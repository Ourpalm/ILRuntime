using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ILRuntime.Hybrid;
using ILRuntime.Mono.Cecil;
using ILRuntime.Mono.Cecil.Cil;
using ILRuntime.Runtime.Intepreter.OpCodes;

namespace ILRuntime
{
    public partial class PrecompiledAssembly
    {
        internal byte[] Metadata { get; private set; }
        internal readonly Dictionary<MethodDefinition, Dictionary<(NeoRelocation, int), MemberReference>> Tokens =
            new Dictionary<MethodDefinition, Dictionary<(NeoRelocation, int), MemberReference>>();

#if !ILRUNTIME_HARDENED || !ILRUNTIME_PRECOMPILED_ONLY
        // Cecil encodes TypeSpec and MethodSpec relative to the declaring method.
        // A token manifest per method preserves that context, including !n vs !!n.
        internal void BuildMetadata(ModuleDefinition module)
        {
            var original = Types.SelectMany(t => t.Methods).Select(m => m.Definition)
                .Where(m => m.HasBody).ToDictionary(m => m, m => m.Body);
            try
            {
                foreach (var info in Types.SelectMany(t => t.Methods))
                {
                    var method = info.Definition;
                    if (!method.HasBody) continue;
                    var source = original[method];
                    var body = new MethodBody(method) { InitLocals = source.InitLocals };
                    foreach (var local in source.Variables) body.Variables.Add(new VariableDefinition(local.VariableType));
                    var il = body.GetILProcessor();
                    void Record(MemberReference token)
                    {
                        switch (token)
                        {
                            case TypeReference t: il.Emit(OpCodes.Ldtoken, t); break;
                            case MethodReference m: il.Emit(OpCodes.Ldtoken, m); break;
                            case FieldReference f: il.Emit(OpCodes.Ldtoken, f); break;
                            default:
#if DEBUG
                                throw new InvalidDataException(method.FullName);
#else
                                throw new InvalidDataException();
#endif
                        }
                        il.Emit(OpCodes.Pop);
                    }
                    if (!info.IsRegisterVM)
                    {
                        foreach (var ins in source.Instructions)
                            if (ins.Operand is MemberReference member) Record(member);
                    }
                    else for (int i = 0; i < info.Relocations.Length; i++)
                    {
                        var fix = info.Relocations[i];
                        if (fix.Kind == NeoRelocation.Type || fix.Kind == NeoRelocation.Method || fix.Kind == NeoRelocation.Field)
                            Record(Tokens[method][(fix.Kind, fix.Index)]);
                        var op = info.CodeBodyRegister[i];
                        if (op.Code == OpCodeREnum.Callvirt && op.Operand4 != 0)
                            Record(Tokens[method][(NeoRelocation.Type, op.Operand4 - 1)]);
                    }
                    foreach (var handler in source.ExceptionHandlers)
                        if (handler.CatchType != null) Record(handler.CatchType);
                    il.Emit(OpCodes.Ldnull);
                    il.Emit(OpCodes.Throw);
                    method.Body = body;
                }
                using var stream = new MemoryStream();
                module.Write(stream);
                Metadata = stream.ToArray();
            }
            finally
            {
                foreach (var pair in original) pair.Key.Body = pair.Value;
                Tokens.Clear();
            }
        }
#endif

        internal ModuleDefinition CreateModule(IAssemblyResolver resolver, Dictionary<TypeDefinition, NeoPatchBody[]> templates)
        {
            if (!UsesMetadataPools || Metadata == null)
#if DEBUG
                throw new NotSupportedException("Missing runtime metadata. Recompile the assembly with the current compiler.");
#else
                throw new NotSupportedException();
#endif
            var parameters = new ReaderParameters { AssemblyResolver = resolver };
            if (heaps != null)
            {
                parameters.ReadMetadataString = heaps.Name;
                parameters.ReadMetadataBlob = heaps.Blob;
            }
            var module = ModuleDefinition.ReadModule(new MemoryStream(Metadata, false), parameters);
            var definitions = module.GetTypes().Where(t => t.Name != "<Module>" || t.HasMethods || t.HasFields).ToArray();
            if (module.Assembly.Name.FullName != Name || definitions.Length != Types.Length)
#if DEBUG
                throw new InvalidDataException("ILC assembly identity mismatch");
#else
                throw new InvalidDataException();
#endif
            int methodId = 0;
            for (int i = 0; i < Types.Length; i++)
            {
                var type = definitions[i];
                var info = Types[i];
                type.GetTypeNames(out var ns, out var name);
                if (name != info.Name || ns != info.Namespace || type.Methods.Count != info.Methods.Length ||
                    type.Fields.Count != info.Fields.Length || type.Attributes != info.Attributes)
#if DEBUG
                    throw new InvalidDataException(type.FullName);
#else
                    throw new InvalidDataException();
#endif
                for (int j = 0; j < type.Fields.Count; j++)
                {
                    var field = type.Fields[j];
                    var data = info.Fields[j];
                    if (field.Name != data.Name || field.Attributes != data.Attributes)
#if DEBUG
                        throw new InvalidDataException(field.FullName);
#else
                        throw new InvalidDataException();
#endif
                    if (field.IsStatic != data.IsStatic || field.InitialValue.Length != (data.InitialValues?.Length ?? 0))
#if DEBUG
                        throw new InvalidDataException(field.FullName);
#else
                        throw new InvalidDataException();
#endif
                    if (data.InitialValues != null && data.InitialValues.Length != 0)
                    {
                        if (!field.InitialValue.SequenceEqual(data.InitialValues))
#if DEBUG
                            throw new InvalidDataException(field.FullName);
#else
                            throw new InvalidDataException();
#endif
                        field.InitialValue = data.InitialValues;
                    }
                }
                if (!type.HasMethods) continue;
                var bodies = new NeoPatchBody[type.Methods.Count];
                for (int j = 0; j < bodies.Length; j++, methodId++)
                    bodies[j] = Attach(type.Methods[j], info.Methods[j], methodId);
                templates.Add(type, bodies);
            }
            return module;
        }

        NeoPatchBody Attach(MethodDefinition method, MethodPatchInfo info, int methodId)
        {
            if (DebugSymbols != null && method.MetadataToken.RID != methodId + 1) throw new InvalidDataException();
            if (method.Name != info.Name || method.Attributes != info.Attributes || method.IsStatic != info.IsStatic ||
                method.Parameters.Count != info.Parameters.Length || method.GenericParameters.Count != info.GenericParameters.Length ||
                method.HasBody != ((info.IsRegisterVM ? info.CodeBodyRegister.Length : info.CodeBody.Length) != 0))
#if DEBUG
                throw new InvalidDataException(method.FullName);
#else
                throw new InvalidDataException();
#endif
            if (!method.HasBody) return null;
            var body = method.Body;
            if (body.Variables.Count != info.LocalVariables.Length)
#if DEBUG
                throw new InvalidDataException(method.FullName);
#else
                throw new InvalidDataException();
#endif
            int cursor = 0;
            T Next<T>() where T : MemberReference
            {
                if (cursor + 2 > body.Instructions.Count || body.Instructions[cursor].OpCode.Code != Code.Ldtoken ||
                    !(body.Instructions[cursor].Operand is T value) || body.Instructions[cursor + 1].OpCode.Code != Code.Pop)
#if DEBUG
                    throw new InvalidDataException("Invalid token manifest in " + method.FullName);
#else
                    throw new InvalidDataException();
#endif
                cursor += 2;
                return value;
            }
            var tokens = new object[info.IsRegisterVM ? info.Relocations.Length : info.CodeBody.Length];
            var constraints = new TypeReference[tokens.Length];
            if (!info.IsRegisterVM)
            {
                for (int i = 0; i < tokens.Length; i++)
                {
                    var op = info.CodeBody[i];
                    switch (op.Code)
                    {
                        case OpCodeEnum.Switch: tokens[i] = JumpTables[op.TokenInteger]; break;
                        case OpCodeEnum.Ldstr: tokens[i] = Literal(checked((int)op.TokenLong)); break;
                        case OpCodeEnum.Call: case OpCodeEnum.Callvirt: case OpCodeEnum.Newobj:
                        case OpCodeEnum.Ldftn: case OpCodeEnum.Ldvirtftn:
                            tokens[i] = Next<MethodReference>(); break;
                        case OpCodeEnum.Ldfld: case OpCodeEnum.Stfld: case OpCodeEnum.Ldflda:
                        case OpCodeEnum.Ldsfld: case OpCodeEnum.Stsfld: case OpCodeEnum.Ldsflda:
                            tokens[i] = Next<FieldReference>(); break;
                        case OpCodeEnum.Ldtoken: tokens[i] = Next<MemberReference>(); break;
                        case OpCodeEnum.Constrained: case OpCodeEnum.Box: case OpCodeEnum.Unbox:
                        case OpCodeEnum.Unbox_Any: case OpCodeEnum.Initobj: case OpCodeEnum.Isinst:
                        case OpCodeEnum.Newarr: case OpCodeEnum.Stobj: case OpCodeEnum.Ldobj:
                        case OpCodeEnum.Castclass: case OpCodeEnum.Cpobj: case OpCodeEnum.Sizeof:
                        case OpCodeEnum.Ldelem_Any: case OpCodeEnum.Stelem_Any: case OpCodeEnum.Ldelema:
                            tokens[i] = Next<TypeReference>(); break;
                    }
                }
            }
            else for (int i = 0; i < tokens.Length; i++)
            {
                var fix = info.Relocations[i];
                switch (fix.Kind)
                {
                    case NeoRelocation.Registers: case NeoRelocation.Catch: break;
                    case NeoRelocation.Local: tokens[i] = body.Variables[fix.Index].VariableType; break;
                    case NeoRelocation.Switch: tokens[i] = JumpTables[fix.Index]; break;
                    case NeoRelocation.String: tokens[i] = Literal(fix.Index); break;
                    case NeoRelocation.Type: tokens[i] = Next<TypeReference>(); break;
                    case NeoRelocation.Field:
                        var field = Next<FieldReference>();
                        if (field.Name != FieldReferences[fix.Index].Name)
#if DEBUG
                            throw new InvalidDataException("Field reference mismatch in " + method.FullName);
#else
                            throw new InvalidDataException();
#endif
                        tokens[i] = field;
                        break;
                    case NeoRelocation.Method:
                        var target = Next<MethodReference>();
                        var reference = MethodReferences[fix.Index];
                        var declaration = reference.IsGenericInstance ? reference.GenericDefinition : reference;
                        if (target.Name != declaration.Name || target.Parameters.Count != declaration.Parameters.Length ||
                            target.IsGenericInstance != reference.IsGenericInstance || target.HasThis == declaration.IsStatic ||
                            target.GetElementMethod().GenericParameters.Count != declaration.GenericArity)
#if DEBUG
                            throw new InvalidDataException("Method reference mismatch in " + method.FullName);
#else
                            throw new InvalidDataException();
#endif
                        tokens[i] = target;
                        var op = info.CodeBodyRegister[i];
                        if (op.Code == OpCodeREnum.Callvirt && op.Operand4 != 0) constraints[i] = Next<TypeReference>();
                        break;
                    default:
#if DEBUG
                        throw new InvalidDataException(fix.Kind.ToString());
#else
                        throw new InvalidDataException();
#endif
                }
            }
            var catches = info.ExceptionHandlers.Select(h => h.CatchTypeIndex < 0 ? null : Next<TypeReference>()).ToArray();
            if (cursor + 2 != body.Instructions.Count || body.Instructions[cursor].OpCode.Code != Code.Ldnull ||
                body.Instructions[cursor + 1].OpCode.Code != Code.Throw)
#if DEBUG
                throw new InvalidDataException(method.FullName);
#else
                throw new InvalidDataException();
#endif
            body.Instructions.Clear();
            return new NeoPatchBody {
                Info = info, Bindings = tokens, Constraints = constraints, CatchTypes = catches
            };
        }

    }
}

namespace ILRuntime.Runtime.Enviorment
{
    public partial class AppDomain
    {
        // Never let Cecil probe the file system for business modules, including on deferred reads.
        sealed class IlcResolver : IAssemblyResolver
        {
            readonly List<ModuleDefinition> modules;
            internal IlcResolver(List<ModuleDefinition> modules) => this.modules = modules;
            public AssemblyDefinition Resolve(AssemblyNameReference name)
            {
                var match = modules.SingleOrDefault(m => m.Assembly.Name.FullName == name.FullName);
                return match?.Assembly ?? throw new AssemblyResolutionException(name);
            }
            public AssemblyDefinition Resolve(AssemblyNameReference name, ReaderParameters parameters) => Resolve(name);
            public void Dispose() { }
        }

        CLR.TypeSystem.IType ResolveIlcType(string fullName, string identity)
        {
            var definition = loadedModules.SingleOrDefault(m => m.Assembly.Name.FullName == identity);
            if (definition != null)
            {
                var type = definition.GetType(fullName);
                if (type == null) throw new TypeLoadException(fullName + ", " + identity);
                return mapTypeToken[type.GetHashCode()];
            }
            var host = referenceAssemblies.Concat(loadedAssemblies).Distinct()
                .SingleOrDefault(a => a.FullName == identity);
            var name = fullName.Replace('/', '+');
            if (host != null) return GetType(host.GetType(name, true));
            // Framework facades (netstandard, System.Runtime) can be forwarded by the host.
            var facade = new System.Reflection.AssemblyName(identity).Name;
            if (facade != "netstandard" && facade != "mscorlib" && facade != "System.Runtime")
                throw new TypeLoadException(name + ", " + identity);
#if ENABLE_IL2CPP
            // Unity strips the netstandard facade. Resolve its types only in the
            // framework implementation assemblies of the Unity .NET Standard profile.
            var forwarded = loadedAssemblies.Where(a =>
            {
                var assemblyName = a.GetName().Name;
                return assemblyName == "mscorlib" || assemblyName == "System" || assemblyName == "System.Core" ||
                    assemblyName == "System.Xml" || assemblyName == "System.Xml.Linq" ||
                    assemblyName == "System.Numerics" || assemblyName == "System.Data" ||
                    assemblyName == "System.Net.Http" || assemblyName == "System.Runtime.Serialization" ||
                    assemblyName == "System.IO.Compression" || assemblyName == "System.IO.Compression.FileSystem";
            }).Select(a => a.GetType(name, false)).Where(t => t != null).Distinct().SingleOrDefault();
#else
            var forwarded = Type.GetType(name + ", " + identity, false);
#endif
            if (forwarded == null) throw new TypeLoadException(name + ", " + identity);
            return GetType(forwarded);
        }

        void LoadPrecompiledModule(Stream stream)
        {
            using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true);
            var assembly = PrecompiledAssembly.FromStream(reader, assemblyMetadataKey);
            if (loadedModules.Any(m => m.Assembly.Name.FullName == assembly.Name))
                throw new InvalidOperationException("Already loaded " + assembly.Name);
            var templates = new Dictionary<TypeDefinition, NeoPatchBody[]>();
            var module = assembly.CreateModule(new IlcResolver(loadedModules), templates);
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
            if (assembly.DebugSymbols != null)
                DebugModuleStreams.Add(module.Mvid, new MemoryStream(assembly.Metadata, false));
#endif
            module.AttributeEnumUnderlyingType = reference =>
            {
                var type = GetType(reference, null, null);
                if (!type.IsEnum)
#if DEBUG
                    throw new InvalidDataException(reference.FullName);
#else
                    throw new InvalidDataException();
#endif
                if (type is CLR.TypeSystem.ILType il)
                    return il.TypeDefinition.Fields.Single(field => !field.IsStatic).FieldType;
                return module.ImportReference(Enum.GetUnderlyingType(type.TypeForCLR));
            };
            InitializeFromModule(module, templates, assembly.DebugSymbols);
        }
    }
}
