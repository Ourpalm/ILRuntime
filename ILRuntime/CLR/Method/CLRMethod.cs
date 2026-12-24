using ILRuntime.CLR.TypeSystem;
using ILRuntime.CLR.Utils;
using ILRuntime.Runtime.Enviorment;
using ILRuntime.Runtime.Intepreter;
using ILRuntime.Runtime.Stack;
using System;
using System.Collections.Generic;
using System.Reflection;
#if ENABLE_NEO_MODE
using System.Threading;
using ILRuntime.Runtime.Intepreter.RegisterVM;
#endif
using System.Text;

#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
using AutoList = System.Collections.Generic.List<object>;
#else
using AutoList = ILRuntime.Other.UncheckedList<object>;
#endif
namespace ILRuntime.CLR.Method
{
    public sealed class CLRMethod : IMethod
    {
        MethodInfo def;
        ConstructorInfo cDef;
        List<IType> parameters;
        ParameterInfo[] parametersCLR;
        ILRuntime.Runtime.Enviorment.AppDomain appdomain;
        CLRType declaringType;
        bool isConstructor;
        CLRRedirectionDelegate redirect;
        CLRRedirectionDelegateNeo redirectNeo;
        IType[] genericArguments;
        Type[] genericArgumentsCLR;
        object[] invocationParam;
        bool isDelegateInvoke, isDelegateDynamicInvoke;
        int hashCode = -1;
        static int instance_id = 0x20000000;

#if ENABLE_NEO_MODE
        internal NeoNullableBinding NullableBinding { get; }
        internal IType RectangularArrayType { get; }
        readonly string arrayMember;

        // Array pseudo-methods are supplied by the execution engine. AOT runtimes
        // need not expose them through reflection for normal IL calls.
        internal CLRMethod(string name, IType array, IType result, List<IType> args, CLRRedirectionDelegateNeo redirect)
        {
            arrayMember = name;
            RectangularArrayType = array;
            appdomain = array.AppDomain;
            isConstructor = name == ".ctor";
            parameters = args;
            ReturnType = result;
            redirectNeo = redirect;
            genericArgumentsCLR = Type.EmptyTypes;
            isExtend = false;
            neoSignatureValidated = true;
        }
        Type deferredNullableReturn;
        bool neoSignatureValidated;
        NeoReflectionLayout callLayout, constructorLayout;

        sealed class NeoReflectionLayout
        {
            internal readonly StackSlotInfo[] Slots;
            internal readonly int[] ByRef;

            internal NeoReflectionLayout(CLRMethod method, bool newObject)
            {
                int offset = newObject ? 4 : !method.HasThis ? 0 : method.declaringType.IsValueType ? 8 : 4;
                int refs = !newObject && method.HasThis && method.IsDelegateInvoke ? 1 : 0;
                Slots = new StackSlotInfo[method.ParameterCount];
                List<int> byRef = null;
                for (int i = 0; i < Slots.Length; i++)
                {
                    var type = method.Parameters[i];
                    Slots[i] = Optimizer.AllocateNeoCallParamSlot(type, ref offset, ref refs, method.appdomain);
                    if (type.IsByRef)
                        (byRef ??= new List<int>()).Add(i);
                }
                ByRef = byRef?.ToArray() ?? Array.Empty<int>();
            }
        }

        internal CLRMethod(MethodBase member, CLRType definition, IType returnType, List<IType> parameterTypes,
            NeoNullableBinding binding, CLRRedirectionDelegateNeo neoRedirection)
        {
            NullableBinding = binding;
            declaringType = definition;
            appdomain = definition.AppDomain;
            def = member as MethodInfo;
            cDef = member as ConstructorInfo;
            isConstructor = cDef != null;
            ReturnType = returnType;
            parameters = parameterTypes;
            if (def != null && def.IsGenericMethodDefinition)
                genericArguments = new[] { binding.NullableType.NeoNullableUnderlyingType };
            redirectNeo = neoRedirection;
        }
#endif

        public IType DeclearingType
        {
            get
            {
#if ENABLE_NEO_MODE
                if (RectangularArrayType != null) return RectangularArrayType;
                if (NullableBinding != null)
                    return NullableBinding.DeclaringType;
#endif
                return declaringType;
            }
        }
        public string Name
        {
            get
            {
#if ENABLE_NEO_MODE
                if (arrayMember != null) return arrayMember;
#endif
                return def != null ? def.Name : cDef.Name;
            }
        }
        public bool HasThis
        {
            get
            {
                return !IsStatic;
            }
        }

        int _genericParameterCount = -1;
        public int GenericParameterCount
        {
            get
            {
                if (_genericParameterCount == -1)
                {
                    if (def != null && def.ContainsGenericParameters && def.IsGenericMethodDefinition)
                        _genericParameterCount = def.GetGenericArguments().Length;
                    else
                        _genericParameterCount = 0;
                }
                return _genericParameterCount;
            }
        }

        public bool IsGenericInstance
        {
            get
            {
                return genericArguments != null;
            }
        }

        public bool IsDelegateInvoke
        {
            get
            {
                return isDelegateInvoke;
            }
        }

        public bool IsDelegateDynamicInvoke
        {
            get
            {
                return isDelegateDynamicInvoke;
            }
        }

        public bool IsStatic
        {
            get
            {
#if ENABLE_NEO_MODE
                if (arrayMember != null) return false;
#endif
                if (cDef != null)
                    return cDef.IsStatic;
                else
                    return def.IsStatic;
            }
        }

        bool TryGetRedirection<T>(Dictionary<MethodBase, T> map, out T redirect)
        {
            redirect = default;
            if (def != null)
            {
                if (def.IsGenericMethod && !def.IsGenericMethodDefinition)
                {
                    if (!map.TryGetValue(def.GetGenericMethodDefinition(), out redirect))
                        map.TryGetValue(def, out redirect);
                }
                else
                    map.TryGetValue(def, out redirect);
                return redirect != null;
            }
            else if (cDef != null)
            {
                map.TryGetValue(cDef, out redirect);
                return redirect != null;
            }
            return false;
        }

        public CLRRedirectionDelegate Redirection
        {
            get
            {
                if (redirect == null)
                {
                    TryGetRedirection(appdomain.RedirectMap, out redirect);
                }
                return redirect;
            }
        }

        public CLRRedirectionDelegateNeo RedirectionNeo
        {
            get
            {
                if (redirectNeo == null)
                {
                    TryGetRedirection(appdomain.RedirectMapNeo, out redirectNeo);
#if ENABLE_NEO_MODE
                    if (redirectNeo == null && isConstructor && declaringType.IsTupleValue &&
                        declaringType.StructStorage == StructStorage.Inline && ParameterCount < 8)
                        redirectNeo = ILIntepreter.BindTupleConstructor(this);
#endif
                }
                return redirectNeo;
            }
        }

        public MethodInfo MethodInfo
        {
            get
            {
#if ENABLE_NEO_MODE
                if (arrayMember != null && !isConstructor && def == null)
                    def = RectangularArrayType.TypeForCLR.GetMethod(arrayMember) ??
                        throw new MissingMethodException(RectangularArrayType.FullName, arrayMember);
#endif
                return def;
            }
        }

        public ConstructorInfo ConstructorInfo
        {
            get
            {
#if ENABLE_NEO_MODE
                if (arrayMember != null && isConstructor && cDef == null)
                {
                    var signature = new Type[parameters.Count];
                    for (int i = 0; i < signature.Length; i++) signature[i] = typeof(int);
                    cDef = RectangularArrayType.TypeForCLR.GetConstructor(signature) ??
                        throw new MissingMethodException(RectangularArrayType.FullName, arrayMember);
                }
#endif
                return cDef;
            }
        }

        public IType[] GenericArguments { get { return genericArguments; } }

        public Type[] GenericArgumentsCLR
        {
            get
            {
                if (genericArgumentsCLR == null)
                {
                    if (cDef != null)
                        genericArgumentsCLR = cDef.GetGenericArguments();
                    else
                        genericArgumentsCLR = def.GetGenericArguments();
                }
                return genericArgumentsCLR;
            }
        }

        internal unsafe CLRMethod(MethodInfo def, CLRType type, ILRuntime.Runtime.Enviorment.AppDomain domain)
        {
            this.def = def;
            declaringType = type;
            this.appdomain = domain;
            if (!def.ReturnType.ContainsGenericParameters)
            {
#if ENABLE_NEO_MODE
                Type nullableType = FindClrNullable(def.ReturnType);
                if (nullableType != null)
                {
                    if (def.ReturnType.IsGenericType || (def.ReturnType.IsByRef || def.ReturnType.IsArray) && def.ReturnType.GetElementType() == nullableType)
                        ReturnType = domain.GetType(def.ReturnType);
                    else
                        deferredNullableReturn = def.ReturnType;
                }
                else
#endif
                {
                    ReturnType = domain.GetType(def.ReturnType.FullName);
                    if (ReturnType == null)
                        ReturnType = domain.GetType(def.ReturnType.AssemblyQualifiedName);
                }
            }
            if (type.IsDelegate)
            {
                if (def.Name == "Invoke")
                    isDelegateInvoke = true;
                if (def.Name == "DynamicInvoke")
                {
                    isDelegateInvoke = true;
                    isDelegateDynamicInvoke = true;
                }

            }
            isConstructor = false;
#if ENABLE_NEO_MODE
            if (type.IsSpanView || type.IsSpanCursor)
                redirectNeo = BindSpanMethod(type);
            else if (def.DeclaringType == typeof(MemoryExtensions) && def.Name == nameof(MemoryExtensions.AsSpan))
                redirectNeo = BindAsSpan();
            else if (def.DeclaringType == typeof(Index))
                redirectNeo = BindIndexMethod(def);
            else if (def.DeclaringType == typeof(Range))
                redirectNeo = BindRangeMethod(def);
            else if (def.DeclaringType == typeof(Array))
                redirectNeo = BindArrayQuery(def);
#endif
        }
        internal unsafe CLRMethod(ConstructorInfo def, CLRType type, ILRuntime.Runtime.Enviorment.AppDomain domain)
        {
            this.cDef = def;
#if ENABLE_NEO_MODE
            if (type.IsSpanView)
                redirectNeo = BindSpanConstructor(def);
            else if (def.DeclaringType == typeof(Index))
                redirectNeo = ILIntepreter.ConstructIndex;
            else if (def.DeclaringType == typeof(Range))
                redirectNeo = ILIntepreter.ConstructRange;
#endif
            declaringType = type;
            this.appdomain = domain;
            if (!def.ContainsGenericParameters)
            {
                ReturnType = type;
            }
            isConstructor = true;
        }

#if ENABLE_NEO_MODE
        // Resolve overloads once. The interpreter calls redirectNeo directly for each invocation.
        internal Type SpanArrayType { get; private set; }

        static unsafe CLRRedirectionDelegateNeo BindArrayQuery(MethodInfo method)
        {
            string name = method.Name;
            if (name == nameof(Array.Clear) || name == nameof(Array.Copy))
                return ILIntepreter.ArrayRangeOperation;
            if (name == "get_" + nameof(Array.Length)) return ILIntepreter.ArrayLength;
            if (name == "get_" + nameof(Array.LongLength)) return ILIntepreter.ArrayLongLength;
            if (name == "get_" + nameof(Array.Rank)) return ILIntepreter.ArrayRank;
            if (name == nameof(Array.GetLength)) return ILIntepreter.ArrayGetLength;
            if (name == nameof(Array.GetLongLength)) return ILIntepreter.ArrayGetLongLength;
            if (name == nameof(Array.GetLowerBound)) return ILIntepreter.ArrayGetLowerBound;
            if (name == nameof(Array.GetUpperBound)) return ILIntepreter.ArrayGetUpperBound;
            return null;
        }

        static unsafe CLRRedirectionDelegateNeo BindIndexMethod(MethodInfo method)
        {
            string name = method.Name;
            if (name == "get_" + nameof(Index.Start)) return ILIntepreter.IndexStart;
            if (name == "get_" + nameof(Index.End)) return ILIntepreter.IndexEnd;
            if (name == "get_" + nameof(Index.Value)) return ILIntepreter.IndexValue;
            if (name == "get_" + nameof(Index.IsFromEnd)) return ILIntepreter.IndexIsFromEnd;
            if (name == nameof(Index.FromStart)) return ILIntepreter.IndexFromStart;
            if (name == nameof(Index.FromEnd)) return ILIntepreter.IndexFromEnd;
            if (name == nameof(Index.GetOffset)) return ILIntepreter.IndexGetOffset;
            if (name == "op_Implicit") return ILIntepreter.IndexImplicit;
            return null;
        }

        static unsafe CLRRedirectionDelegateNeo BindRangeMethod(MethodInfo method)
        {
            string name = method.Name;
            if (name == "get_" + nameof(Range.Start)) return ILIntepreter.RangeStart;
            if (name == "get_" + nameof(Range.End)) return ILIntepreter.RangeEnd;
            if (name == "get_" + nameof(Range.All)) return ILIntepreter.RangeAll;
            if (name == nameof(Range.StartAt)) return ILIntepreter.RangeStartAt;
            if (name == nameof(Range.EndAt)) return ILIntepreter.RangeEndAt;
            if (name == nameof(Range.GetOffsetAndLength)) return ILIntepreter.RangeGetOffsetAndLength;
            return null;
        }

        static bool IsArraySlice(ParameterInfo[] parameters)
        {
            return parameters.Length > 0 && parameters[0].ParameterType.IsSZArray &&
                (parameters.Length == 1 || (parameters.Length == 3 &&
                 parameters[1].ParameterType == typeof(int) && parameters[2].ParameterType == typeof(int)));
        }

        unsafe CLRRedirectionDelegateNeo BindSpanConstructor(ConstructorInfo constructor)
        {
            var parameters = constructor.GetParameters();
            if (!IsArraySlice(parameters)) return ILIntepreter.UnsupportedSpanMember;
            if (constructor.DeclaringType.GetGenericTypeDefinition() == typeof(ReadOnlySpan<>))
            {
                if (parameters.Length == 1) return ILIntepreter.ConstructReadOnlySpan;
                return ILIntepreter.ConstructReadOnlySpanSegment;
            }
            SpanArrayType = parameters[0].ParameterType;
            if (parameters.Length == 1) return ILIntepreter.ConstructSpan;
            return ILIntepreter.ConstructSpanSegment;
        }

        unsafe CLRRedirectionDelegateNeo BindAsSpan()
        {
            var parameters = ParametersCLR;
            Type source = parameters[0].ParameterType;
            if (source != typeof(string) && !source.IsSZArray) return null;
            if (parameters.Length > 3 || (parameters.Length >= 2 && parameters[1].ParameterType != typeof(int)) ||
                (parameters.Length == 3 && parameters[2].ParameterType != typeof(int)))
                return ILIntepreter.UnsupportedSpanMember;
            if (source == typeof(string))
            {
                if (parameters.Length == 1) return ILIntepreter.StringAsSpan;
                if (parameters.Length == 2) return ILIntepreter.StringAsSpanFrom;
                return ILIntepreter.StringAsSpanSegment;
            }
            SpanArrayType = source;
            if (parameters.Length == 1) return ILIntepreter.ArrayAsSpan;
            if (parameters.Length == 2) return ILIntepreter.ArrayAsSpanFrom;
            return ILIntepreter.ArrayAsSpanSegment;
        }

        unsafe CLRRedirectionDelegateNeo BindSpanMethod(CLRType type)
        {
            string name = def.Name;
            if (type.IsSpanCursor)
            {
                if (name == nameof(Span<int>.Enumerator.MoveNext)) return ILIntepreter.SpanMoveNext;
                if (name == "get_" + nameof(Span<int>.Enumerator.Current)) return ILIntepreter.SpanCurrent;
                return ILIntepreter.UnsupportedSpanMember;
            }
            if (name == "get_Item") return ILIntepreter.SpanItem;
            if (name == "get_" + nameof(Span<int>.Length)) return ILIntepreter.SpanLength;
            if (name == "get_" + nameof(Span<int>.IsEmpty)) return ILIntepreter.SpanIsEmpty;
            if (name == "get_" + nameof(Span<int>.Empty)) return ILIntepreter.SpanEmpty;
            if (name == nameof(Span<int>.GetEnumerator)) return ILIntepreter.SpanGetEnumerator;
            if (name == nameof(Span<int>.Clear)) return ILIntepreter.SpanClear;
            if (name == nameof(Span<int>.CopyTo)) return ILIntepreter.SpanCopyTo;
            if (name == nameof(Span<int>.TryCopyTo)) return ILIntepreter.SpanTryCopyTo;
            if (name == nameof(Span<int>.Slice))
            {
                if (ParameterCount == 1) return ILIntepreter.SpanSliceFrom;
                if (ParameterCount == 2) return ILIntepreter.SpanSlice;
            }
            if (name == "op_Implicit" && ParameterCount == 1)
            {
                var source = ParametersCLR[0].ParameterType;
                if (source.IsSZArray)
                {
                    if (def.DeclaringType.GetGenericTypeDefinition() == typeof(ReadOnlySpan<>))
                        return ILIntepreter.ArrayToReadOnlySpan;
                    SpanArrayType = source;
                    return ILIntepreter.ArrayToSpan;
                }
                if (source.IsGenericType && source.GetGenericTypeDefinition() == typeof(Span<>))
                    return ILIntepreter.SpanToReadOnly;
            }
            return ILIntepreter.UnsupportedSpanMember;
        }
#endif

        public int ParameterCount
        {
            get
            {
#if ENABLE_NEO_MODE
                if (arrayMember != null) return parameters.Count;
#endif
                return ParametersCLR.Length;
            }
        }


        public List<IType> Parameters
        {
            get
            {
                if (parameters == null)
                {
                    InitParameters();
                }
                return parameters;
            }
        }

        public ParameterInfo[] ParametersCLR
        {
            get
            {
                if (parametersCLR == null)
                {
                    parametersCLR = isConstructor ? ConstructorInfo.GetParameters() : MethodInfo.GetParameters();
                }
                return parametersCLR;
            }
        }

        public IType ReturnType
        {
#if ENABLE_NEO_MODE
            get
            {
                if (deferredNullableReturn != null)
                    throw new NotSupportedException($"Unsupported CLR return type '{deferredNullableReturn}' in '{this}'.");
                return returnType;
            }
            private set => returnType = value;
#else
            get;
            private set;
#endif
        }

#if ENABLE_NEO_MODE
        IType returnType;

        static Type FindClrNullable(Type type)
        {
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Nullable<>))
                return type;
            if (type.HasElementType)
                return FindClrNullable(type.GetElementType());
            if (type.IsGenericType)
                foreach (var argument in type.GetGenericArguments())
                    if (FindClrNullable(argument) is Type nullable)
                        return nullable;
            return null;
        }
#endif
        string signatureString;
        public string SignatureString
        {
            get
            {
                if (signatureString == null)
                {
                    StringBuilder sb = new StringBuilder();
                    sb.Append(Name);
                    sb.Append('|');
                    sb.Append(GenericParameterCount);
                    sb.Append('(');
                    var ps = Parameters;
                    if (ps != null)
                    {
                        for (int i = 0; i < ps.Count; i++)
                        {
                            if (i > 0)
                                sb.Append(',');
                            sb.Append(ps[i] != null ? ps[i].FullName : string.Empty);
                        }
                    }
                    sb.Append(")->");
                    sb.Append(ReturnType != null ? ReturnType.FullName : string.Empty);
                    signatureString = sb.ToString();
                }
                return signatureString;
            }
        }

        public bool IsConstructor
        {
            get
            {
                return cDef != null;
            }
        }

        void InitParameters()
        {
            parameters = new List<IType>();
#if ENABLE_NEO_MODE
            if (isConstructor && declaringType.IsTupleValue && declaringType.GenericArguments != null &&
                declaringType.StructStorage == StructStorage.Inline)
            {
                foreach (var argument in declaringType.GenericArguments) parameters.Add(argument.Value);
                return;
            }
#endif
            foreach (var i in ParametersCLR)
            {
#if ENABLE_NEO_MODE
                if (!i.ParameterType.ContainsGenericParameters && FindClrNullable(i.ParameterType) is Type nullable)
                {
                    if (i.ParameterType.IsGenericType || (i.ParameterType.IsByRef || i.ParameterType.IsArray) && i.ParameterType.GetElementType() == nullable)
                    {
                        parameters.Add(appdomain.GetType(i.ParameterType));
                        continue;
                    }
                    throw new NotSupportedException($"Unsupported CLR parameter type '{i.ParameterType}' in '{this}'.");
                }
#endif
                IType type = appdomain.GetType(i.ParameterType.FullName);
                if (type == null)
                    type = appdomain.GetType(i.ParameterType.AssemblyQualifiedName);
                if (i.ParameterType.IsGenericTypeDefinition)
                {
                    if (type == null)
                        type = appdomain.GetType(i.ParameterType.GetGenericTypeDefinition().FullName);
                    if (type == null)
                        type = appdomain.GetType(i.ParameterType.GetGenericTypeDefinition().AssemblyQualifiedName);
                }
                if (i.ParameterType.ContainsGenericParameters)
                {
                    var t = i.ParameterType;
                    if (t.HasElementType)
                        t = i.ParameterType.GetElementType();
                    else if (t.GetGenericArguments().Length > 0)
                    {
                        t = t.GetGenericArguments()[0];
                    }
                    type = new ILGenericParameterType(t.Name);
                }
                if (type == null)
                    throw new TypeLoadException();
                parameters.Add(type);
            }
        }

        unsafe StackObject* Minus(StackObject* a, int b)
        {
            return (StackObject*)((long)a - sizeof(StackObject) * b);
        }

#if ENABLE_NEO_MODE
        internal void ValidateNeoNullableSignature()
        {
            if (neoSignatureValidated || NullableBinding != null)
                return;
            if (ReturnType is CLRType { IsNeoNullable: true } result && result.IsByRef)
                throw result.UnsupportedNeoNullable($"CLR ref return of '{def}'");
            foreach (var parameter in Parameters)
                if (parameter is CLRType { IsNeoNullable: true } reference && reference.IsByRef)
                    throw reference.UnsupportedNeoNullable($"CLR ref/out parameter of '{this}'");
            neoSignatureValidated = true;
        }

        public unsafe object Invoke(ILIntepreter interpreter, byte* targetBase, AutoList mStack, bool isNewObj = false)
        {
            return Invoke(interpreter, targetBase, mStack, isNewObj, -1);
        }

        internal unsafe object Invoke(ILIntepreter interpreter, byte* targetBase, AutoList mStack, bool isNewObj, int argumentRefBase)
        {
            if (NullableBinding != null)
                throw new NotSupportedException($"'{this}' requires Nullable redirection.");
            if (parameters == null) InitParameters();
            ValidateNeoNullableSignature();
            if (ReturnType.IsByRef)
                throw new NotSupportedException("CLR ref returns require a managed-pointer redirection; reflection cannot preserve their identity.");
            int paramCount = ParameterCount;
            var layout = isNewObj ? (constructorLayout ??= new NeoReflectionLayout(this, true))
                                  : (callLayout ??= new NeoReflectionLayout(this, false));
            // Keep one idle array per method. An overlapping invocation must not
            // overwrite this call's arguments during marshalling or ref/out writeback.
            object[] param = paramCount == 0 ? Array.Empty<object>() :
                Interlocked.Exchange(ref invocationParam, null) ?? new object[paramCount];
            object instance = null;
            bool invoked = false;
            try
            {
                if (!isNewObj && HasThis)
                {
                    if (declaringType.IsValueType)
                    {
                        instance = interpreter.ReadAddress(*(int*)targetBase, *(int*)(targetBase + 4), declaringType, mStack);
                    }
                    else
                    {
                        int offset = 0;
                        instance = ILIntepreter.ReadNeoReference(targetBase, ref offset, mStack);
                        if (instance is ILRuntimeValueTypeArray || instance is ILRuntimeJaggedArray)
                            instance = declaringType.TypeForCLR.ToNeoCLRReference(instance);
                        if (isConstructor && instance is ILTypeInstance)
                            instance = ((ILTypeInstance)instance).CLRInstance;
                    }
                }
                for (int i = 0; i < paramCount; i++)
                {
                    var pt = Parameters[i];
                    ref readonly var slot = ref layout.Slots[i];
                    byte* source = targetBase + slot.Offset;
                    param[i] = pt.IsByRef
                        ? interpreter.ReadAddress(*(int*)source, *(int*)(source + 4), pt.ElementType, mStack)
                        : interpreter.ReadValue(source, pt, mStack, argumentRefBase < 0 ? 0 : argumentRefBase + slot.RefOffset);
                    var argumentType = pt.IsByRef ? pt.ElementType : pt;
                    if (argumentType is CLRType && !argumentType.IsValueType)
                        param[i] = argumentType.TypeForCLR.ToNeoCLRReference(param[i]);
                }
                try
                {
                    object res = null;
                    if (isConstructor)
                    {
                        if (!isNewObj)
                        {
                            if (!cDef.IsStatic)
                            {
                                if (instance == null)
                                    throw new NullReferenceException();
                                if (instance is CrossBindingAdaptorType && paramCount == 0)
                                    return null;
                                invoked = true;
                                cDef.Invoke(instance, param);
                            }
                            else
                                throw new NotImplementedException();
                        }
                        else
                        {
                            invoked = true;
                            res = cDef.Invoke(param);
                        }
                    }
                    else
                    {
                        if (!def.IsStatic)
                        {
                            if (!(instance is Reflection.ILRuntimeWrapperType))
                                instance = declaringType.TypeForCLR.CheckCLRTypes(instance);
                            if (instance == null)
                                throw new NullReferenceException($"Null receiver for {def.DeclaringType}.{def.Name}");
                        }
                        invoked = true;
                        res = def.Invoke(instance, param);
                    }

                    return res;
                }
                catch (System.Reflection.TargetInvocationException ex) when (ex.InnerException != null)
                {
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                    throw;
                }
            }
            finally
            {
                try
                {
                    if (invoked)
                    {
                        foreach (int i in layout.ByRef)
                        {
                            byte* address = targetBase + layout.Slots[i].Offset;
                            interpreter.WriteAddress(*(int*)address, *(int*)(address + 4), Parameters[i].ElementType, param[i], mStack);
                        }
                        if (!isNewObj && HasThis && declaringType.IsValueType)
                            interpreter.WriteAddress(*(int*)targetBase, *(int*)(targetBase + 4), declaringType, instance, mStack);
                    }
                }
                finally
                {
                    if (paramCount != 0)
                    {
                        Array.Clear(param, 0, paramCount);
                        Volatile.Write(ref invocationParam, param);
                    }
                }
            }
        }
#endif

        public unsafe object Invoke(Runtime.Intepreter.ILIntepreter intepreter, StackObject* esp, AutoList mStack, bool isNewObj = false)
        {
            if (parameters == null)
            {
                InitParameters();
            }
            int paramCount = ParameterCount;
            if (invocationParam == null)
                invocationParam = new object[paramCount];
            object[] param = invocationParam;
            for (int i = paramCount; i >= 1; i--)
            {
                var p = Minus(esp, i);
                var pt = this.ParametersCLR[paramCount - i].ParameterType;
                var obj = pt.CheckCLRTypes(StackObject.ToObject(p, appdomain, mStack));
                obj = ILIntepreter.CheckAndCloneValueType(obj, appdomain);
                param[paramCount - i] = obj;
            }

            if (isConstructor)
            {
                if (!isNewObj)
                {
                    if (!cDef.IsStatic)
                    {
                        object instance = declaringType.TypeForCLR.CheckCLRTypes(StackObject.ToObject((Minus(esp, paramCount + 1)), appdomain, mStack));
                        if (instance == null)
                            throw new NullReferenceException();
                        if (instance is CrossBindingAdaptorType && paramCount == 0)//It makes no sense to call the Adaptor's default constructor
                            return null;
                        cDef.Invoke(instance, param);
                        Array.Clear(invocationParam, 0, invocationParam.Length);
                        return null;
                    }
                    else
                    {
                        throw new NotImplementedException();
                    }
                }
                else
                {
                    var res = cDef.Invoke(param);
                    FixReference(paramCount, esp, param, mStack, null, false);
                    Array.Clear(invocationParam, 0, invocationParam.Length);
                    return res;
                }

            }
            else
            {
                object instance = null;

                if (!def.IsStatic)
                {
                    instance = StackObject.ToObject((Minus(esp, paramCount + 1)), appdomain, mStack);
                    if (!(instance is Reflection.ILRuntimeWrapperType))
                        instance = declaringType.TypeForCLR.CheckCLRTypes(instance);
                    //if (declaringType.IsValueType)
                    //    instance = ILIntepreter.CheckAndCloneValueType(instance, appdomain);
                    if (instance == null)
                        throw new NullReferenceException();
                }
                object res = null;
                /*if (redirect != null)
                    res = redirect(new ILContext(appdomain, intepreter, esp, mStack, this), instance, param, genericArguments);
                else*/
                {
                    res = def.Invoke(instance, param);
                }

                FixReference(paramCount, esp, param, mStack, instance, !def.IsStatic);
                Array.Clear(invocationParam, 0, invocationParam.Length);
                return res;
            }
        }

        unsafe void FixReference(int paramCount, StackObject* esp, object[] param, AutoList mStack, object instance, bool hasThis)
        {
            var cnt = hasThis ? paramCount + 1 : paramCount;
            for (int i = cnt; i >= 1; i--)
            {
                var p = Minus(esp, i);
                var val = i <= paramCount ? param[paramCount - i] : instance;
                switch (p->ObjectType)
                {
                    case ObjectTypes.StackObjectReference:
                        {
                            var addr = *(long*)&p->Value;
                            var dst = (StackObject*)addr;
                            if (dst->ObjectType >= ObjectTypes.Object)
                            {
                                var obj = val;
                                if (obj is CrossBindingAdaptorType)
                                    obj = ((CrossBindingAdaptorType)obj).ILInstance;
                                mStack[dst->Value] = obj;
                            }
                            else
                            {
                                ILIntepreter.UnboxObject(dst, val, mStack, appdomain);
                            }
                        }
                        break;
                    case ObjectTypes.FieldReference:
                        {
                            var obj = mStack[p->Value];
                            if (obj is ILTypeInstance)
                            {
                                ((ILTypeInstance)obj)[p->ValueLow] = val;
                            }
                            else
                            {
                                var t = appdomain.GetType(obj.GetType()) as CLRType;
                                t.GetField(p->ValueLow).SetValue(obj, val);
                            }
                        }
                        break;
                    case ObjectTypes.StaticFieldReference:
                        {
                            var t = appdomain.GetType(p->Value);
                            if (t is ILType)
                            {
                                ((ILType)t).StaticInstance[p->ValueLow] = val;
                            }
                            else
                            {
                                ((CLRType)t).SetStaticFieldValue(p->ValueLow, val);
                            }
                        }
                        break;
                    case ObjectTypes.ArrayReference:
                        {
                            var arr = mStack[p->Value] as Array;
                            arr.SetValue(val, p->ValueLow);
                        }
                        break;
                }
            }
        }

#if ENABLE_NEO_MODE
        internal static CLRMethod BindNative(CLRType builder, MethodInfo native, IType[] arguments, List<IType> signature,
            Func<CLRMethod, CLRRedirectionDelegateNeo> bind)
        {
            var method = new CLRMethod(native, builder, builder.AppDomain)
            {
                genericArguments = arguments,
                parameters = signature
            };
            if (method.RedirectionNeo == null) method.redirectNeo = bind(method);
            return method;
        }
#endif
        public IMethod MakeGenericMethod(IType[] genericArguments)
        {
            Type[] p = new Type[genericArguments.Length];
            for (int i = 0; i < genericArguments.Length; i++)
            {
#if ENABLE_NEO_MODE
                if (genericArguments[i] is ILType && (FindClrNullable(def.ReturnType) != null ||
                    Array.Exists(def.GetParameters(), parameter => FindClrNullable(parameter.ParameterType) != null)))
                    throw new NotSupportedException($"Cannot map '{genericArguments[i].FullName}' to a CLR Nullable signature in '{def}'.");
                p[i] = CLRType.GetClrGenericArgument(genericArguments[i]);
#else
                p[i] = genericArguments[i].TypeForCLR;
#endif
            }

            MethodInfo t = null;
#if UNITY_EDITOR || (DEBUG && !DISABLE_ILRUNTIME_DEBUG)
            try
            {
#endif
                t = def.MakeGenericMethod(p);
#if UNITY_EDITOR || (DEBUG && !DISABLE_ILRUNTIME_DEBUG)
            }
            catch (Exception e)
            {
                string argString = "";
                for (int i = 0; i < genericArguments.Length; i++)
                {
                    argString += genericArguments[i].TypeForCLR.FullName + ", ";
                }

                argString = argString.Substring(0, argString.Length - 2);
                throw new Exception(string.Format("MakeGenericMethod failed : {0}.{1}<{2}>", def.DeclaringType.FullName, def.Name, argString));
            }
#endif
            var res = new CLRMethod(t, declaringType, appdomain);
            res.genericArguments = genericArguments;
            return res;
        }

        public override string ToString()
        {
#if ENABLE_NEO_MODE
            if (arrayMember != null) return RectangularArrayType.FullName + "." + SignatureString;
#endif
            if (def != null)
                return def.ToString();
            else
                return cDef.ToString();
        }

        public override int GetHashCode()
        {
            if (hashCode == -1)
                hashCode = System.Threading.Interlocked.Increment(ref instance_id);
            return hashCode;
        }



        bool? isExtend;
        public bool IsExtend
        {
            get
            {
                if (isExtend == null)
                {
                    isExtend = this.IsExtendMethod();
                }
                return isExtend.Value;
            }
        }
    }
}
