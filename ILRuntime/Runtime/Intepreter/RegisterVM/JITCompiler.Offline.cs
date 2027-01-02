#if ENABLE_NEO_MODE
using System;
using System.Collections.Generic;
using System.Linq;
using ILRuntime.CLR.Method;
using ILRuntime.CLR.TypeSystem;
using ILRuntime.Metadata;
using ILRuntime.Mono.Cecil;
using ILRuntime.Mono.Cecil.Cil;
using ILRuntime.Runtime.Intepreter.OpCodes;

namespace ILRuntime.Runtime.Intepreter.RegisterVM
{
    partial struct JITCompiler
    {
        internal sealed partial class TemplateSet
        {
            internal Func<IType, int> TypeIndex;
            internal Func<IMethod, int> MethodIndex;
            readonly HashSet<TypeDefinition> virtualOwners = new HashSet<TypeDefinition>();

            internal bool RequiresDispatch(IMethod target) =>
                target.DeclearingType is ILType type && virtualOwners.Contains(type.TypeDefinition);

            internal void LowerMethods(int methodCount)
            {
                foreach (var entry in assembly.Types)
                    if (entry.RequiresVirtualBinding) virtualOwners.Add(entry.Definition);
                var targets = new MethodReference[methodCount];
                foreach (var pair in compiled)
                {
                    var definition = pair.Key;
                    var entry = methods[definition];
                    ref var info = ref entry.Owner.Methods[entry.Index];
                    try
                    {
                        info.SymbolLength = info.CodeBodyRegister.Length;
                        var template = CreateTemplate(info, pair.Value, targets);
                        info.RequiresBinding = RequiresBinding(template);
                        if (info.RequiresBinding) continue;

                        var owner = (ILType)layoutDomain.GetType(definition.DeclaringType.GetHashCode());
                        var method = definition.IsConstructor && definition.IsStatic
                            ? (ILMethod)owner.GetStaticConstroctor() : (ILMethod)owner.GetMethod(definition);
                        var compiler = new JITCompiler(layoutDomain, owner, method) { offline = this };
                        var diagnostics = layoutDomain.OfflineFrame = new OfflineFrame(assembly.DebugSymbols != null);
                        var redirections = compiler.LowerTemplate(template, out var frame);
                        // Pointer arithmetic and raw memory accesses use the consumer's
                        // native width, even though their VM slots are always eight bytes.
                        if (diagnostics.UsesNativeWidth)
                        {
                            info.RequiresBinding = true;
                            continue;
                        }
                        frame.Redirections = redirections;
                        frame.CodeBody = null;
                        info.Frame = new System.Runtime.CompilerServices.StrongBox<CompiledFrame>(frame);
                        info.FrameData = FrameWriter.Encode(frame, TypeIndex, diagnostics, method.SymbolAddresses);
                        info.CodeBodyRegister = null;
                        info.Relocations = null;
                        info.ExceptionHandlers = null;
                    }
                    catch (Exception error)
                    {
                        throw new InvalidProgramException("Cannot lower " + definition.FullName, error);
                    }
                }
                layoutDomain.OfflineFrame = null;
                RetainTemplateSwitches();
            }

            void RetainTemplateSwitches()
            {
                // Final frames carry their own expanded targets. Only templates
                // still refer to the module table using pre-expansion addresses.
                var retained = new List<int[]>();
                foreach (var owner in assembly.Types)
                foreach (ref var info in owner.Methods.AsSpan())
                {
                    if (!info.RequiresBinding) continue;
                    for (int pc = 0; pc < info.Relocations.Length; pc++)
                    {
                        ref var fix = ref info.Relocations[pc];
                        if (fix.Kind != RelocationKind.Switch) continue;
                        var targets = switches[fix.Index];
                        fix.Index = info.CodeBodyRegister[pc].Operand = retained.Count;
                        retained.Add(targets);
                    }
                }
                switches.Clear();
                switches.AddRange(retained);
            }

            MethodBodyData CreateTemplate(MethodMetadata info, SymbolicBody body, MethodReference[] targets)
            {
                var definition = info.Definition;
                var tokens = new object[info.Relocations.Length];
                var constraints = new TypeReference[tokens.Length];
                for (int pc = 0; pc < tokens.Length; pc++)
                {
                    var fix = info.Relocations[pc];
                    var source = body.Sources[pc];
                    switch (fix.Kind)
                    {
                        case RelocationKind.Local: tokens[pc] = definition.Body.Variables[fix.Index].VariableType; break;
                        case RelocationKind.Switch: tokens[pc] = switches[fix.Index]; break;
                        case RelocationKind.Method:
                            var call = (MethodReference)source.Operand;
                            tokens[pc] = ModuleBuilder.DependsOnInstance(call) ? call : targets[fix.Index] ??= call;
                            if (source.Previous?.OpCode.Code == Code.Constrained)
                                constraints[pc] = (TypeReference)source.Previous.Operand;
                            break;
                        case RelocationKind.Field:
                        case RelocationKind.Type: tokens[pc] = source.Operand; break;
                        case RelocationKind.Registers:
                        case RelocationKind.Catch:
                        case RelocationKind.String: break;
                        default: throw new InvalidProgramException(fix.Kind.ToString());
                    }
                }
                return new MethodBodyData {
                    Info = info, Bindings = tokens, Constraints = constraints,
                    CatchTypes = definition.Body.ExceptionHandlers.Select(e => e.CatchType).ToArray()
                };
            }

            // A generic declaration alone does not make its execution data instance-specific.
            static bool RequiresBinding(MethodBodyData template)
            {
                // CLR array element mapping and ref/out signature rejection must
                // occur at method initialization, just as they do for DLL input.
                bool InterpretedNullable(TypeReference type) =>
                    type is GenericInstanceType generic && generic.ElementType.FullName == "System.Nullable`1" &&
                    generic.GenericArguments[0].GetElementType() is TypeDefinition local &&
                    local.Module == template.Info.Definition.Module;
                bool NullableReference(TypeReference type) => type is ByReferenceType reference &&
                    reference.ElementType.GetElementType().FullName == "System.Nullable`1";

                var def = template.Info.Definition;
                if (def.ReturnType.ContainsGenericParameter ||
                    def.Parameters.Any(p => p.ParameterType.ContainsGenericParameter) ||
                    def.Body.Variables.Any(v => v.VariableType.ContainsGenericParameter) ||
                    template.CatchTypes.Any(t => t?.ContainsGenericParameter == true))
                    return true;

                for (int pc = 0; pc < template.Bindings.Length; pc++)
                {
                    if (template.Constraints[pc]?.ContainsGenericParameter == true) return true;
                    switch (template.Bindings[pc])
                    {
                        case TypeReference type:
                            if (type.ContainsGenericParameter) return true;
                            if (template.Info.CodeBodyRegister[pc].Code == OpCodeREnum.Newarr &&
                                InterpretedNullable(type)) return true;
                            // Standalone native sizeof follows the execution platform.
                            if (template.Info.CodeBodyRegister[pc].Code == OpCodeREnum.Sizeof &&
                                (type.IsPointer || type.MetadataType == MetadataType.IntPtr ||
                                type.MetadataType == MetadataType.UIntPtr)) return true;
                            break;
                        case FieldReference field:
                            if (field.DeclaringType.ContainsGenericParameter) return true;
                            break;
                        case MethodReference call:
                            if (ModuleBuilder.DependsOnInstance(call)) return true;
                            if (!(call.DeclaringType.GetElementType() is TypeDefinition) &&
                                (NullableReference(call.ReturnType) || call.Parameters.Any(p => NullableReference(p.ParameterType))))
                                return true;
                            break;
                    }
                }
                return false;
            }
        }
    }
}
#endif
