using System;
using ILRuntime.Metadata;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ILRuntime.Hybrid;
using ILRuntime.Mono.Cecil;
using ILRuntime.Mono.Cecil.Cil;
using ILRuntime.Runtime.Intepreter.OpCodes;

namespace ILRuntime
{
    internal partial class PrecompiledAssembly
    {
#if ENABLE_NEO_MODE
        internal byte[] Bodies;
        internal MemoryStream OpenBody(MethodMetadata info) =>
            new MemoryStream(Bodies, info.BodyOffset, info.BodyLength, false);
#endif
        internal byte[] declarations;
        IlcProtection declarationPool;
        int declarationId;
        byte[] Declarations => declarationPool == null ? declarations : declarationPool.GetBlob(declarationId);

#if DEBUG && !DISABLE_ILRUNTIME_DEBUG && !ILRUNTIME_HARDENED
        internal byte[] ExportDeclarations()
        {
            using var data = new MemoryStream();
            using var w = new PooledMetadataWriter(data, null);
            w.Write(Magic);
            w.Write(Name);
            WriteTable(w, MethodReferences, m => m.WriteToStream(w));
            WriteTable(w, Types, t => t.WriteToStream(w, null));
            foreach (var type in Types) type.WriteMetadata(w);
            w.Write(Declarations);
            return data.ToArray();
        }
#endif

#if !ILRUNTIME_HARDENED
        public static ModuleDefinition ReadDebugDeclarations(Stream data)
        {
            using var r = new PooledMetadataReader(data, new MetadataPools(), null);
            if (r.ReadUInt32() != Magic) throw new InvalidDataException();
            var a = new PrecompiledAssembly { Name = r.ReadString() };
            a.MethodReferences = ReadTable(r, MethodReferenceMetadata.FromStream);
            a.Types = ReadTable(r, input => TypeMetadata.FromStream(input, null));
            foreach (var t in a.Types) t.ReadMetadata(r);
            using var declarationsReader = new PooledMetadataReader(data, new MetadataPools(), null);
            return new ModuleBuilder(a, declarationsReader, null).Build();
        }
#endif

        internal ModuleDefinition CreateModule(IAssemblyResolver resolver, Dictionary<TypeDefinition, MethodBodyData[]> templates)
        {
            if (!UsesMetadataPools) throw new NotSupportedException();
            var bytes = declarationPool == null ? new ArraySegment<byte>(declarations)
                : declarationPool.OpenDeclarations(declarationId);
            ModuleBuilder builder;
            ModuleDefinition module;
            try
            {
                using var stream = new MemoryStream(bytes.Array, bytes.Offset, bytes.Count, false);
                using var input = new PooledMetadataReader(stream, new MetadataPools(), null);
                builder = new ModuleBuilder(this, input, resolver);
                module = builder.Build();
            }
            finally
            {
                if (declarationPool != null) System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes.AsSpan());
            }
            for (int i = 0; i < Types.Length; i++)
            {
                var type = builder.Types[i];
                var bodies = new MethodBodyData[type.Methods.Count];
                for (int j = 0; j < bodies.Length; j++)
                    bodies[j] = Attach(type.Methods[j], Types[i].Methods[j], builder);
                templates.Add(type, bodies);
            }
            // Only the debug exporter needs the declaration records after linking.
            if (DebugSymbols == null)
            {
                declarations = null;
                Types = null;
            }
            return module;
        }

#if ILRUNTIME_HARDENED && ILRUNTIME_PRECOMPILED_ONLY
        // Hardened AOT checks deferred template references when decoding the method.
        void CheckBindingIndices()
        {
            foreach (var t in Types)
            foreach (var m in t.Methods)
            {
                if (!m.IsRegisterVM) throw new InvalidDataException();
#if ENABLE_NEO_MODE
                if (UsesMetadataPools && m.CodeBodyRegister == null) continue;
#endif
                CheckBindingIndices(m);
            }
        }

        void CheckBindingIndices(MethodMetadata m)
        {
            foreach (var h in m.ExceptionHandlers)
                if (h.CatchTypeIndex < -1 || h.CatchTypeIndex >= TypeReferences.Length) throw new InvalidDataException();
            for (int i = 0; i < m.Relocations.Length; i++)
            {
                var fix = m.Relocations[i];
                if (fix.Kind == RelocationKind.Registers) continue;
                int count = fix.Kind switch {
                    RelocationKind.Local => m.LocalVariables.Length,
                    RelocationKind.Catch => m.ExceptionHandlers.Length,
                    RelocationKind.Switch => JumpTables.Length,
                    RelocationKind.String => StringCount,
                    RelocationKind.Method => MethodReferences.Length,
                    RelocationKind.Type => TypeReferences.Length,
                    RelocationKind.Field => FieldReferences.Length,
                    _ => throw new InvalidDataException()
                };
                if ((uint)fix.Index >= count) throw new InvalidDataException();
                var op = m.CodeBodyRegister[i];
                if (op.Code == OpCodeREnum.Callvirt && (uint)op.Operand4 > TypeReferences.Length)
                    throw new InvalidDataException();
            }
        }
#endif

        MethodBodyData Attach(MethodDefinition method, MethodMetadata info, ModuleBuilder builder)
        {
            if (method.Name != info.Name || method.Attributes != info.Attributes || method.IsStatic != info.IsStatic ||
                method.Parameters.Count != info.Parameters.Length || method.GenericParameters.Count != info.GenericParameters.Length ||
#if ENABLE_NEO_MODE
                method.HasBody != (info.BodyLength != 0))
#else
                method.HasBody != ((info.IsRegisterVM ? info.CodeBodyRegister.Length : info.CodeBody.Length) != 0))
#endif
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
#if ENABLE_NEO_MODE
            // Cecil now owns the signatures. Template validation still needs
            // the return type and slot counts. Source scopes need the locals.
            info.Overrides = null;
            info.GenericParameters = null;
            if (!info.RequiresBinding)
            {
                info.ReturnType = null;
                info.Parameters = null;
                if (DebugSymbols == null) info.LocalVariables = null;
                return new MethodBodyData { Info = info, Pending = builder };
            }
#endif
            return new MethodBodyData { Info = info, Pending = builder, Owner = method };
        }

        internal void BindReferences(MethodBodyData template, ModuleBuilder builder)
        {
            var method = template.Owner;
            var info = template.Info;
#if ENABLE_NEO_MODE
            using (var reader = new BinaryReader(OpenBody(info))) info.DecodeTemplate(reader);
#if ILRUNTIME_HARDENED && ILRUNTIME_PRECOMPILED_ONLY
            CheckBindingIndices(info);
#else
            ValidateBody(info);
#endif
#endif
            var body = method.Body;
            TypeReference TypeAt(int i) => builder.Type(TypeReferences[i], method.DeclaringType, method);
#if ENABLE_NEO_MODE
            MethodReference MethodAt(int i) => builder.MethodAt(i, method);
#else
            MethodReference MethodAt(int i) => builder.Method(MethodReferences[i], method.DeclaringType, method);
#endif
            FieldReference FieldAt(int i) => builder.Field(FieldReferences[i], method);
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
                            tokens[i] = MethodAt(op.TokenInteger - 1); break;
                        case OpCodeEnum.Ldfld: case OpCodeEnum.Stfld: case OpCodeEnum.Ldflda:
                        case OpCodeEnum.Ldsfld: case OpCodeEnum.Stsfld: case OpCodeEnum.Ldsflda:
                            tokens[i] = FieldAt(checked((int)op.TokenLong)); break;
                        case OpCodeEnum.Ldtoken:
                            int index = checked((int)op.TokenLong);
                            tokens[i] = op.TokenInteger switch {
                                0 => FieldAt(index), 1 => TypeAt(index), 2 => MethodAt(index),
                                _ => throw new InvalidDataException()
                            };
                            break;
                        case OpCodeEnum.Constrained: case OpCodeEnum.Box: case OpCodeEnum.Unbox:
                        case OpCodeEnum.Unbox_Any: case OpCodeEnum.Initobj: case OpCodeEnum.Isinst:
                        case OpCodeEnum.Newarr: case OpCodeEnum.Stobj: case OpCodeEnum.Ldobj:
                        case OpCodeEnum.Castclass: case OpCodeEnum.Cpobj: case OpCodeEnum.Sizeof:
                        case OpCodeEnum.Ldelem_Any: case OpCodeEnum.Stelem_Any: case OpCodeEnum.Ldelema:
                            tokens[i] = TypeAt(op.TokenInteger); break;
                    }
                }
            }
            else for (int i = 0; i < tokens.Length; i++)
            {
                var fix = info.Relocations[i];
                switch (fix.Kind)
                {
                    case RelocationKind.Registers: case RelocationKind.Catch: break;
                    case RelocationKind.Local: tokens[i] = body.Variables[fix.Index].VariableType; break;
                    case RelocationKind.Switch: tokens[i] = JumpTables[fix.Index]; break;
                    case RelocationKind.String:
#if !ENABLE_NEO_MODE
                        tokens[i] = Literal(fix.Index);
#endif
                        break;
                    case RelocationKind.Type: tokens[i] = TypeAt(fix.Index); break;
                    case RelocationKind.Field: tokens[i] = FieldAt(fix.Index); break;
                    case RelocationKind.Method:
                        tokens[i] = MethodAt(fix.Index);
                        var op = info.CodeBodyRegister[i];
                        if (op.Code == OpCodeREnum.Callvirt && op.Operand4 != 0) constraints[i] = TypeAt(op.Operand4 - 1);
                        break;
                    default:
#if DEBUG
                        throw new InvalidDataException(fix.Kind.ToString());
#else
                        throw new InvalidDataException();
#endif
                }
            }
            var catches = info.ExceptionHandlers.Select(h => h.CatchTypeIndex < 0 ? null : TypeAt(h.CatchTypeIndex)).ToArray();
#if ENABLE_NEO_MODE
            info.ReturnType = null;
            info.Parameters = null;
            if (DebugSymbols == null) info.LocalVariables = null;
            template.Info = info;
#endif
            template.Bindings = tokens;
            template.Constraints = constraints;
            template.CatchTypes = catches;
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
            var templates = new Dictionary<TypeDefinition, MethodBodyData[]>();
            var module = assembly.CreateModule(new IlcResolver(loadedModules), templates);
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG && !ILRUNTIME_HARDENED
            if (assembly.DebugSymbols != null)
                DebugDeclarations.Add(module.Mvid, assembly.ExportDeclarations);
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
            InitializeFromModule(module, templates, assembly);
        }
    }
}
