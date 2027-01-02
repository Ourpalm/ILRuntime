#if !ILRUNTIME_HARDENED || !ILRUNTIME_PRECOMPILED_ONLY
using ILRuntime.Metadata;
using System;
using System.Collections.Generic;
using System.Linq;
using ILRuntime.Mono.Cecil;
using ILRuntime.Mono.Cecil.Cil;
using ILRuntime.Runtime.Intepreter.OpCodes;
using ILRuntime.Runtime.Intepreter.RegisterVM;

namespace ILRuntime
{
    using Hybrid;
    internal static partial class AssemblyCompiler
    {
        internal static void BuildMethods(PrecompiledAssembly output, IEnumerable<TypeMetadata> owners,
            HashSet<MemberReference> internalRefs, Dictionary<FieldDefinition, int> fieldIndices,
            Func<FieldReference, FieldReferenceMetadata> patchData, ReferenceTable<MethodReferenceMetadata> methods,
            Runtime.Enviorment.AppDomain layoutDomain = null, ModuleDefinition module = null)
        {
            bool pool = output.HasDefinitionMetadata;
            using var types = new ReferenceTable<TypeReferenceMetadata>(pool, (w, x) => x.WriteToStream(w));
            using var fields = new ReferenceTable<FieldReferenceMetadata>(pool, (w, x) => x.WriteToStream(w));
            using var strings = new ReferenceTable<string>(pool, (w, x) => w.Write(x));
            var tables = new List<int[]>();
            var templates = new JITCompiler.TemplateSet(output, tables, layoutDomain);
            int TypeIndex(TypeReference type) => types.Add(TypeReferenceMetadata.Create(type, internalRefs));
            int MethodIndex(MethodReference method) => methods.Add(MethodReferenceMetadata.Create(method, internalRefs));
            foreach (var owner in owners)
            for (int m = 0; m < owner.Methods.Length; m++)
            {
                ref var info = ref owner.Methods[m];
                var definition = info.Definition;
                if (output.HasDefinitionMetadata)
                    info.Overrides = definition.Overrides.Select(MethodIndex).ToArray();
                info.IsRegisterVM = output.Mode != 0;
                if (!definition.HasBody)
                {
                    info.ExceptionHandlers = Array.Empty<ExceptionHandlerMetadata>();
                    info.RegisterCount = checked((short)(definition.Parameters.Count + (definition.HasThis ? 1 : 0)));
                    info.CodeBodyRegister = Array.Empty<OpCodeR>();
                    info.Relocations = Array.Empty<Relocation>();
                    info.CodeBody = Array.Empty<Runtime.Intepreter.OpCodes.OpCode>();
                    continue;
                }
                var body = definition.Body;
#if !ENABLE_NEO_MODE
                if (body.ExceptionHandlers.Any(e => e.HandlerType == ExceptionHandlerType.Filter))
                    throw new NotSupportedException("Legacy exception filter in " + definition.FullName);
#endif
                var instructions = body.Instructions;
                var indices = instructions.Select((ins, index) => (ins, index)).ToDictionary(x => x.ins, x => x.index);
                int Address(Instruction ins) => ins == null ? instructions.Count : indices[ins];
                info.CodeBodyRegister = new OpCodeR[instructions.Count];
                info.Relocations = new Relocation[instructions.Count];
                for (int i = 0; i < instructions.Count; i++)
                {
                    var ins = instructions[i];
                    ref var op = ref info.CodeBodyRegister[i];
                    ref var fix = ref info.Relocations[i];
                    op.Code = RegisterOpcodes.FromCecil(ins.OpCode.Code);
                    switch (ins.Operand)
                    {
                        case MethodReference target:
                            if (output is AssemblyPatchInfo && !owner.IsNew && definition.IsConstructor && ins.OpCode.Code == Code.Call &&
                                target.Name == ".ctor" && (target.DeclaringType.GetElementType().FullName == owner.Definition.FullName ||
                                target.DeclaringType.FullName == owner.Definition.BaseType?.FullName))
                            {
                                fix.Kind = RelocationKind.Constructor;
                                fix.Index = target.Parameters.Count + 1;
                                break;
                            }
                            fix.Kind = RelocationKind.Method;
                            fix.Index = MethodIndex(target);
                            break;
                        case FieldReference field:
                            fix.Kind = RelocationKind.Field;
                            fix.Index = fields.Add(output is AssemblyPatchInfo && field.DeclaringType.Name.Contains("<PrivateImplementationDetails>")
                                ? patchData(field) : FieldReferenceMetadata.Create(field, internalRefs, fieldIndices));
                            break;
                        case TypeReference type:
                            fix.Kind = RelocationKind.Type;
                            fix.Index = TypeIndex(type);
                            break;
                        case string value:
                            fix.Kind = RelocationKind.String;
                            fix.Index = strings.Add(value);
                            break;
                        case Instruction branch:
                            fix.Kind = RelocationKind.Branch;
                            fix.Index = Address(branch);
                            break;
                        case Instruction[] targets:
                            fix.Kind = RelocationKind.Switch;
                            fix.Index = tables.Count;
                            tables.Add(targets.Select(Address).ToArray());
                            break;
                        default:
                            fix.Kind = RelocationKind.Registers;
                            break;
                    }
                }
                info.ExceptionHandlers = body.ExceptionHandlers.Select(e => new ExceptionHandlerMetadata {
                    HandlerType = (byte)e.HandlerType, CatchTypeIndex = e.CatchType == null ? -1 : TypeIndex(e.CatchType),
                    TryStart = Address(e.TryStart), TryEnd = Address(e.TryEnd),
                    FilterStart = e.FilterStart == null ? -1 : Address(e.FilterStart),
                    HandlerStart = Address(e.HandlerStart), HandlerEnd = Address(e.HandlerEnd)
                }).ToArray();
                try
                {
                    if (info.IsRegisterVM) templates.Add(owner, m);
                    else CompileStack(ref info);
                }
                catch (Exception error)
                {
                    throw new InvalidProgramException("Cannot compile " + definition.FullName, error);
                }
#if !ENABLE_NEO_MODE
                foreach (ref var handler in info.ExceptionHandlers.AsSpan())
                    handler.HandlerType = (byte)((ExceptionHandlerType)handler.HandlerType switch
                    {
                        ExceptionHandlerType.Catch => CLR.Method.ExceptionHandlerType.Catch,
                        ExceptionHandlerType.Finally => CLR.Method.ExceptionHandlerType.Finally,
                        ExceptionHandlerType.Fault => CLR.Method.ExceptionHandlerType.Fault,
                        _ => throw new NotSupportedException("Legacy exception handler in " + definition.FullName)
                    });
#endif
            }
            templates.CompileAll();
#if ENABLE_NEO_MODE
            if (layoutDomain != null)
            {
                // Frame layouts may refer to a CLR implementation behind the input's
                // framework facade. Preserve the input scope for forwarded types.
                var scopes = module.GetTypeReferences()
                    .Where(t => t.Scope is AssemblyNameReference && t.Scope.Name == "netstandard")
                    .Select(t => t.Scope).OfType<AssemblyNameReference>().Distinct().ToArray();
                var facade = scopes.SingleOrDefault();
                void UseInputScope(TypeReferenceMetadata signature)
                {
                    if (signature.ElementType != null) UseInputScope(signature.ElementType);
                    if (signature.GenericArguments != null)
                        foreach (var argument in signature.GenericArguments) UseInputScope(argument.Value);
                    if (signature.AssemblyIdentity == null || signature.AssemblyIdentity == output.Name ||
                        signature.AssemblyIdentity == facade.FullName) return;
                    var forwarded = Type.GetType(signature.Name + ", " + facade.FullName, false);
                    if (forwarded != null && forwarded.Assembly.FullName == signature.AssemblyIdentity)
                        signature.AssemblyIdentity = facade.FullName;
                }
                templates.TypeIndex = type => {
                    var signature = TypeReferenceMetadata.Create(type, module, internalRefs);
                    if (facade != null) UseInputScope(signature);
                    return types.Add(signature);
                };
                templates.MethodIndex = method => methods.Add(MethodReferenceMetadata.Create(method, module, internalRefs));
                templates.LowerMethods(methods.Count);
            }
#endif
            output.TypeReferences = types.ToArray();
            output.FieldReferences = fields.ToArray();
            output.StringReferences = strings.ToArray();
            output.JumpTables = tables.ToArray();
        }
    }
}
#endif
