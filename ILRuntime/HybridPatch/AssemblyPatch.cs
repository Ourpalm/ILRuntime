using ILRuntime.CLR.Method;
using ILRuntime.Metadata;
using ILRuntime.CLR.TypeSystem;
using ILRuntime.Mono.Cecil;
using ILRuntime.Runtime.Intepreter;
using ILRuntime.Runtime.Intepreter.OpCodes;
using ILRuntime.Runtime.Stack;
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
namespace ILRuntime.Hybrid
{
    public partial class AssemblyPatch
    {
        AssemblyPatchInfo patchInfo;
        Assembly targetAssembly;
        const string PatchedTypeName = "ILRuntime.Hybrid.Patched";
        List<KeyValuePair<ILType, int>> patchedTypes = new List<KeyValuePair<ILType, int>>();
        List<KeyValuePair<ILMethod, int>> patchedMethods = new List<KeyValuePair<ILMethod, int>>();
        Dictionary<string, TypeDefinition> internalTypes;
        Dictionary<string, TypeReference> genericParameters = new Dictionary<string, TypeReference>();
        ModuleDefinition module;
        public string Name { get { return patchInfo.Name; } }
        
        public static IMethod MakeGenericMethod(ILMethod method, Type[] genericArguments)
        {
            if (genericArguments == null) throw new ArgumentNullException(nameof(genericArguments));
            IType[] args = new IType[genericArguments.Length];
            for (int i = 0; i < args.Length; i++)
            {
                if (genericArguments[i] == null) throw new Exception("genericArguments[" + i + "] is null!");
                args[i] = method.AppDomain.GetType(genericArguments[i]);
            }
            return method.MakeGenericMethod(args);
        }

        public bool IsPatched { get;private set; }

        public void ApplyPatch(ILType[] types, ILMethod[] methods)
        {
            foreach(var i in patchedTypes)
            {
                types[i.Value] = i.Key;
            }
            foreach(var i in patchedMethods)
            {
                methods[i.Value] = i.Key;
            }
        }

        TypeReference FindGenericArgument(string name, TypeReference ctxType)
        {
            if (ctxType != null && ctxType is GenericInstanceType git)
            {
                var gd = git.ElementType;
                for (int i = 0; i < gd.GenericParameters.Count; i++)
                {
                    if (gd.GenericParameters[i].Name == name)
                        return git.GenericArguments[i];
                }
            }
            else if (ctxType != null && ctxType.GenericParameters.Count > 0)
            {
                for (int i = 0; i < ctxType.GenericParameters.Count; i++)
                {
                    if (ctxType.GenericParameters[i].Name == name)
                        return ctxType.GenericParameters[i];
                }
            }
            return null;
        }

        TypeReference ResolveType(TypeReferencePatchInfo info, Runtime.Enviorment.AppDomain domain, TypeReference ctxType, bool preferInternal = false)
        {
            if (info.IsPointer)
                return new PointerType(ResolveType(info.ElementType, domain, ctxType, preferInternal));
            if (info.IsByReference)
            {
                var et = ResolveType(info.ElementType, domain, ctxType, preferInternal);
                return new ByReferenceType(et);
            }
            else if (info.IsArray)
            {
                var et = ResolveType(info.ElementType, domain, ctxType, preferInternal);
                return new ArrayType(et, info.ArrayRank);
            }
            else if (info.IsGenericInstance)
            {
                var et = ResolveType(info.ElementType, domain, null, preferInternal);
                TypeReference[] args = new TypeReference[info.GenericArguments.Length];
                for(int i = 0; i < args.Length; i++)
                {
                    args[i] = ResolveType(info.GenericArguments[i].Value, domain, ctxType, preferInternal);
                }
                return et.MakeGenericInstanceType(args);
            }
            else if (info.IsGenericParameter)
            {
                var ga = FindGenericArgument(info.Name, ctxType);
                if (ga != null)
                    return ga;
                if(!genericParameters.TryGetValue(info.Name, out var gp))
                {
                    gp = new GenericParameter(info.Name, new TypeDefinition("dummy", "dummy", Mono.Cecil.TypeAttributes.Public));
                    genericParameters[info.Name] = gp;
                }
                return gp;
            }
            else
            {
                TypeReference res;
                if (preferInternal && internalTypes.TryGetValue(info.Name, out var internalType))
                    res = internalType;
                else if (targetAssembly.GetType(info.Name) is Type clrType)
                {
                    // The same assembly may also be loaded for interpretation in this domain.
                    res = module.ImportReference(clrType);
                    domain.CacheType(domain.GetType(clrType), res);
                }
                else
                {
                    var it = domain.GetType(info.Name);
                    if (it is ILType iltype)
                        res = iltype.TypeDefinition;
                    else if (it is CLRType externalType)
                    {
                        res = module.ImportReference(externalType.TypeForCLR);
                        domain.CacheType(externalType, res);
                    }
                    else if (internalTypes.TryGetValue(info.Name, out internalType))
                        res = internalType;
                    else
                        throw new TypeLoadException(info.Name);
                }
                if (res.HasGenericParameters && ctxType != null)
                {
                    TypeReference[] args = new TypeReference[res.GenericParameters.Count];
                    for (int i = 0; i < args.Length; i++)
                    {
                        var p = res.GenericParameters[i];
                        args[i] = FindGenericArgument(p.Name, ctxType);
                    }
                    res = res.MakeGenericInstanceType(args);
                }
                return res;
            }
        }

        void InitializeTypes(Runtime.Enviorment.AppDomain domain)
        {
            internalTypes = new Dictionary<string, TypeDefinition>();
            List<TypeDefinition> defs = new List<TypeDefinition>();
            List<ILType> types = new List<ILType>();
#if ENABLE_NEO_MODE
            var indices = patchInfo.CreateModuleIndices();
#endif
            foreach (var i in patchInfo.Types)
            {
                string name = i.IsNew ? i.Name : $"{i.Name}___Extra";
                TypeDefinition td = new TypeDefinition(i.Namespace, name, Mono.Cecil.TypeAttributes.Public, module.TypeSystem.Object);
                internalTypes[$"{i.Namespace}.{i.Name}"] = td;
                if (i.IsGenericDefinition)
                {
                    foreach (var j in i.GenericParameters)
                    {
                        td.GenericParameters.Add(new GenericParameter(j, td));
                    }
                }
                ILType type = new ILType(td, domain);
#if ENABLE_NEO_MODE
                type.ModuleIndices = indices;
                type.PrecompiledBodies = new NeoPatchBody[i.Methods.Length];
#endif
                domain.AddType(type);
                types.Add(type);
                defs.Add(td);
            }
            for (int i = 0; i < defs.Count; i++)
            {
                var td = defs[i];
                var type = types[i];
                var info = patchInfo.Types[i];
                if(info.BaseType != null)
                {
                    td.BaseType = ResolveType(info.BaseType, domain, td, true);
                }
                foreach(var f in info.Fields)
                {
                    var ft = ResolveType(f.FieldType, domain, td);
                    Mono.Cecil.FieldAttributes attr = Mono.Cecil.FieldAttributes.Public;
                    if (f.IsStatic)
                        attr |= Mono.Cecil.FieldAttributes.Static;
                    FieldDefinition fd = new FieldDefinition(f.Name, attr, ft);
                    fd.InitialValue = f.InitialValues;
                    td.Fields.Add(fd);
                }
                if (!info.IsNew)
                    patchedTypes.Add(new KeyValuePair<ILType, int>(type, info.Index));
                foreach (var m in info.Methods)
                {
                    Mono.Cecil.MethodAttributes attr = Mono.Cecil.MethodAttributes.Public;
                    if (!info.IsNew || m.IsStatic)
                        attr |= Mono.Cecil.MethodAttributes.Static;
                    MethodDefinition mdef = new MethodDefinition(m.Name, attr, ResolveType(m.ReturnType, domain, td));

                    foreach(var p in m.Parameters)
                    {
                        mdef.Parameters.Add(new ParameterDefinition(ResolveType(p, domain, td)));
                    }
                    if (m.GenericParameters.Length > 0)
                    {
                        foreach (var ga in m.GenericParameters)
                        {
                            mdef.GenericParameters.Add(new GenericParameter(ResolveType(ga, domain, td).Name, mdef));
                        }
                    }
                    mdef.Body = new Mono.Cecil.Cil.MethodBody(mdef);
                    foreach(var v in m.LocalVariables)
                    {
                        mdef.Body.Variables.Add(new Mono.Cecil.Cil.VariableDefinition(ResolveType(v, domain, td)));
                    }
                    td.Methods.Add(mdef);
                }
            }

            for(int i = 0; i < defs.Count; i++)
            {
                var td = defs[i];
                var type = types[i];
                var info = patchInfo.Types[i];
                var methods = type.GetMethods();
                for (int j = 0; j < methods.Count; j++)
                {
                    var m = methods[j];
                    var mi = info.Methods[j];
                    if (!mi.IsNew)
                        patchedMethods.Add(new KeyValuePair<ILMethod, int>((ILMethod)m, mi.Index));

#if ENABLE_NEO_MODE
                    var method = (ILMethod)m;
                    type.PrecompiledBodies[method.DefinitionIndex] = BindNeoBody(td, mi, method.Definition, domain);
#else
                    if (td.HasGenericParameters || (mi.GenericParameters != null && mi.GenericParameters.Length > 0))
                    {
                        ((ILMethod)m).SetMethodPatchContext(new MethodPatchContext(this, mi));
                    }
                    else
                        InitializeMethodBody(td, mi, (ILMethod)m, domain);
#endif
                }
            }
        }

        int GetFieldIndex(IType type, string name)
        {
            if(type is ILType ilType)
            {
                ilType.GetField(name, out int idx);
                return idx;
            }
            else
            {
                CLRType clrType = type as CLRType;
                return clrType.GetFieldIndex(name);
            }
        }

        IEnumerable<MethodReference> GetCLRMethodReferences(Type type, string name)
        {
            const BindingFlags flags = BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic |
                                       BindingFlags.Instance | BindingFlags.Static;
            if (type.IsGenericType && !type.IsGenericTypeDefinition)
                type = type.GetGenericTypeDefinition();

            // Import open declarations so Cecil never needs to resolve reflection metadata tokens.
            foreach (MethodBase member in type.GetMember(name, MemberTypes.Method | MemberTypes.Constructor, flags))
                yield return module.ImportReference(member);
        }

        static TypeReference BindDeclaringTypeArguments(TypeReference signature, GenericInstanceType declaringType)
        {
            if (declaringType == null || !signature.ContainsGenericParameter)
                return signature;
            if (signature is GenericParameter parameter && parameter.Type == GenericParameterType.Type)
                return declaringType.GenericArguments[parameter.Position];
            if (signature is GenericInstanceType generic)
            {
                var result = new GenericInstanceType(generic.ElementType);
                foreach (var argument in generic.GenericArguments)
                    result.GenericArguments.Add(BindDeclaringTypeArguments(argument, declaringType));
                return result;
            }
            if (signature is ArrayType array)
                return new ArrayType(BindDeclaringTypeArguments(array.ElementType, declaringType), array.Rank);
            if (signature is ByReferenceType byReference)
                return new ByReferenceType(BindDeclaringTypeArguments(byReference.ElementType, declaringType));
            if (signature is PointerType pointer)
                return new PointerType(BindDeclaringTypeArguments(pointer.ElementType, declaringType));
            return signature;
        }

        MethodReference ResolveMethod(MethodReferencePatchInfo method, Runtime.Enviorment.AppDomain domain,
                                      TypeReference ctxType, bool preferInternal = false,
                                      KeyValuePair<string, TypeReferencePatchInfo>[] genericArguments = null)
        {
            if (method.IsGenericInstance)
            {
                var definition = ResolveMethod(method.GenericDefinition, domain, ctxType, preferInternal, method.GenericArguments);
                var instance = new GenericInstanceMethod(definition);
                foreach (var argument in method.GenericArguments)
                    instance.GenericArguments.Add(ResolveType(argument.Value, domain, ctxType));
                return instance;
            }

            var declaringType = ResolveType(method.DeclaringType, domain, ctxType, preferInternal);
            var elementType = declaringType.GetElementType();
            var genericType = declaringType as GenericInstanceType;
            var clrType = elementType is TypeDefinition ? null : domain.GetType(elementType.GetHashCode()) as CLRType;
            IEnumerable<MethodReference> candidates = clrType != null
                ? GetCLRMethodReferences(clrType.TypeForCLR, method.Name)
                : (genericType != null && declaringType.Module == null ? elementType : declaringType).Resolve().Methods;

            foreach (var candidate in candidates)
            {
                bool isStatic = candidate is MethodDefinition definition ? definition.IsStatic : !candidate.HasThis;
                bool hasExtraReceiver = isStatic != method.IsStatic && candidate.Parameters.Count == method.Parameters.Length + 1;
                if (candidate.Name != method.Name || candidate.GenericParameters.Count != method.GenericArity ||
                    (candidate.Parameters.Count != method.Parameters.Length && !hasExtraReceiver))
                    continue;
                var expectedReturn = ResolveType(method.ReturnType, domain, declaringType);
                var actualReturn = clrType == null
                    ? ResolveType(TypeReferencePatchInfo.CreateRuntimeSignature(candidate.ReturnType), domain, declaringType)
                    : BindDeclaringTypeArguments(candidate.ReturnType, genericType);
                if (!expectedReturn.CheckTypeReferenceEqual(actualReturn))
                    continue;

                if (genericArguments != null)
                {
                    if (candidate.GenericParameters.Count != genericArguments.Length)
                        continue;
                    bool matchesGenericParameters = true;
                    for (int i = 0; i < genericArguments.Length; i++)
                    {
                        if (candidate.GenericParameters[i].Name != genericArguments[i].Key)
                        {
                            matchesGenericParameters = false;
                            break;
                        }
                    }
                    if (!matchesGenericParameters)
                        continue;
                }

                bool matches = true;
                for (int i = 0; i < candidate.Parameters.Count; i++)
                {
                    int parameterIndex = hasExtraReceiver ? i - 1 : i;
                    var expected = ResolveType(parameterIndex < 0 ? method.DeclaringType : method.Parameters[parameterIndex],
                                               domain, declaringType);
                    var actual = candidate.Parameters[i].ParameterType;
                    if (clrType == null)
                        actual = ResolveType(TypeReferencePatchInfo.CreateRuntimeSignature(actual), domain, declaringType);
                    else
                    {
                        actual = BindDeclaringTypeArguments(actual, genericType);
                        candidate.Parameters[i].ParameterType = actual;
                    }

                    if (!expected.CheckTypeReferenceEqual(actual))
                    {
                        matches = false;
                        break;
                    }
                }
                if (!matches)
                    continue;

                if (clrType != null)
                {
                    candidate.DeclaringType = declaringType;
                    candidate.ReturnType = BindDeclaringTypeArguments(candidate.ReturnType, genericType);
                    return candidate;
                }
                if (genericType != null)
                {
                    var reference = new MethodReference(candidate.Name, candidate.ReturnType, declaringType)
                    {
                        HasThis = candidate.HasThis,
                        ExplicitThis = candidate.ExplicitThis,
                        CallingConvention = candidate.CallingConvention
                    };
                    foreach (var parameter in candidate.GenericParameters)
                        reference.GenericParameters.Add(new GenericParameter(parameter.Name, reference));
                    foreach (var parameter in candidate.Parameters)
                    {
                        var parameterType = ResolveType(TypeReferencePatchInfo.CreateRuntimeSignature(parameter.ParameterType), domain, declaringType);
                        reference.Parameters.Add(new ParameterDefinition(parameterType));
                    }
                    return reference;
                }
                if (declaringType is TypeDefinition)
                    return candidate;

                var imported = module.ImportReference(candidate);
                imported.DeclaringType = declaringType;
                return imported;
            }

            if (!preferInternal)
                return ResolveMethod(method, domain, ctxType, true, genericArguments);
            throw new MissingMethodException(declaringType.FullName, method.Name);
        }

        internal void InitializeMethodBody(TypeReference declaringType, MethodPatchInfo info, ILMethod method, Runtime.Enviorment.AppDomain domain)
        {
            var body = info.CodeBody;
            OpCode[] res = new OpCode[body.Length];
            Dictionary<int, int[]> jumptables = null;
            for(int i = 0; i < body.Length; i++)
            {
                var opcode = body[i];
                switch (opcode.Code)
                {
                    case OpCodeEnum.Call:
                    case OpCodeEnum.Newobj:
                    case OpCodeEnum.Ldftn:
                    case OpCodeEnum.Ldvirtftn:
                    case OpCodeEnum.Callvirt:
                        {
                            if (opcode.TokenInteger > 0)
                            {
                                var mr = ResolveMethod(patchInfo.MethodReferences[opcode.TokenInteger - 1], domain, declaringType);
                                var im = domain.GetMethod(mr, (ILType)method.DeclearingType, method, out var invalidToken);
                                domain.CacheMethod(im);
                                opcode.TokenInteger = im.GetHashCode();
                            }
                        }
                        break;
                    case OpCodeEnum.Box:
                    case OpCodeEnum.Unbox_Any:
                    case OpCodeEnum.Unbox:
                    case OpCodeEnum.Initobj:
                    case OpCodeEnum.Isinst:
                    case OpCodeEnum.Newarr:
                    case OpCodeEnum.Stobj:
                    case OpCodeEnum.Ldobj:
                    case OpCodeEnum.Castclass:
                        {
                            var it = domain.GetType(ResolveType(patchInfo.TypeReferences[opcode.TokenInteger], domain, null), method.DeclearingType, method);
                            opcode.TokenInteger = it.GetHashCode();
                        }
                        break;
                    case OpCodeEnum.Constrained:
                        {
                            var it = domain.GetType(ResolveType(patchInfo.TypeReferences[opcode.TokenInteger], domain, null), method.DeclearingType, method);
                            opcode.TokenInteger = it.GetHashCode();

                            var mr = ResolveMethod(patchInfo.MethodReferences[opcode.TokenLong - 1], domain, declaringType);
                            var im = domain.GetMethod(mr, (ILType)method.DeclearingType, method, out var invalidToken);
                            domain.CacheMethod(im);
                            opcode.TokenLong = im.GetHashCode();
                        }
                        break;
                    case OpCodeEnum.Stfld:
                    case OpCodeEnum.Ldfld:
                    case OpCodeEnum.Ldflda:
                    case OpCodeEnum.Stsfld:
                    case OpCodeEnum.Ldsfld:
                    case OpCodeEnum.Ldsflda:
                        {
                            var fr = patchInfo.FieldReferences[(int)opcode.TokenLong];
                            var ft = domain.GetType(ResolveType(fr.DeclaringType, domain, null, fr.IsInternal), method.DeclearingType, method);
                            // Keep the injected accessor index separate from the runtime field token.
                            bool takesAddress = opcode.Code == OpCodeEnum.Ldflda || opcode.Code == OpCodeEnum.Ldsflda;
                            opcode.TokenInteger = takesAddress ? 0 : fr.FieldIndex;
                            int fieldIndex = GetFieldIndex(ft, fr.Name);
                            opcode.TokenLong = ((long)ft.GetHashCode() << 32) | (uint)fieldIndex;
                        }
                        break;
                    case OpCodeEnum.Ldstr:
                        {
                            int index = checked((int)opcode.TokenLong);
                            opcode.TokenLong = domain.BindString(patchInfo.Literal(index), index);
                        }
                        break;
                    case OpCodeEnum.Ldtoken:
                        {
                            switch (opcode.TokenInteger)
                            {
                                case 0:
                                    var fr = patchInfo.FieldReferences[(int)opcode.TokenLong];
                                    var ft = domain.GetType(ResolveType(fr.DeclaringType, domain, null, fr.IsInternal), method.DeclearingType, method);
                                    int fieldIndex = GetFieldIndex(ft, fr.Name);
                                    opcode.TokenLong = ((long)ft.GetHashCode() << 32) | (uint)fieldIndex;
                                    break;
                                case 1:
                                    var it = domain.GetType(ResolveType(patchInfo.TypeReferences[(int)opcode.TokenLong], domain, null), method.DeclearingType, method);
                                    opcode.TokenLong = it.GetHashCode();
                                    break;
                                default:
                                    throw new Exception();
                            }
                        }
                        break;
                    case OpCodeEnum.Switch:
                        if (jumptables == null)
                            jumptables = new Dictionary<int, int[]>();
                        jumptables[opcode.TokenInteger] = patchInfo.JumpTables[opcode.TokenInteger];
                        break;
                    default:
                        break;
                }
                res[i] = opcode;
            }
            method.SetBodyAndJumptables(res, jumptables);

            if (info.ExceptionHandlers != null && info.ExceptionHandlers.Length > 0)
            {
                var ehs = new CLR.Method.ExceptionHandler[info.ExceptionHandlers.Length];
                for (int i = 0; i < info.ExceptionHandlers.Length; i++)
                {
                    var ehInfo = info.ExceptionHandlers[i];
                    var eh = new CLR.Method.ExceptionHandler();
                    eh.HandlerType = (CLR.Method.ExceptionHandlerType)ehInfo.HandlerType;
                    eh.TryStart = ehInfo.TryStart;
                    eh.TryEnd = ehInfo.TryEnd;
                    eh.HandlerStart = ehInfo.HandlerStart;
                    eh.HandlerEnd = ehInfo.HandlerEnd;
                    if (eh.HandlerType == CLR.Method.ExceptionHandlerType.Catch && ehInfo.CatchTypeIndex >= 0)
                    {
                        eh.CatchType = domain.GetType(ResolveType(patchInfo.TypeReferences[ehInfo.CatchTypeIndex], domain, null), method.DeclearingType, method);
                    }
                    ehs[i] = eh;
                }
                method.SetExceptionHandler(ehs);
            }
        }

        public bool CanApplyPatch(Assembly assembly)
        {
            if (IsPatched)
                return false;
            var type = assembly.GetType(PatchedTypeName);
            if (type == null)
                return false;
            var attr = type.GetCustomAttribute<PatchableAssemblyAttribute>(false);
            if (attr == null)
                return false;
            if (attr.Name != patchInfo.Name || attr.AssemblyHash != patchInfo.BaseHash)
                return false;
            return true;
        }

        public void PatchAssembly(Assembly assembly, Runtime.Enviorment.AppDomain domain)
        {
            if (IsPatched)
                throw new NotSupportedException("This patch is already applied");
            var type = assembly.GetType(PatchedTypeName);
            if (type == null)
                throw new NotSupportedException("The specified assembly is not patchable");
            var attr = type.GetCustomAttribute<PatchableAssemblyAttribute>(false);
            if (attr == null)
                throw new NotSupportedException("The specified assembly is not patchable");
            if (attr.Name != patchInfo.Name || attr.AssemblyHash != patchInfo.BaseHash)
#if DEBUG
                throw new NotSupportedException($"Patch not compatible, expected:{attr.Name}({attr.AssemblyHash}) got:{patchInfo.Name}({patchInfo.BaseHash})");
#else
                throw new NotSupportedException();
#endif
            targetAssembly = assembly;
            domain.AddReferenceAssembly(assembly);
            MethodInfo getTypesMI = type.GetMethod(AssemblyInjector.PatchTypeGetPatchableTypesMethodName);
            Type[] types = getTypesMI.Invoke(null, null) as Type[];
            foreach (var i in types)
            {
                domain.GetType(i);
            }
            string location = null;
            try
            {
                location = assembly.Location;
            }
            catch (NotSupportedException)
            {
                // A reflection assembly can have no corresponding managed file.
            }
            if (!string.IsNullOrEmpty(location))
            {
                var directory = Path.GetDirectoryName(location);
                if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
                    ((DefaultAssemblyResolver)module.AssemblyResolver).AddSearchDirectory(directory);
            }
            InitializeTypes(domain);

            MethodInfo applyMI = type.GetMethod(AssemblyInjector.PatchApplyPatchMethodName);
            applyMI.Invoke(null, new[] { (object)this , domain});
        }

        public static AssemblyPatch LoadFromStream(Stream stream) => LoadFromStream(stream, null);

        public static AssemblyPatch LoadFromStream(Stream stream, byte[] metadataKey)
        {
            AssemblyPatch patch = new AssemblyPatch();
            patch.patchInfo = AssemblyPatchInfo.FromStream(new BinaryReader(stream), metadataKey);
            patch.module = ModuleDefinition.CreateModule("HotfixModule", ModuleKind.Dll);
            return patch;
        }
    }

    public class PatchableAssemblyAttribute : Attribute
    {
        public string Name { get; set; }
        public string AssemblyHash { get; set; }
    }

    public unsafe delegate StackObject* PatchGetFieldDelegate(int fieldIdx, ILIntepreter intp, StackObject* esp, IList<object> mStack);
    public unsafe delegate void PatchSetFieldDelegate(int fieldIdx, ILIntepreter intp, StackObject* esp, IList<object> mStack);

    public interface IPatchableType
    {
        ILTypeInstance ILRuntimeExtraFieldObject { get; }
        unsafe StackObject* ILRuntimeGetFieldValue(int fieldIdx, ILIntepreter intp, StackObject* esp, IList<object> mStack);
        unsafe void ILRuntimeSetFieldValue(int fieldIdx, ILIntepreter intp, StackObject* esp, IList<object> mStack);
    }

    internal interface IPatchSettings
    {
        bool ShouldTypeIncludeInPatch(TypeDefinition type);
    }
}
