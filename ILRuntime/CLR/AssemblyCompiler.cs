#if !ILRUNTIME_HARDENED || !ILRUNTIME_PRECOMPILED_ONLY
using ILRuntime.Metadata;
using System;
using System.Collections.Generic;
using System.Linq;
using ILRuntime.Hybrid;
using ILRuntime.Mono.Cecil;
using ILRuntime.Runtime.Intepreter.OpCodes;
using VariableDefinition = ILRuntime.Mono.Cecil.Cil.VariableDefinition;

namespace ILRuntime
{
    internal static partial class AssemblyCompiler
    {
#if ENABLE_NEO_MODE
        public static PrecompiledAssembly Compile(ModuleDefinition module) => Compile(module, false);
        public static PrecompiledAssembly Compile(ModuleDefinition module, bool debug, IEnumerable<Type> binderTypes = null)
#else
        public static PrecompiledAssembly Compile(ModuleDefinition module, bool register) => Compile(module, register, false);
        public static PrecompiledAssembly Compile(ModuleDefinition module, bool register, bool debug)
#endif
        {
#if ILRUNTIME_HARDENED
            if (debug) throw new NotSupportedException("Hardened ILC cannot contain symbols");
#endif
            if (debug && !module.HasSymbols) throw new InvalidOperationException("Missing input symbols");
            var output = new PrecompiledAssembly {
                Name = module.Assembly.Name.FullName, HasDefinitionMetadata = true, UsesMetadataPools = true
            };
#if !ENABLE_NEO_MODE
            output.Mode = (byte)(register ? 1 : 0);
#endif
            if (debug) output.DebugSymbols = new EmbeddedSymbols();
            var members = new DefinitionSet();
            var fieldIds = new Dictionary<FieldDefinition, int>();
            var definitions = module.GetTypes().Where(t => t.Name != "<Module>" || t.HasMethods || t.HasFields).ToArray();
            foreach (var type in definitions)
            {
                members.Add(type);
                foreach (var method in type.Methods) members.Add(method);
                foreach (var field in type.Fields)
                {
                    members.Add(field);
                    fieldIds.Add(field, fieldIds.Count + 1);
                }
            }
            TypeReferenceMetadata Signature(TypeReference type) => TypeReferenceMetadata.Create(type, members);
            output.Types = definitions.Select(t => new TypeMetadata {
                Definition = t, IsGenericDefinition = t.HasGenericParameters, Attributes = t.Attributes,
                Interfaces = t.Interfaces.Select(i => Signature(i.InterfaceType)).ToArray(),
                GenericParameters = t.GenericParameters.Select(g => g.Name).ToArray(),
                BaseType = t.BaseType == null ? null : Signature(t.BaseType),
                Fields = t.Fields.Select(f => new FieldMetadata {
                    Definition = f, Name = f.Name, FieldType = Signature(f.FieldType), Attributes = f.Attributes,
                    IsStatic = f.IsStatic, InitialValues = f.InitialValue
                }).ToArray(),
                Methods = t.Methods.Select(m => new MethodMetadata {
                    Definition = m, Name = m.Name, IsStatic = m.IsStatic, ReturnType = Signature(m.ReturnType), Attributes = m.Attributes,
                    GenericParameters = m.GenericParameters.Select(g => Signature(g)).ToArray(),
                    Parameters = m.Parameters.Select(p => Signature(p.ParameterType)).ToArray(),
                    LocalVariables = m.HasBody ? m.Body.Variables.Select(v => Signature(v.VariableType)).ToArray()
                        : Array.Empty<TypeReferenceMetadata>()
                }).ToArray()
            }).ToArray();
            foreach (var owner in output.Types)
            {
                owner.Definition.GetTypeNames(out var ns, out var name);
                owner.Namespace = ns;
                owner.Name = name;
            }
            using var methods = new ReferenceTable<MethodReferenceMetadata>(true, (w, x) => x.WriteToStream(w));
#if ENABLE_NEO_MODE
            var domain = new Runtime.Enviorment.AppDomain { SuppressStaticConstructor = true, ComputingPrecompiledLayout = true };
            try
            {
                if (binderTypes != null)
                {
                    domain.PrecompiledBinderTypes = new HashSet<Type>();
                    foreach (var type in binderTypes)
                    {
                        if (!type.IsValueType || type.ContainsGenericParameters || !domain.PrecompiledBinderTypes.Add(type))
                            throw new ArgumentException($"Invalid or duplicate ValueTypeBinder type: {type}");
                    }
                }
                domain.InitializeFromModule(module);
                var bindings = new Dictionary<TypeDefinition, bool>();
                bool RequiresBinding(TypeDefinition definition)
                {
                    if (bindings.TryGetValue(definition, out var required)) return required;
                    // A host may supply adaptor implementations or register CLR interfaces.
                    // Keep virtual calls symbolic until those choices are known.
                    if (definition.Module != module)
                        return definition.FullName != "System.Object" && definition.FullName != "System.Enum" &&
                            definition.FullName != "System.ValueType" && definition.FullName != "System.MulticastDelegate";
                    required = definition.BaseType != null && RequiresBinding(definition.BaseType.Resolve()) ||
                        definition.Interfaces.Any(i => RequiresBinding(i.InterfaceType.Resolve()));
                    bindings.Add(definition, required);
                    return required;
                }
                foreach (var owner in output.Types)
                {
                    owner.RequiresVirtualBinding = owner.IsGenericDefinition || RequiresBinding(owner.Definition);
                    // An open generic has no fixed field offsets until its type arguments are bound.
                    if (owner.IsGenericDefinition) continue;
                    try
                    {
                        var type = (CLR.TypeSystem.ILType)domain.GetType(owner.Definition.GetHashCode());
                        var slots = owner.RequiresVirtualBinding ? Array.Empty<int>() : type.NeoVTable.Select(method =>
                            methods.Add(MethodReferenceMetadata.Create(method, module, members))).ToArray();
                        owner.Layout = new PrecompiledTypeLayout(type.TotalPrimitiveSize, type.TotalReferenceCount, slots);
                        owner.InterfaceOffsets = owner.RequiresVirtualBinding ? Array.Empty<(string, int)>() :
                            type.GetNeoInterfaceOffsets().Select(x => (x.Key.FullName, x.Value)).ToArray();
                        owner.StaticPrimitiveBytes = type.StaticTotalPrimitiveSize;
                        owner.StaticReferenceCount = type.StaticTotalReferenceCount;
                        int instance = type.FieldStartIndex, statics = 0;
                        foreach (ref var field in owner.Fields.AsSpan())
                        {
                            var offset = field.IsStatic ? type.GetStaticFieldOffset(statics++) : type.GetFieldOffset(instance++);
                            field.PrimitiveOffset = offset.PrimitiveOffset;
                            field.ReferenceOffset = offset.ReferenceOffset;
                        }
                    }
                    catch (Exception error) { throw new TypeLoadException(owner.Definition.FullName, error); }
                }
                BuildMethods(output, output.Types, members, fieldIds, null, methods, domain, module);
                output.MethodReferences = methods.ToArray();
            }
            finally { domain.Dispose(); }
#else
            BuildMethods(output, output.Types, members, fieldIds, null, methods);
            output.MethodReferences = methods.ToArray();
#endif
            if (debug) output.DebugSymbols.Encode(output);
            output.declarations = DeclarationWriter.Encode(module, definitions, members);
            return output;
        }

        static void CompileStack(ref MethodMetadata info)
        {
            var method = info.Definition;
            var instructions = method.Body.Instructions;
            var code = new OpCode[instructions.Count];
            for (int i = 0; i < instructions.Count; i++)
            {
                var ins = instructions[i];
                var fix = info.Relocations[i];
                ref var op = ref code[i];
                op.Code = (OpCodeEnum)ins.OpCode.Code;
                switch (fix.Kind)
                {
                    case RelocationKind.Branch:
                    case RelocationKind.Switch: op.TokenInteger = fix.Index; break;
                    case RelocationKind.Method:
                        if (op.Code == OpCodeEnum.Ldtoken)
                        {
                            op.TokenInteger = 2;
                            op.TokenLong = fix.Index;
                        }
                        else op.TokenInteger = fix.Index + 1;
                        break;
                    case RelocationKind.String:
                    case RelocationKind.Field: op.TokenLong = fix.Index; break;
                    case RelocationKind.Type:
                        if (op.Code == OpCodeEnum.Ldtoken)
                        {
                            op.TokenInteger = 1;
                            op.TokenLong = fix.Index;
                        }
                        else op.TokenInteger = fix.Index;
                        if (op.Code == OpCodeEnum.Constrained)
                        {
                            if (ins.Next.OpCode.Code != Mono.Cecil.Cil.Code.Callvirt)
                                throw new InvalidProgramException(method.FullName);
                            op.TokenLong = info.Relocations[i + 1].Index + 1;
                        }
                        break;
                    case RelocationKind.Registers:
                        switch (ins.Operand)
                        {
                            case null: break;
                            case VariableDefinition v: op.TokenInteger = v.Index; break;
                            case ParameterDefinition p: op.TokenInteger = p.Index + (method.HasThis ? 1 : 0); break;
                            case byte b: op.TokenInteger = b; break;
                            case sbyte b: op.TokenInteger = b; break;
                            case int n: op.TokenInteger = n; break;
                            case long n: op.TokenLong = n; break;
                            case float f: op.TokenInteger = BitConverter.SingleToInt32Bits(f); break;
                            case double d: op.TokenLong = BitConverter.DoubleToInt64Bits(d); break;
                            default: throw new NotSupportedException(method.FullName + " " + ins);
                        }
                        break;
                    default: throw new NotSupportedException(method.FullName + " " + ins);
                }
            }
            foreach (ref var handler in info.ExceptionHandlers.AsSpan())
            {
                handler.TryEnd--;
                handler.HandlerEnd--;
            }
            info.CodeBody = code;
            info.CodeBodyRegister = null;
            info.Relocations = null;
        }
    }
}
#endif
