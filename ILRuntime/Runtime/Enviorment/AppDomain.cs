using System;
using ILRuntime.Metadata;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.IO;
using ILRuntime.Mono.Cecil;
using System.Reflection;
using ILRuntime.Mono.Cecil.Cil;

using ILRuntime.CLR.TypeSystem;
using ILRuntime.CLR.Method;
using ILRuntime.CLR.Utils;
using ILRuntime.Runtime.Intepreter;
using ILRuntime.Runtime.Debugger;
using ILRuntime.Runtime.Stack;
using ILRuntime.Other;
using ILRuntime.Runtime.Intepreter.RegisterVM;
using System.Threading;
using ILRuntime.Hybrid;
using ILRuntime.Runtime.Intepreter.OpCodes;
using ILRuntime.Reflection;



#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
using AutoList = System.Collections.Generic.List<object>;
#else
using AutoList = ILRuntime.Other.UncheckedList<object>;
#endif
namespace ILRuntime.Runtime.Enviorment
{
    public unsafe delegate StackObject* CLRRedirectionDelegate(ILIntepreter intp, StackObject* esp, AutoList mStack, CLRMethod method, bool isNewObj);
    public unsafe delegate void CLRRedirectionDelegateNeo(ILIntepreter intp, byte* frameBase, AutoList mStack, CLRMethod method, bool isNewObj, byte* retDst, int retRefBase);
    public delegate object CLRFieldGetterDelegate(ref object target);
    public unsafe delegate StackObject* CLRFieldBindingDelegate(ref object target, ILIntepreter __intp, StackObject* __esp, AutoList __mStack);
    public delegate void CLRFieldSetterDelegate(ref object target, object value);
    // Neo-mode field bindings: read/write CLR fields directly against the Neo byte* frame layout.
    // Generator emits per-field getter/setter that writes primitive width native to the field type
    // (sub-int fields extend to a 4-byte slot with the correct sign/zero semantics) and stores
    // reference fields into mStack[dstRefBase] with the -1 null sentinel on the primitive slot.
    public unsafe delegate void CLRFieldNeoGetterDelegate(ref object target, ILIntepreter __intp, byte* __dst, int __dstRefBase, AutoList __mStack);
    public unsafe delegate void CLRFieldNeoSetterDelegate(ref object target, ILIntepreter __intp, byte* __src, AutoList __mStack);
    public delegate object CLRMemberwiseCloneDelegate(ref object target);
    public delegate object CLRCreateDefaultInstanceDelegate();
    public delegate object CLRCreateArrayInstanceDelegate(int size);

    public struct TypeSizeInfo
    {
        public ILType Type;
        public int StaticFieldSize;
        public int MethodBodySize;
        public int TotalSize;
    }

    public struct PrewarmInfo
    {
        public string TypeName;
        public string[] MethodNames;
    }
    public partial class AppDomain
    {
#if ENABLE_NEO_MODE
        readonly HashSet<Type> interfacesSupportingILDispatch = new HashSet<Type>
        {
            typeof(IDisposable), typeof(System.Collections.IEnumerable), typeof(System.Collections.IEnumerator),
            typeof(IEnumerable<>), typeof(IEnumerator<>), typeof(IAsyncDisposable),
            typeof(IAsyncEnumerable<>), typeof(IAsyncEnumerator<>),
            typeof(System.Runtime.CompilerServices.IAsyncStateMachine),
            typeof(System.Runtime.CompilerServices.INotifyCompletion),
            typeof(System.Runtime.CompilerServices.ICriticalNotifyCompletion),
            typeof(System.Threading.Tasks.Sources.IValueTaskSource),
            typeof(System.Threading.Tasks.Sources.IValueTaskSource<>),
            typeof(IComparable), typeof(IComparable<>), typeof(IEquatable<>)
        };

        /// <summary>Enable IL-side dispatch before loading implementations. Does not create a CLR proxy.</summary>
        public void RegisterCLRInterface(Type contract)
        {
            if (!contract.IsInterface || contract.ContainsGenericParameters)
                throw new ArgumentException("Expected a closed CLR interface.", nameof(contract));
            interfacesSupportingILDispatch.Add(contract);
            foreach (var parent in contract.GetInterfaces()) interfacesSupportingILDispatch.Add(parent);
        }

        internal bool SupportsILInterfaceDispatch(Type type) =>
            interfacesSupportingILDispatch.Contains(type) ||
            (type.IsConstructedGenericType && interfacesSupportingILDispatch.Contains(type.GetGenericTypeDefinition()));
#endif
        Queue<ILIntepreter> freeIntepreters = new Queue<ILIntepreter>();
        Dictionary<int, ILIntepreter> intepreters = new Dictionary<int, ILIntepreter>();
        Dictionary<Type, CrossBindingAdaptor> crossAdaptors = new Dictionary<Type, CrossBindingAdaptor>(new ByReferenceKeyComparer<Type>());
        Dictionary<Type, ValueTypeBinder> valueTypeBinders = new Dictionary<Type, ValueTypeBinder>();
        ThreadSafeDictionary<string, IType> mapType = new ThreadSafeDictionary<string, IType>();
        Dictionary<Type, IType> clrTypeMapping = new Dictionary<Type, IType>(new ByReferenceKeyComparer<Type>());
        List<IType> typesByIndex = new List<IType>();
        ThreadSafeDictionary<int, IType> mapTypeToken = new ThreadSafeDictionary<int, IType>();
        ThreadSafeDictionary<int, IMethod> mapMethod = new ThreadSafeDictionary<int, IMethod>();
#if ENABLE_NEO_MODE
        // Slot zero represents an ignored call (e.g. System.Object::.ctor).
        readonly UncheckedList<IMethod> methodsByIndex = new UncheckedList<IMethod> { null };
        readonly Dictionary<IMethod, int> methodIndices = new Dictionary<IMethod, int>(new ByReferenceKeyComparer<IMethod>());

        internal IMethod[] NeoMethods => methodsByIndex.InnerArray;

        internal int GetNeoMethodIndex(int tokenHash)
        {
            var method = GetMethod(tokenHash);
            if (method == null)
                return 0;
            lock (methodsByIndex)
            {
                if (!methodIndices.TryGetValue(method, out int index))
                {
                    index = methodsByIndex.Count;
                    methodsByIndex.Add(method);
                    methodIndices.Add(method, index);
                }
                return index;
            }
        }
#endif
        ThreadSafeDictionary<int, Exception> mapException = new ThreadSafeDictionary<int, Exception>();
        ThreadSafeDictionary<long, string> mapString = new ThreadSafeDictionary<long, string>();
        IlcProtection[] literalPools = Array.Empty<IlcProtection>();
        Dictionary<System.Reflection.MethodBase, CLRRedirectionDelegate> redirectMap = new Dictionary<System.Reflection.MethodBase, CLRRedirectionDelegate>();
        Dictionary<System.Reflection.MethodBase, CLRRedirectionDelegateNeo> redirectMapNeo = new Dictionary<System.Reflection.MethodBase, CLRRedirectionDelegateNeo>();
        Dictionary<System.Reflection.FieldInfo, CLRFieldGetterDelegate> fieldGetterMap = new Dictionary<System.Reflection.FieldInfo, CLRFieldGetterDelegate>();
        Dictionary<System.Reflection.FieldInfo, CLRFieldSetterDelegate> fieldSetterMap = new Dictionary<System.Reflection.FieldInfo, CLRFieldSetterDelegate>();
        Dictionary<System.Reflection.FieldInfo, KeyValuePair<CLRFieldBindingDelegate, CLRFieldBindingDelegate>> fieldBindingMap = new Dictionary<FieldInfo, KeyValuePair<CLRFieldBindingDelegate, CLRFieldBindingDelegate>>();
        Dictionary<System.Reflection.FieldInfo, KeyValuePair<CLRFieldNeoGetterDelegate, CLRFieldNeoSetterDelegate>> fieldNeoBindingMap = new Dictionary<FieldInfo, KeyValuePair<CLRFieldNeoGetterDelegate, CLRFieldNeoSetterDelegate>>();
        Dictionary<Type, CLRMemberwiseCloneDelegate> memberwiseCloneMap = new Dictionary<Type, CLRMemberwiseCloneDelegate>(new ByReferenceKeyComparer<Type>());
        Dictionary<Type, CLRCreateDefaultInstanceDelegate> createDefaultInstanceMap = new Dictionary<Type, CLRCreateDefaultInstanceDelegate>(new ByReferenceKeyComparer<Type>());
        Dictionary<Type, CLRCreateArrayInstanceDelegate> createArrayInstanceMap = new Dictionary<Type, CLRCreateArrayInstanceDelegate>(new ByReferenceKeyComparer<Type>());
        IType voidType, sbyteType, shortType, intType, longType, byteType, ushortType, uintType, ulongType, intptrType, uintptrType, boolType, floatType, doubleType, charType, objectType, jitAttributeType;
        DelegateManager dMgr;
        Assembly[] loadedAssemblies;
        Dictionary<string, byte[]> references = new Dictionary<string, byte[]>();
        DebugService debugService;
        AsyncJITCompileWorker jitWorker = new AsyncJITCompileWorker();
        int defaultJITFlags;
        List<ModuleDefinition> loadedModules = new List<ModuleDefinition>();
        List<Assembly> referenceAssemblies = new List<Assembly>();
        
        public static string Version { get { return "3.0.0"; } }

        /// <summary>
        /// Determine if invoking unbinded CLR method(using reflection) is allowed
        /// </summary>
        public bool AllowUnboundCLRMethod { get; set; }

#if DEBUG && !NO_PROFILER
        public int UnityMainThreadID { get; set; }
        public bool IsNotUnityMainThread()
        {
            return UnityMainThreadID != 0 && (UnityMainThreadID != System.Threading.Thread.CurrentThread.ManagedThreadId);
        }
#endif

        internal bool SuppressStaticConstructor { get; set; }
#if ENABLE_NEO_MODE
        internal bool ComputingPrecompiledLayout { get; set; }
#endif

        internal List<ModuleDefinition> LoadedModules { get { return loadedModules; } }
        // Cecil already requires the backing stream to remain readable for deferred bodies.
        internal readonly Dictionary<Guid, Stream> DebugModuleStreams = new Dictionary<Guid, Stream>();
        internal readonly Dictionary<Guid, Func<byte[]>> DebugDeclarations = new Dictionary<Guid, Func<byte[]>>();
        internal readonly Dictionary<string, ILMethod> DebugSnippets = new Dictionary<string, ILMethod>();

        public int DefaultJITFlags { get { return defaultJITFlags; } }

        public bool IsNeoMode
        {
            get
            {
                return (defaultJITFlags & ILRuntimeJITFlags.JITNeo) != 0;
            }
        }

        public unsafe AppDomain(int defaultJITFlags = ILRuntimeJITFlags.None)
        {
            AllowUnboundCLRMethod = true;
            InvocationContext.InitializeDefaultConverters();
            loadedAssemblies = System.AppDomain.CurrentDomain.GetAssemblies();
#if ENABLE_NEO_MODE
            foreach (var constructor in typeof(string).GetConstructors())
            {
                var parameters = constructor.GetParameters();
                CLRRedirectionDelegateNeo redirect;
                if (parameters.Length == 2 && parameters[0].ParameterType == typeof(char) &&
                    parameters[1].ParameterType == typeof(int))
                    redirect = CLRRedirections.StringRepeatConstructorNeo;
                else if (parameters.Length == 1 && parameters[0].ParameterType == typeof(char[]))
                    redirect = CLRRedirections.StringArrayConstructorNeo;
                else if (parameters.Length == 3 && parameters[0].ParameterType == typeof(char[]) &&
                    parameters[1].ParameterType == typeof(int) && parameters[2].ParameterType == typeof(int))
                    redirect = CLRRedirections.StringArraySliceConstructorNeo;
                else
                    redirect = CLRRedirections.UnsupportedStringConstructorNeo;
                RegisterCLRMethodRedirectionNeo(constructor, redirect);
            }

            RegisterCLRMethodRedirectionNeo(typeof(Index).GetConstructor(new[] { typeof(int), typeof(bool) }), CLRRedirections.ConstructIndex);
            RegisterCLRMethodRedirectionNeo(typeof(Index).GetProperty(nameof(Index.Start)).GetMethod, CLRRedirections.IndexStart);
            RegisterCLRMethodRedirectionNeo(typeof(Index).GetProperty(nameof(Index.End)).GetMethod, CLRRedirections.IndexEnd);
            RegisterCLRMethodRedirectionNeo(typeof(Index).GetProperty(nameof(Index.Value)).GetMethod, CLRRedirections.IndexValue);
            RegisterCLRMethodRedirectionNeo(typeof(Index).GetProperty(nameof(Index.IsFromEnd)).GetMethod, CLRRedirections.IndexIsFromEnd);
            RegisterCLRMethodRedirectionNeo(typeof(Index).GetMethod(nameof(Index.FromStart)), CLRRedirections.IndexFromStart);
            RegisterCLRMethodRedirectionNeo(typeof(Index).GetMethod(nameof(Index.FromEnd)), CLRRedirections.IndexFromEnd);
            RegisterCLRMethodRedirectionNeo(typeof(Index).GetMethod(nameof(Index.GetOffset)), CLRRedirections.IndexGetOffset);
            RegisterCLRMethodRedirectionNeo(typeof(Index).GetMethod("op_Implicit", new[] { typeof(int) }), CLRRedirections.IndexImplicit);

            RegisterCLRMethodRedirectionNeo(typeof(Range).GetConstructor(new[] { typeof(Index), typeof(Index) }), CLRRedirections.ConstructRange);
            RegisterCLRMethodRedirectionNeo(typeof(Range).GetProperty(nameof(Range.Start)).GetMethod, CLRRedirections.RangeStart);
            RegisterCLRMethodRedirectionNeo(typeof(Range).GetProperty(nameof(Range.End)).GetMethod, CLRRedirections.RangeEnd);
            RegisterCLRMethodRedirectionNeo(typeof(Range).GetProperty(nameof(Range.All)).GetMethod, CLRRedirections.RangeAll);
            RegisterCLRMethodRedirectionNeo(typeof(Range).GetMethod(nameof(Range.StartAt)), CLRRedirections.RangeStartAt);
            RegisterCLRMethodRedirectionNeo(typeof(Range).GetMethod(nameof(Range.EndAt)), CLRRedirections.RangeEndAt);
            RegisterCLRMethodRedirectionNeo(typeof(Range).GetMethod(nameof(Range.GetOffsetAndLength)), CLRRedirections.RangeGetOffsetAndLength);

            RegisterCLRMethodRedirectionNeo(typeof(Array).GetProperty(nameof(Array.Length)).GetMethod, CLRRedirections.ArrayLength);
            RegisterCLRMethodRedirectionNeo(typeof(Array).GetProperty(nameof(Array.LongLength)).GetMethod, CLRRedirections.ArrayLongLength);
            RegisterCLRMethodRedirectionNeo(typeof(Array).GetProperty(nameof(Array.Rank)).GetMethod, CLRRedirections.ArrayRank);
            RegisterCLRMethodRedirectionNeo(typeof(Array).GetMethod(nameof(Array.GetLength)), CLRRedirections.ArrayGetLength);
            RegisterCLRMethodRedirectionNeo(typeof(Array).GetMethod(nameof(Array.GetLongLength)), CLRRedirections.ArrayGetLongLength);
            RegisterCLRMethodRedirectionNeo(typeof(Array).GetMethod(nameof(Array.GetLowerBound)), CLRRedirections.ArrayGetLowerBound);
            RegisterCLRMethodRedirectionNeo(typeof(Array).GetMethod(nameof(Array.GetUpperBound)), CLRRedirections.ArrayGetUpperBound);
            foreach (var method in typeof(Array).GetMethods(BindingFlags.Public | BindingFlags.Static))
                if (method.Name == nameof(Array.Clear) || method.Name == nameof(Array.Copy))
                    RegisterCLRMethodRedirectionNeo(method, CLRRedirections.ArrayRangeOperation);

            foreach (var method in typeof(MemoryExtensions).GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (method.Name != nameof(MemoryExtensions.AsSpan)) continue;
                var parameters = method.GetParameters();
                var source = parameters[0].ParameterType;
                if (source != typeof(string) && !source.IsSZArray) continue;
                CLRRedirectionDelegateNeo redirect;
                if (parameters.Length > 3 || (parameters.Length >= 2 && parameters[1].ParameterType != typeof(int)) ||
                    (parameters.Length == 3 && parameters[2].ParameterType != typeof(int)))
                    redirect = CLRRedirections.UnsupportedSpanMember;
                else if (source == typeof(string))
                {
                    if (parameters.Length == 1) redirect = CLRRedirections.StringAsSpan;
                    else if (parameters.Length == 2) redirect = CLRRedirections.StringAsSpanFrom;
                    else redirect = CLRRedirections.StringAsSpanSegment;
                }
                else
                {
                    if (parameters.Length == 1) redirect = CLRRedirections.ArrayAsSpan;
                    else if (parameters.Length == 2) redirect = CLRRedirections.ArrayAsSpanFrom;
                    else redirect = CLRRedirections.ArrayAsSpanSegment;
                }
                RegisterCLRMethodRedirectionNeo(method, redirect);
            }
#endif
            var mi = typeof(System.Runtime.CompilerServices.RuntimeHelpers).GetMethod("InitializeArray");
            RegisterCLRMethodRedirection(mi, CLRRedirections.InitializeArray);
#if ENABLE_NEO_MODE
            RegisterCLRMethodRedirectionNeo(mi, CLRRedirections.InitializeArrayNeo);
#endif
            mi = typeof(AppDomain).GetMethod("GetCurrentStackTrace");
            RegisterCLRMethodRedirection(mi, CLRRedirections.GetCurrentStackTrace);
            foreach (var i in typeof(System.Activator).GetMethods())
            {
                if (i.Name == "CreateInstance" && i.IsGenericMethodDefinition)
                {
                    RegisterCLRMethodRedirection(i, CLRRedirections.CreateInstance);
#if ENABLE_NEO_MODE
                    RegisterCLRMethodRedirectionNeo(i, CLRRedirections.CreateInstanceNeo);
#endif
                }
                else if (i.Name == "CreateInstance" && i.GetParameters().Length == 1)
                {
                    RegisterCLRMethodRedirection(i, CLRRedirections.CreateInstance2);
#if ENABLE_NEO_MODE
                    if (i.GetParameters()[0].ParameterType == typeof(Type))
                        RegisterCLRMethodRedirectionNeo(i, CLRRedirections.CreateInstanceNeo);
#endif
                }
                else if (i.Name == "CreateInstance" && i.GetParameters().Length == 2)
                {
                    RegisterCLRMethodRedirection(i, CLRRedirections.CreateInstance3);
#if ENABLE_NEO_MODE
                    if (i.GetParameters()[0].ParameterType == typeof(Type) && i.GetParameters()[1].ParameterType == typeof(object[]))
                        RegisterCLRMethodRedirectionNeo(i, CLRRedirections.CreateInstanceNeo);
#endif
                }
            }
            foreach (var i in typeof(System.Type).GetMethods())
            {
                if (i.Name == "GetType" && i.IsStatic)
                {
                    RegisterCLRMethodRedirection(i, CLRRedirections.GetType);
#if ENABLE_NEO_MODE
                    if (i.GetParameters().Length == 1 && i.GetParameters()[0].ParameterType == typeof(string))
                        RegisterCLRMethodRedirectionNeo(i, CLRRedirections.TypeGetTypeNeo);
#endif
                }
                if (i.Name == "Equals" && i.GetParameters()[0].ParameterType == typeof(Type))
                {
                    RegisterCLRMethodRedirection(i, CLRRedirections.TypeEquals);
                }
                if (i.Name == "IsAssignableFrom" && i.GetParameters()[0].ParameterType == typeof(Type))
                {
                    RegisterCLRMethodRedirection(i, CLRRedirections.IsAssignableFrom);
                }
            }
            var delegatePair = new[] { typeof(Delegate), typeof(Delegate) };
            mi = typeof(Delegate).GetMethod("Combine", delegatePair);
            RegisterCLRMethodRedirection(mi, CLRRedirections.DelegateCombine);
#if ENABLE_NEO_MODE
            RegisterCLRMethodRedirectionNeo(mi, CLRRedirections.DelegateCombineNeo);
#endif
            mi = typeof(Delegate).GetMethod("Remove", delegatePair);
            RegisterCLRMethodRedirection(mi, CLRRedirections.DelegateRemove);
#if ENABLE_NEO_MODE
            RegisterCLRMethodRedirectionNeo(mi, CLRRedirections.DelegateRemoveNeo);
#endif
            mi = typeof(Delegate).GetMethod("op_Equality", delegatePair);
            RegisterCLRMethodRedirection(mi, CLRRedirections.DelegateEqulity);
#if ENABLE_NEO_MODE
            RegisterCLRMethodRedirectionNeo(mi, CLRRedirections.DelegateEqualityNeo);
#endif
            mi = typeof(Delegate).GetMethod("op_Inequality", delegatePair);
            RegisterCLRMethodRedirection(mi, CLRRedirections.DelegateInequlity);
#if ENABLE_NEO_MODE
            RegisterCLRMethodRedirectionNeo(mi, CLRRedirections.DelegateInequalityNeo);
#endif
            foreach (var i in typeof(MethodBase).GetMethods())
            {
                if (i.Name == "Invoke" && i.GetParameters().Length == 2)
                {
                    RegisterCLRMethodRedirection(i, CLRRedirections.MethodInfoInvoke);
                }
            }
#if ENABLE_NEO_MODE
            RegisterCLRMethodRedirectionNeo(typeof(Enum).GetMethod("GetValues", new[] { typeof(Type) }), CLRRedirections.EnumGetValuesNeo);
            RegisterCLRMethodRedirectionNeo(typeof(Enum).GetMethod("HasFlag", new[] { typeof(Enum) }), CLRRedirections.EnumHasFlagNeo);
            RegisterCLRMethodRedirectionNeo(typeof(Enum).GetMethod("CompareTo", new[] { typeof(object) }), CLRRedirections.EnumCompareNeo);
            RegisterCLRMethodRedirectionNeo(typeof(Enum).GetMethod("ToObject", new[] { typeof(Type), typeof(int) }), CLRRedirections.EnumToObjectNeo);
#endif
            foreach (var i in typeof(Enum).GetMethods())
            {
                if (i.Name == "Parse" && i.GetParameters().Length == 2)
                {
                    RegisterCLRMethodRedirection(i, CLRRedirections.EnumParse);
                }
                if (i.Name == "GetValues" && i.GetParameters().Length == 1)
                {
                    RegisterCLRMethodRedirection(i, CLRRedirections.EnumGetValues);
                }
                if (i.Name == "GetNames" && i.GetParameters().Length == 1)
                {
                    RegisterCLRMethodRedirection(i, CLRRedirections.EnumGetNames);
                }
                if (i.Name == "GetName")
                {
                    RegisterCLRMethodRedirection(i, CLRRedirections.EnumGetName);
                }
#if NET_4_6 || NET_STANDARD_2_0
                if (i.Name == "HasFlag")
                {
                    RegisterCLRMethodRedirection(i, CLRRedirections.EnumHasFlag);
                }
                if (i.Name == "CompareTo")
                {
                    RegisterCLRMethodRedirection(i, CLRRedirections.EnumCompareTo);
                }
#endif
                if (i.Name == "ToObject" && i.GetParameters()[1].ParameterType == typeof(int))
                {
                    RegisterCLRMethodRedirection(i, CLRRedirections.EnumToObject);
                }
            }
            mi = typeof(System.Type).GetMethod("GetTypeFromHandle");
            RegisterCLRMethodRedirection(mi, CLRRedirections.GetTypeFromHandle);
            mi = typeof(System.Type).GetMethod("MakeGenericType");
            RegisterCLRMethodRedirection(mi, CLRRedirections.TypeMakeGenericType);
#if ENABLE_NEO_MODE
            RegisterCLRMethodRedirectionNeo(mi, CLRRedirections.TypeMakeGenericTypeNeo);
#endif
            mi = typeof(object).GetMethod("GetType");
            RegisterCLRMethodRedirection(mi, CLRRedirections.ObjectGetType);
#if ENABLE_NEO_MODE
            RegisterCLRMethodRedirectionNeo(mi, CLRRedirections.ObjectGetTypeNeo);
#endif
            mi = typeof(Delegate).GetMethod("CreateDelegate", new[] { typeof(Type), typeof(MethodInfo) });
            RegisterCLRMethodRedirection(mi, CLRRedirections.DelegateCreateDelegate);
#if ENABLE_NEO_MODE
            RegisterCLRMethodRedirectionNeo(mi, CLRRedirections.DelegateCreateDelegateNeo);
#endif
            mi = typeof(Delegate).GetMethod("CreateDelegate", new[] { typeof(Type), typeof(object), typeof(string) });
            RegisterCLRMethodRedirection(mi, CLRRedirections.DelegateCreateDelegate2);
#if ENABLE_NEO_MODE
            RegisterCLRMethodRedirectionNeo(mi, CLRRedirections.DelegateCreateDelegateByNameNeo);
#endif
            mi = typeof(Delegate).GetMethod("CreateDelegate", new[] { typeof(Type), typeof(object), typeof(MethodInfo) });
            RegisterCLRMethodRedirection(mi, CLRRedirections.DelegateCreateDelegate3);
#if ENABLE_NEO_MODE
            RegisterCLRMethodRedirectionNeo(mi, CLRRedirections.DelegateCreateBoundDelegateNeo);
#endif
            mi = typeof(Delegate).GetMethod("get_Target");
            RegisterCLRMethodRedirection(mi, CLRRedirections.DelegateGetTarget);
#if ENABLE_NEO_MODE
            RegisterCLRMethodRedirectionNeo(mi, CLRRedirections.DelegateGetTargetNeo);
#endif
#if ENABLE_NEO_MODE
            mi = typeof(Delegate).GetMethod("get_Method");
            RegisterCLRMethodRedirectionNeo(mi, CLRRedirections.DelegateGetMethodNeo);
            foreach (var delegateClass in new[] { typeof(Delegate), typeof(MulticastDelegate) })
            {
                var equals = delegateClass.GetMethod("Equals", new[] { typeof(object) });
                RegisterCLRMethodRedirectionNeo(equals, CLRRedirections.DelegateObjectEqualsNeo);
            }
            mi = typeof(MethodBase).GetMethod("GetMethodFromHandle", new[] { typeof(RuntimeMethodHandle) });
            RegisterCLRMethodRedirectionNeo(mi, CLRRedirections.GetMethodFromHandleNeo);
            mi = typeof(MethodBase).GetMethod("GetMethodFromHandle", new[] { typeof(RuntimeMethodHandle), typeof(RuntimeTypeHandle) });
            RegisterCLRMethodRedirectionNeo(mi, CLRRedirections.GetMethodFromHandleWithDeclaringTypeNeo);
            mi = typeof(MethodInfo).GetMethod("CreateDelegate", new[] { typeof(Type) });
            RegisterCLRMethodRedirectionNeo(mi, CLRRedirections.MethodInfoCreateDelegateNeo);
            mi = typeof(MethodInfo).GetMethod("CreateDelegate", new[] { typeof(Type), typeof(object) });
            RegisterCLRMethodRedirectionNeo(mi, CLRRedirections.MethodInfoCreateBoundDelegateNeo);
#endif
            dMgr = new DelegateManager(this);
            dMgr.RegisterDelegateConvertor<Action>((dele) =>
            {
                return dele;
            });

            RegisterCrossBindingAdaptor(new Adapters.AttributeAdapter());

            debugService = new Debugger.DebugService(this);

#if ENABLE_NEO_MODE
            defaultJITFlags = ILRuntimeJITFlags.JITNeo | ILRuntimeJITFlags.JITImmediately;            
#else
            if ((defaultJITFlags & ILRuntimeJITFlags.JITNeo) != 0)
                throw new NotSupportedException("The requested JIT mode is disabled in this build.");
#endif
            this.defaultJITFlags = defaultJITFlags;
        }

        public void Dispose()
        {
            if (assemblyMetadataKey != null)
                Array.Clear(assemblyMetadataKey, 0, assemblyMetadataKey.Length);
            debugService.StopDebugService();
            jitWorker.Dispose();
        }

        public IType VoidType { get { return voidType; } }
        public IType SByteType { get { return sbyteType; } }
        public IType ShortType { get { return shortType; } }
        public IType IntType { get { return intType; } }
        public IType LongType { get { return longType; } }
        public IType ByteType { get { return byteType; } }
        public IType UShortType { get { return ushortType; } }
        public IType UIntType { get { return uintType; } }
        public IType ULongType { get { return ulongType; } }
        public IType IntPtrType { get { return intptrType; } }
        public IType UIntPtrType { get { return uintptrType; } }
        public IType CharType { get { return charType; } }
        public IType BoolType { get { return boolType; } }
        public IType FloatType { get { return floatType; } }
        public IType DoubleType { get { return doubleType; } }
        public IType ObjectType { get { return objectType; } }

        public IType JITAttributeType { get { return jitAttributeType; } }

        /// <summary>
        /// Attention, this property isn't thread safe
        /// </summary>
        public Dictionary<string, IType> LoadedTypes { get { return mapType.InnerDictionary; } }

        bool IsThreadBinding = false;
        bool IsBindingDone = false;
        static object bindingLockObject = new object();
        internal Dictionary<MethodBase, CLRRedirectionDelegate> RedirectMap 
        { 
            get 
            {
                if (!IsThreadBinding && IsBindingDone)
                {
                    return redirectMap;
                }
                else
                {
                    lock(bindingLockObject)
                    {
                        return redirectMap;
                    }
                }
            } 
        }
        internal Dictionary<MethodBase, CLRRedirectionDelegateNeo> RedirectMapNeo 
        { 
            get 
            {
                if (!IsThreadBinding && IsBindingDone)
                {
                    return redirectMapNeo;
                }
                else
                {
                    lock(bindingLockObject)
                    {
                        return redirectMapNeo;
                    }
                }
            } 
        }
        internal Dictionary<FieldInfo, CLRFieldGetterDelegate> FieldGetterMap
        {
            get 
            {
                if (!IsThreadBinding && IsBindingDone)
                {
                    return fieldGetterMap;
                }
                else
                {
                    lock (bindingLockObject)
                    {
                        return fieldGetterMap;
                    }
                }
            } 
        }
        internal Dictionary<FieldInfo, CLRFieldSetterDelegate> FieldSetterMap 
        { 
            get 
            {
                if (!IsThreadBinding && IsBindingDone)
                {
                    return fieldSetterMap;
                }
                else
                {
                    lock (bindingLockObject)
                    {
                        return fieldSetterMap;
                    }
                }
            }
        }
        internal Dictionary<FieldInfo, KeyValuePair<CLRFieldBindingDelegate, CLRFieldBindingDelegate>> FieldBindingMap 
        {
            get 
            {
                if (!IsThreadBinding && IsBindingDone)
                {
                    return fieldBindingMap;
                }
                else
                {
                    lock (bindingLockObject)
                    {
                        return fieldBindingMap;
                    }
                }
            }
        }
        internal Dictionary<FieldInfo, KeyValuePair<CLRFieldNeoGetterDelegate, CLRFieldNeoSetterDelegate>> FieldNeoBindingMap
        {
            get
            {
                if (!IsThreadBinding && IsBindingDone)
                {
                    return fieldNeoBindingMap;
                }
                else
                {
                    lock (bindingLockObject)
                    {
                        return fieldNeoBindingMap;
                    }
                }
            }
        }
        internal Dictionary<Type, CLRMemberwiseCloneDelegate> MemberwiseCloneMap 
        {
            get 
            {
                if (!IsThreadBinding && IsBindingDone)
                {
                    return memberwiseCloneMap;
                }
                else
                {
                    lock (bindingLockObject)
                    {
                        return memberwiseCloneMap;
                    }
                }
            }
        }
        internal Dictionary<Type, CLRCreateDefaultInstanceDelegate> CreateDefaultInstanceMap 
        { 
            get 
            {
                if (!IsThreadBinding && IsBindingDone)
                {
                    return createDefaultInstanceMap;
                }
                else
                {
                    lock (bindingLockObject)
                    {
                        return createDefaultInstanceMap;
                    }
                }
            } 
        }

        internal Dictionary<Type, CLRCreateArrayInstanceDelegate> CreateArrayInstanceMap 
        { 
            get 
            {
                if (!IsThreadBinding && IsBindingDone)
                {
                    return createArrayInstanceMap;
                }
                else
                {
                    lock (bindingLockObject)
                    {
                        return createArrayInstanceMap;
                    }
                }
            }
        }
        internal Dictionary<Type, CrossBindingAdaptor> CrossBindingAdaptors { get { return crossAdaptors; } }

        internal Dictionary<Type, ValueTypeBinder> ValueTypeBinders 
        { 
            get 
            {
                if (!IsThreadBinding && IsBindingDone)
                {
                    return valueTypeBinders;
                }
                else
                {
                    lock (bindingLockObject)
                    {
                        return valueTypeBinders;
                    }
                }
            }
        }
        public DebugService DebugService { get { return debugService; } }
        internal Dictionary<int, ILIntepreter> Intepreters { get { return intepreters; } }
        internal Queue<ILIntepreter> FreeIntepreters { get { return freeIntepreters; } }

        public DelegateManager DelegateManager { get { return dMgr; } }

        internal void EnqueueJITCompileJob(ILMethod method)
        {
            jitWorker.QueueCompileJob(method);
        }

        /// <summary>
        /// 加载Assembly 文件，从指定的路径
        /// </summary>
        /// <param name="path">路径</param>
        public void LoadAssemblyFile(string path)
        {
            FileInfo file = new FileInfo(path);

            if (!file.Exists)
            {
                throw new FileNotFoundException(string.Format("Assembly File not find!:\r\n{0}", path));
            }
            else
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read))
                {
                    LoadAssembly(fs);

                    fs.Dispose();
                }
            }
        }

        public string GetCurrentStackTrace()
        {
            throw new NotSupportedException("Cannot call this method from CLR side");
        }

#if USE_MDB || USE_PDB
        /// <summary>
        /// 加载Assembly 文件和PDB文件或MDB文件，从指定的路径（PDB和MDB文件按默认命名方式，并且和Assembly文件处于同一目录中
        /// </summary>
        /// <param name="path">路径</param>
        public void LoadAssemblyFileAndSymbol(string path)
        {
            FileInfo file = new FileInfo(path);

            if (!file.Exists)
            {
                throw new FileNotFoundException(string.Format("Assembly File not find!:\r\n{0}", path));
            }
            else
            {
                var dlldir = file.DirectoryName;
                var assname = Path.GetFileNameWithoutExtension(file.Name);
                var pdbpath = string.Format("{0}/{1}.pdb",dlldir,assname);
                var mdbpath = string.Format("{0}/{1}.mdb", dlldir, assname);

                string symbolPath = "";

                bool isPDB = true;
                if (File.Exists(pdbpath))
                {
                    symbolPath = pdbpath;
                }
                else if (File.Exists(mdbpath))
                {
                    symbolPath = mdbpath;
                    isPDB = false;
                }


                if (string.IsNullOrEmpty(symbolPath))
                {
                    throw new FileNotFoundException(string.Format("symbol file not find!:\r\ncheck:\r\n{0}\r\n{1}\r\n", pdbpath,mdbpath));
                }

                using (FileStream fs = new FileStream(file.FullName, FileMode.Open, FileAccess.Read))
                {                  
                    
                    using (var pdbfs = new System.IO.FileStream(symbolPath, FileMode.Open))
                    {
                        if (isPDB)
                        {
                            LoadAssemblyPDB(fs, pdbfs);
                        }
                        else
                        {
                            LoadAssemblyMDB(fs, pdbfs);
                        }
                    }
                }
            }
        }
#endif

#if USE_PDB
        /// <summary>
        /// 加载Assembly 文件和PDB文件，两者都从指定的路径
        /// </summary>
        /// <param name="assemblyFilePath">Assembly 文件路径</param>
        /// <param name="symbolFilePath">symbol文件路径</param>
        public void LoadAssemblyFileAndPDB(string assemblyFilePath,string symbolFilePath)
        {
            FileInfo assfile = new FileInfo(assemblyFilePath);
            FileInfo pdbfile = new FileInfo(symbolFilePath);
            if (!assfile.Exists)
            {
                throw new FileNotFoundException(string.Format("Assembly File not find!:\r\n{0}", assemblyFilePath));
            }

            if (!pdbfile.Exists)
            {
                throw new FileNotFoundException(string.Format("symbol file not find!:\r\n{0}", symbolFilePath));
            }

            using (FileStream fs = new FileStream(assfile.FullName, FileMode.Open, FileAccess.Read))
            {

                using (var pdbfs = new System.IO.FileStream(pdbfile.FullName, FileMode.Open))
                {
                    LoadAssemblyPDB(fs, pdbfs);
                }
            }

        }

        /// <summary>
        ///  从流加载Assembly,以及symbol符号文件(pdb)
        /// </summary>
        /// <param name="stream">Assembly Stream</param>
        /// <param name="symbol">PDB Stream</param>
        public void LoadAssemblyPDB(System.IO.Stream stream, System.IO.Stream symbol)
        {
            LoadAssembly(stream, symbol, new Mono.Cecil.Pdb.PdbReaderProvider());
        }

#endif

#if USE_MDB
        /// <summary>
        /// 加载Assembly 文件和MDB文件，两者都从指定的路径
        /// </summary>
        /// <param name="assemblyFilePath">Assembly 文件路径</param>
        /// <param name="symbolFilePath">symbol文件路径</param>
        public void LoadAssemblyFileAndMDB(string assemblyFilePath, string symbolFilePath)
        {
            FileInfo assfile = new FileInfo(assemblyFilePath);
            FileInfo pdbfile = new FileInfo(symbolFilePath);
            if (!assfile.Exists)
            {
                throw new FileNotFoundException(string.Format("Assembly File not find!:\r\n{0}", assemblyFilePath));
            }

            if (!pdbfile.Exists)
            {
                throw new FileNotFoundException(string.Format("symbol file not find!:\r\n{0}", symbolFilePath));
            }

            using (FileStream fs = new FileStream(assfile.FullName, FileMode.Open, FileAccess.Read))
            {

                using (var pdbfs = new System.IO.FileStream(pdbfile.FullName, FileMode.Open))
                {
                    LoadAssemblyMDB(fs, pdbfs);
                }
            }
        }

        /// <summary>
        ///  从流加载Assembly,以及symbol符号文件(Mdb)
        /// </summary>
        /// <param name="stream">Assembly Stream</param>
        /// <param name="symbol">PDB Stream</param>
        public void LoadAssemblyMDB(System.IO.Stream stream, System.IO.Stream symbol)
        {
            LoadAssembly(stream, symbol, new Mono.Cecil.Mdb.MdbReaderProvider());
        }
#endif
        /// <summary>
        /// 从流加载Assembly 不加载symbol符号文件
        /// </summary>
        /// <param name="stream">Dll数据流</param>
        public void LoadAssembly(System.IO.Stream stream)
        {
            LoadAssembly(stream, precompiledAsm: false);
        }

        byte[] assemblyMetadataKey;

        public void SetAssemblyMetadataKey(byte[] metadataKey)
        {
            if (metadataKey == null) throw new ArgumentNullException(nameof(metadataKey));
#if ILRUNTIME_HARDENED
            if (metadataKey.Length != 32) throw new ArgumentException(nameof(metadataKey));
            var copy = (byte[])metadataKey.Clone();
            if (System.Threading.Interlocked.CompareExchange(ref assemblyMetadataKey, copy, null) != null)
            {
                Array.Clear(copy, 0, copy.Length);
                throw new InvalidOperationException();
            }
#else
            throw new NotSupportedException();
#endif
        }

        public void LoadAssembly(System.IO.Stream stream, bool precompiledAsm = false)
        {
            if (precompiledAsm) LoadPrecompiledModule(stream);
            else LoadAssembly(stream, null, null);
        }

        /// <summary>
        /// 从流加载Assembly,以及symbol符号文件(pdb)
        /// </summary>
        /// <param name="stream">Assembly Stream</param>
        /// <param name="symbol">symbol Stream</param>
        /// <param name="symbolReader">symbol 读取器</param>
        /// <param name="inMemory">是否完整读入内存</param>
        public void LoadAssembly(System.IO.Stream stream, System.IO.Stream symbol, ISymbolReaderProvider symbolReader)
        {
            var module = ModuleDefinition.ReadModule(stream); //从MONO中加载模块

            if (symbolReader != null && symbol != null)
            {
                module.ReadSymbols(symbolReader.GetSymbolReader(module, symbol)); //加载符号表
            }
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
            DebugModuleStreams[module.Mvid] = stream;
#endif
            InitializeFromModule(module);
        }

        internal void AddType(ILType type)
        {
            mapType[type.FullName] = type;
            mapTypeToken[type.GetHashCode()] = type;
            mapTypeToken[type.TypeDefinition.GetHashCode()] = type;
        }

        internal void InitializeFromModule(ModuleDefinition module, Dictionary<TypeDefinition, NeoPatchBody[]> templates = null,
            EmbeddedSymbols symbols = null)
        {
            loadedModules.Add(module);
            if (module.HasAssemblyReferences) //如果此模块引用了其他模块
            {
                /*foreach (var ar in module.AssemblyReferences)
                {
                    if (moduleref.Contains(ar.Name) == false)
                        moduleref.Add(ar.Name);
                    if (moduleref.Contains(ar.FullName) == false)
                        moduleref.Add(ar.FullName);
                }
                */
            }

            if (module.HasTypes)
            {
                foreach (var t in module.GetTypes()) //获取所有此模块定义的类型
                {
                    if (t.IsPrimitive)
                        continue;
                    ILType type = new ILType(t, this);
                    if (templates != null && t.HasMethods)
                    {
                        type.PrecompiledBodies = templates[t];
                        type.DebugSymbols = symbols;
                    }

                    AddType(type);

                }
            }

            if (voidType == null)
            {
                voidType = GetType("System.Void");
                sbyteType = GetType("System.SByte");
                shortType = GetType("System.Int16");
                intType = GetType("System.Int32");
                longType = GetType("System.Int64");
                byteType = GetType("System.Byte");
                ushortType = GetType("System.UInt16");
                uintType = GetType("System.UInt32");
                ulongType = GetType("System.UInt64");
                intptrType = GetType("System.IntPtr");
                uintptrType = GetType("System.UIntPtr");
                charType = GetType("System.Char");
                boolType = GetType("System.Boolean");
                floatType = GetType("System.Single");
                doubleType = GetType("System.Double");
                objectType = GetType("System.Object");
                jitAttributeType = GetType("ILRuntime.Runtime.ILRuntimeJITAttribute");
            }
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
            debugService.NotifyModuleLoaded(module.Name);
#endif
        }

        /// <summary>
        /// External reference should be added to the AppDomain by the method
        /// </summary>
        /// <param name="name">Assembly name, without .dll</param>
        /// <param name="content">file content</param>
        public void AddReferenceBytes(string name, byte[] content)
        {
            references[name] = content;
        }

        public void AddReferenceAssembly(Assembly asm)
        {
            referenceAssemblies.Add(asm);
        }

        public void RegisterCLRMethodRedirection(MethodBase mi, CLRRedirectionDelegate func)
        {
            if (mi == null)
                return;

            if (!IsThreadBinding)
            {
                if (!redirectMap.ContainsKey(mi))
                    redirectMap[mi] = func;
            }
            else
            {
                lock (bindingLockObject)
                {
                    if (!redirectMap.ContainsKey(mi))
                        redirectMap[mi] = func;
                }
            }
            
        }

        // Keep bindings generated before the registration overloads source-compatible.
        public void RegisterCLRMethodRedirectionNeo(MethodBase mi, CLRRedirectionDelegateNeo func)
            => RegisterCLRMethodRedirection(mi, func);

        public void RegisterCLRMethodRedirection(MethodBase mi, CLRRedirectionDelegateNeo func)
        {
            if (mi == null)
                return;

            if (!IsThreadBinding)
            {
                if (!redirectMapNeo.ContainsKey(mi))
                    redirectMapNeo[mi] = func;
            }
            else
            {
                lock (bindingLockObject)
                {
                    if (!redirectMapNeo.ContainsKey(mi))
                        redirectMapNeo[mi] = func;
                }
            }
            
        }

        public void RegisterCLRFieldGetter(FieldInfo f, CLRFieldGetterDelegate getter)
        {
            if (!IsThreadBinding)
            {
                if (!fieldGetterMap.ContainsKey(f))
                    fieldGetterMap[f] = getter;
            }
            else
            {
                lock (bindingLockObject)
                {
                    if (!fieldGetterMap.ContainsKey(f))
                        fieldGetterMap[f] = getter;
                }
            }
        }

        public void RegisterCLRFieldSetter(FieldInfo f, CLRFieldSetterDelegate setter)
        {
            if (!IsThreadBinding)
            {
                if (!fieldSetterMap.ContainsKey(f))
                    fieldSetterMap[f] = setter;
            }
            else
            {
                lock (bindingLockObject)
                {
                    if (!fieldSetterMap.ContainsKey(f))
                        fieldSetterMap[f] = setter;
                }
            }
        }

        public void RegisterCLRFieldBinding(FieldInfo f, CLRFieldBindingDelegate copyToStack, CLRFieldBindingDelegate assignFromStack)
        {
            if (!IsThreadBinding)
            {
                if (!fieldBindingMap.ContainsKey(f))
                    fieldBindingMap[f] = new KeyValuePair<CLRFieldBindingDelegate, CLRFieldBindingDelegate>(copyToStack, assignFromStack);
            }
            else
            {
                lock (bindingLockObject)
                {
                    if (!fieldBindingMap.ContainsKey(f))
                        fieldBindingMap[f] = new KeyValuePair<CLRFieldBindingDelegate, CLRFieldBindingDelegate>(copyToStack, assignFromStack);
                }
            }
        }

        public void RegisterCLRFieldNeoBinding(FieldInfo f, CLRFieldNeoGetterDelegate copyToFrame, CLRFieldNeoSetterDelegate assignFromFrame)
            => RegisterCLRFieldBinding(f, copyToFrame, assignFromFrame);

        public void RegisterCLRFieldBinding(FieldInfo f, CLRFieldNeoGetterDelegate copyToFrame, CLRFieldNeoSetterDelegate assignFromFrame)
        {
            if (!IsThreadBinding)
            {
                if (!fieldNeoBindingMap.ContainsKey(f))
                    fieldNeoBindingMap[f] = new KeyValuePair<CLRFieldNeoGetterDelegate, CLRFieldNeoSetterDelegate>(copyToFrame, assignFromFrame);
            }
            else
            {
                lock (bindingLockObject)
                {
                    if (!fieldNeoBindingMap.ContainsKey(f))
                        fieldNeoBindingMap[f] = new KeyValuePair<CLRFieldNeoGetterDelegate, CLRFieldNeoSetterDelegate>(copyToFrame, assignFromFrame);
                }
            }
        }

        public void RegisterCLRMemberwiseClone(Type t, CLRMemberwiseCloneDelegate memberwiseClone)
        {
            if (!IsThreadBinding)
            {
                if (!memberwiseCloneMap.ContainsKey(t))
                    memberwiseCloneMap[t] = memberwiseClone;
            }
            else
            {
                lock (bindingLockObject)
                {
                    if (!memberwiseCloneMap.ContainsKey(t))
                        memberwiseCloneMap[t] = memberwiseClone;
                }
            }
        }

        public void RegisterCLRCreateDefaultInstance(Type t, CLRCreateDefaultInstanceDelegate createDefaultInstance)
        {
            if (!IsThreadBinding)
            {
                if (!createDefaultInstanceMap.ContainsKey(t))
                    createDefaultInstanceMap[t] = createDefaultInstance;
            }
            else
            {
                lock (bindingLockObject)
                {
                    if (!createDefaultInstanceMap.ContainsKey(t))
                        createDefaultInstanceMap[t] = createDefaultInstance;
                }
            }
        }

        public void RegisterCLRCreateArrayInstance(Type t, CLRCreateArrayInstanceDelegate createArray)
        {
            if (!IsThreadBinding)
            {
                if (!createArrayInstanceMap.ContainsKey(t))
                    createArrayInstanceMap[t] = createArray;
            }
            else
            {
                lock (bindingLockObject)
                {
                    if (!createArrayInstanceMap.ContainsKey(t))
                        createArrayInstanceMap[t] = createArray;
                }
            }
        }

        public void RegisterValueTypeBinder(Type t, ValueTypeBinder binder)
        {
            if (!IsThreadBinding)
            {
                if (!valueTypeBinders.ContainsKey(t))
                {
                    valueTypeBinders[t] = binder;
                    binder.RegisterCLRRedirection(this);

                    var ct = GetType(t) as CLRType;
                    binder.CLRType = ct;
                }
            }
            else
            {
                lock (bindingLockObject)
                {
                    if (!valueTypeBinders.ContainsKey(t))
                    {
                        valueTypeBinders[t] = binder;
                        binder.RegisterCLRRedirection(this);

                        var ct = GetType(t) as CLRType;
                        binder.CLRType = ct;
                    }
                }
            }
            
        }

        /// <summary>
        /// 初始化注册Bindings(开启线程做binding没完成时，获取CLR重定向方法会有些消耗)
        /// </summary>
        /// <param name="isThread"></param>
        public void InitializeBindings(bool isThread = false)
        {
            if (IsBindingDone) 
                return;

            IsThreadBinding = isThread;

            if (isThread)
            {
                Thread thread = new Thread(() =>
                {
                    CLRBinding.CLRBindingUtils.Initialize(this);

                    IsBindingDone = true;   //这里线程没有竞争写

#if DEBUG && !NO_PROFILER
                    UnityEngine.Debug.Log("CLRBindingUtils.Initialize Done in thread..");
#endif
                });
                thread.Name = string.Format("CLRBindings-Thread #{0}",thread.ManagedThreadId);
                thread.Start();
            }
            else
            {
                CLRBinding.CLRBindingUtils.Initialize(this);
                IsBindingDone = true;
            }
        }

        /// <summary>
        /// 更近类型名称返回类型
        /// </summary>
        /// <param name="fullname">类型全名 命名空间.类型名</param>
        /// <returns></returns>
        public IType GetType(string fullname)
        {
            IType res;
            if (fullname == null)
            {
                return null;
            }

            if (mapType.InnerDictionary.TryGetValue(fullname, out res))
                return res;


            string baseType;
            List<string> genericParams;
            bool isArray;
            byte rank;
            ParseGenericType(fullname, out baseType, out genericParams, out isArray, out rank);

            bool isByRef = !string.IsNullOrEmpty(baseType) && baseType[baseType.Length - 1] == '&';
            if (isByRef)
                baseType = baseType.Substring(0, baseType.Length - 1);
            if (genericParams != null || isArray || isByRef)
            {
                IType bt = GetType(baseType);
                if (bt == null)
                {
                    bt = GetType(baseType.Replace("/", "+"));
                }

                if (bt == null)
                    return null;
                if (genericParams != null)
                {
                    KeyValuePair<string, IType>[] genericArguments = new KeyValuePair<string, IType>[genericParams.Count];
                    for (int i = 0; i < genericArguments.Length; i++)
                    {
                        string key = null;
                        if (bt is ILType)
                        {
                            ILType ilt = (ILType)bt;
                            key = ilt.TypeDefinition.GenericParameters[i].FullName;
                        }
                        else
                            key = "!" + i;
                        IType val = GetType(genericParams[i]);
                        if (val == null)
                            return null;
                        genericArguments[i] = new KeyValuePair<string, IType>(key, val);
                    }
                    bt = bt.MakeGenericInstance(genericArguments);
#if ENABLE_NEO_MODE
                    if (bt is ILGenericParameterType)
                        return bt;
#endif
                    mapType[bt.FullName] = bt;
                    mapTypeToken[bt.GetHashCode()] = bt;
                    if (bt is CLRType)
                    {
                        clrTypeMapping[bt.TypeForCLR] = bt;

                        //It still make sense for CLRType, since CLR uses [T] for generics instead of <T>
                        StringBuilder sb = new StringBuilder();
                        sb.Append(baseType);
                        sb.Append('<');
                        for (int i = 0; i < genericParams.Count; i++)
                        {
                            if (i > 0)
                                sb.Append(",");
                            /*if (genericParams[i].Contains(","))
                                sb.Append(genericParams[i].Substring(0, genericParams[i].IndexOf(',')));
                            else*/
                            sb.Append(genericParams[i]);
                        }
                        sb.Append('>');
                        var asmName = sb.ToString();
                        if (bt.FullName != asmName)
                            mapType[asmName] = bt;
                    }
                }

                if (isArray)
                {
                    bt = bt.MakeArrayType(rank);
                    if (bt is CLRType)
                        clrTypeMapping[bt.TypeForCLR] = bt;
                    mapType[bt.FullName] = bt;
                    mapTypeToken[bt.GetHashCode()] = bt;
                    if (!isByRef)
                    {
                        mapType[fullname] = bt;
                        return bt;
                    }
                }

                if (isByRef)
                {
                    res = bt.MakeByRefType();
                    if (bt is CLRType)
                        clrTypeMapping[bt.TypeForCLR] = bt;
                    mapType[fullname] = res;
                    mapType[res.FullName] = res;
                    mapTypeToken[res.GetHashCode()] = res;
                    return res;
                }
                else
                {
                    mapType[fullname] = bt;
                    return bt;
                }
            }
            else
            {
                Type t = Type.GetType(fullname);
                if(t == null)
                {
                    foreach(var i in referenceAssemblies)
                    {
                        t = i.GetType(fullname);
                        if (t != null)
                            break;
                    }
                }
                if (t == null)
                {
                    foreach(var i in System.AppDomain.CurrentDomain.GetAssemblies())
                    {
                        t = i.GetType(fullname);
                        if (t != null)
                            break;
                    }
                }
                if (t != null)
                {
                    if (!clrTypeMapping.TryGetValue(t, out res))
                    {
                        res = new CLRType(t, this);
                        clrTypeMapping[t] = res;
                    }
                    mapType[fullname] = res;
                    mapType[res.FullName] = res;
                    mapType[t.AssemblyQualifiedName] = res;
                    mapTypeToken[res.GetHashCode()] = res;
                    return res;
                }
            }
            return null;
        }

        internal static void ParseGenericType(string fullname, out string baseType, out List<string> genericParams, out bool isArray, out byte rank)
        {
            StringBuilder sb = new StringBuilder();
            int depth = 0;
            rank = 0;
            baseType = "";
            genericParams = null;

            if (fullname.Length > 2 && fullname[fullname.Length - 2] == '[' && fullname[fullname.Length - 1] == ']')
            {
                fullname = fullname.Substring(0, fullname.Length - 2);
                rank = 1;
                isArray = true;
            }
            else
                isArray = false;
            if (fullname.Length > 2 && fullname[fullname.Length - 2] == '[' && fullname[fullname.Length - 1] == ']')
            {
                baseType = fullname;
                return;
            }
            bool isGenericType = false;
            foreach (var i in fullname)
            {
                if (i == '<' || i == '[')
                {
                    isGenericType = true;
                    break;
                }
            }
            if (isGenericType)
            {
                foreach (var i in fullname)
                {
                    if (i == '<' || i == '[')
                    {
                        depth++;
                        if (depth == 1)
                        {
                            if (isArray && sb.Length == 0)
                            {
                                continue;
                            }
                            else
                            {
                                baseType = sb.ToString();
                                sb.Length = 0;
                                genericParams = new List<string>();
                                continue;
                            }
                        }
                    }
                    if (i == ',' && depth == 1)
                    {
                        string name = sb.ToString();
                        if (name.StartsWith("["))
                            name = name.Substring(1, name.Length - 2);
                        if (!string.IsNullOrEmpty(name))
                            genericParams.Add(name);
                        else
                            ++rank;
                        sb.Length = 0;
                        continue;
                    }
                    if (i == '>' || i == ']')
                    {
                        depth--;
                        if (depth == 0)
                        {
                            string name = sb.ToString();
                            if (name.StartsWith("["))
                                name = name.Substring(1, name.Length - 2);
                            if (!string.IsNullOrEmpty(name))
                                genericParams.Add(name);
                            else if (!string.IsNullOrEmpty(baseType))
                            {
                                if (!isArray)
                                {
                                    isArray = true;
                                    ++rank;
                                }
                                else
                                {
                                    baseType += "[]";
                                }
                            }
                            else
                            {
                                sb.Append("<>");
                                continue;
                            }
                            sb.Length = 0;
                            continue;
                        }
                    }
                    sb.Append(i);
                }
                if (sb.Length > 0)
                {
                    baseType += sb.ToString();
                }
                if (genericParams != null && genericParams.Count == 0)
                    genericParams = null;
            }
            else
                baseType = fullname;
        }

        string GetAssemblyName(IMetadataScope scope)
        {
            return scope is AssemblyNameReference ? ((AssemblyNameReference)scope).FullName : null;
        }

        internal int AllocTypeIndex(IType type)
        {
            lock (typesByIndex)
            {
                int index = typesByIndex.Count;
                typesByIndex.Add(type);
                return index;
            }
        }

        internal IType GetTypeByIndex(int index)
        {
            return typesByIndex[index];
        }

        internal IType GetType(object token, IType contextType, IMethod contextMethod)
        {
            if (token is RequiredModifierType rmt)
                token = rmt.ElementType;
            int hash = token.GetHashCode();
            IType res;
            if (mapTypeToken.TryGetValue(hash, out res))
                return res;
            Mono.Cecil.ModuleDefinition module = null;
            KeyValuePair<string, IType>[] genericArguments = null;
            string typename = null;
            string scope = null;
            IType genericDefinition = null;
            bool dummyGenericInstance = false;
            if (token is Mono.Cecil.TypeDefinition)
            {
                Mono.Cecil.TypeDefinition _def = (token as Mono.Cecil.TypeDefinition);
                module = _def.Module;
                typename = _def.FullName;
                scope = GetAssemblyName(_def.Scope);
            }
            else if (token is Mono.Cecil.TypeReference)
            {
                Mono.Cecil.TypeReference _ref = (token as Mono.Cecil.TypeReference);
                if (_ref.IsGenericParameter)
                {
                    IType t = null;
                    if (contextType != null)
                    {
                        t = contextType.FindGenericArgument(_ref.Name);
                    }
                    if ((t == null || t is ILGenericParameterType) && contextMethod != null && contextMethod is ILMethod)
                    {
                        t = ((ILMethod)contextMethod).FindGenericArgument(_ref.Name, false);
                    }
                    if (t != null)
                    {
                        mapTypeToken[t.GetHashCode()] = t;
                        mapType[t.FullName] = t;
                    }
                    return t;
                }
#if ENABLE_NEO_MODE
                if (_ref is PinnedType pinned)
                    return GetType(pinned.ElementType, contextType, contextMethod);
                if (_ref is PointerType)
                    return IntPtrType;
#endif
                if (_ref.IsByReference)
                {
                    var et = ((ByReferenceType)_ref).ElementType;
                    bool valid = !et.ContainsGenericParameter;
                    var t = GetType(et, contextType, contextMethod);
                    if (t != null)
                    {
                        res = t.MakeByRefType();
                        if (res is ILType && valid)
                        {
                            ///Unify the TypeReference
                            ((ILType)res).TypeReference = _ref;
                        }
                        if (valid)
                        {
                            mapTypeToken[hash] = res;
                            mapTypeToken[res.GetHashCode()] = res;
                            if (!string.IsNullOrEmpty(res.FullName))
                                mapType[res.FullName] = res;
                        }
                        return res;
                    }
                    return null;
                }
                if (_ref.IsArray)
                {
                    ArrayType at = (ArrayType)_ref;
                    var t = GetType(at.ElementType, contextType, contextMethod);
                    bool isInvalidToken = false;
                    if (t == null && at.ElementType.IsGenericParameter)
                    {
                        t = new ILGenericParameterType(at.ElementType);
                        isInvalidToken = true;
                    }
                    if (t != null)
                    {
                        res = t.MakeArrayType(at.Rank);
                        if (!_ref.ContainsGenericParameter)
                        {
                            if (res is ILType)
                            {
                                ///Unify the TypeReference
                                ((ILType)res).TypeReference = _ref;
                            }
                            mapTypeToken[hash] = res;
                        }
                        if (!isInvalidToken)
                        {
                            mapTypeToken[res.GetHashCode()] = res;

                            if (!string.IsNullOrEmpty(res.FullName))
                                mapType[res.FullName] = res;
                        }
                        return res;
                    }
                    return t;
                }
                module = _ref.Module;
                if (_ref.IsGenericInstance)
                {
                    GenericInstanceType gType = (GenericInstanceType)_ref;
                    typename = gType.ElementType.FullName;
                    scope = GetAssemblyName(gType.ElementType.Scope);
                    TypeReference tr = gType.ElementType;
                    mapTypeToken.TryGetValue(tr.GetHashCode(), out genericDefinition);
                    genericArguments = new KeyValuePair<string, IType>[gType.GenericArguments.Count];
                    for (int i = 0; i < genericArguments.Length; i++)
                    {
                        string key = tr.GenericParameters[i].Name;
                        IType val;
                        if (gType.GenericArguments[i].IsGenericParameter)
                        {
                            val = contextType.FindGenericArgument(gType.GenericArguments[i].Name);
                            dummyGenericInstance = true;
                            if (val == null || val is ILGenericParameterType)
                            {
                                if (contextMethod != null && contextMethod is ILMethod)
                                {
                                    var resGA = ((ILMethod)contextMethod).FindGenericArgument(gType.GenericArguments[i].Name, false);
                                    if (resGA != null)
                                        val = resGA;
                                }
                                else if (val == null)
                                    return null;
                            }
                        }
                        else
                            val = GetType(gType.GenericArguments[i], contextType, contextMethod);
                        if (gType.GenericArguments[i].ContainsGenericParameter)
                            dummyGenericInstance = true;
                        if (val != null)
                            genericArguments[i] = new KeyValuePair<string, IType>(key, val);
                        else
                        {
                            if (!dummyGenericInstance)
                                return null;
                            genericArguments = null;
                            break;
                        }
                    }
                }
                else
                {
                    typename = _ref.FullName;
                    scope = GetAssemblyName(_ref.Scope);
                }
            }
            else
            {
                throw new NotImplementedException();
            }
            if (genericDefinition == null && scope != null && module?.AssemblyResolver is IlcResolver)
                genericDefinition = ResolveIlcType(typename, scope);
            res = genericDefinition ?? GetType(typename);
            if (res == null)
            {
                typename = typename.Replace("/", "+");
                res = GetType(typename);
            }
            if (res == null && scope != null)
                res = GetType(typename + ", " + scope);
            if (res == null)
            {
                if (scope != null)
                {
                    string aname = scope.Split(',')[0];
                    foreach (var i in loadedAssemblies)
                    {
                        if (aname == i.GetName().Name)
                        {
                            res = GetType(typename + ", " + i.FullName);
                            if (res != null)
                                break;
                        }
                    }
                }
                if (res == null)
                {
                    foreach (var j in loadedAssemblies)
                    {
                        res = GetType(typename + ", " + j.FullName);
                        if (res != null)
                            break;
                    }
                }
                if (res != null && scope != null)
                {
                    mapType[typename + ", " + scope] = res;
                }
            }
            if (res == null)
                throw new KeyNotFoundException("Cannot find Type:" + typename);
            if (genericArguments != null)
            {
#if ENABLE_NEO_MODE
                if (res is CLRType nullableDefinition && nullableDefinition.TypeForCLR == typeof(Nullable<>) &&
                    genericArguments[0].Value.HasGenericParameter)
                    return new ILGenericParameterType((TypeReference)token);
#endif
                res = res.MakeGenericInstance(genericArguments);
                if (!dummyGenericInstance && res is ILType)
                {
                    ((ILType)res).TypeReference = (TypeReference)token;
                }
                if (!string.IsNullOrEmpty(res.FullName))
                {
                    if (!(res is ILType il) || !il.TypeReference.HasGenericParameters)
                        mapType[res.FullName] = res;
                }
            }
            mapTypeToken[res.GetHashCode()] = res;
            if (!dummyGenericInstance)
                mapTypeToken[hash] = res;
            return res;
        }

        public IType GetType(int hash)
        {
            IType res;
            if (mapTypeToken.TryGetValue(hash, out res))
                return res;
            else
                return null;
        }

        /// <summary>
        /// 根据CLR类型获取 IL类型
        /// </summary>
        /// <param name="t"></param>
        /// <returns></returns>
        public IType GetType(Type t)
        {
#if ENABLE_NEO_MODE
            if (t is ILRuntimeWrapperType reflectionType && reflectionType.CLRType.IsNeoNullable)
            {
                if (reflectionType.CLRType.AppDomain != this)
                    throw new ArgumentException("The logical Nullable type belongs to another AppDomain.");
                return reflectionType.CLRType;
            }
            if (t.IsArray && (t.IsSZArray || t.GetArrayRank() > 1) &&
                Nullable.GetUnderlyingType(t.GetElementType()) is Type arrayUnderlying)
                return GetNeoNullable(GetType(arrayUnderlying)).MakeArrayType(t.GetArrayRank());
            if (t.IsByRef && Nullable.GetUnderlyingType(t.GetElementType()) is Type byRefUnderlying)
                return GetNeoNullable(GetType(byRefUnderlying)).ByRefType;
            if (Nullable.GetUnderlyingType(t) is Type underlying)
                return GetNeoNullable(GetType(underlying));
#endif
            IType res;
            if (clrTypeMapping.TryGetValue(t, out res))
                return res;
            else
            {
                res = GetType(t.AssemblyQualifiedName);
                if(res == null)
                {
                    res = new CLRType(t, this);
                    clrTypeMapping[t] = res;
                    mapType[res.FullName] = res;
                    mapType[t.AssemblyQualifiedName] = res;
                    mapTypeToken[res.GetHashCode()] = res;
                }
                return res;
            }
        }

#if ENABLE_NEO_MODE
        readonly Dictionary<IType, CLRType> neoNullableTypes = new Dictionary<IType, CLRType>();

        internal CLRType GetNeoNullable(IType underlying)
        {
            if (!underlying.IsValueType || underlying.IsByRef || underlying is CLRType { IsNeoNullable: true } ||
                underlying == VoidType || underlying.HasGenericParameter ||
                underlying is CLRType clr && clr.TypeForCLR.IsByRefLike)
                throw new NotSupportedException($"'{underlying.FullName}' cannot be used as the underlying type of Nullable<T>.");

            lock (neoNullableTypes)
            {
                if (!neoNullableTypes.TryGetValue(underlying, out var type))
                {
                    type = new CLRType(underlying);
                    CacheType(type);
                    CacheType(type.ByRefType);
                    neoNullableTypes.Add(underlying, type);
                }
                return type;
            }
        }

        CLRMethod BindNullableHelper(MethodReference reference, IType[] arguments)
        {
            if (reference.HasThis)
                return null;
            if (reference.Name == "GetUnderlyingType" && reference.Parameters.Count == 1 &&
                reference.Parameters[0].ParameterType.FullName == typeof(Type).FullName &&
                reference.ReturnType.FullName == typeof(Type).FullName)
                return GetNeoNullable(IntType).BindNeoNullable(NeoNullableOperation.UnderlyingType);
            if (arguments == null || arguments.Length != 1)
                return null;
            if (reference.Parameters.Count == 2 &&
                IsOpenNullableSignature(reference.Parameters[0].ParameterType) &&
                IsOpenNullableSignature(reference.Parameters[1].ParameterType))
            {
                if (reference.Name == "Compare" && reference.ReturnType.MetadataType == MetadataType.Int32)
                    return GetNeoNullable(arguments[0]).BindNeoNullable(NeoNullableOperation.Compare);
                if (reference.Name == "Equals" && reference.ReturnType.MetadataType == MetadataType.Boolean)
                    return GetNeoNullable(arguments[0]).BindNeoNullable(NeoNullableOperation.Equals);
            }
            if (reference.Name == "GetValueRefOrDefaultRef" && reference.Parameters.Count == 1 &&
                WithoutModifiers(reference.Parameters[0].ParameterType) is ByReferenceType byRef &&
                IsOpenNullableSignature(WithoutModifiers(byRef.ElementType)) &&
                WithoutModifiers(reference.ReturnType).IsByReference &&
                typeof(Nullable).GetMethod(reference.Name) != null)
                return GetNeoNullable(arguments[0]).BindNeoNullable(NeoNullableOperation.ValueReference);
            return null;
        }

        static TypeReference WithoutModifiers(TypeReference type)
        {
            while (type is RequiredModifierType || type is OptionalModifierType)
                type = ((TypeSpecification)type).ElementType;
            return type;
        }

        static bool IsOpenNullableSignature(TypeReference type) =>
            type is GenericInstanceType generic && generic.ElementType.FullName == typeof(Nullable<>).FullName &&
            generic.GenericArguments.Count == 1 && generic.GenericArguments[0] is GenericParameter parameter &&
            parameter.Type == GenericParameterType.Method && parameter.Position == 0;
#endif

        /// <summary>
        /// Create a instance of the specified type, which is inherited from a CLR Type
        /// </summary>
        /// <typeparam name="T">CLR Type</typeparam>
        /// <param name="type">Full Name of the type</param>
        /// <param name="args">Arguments for the constructor</param>
        /// <returns></returns>
        public T Instantiate<T>(string type, object[] args = null)
        {
            ILTypeInstance ins = Instantiate(type, args);
            return (T)ins.CLRInstance;
        }

        /// <summary>
        /// Create a instance of the specified type
        /// </summary>
        /// <param name="type">Full Name of the type</param>
        /// <param name="args">Arguments for the constructor</param>
        /// <returns></returns>
        public ILTypeInstance Instantiate(string type, object[] args = null)
        {
            IType t;
            if (mapType.TryGetValue(type, out t))
            {
                ILType ilType = t as ILType;
                if (ilType != null)
                {
                    bool hasConstructor = args != null && args.Length != 0;
                    var res = ilType.Instantiate(!hasConstructor);
                    if (hasConstructor)
                    {
                        var ilm = ilType.GetConstructor(args.Length);
                        Invoke(ilm, res, args);
                    }
                    return res;
                }
            }

            return null;
        }

        /// <summary>
        /// Prewarm all methods of the specified type
        /// </summary>
        /// <param name="type"></param>
        /// <param name="recursive"></param>
        public void Prewarm(string type, bool recursive = true)
        {
            IType t = GetType(type);
            if (t == null || t is CLRType)
                return;
            ILType ilType = (ILType)t;
            foreach(var i in ilType.TypeDefinition.NestedTypes)
            {
                Prewarm(i.FullName, recursive);
            }
            var methods = t.GetMethods();
            foreach (var i in methods)
            {
                ((ILMethod)i).Prewarm(recursive);
            }
        }

        /// <summary>
        /// Prewarm all methods specified by the parameter
        /// </summary>
        /// <param name="info"></param>
        /// <param name="recursive"></param>
        public void Prewarm(PrewarmInfo[] info, bool recursive = true)
        {
            foreach(var i in info)
            {
                IType t = GetType(i.TypeName);
                if (t == null || t is CLRType || i.MethodNames == null)
                    continue;
                var methods = t.GetMethods();
                foreach (var mn in i.MethodNames)
                {
                    foreach(var j in methods)
                    {
                        ILMethod m = (ILMethod)j;
                        if(m.Name == mn && m.GenericParameterCount == 0)
                        {
                            m.Prewarm(recursive);
                        }
                    }
                }
            }
        }
        /// <summary>
        /// Invoke a method
        /// </summary>
        /// <param name="type">Type's fullname</param>
        /// <param name="method">Method name</param>
        /// <param name="p">Parameters</param>
        /// <returns></returns>
        public object Invoke(string type, string method, object instance, params object[] p)
        {
            IType t = GetType(type);
            if (t == null)
                return null;
            var m = t.GetMethod(method, p != null ? p.Length : 0);
            if (m != null)
            {
                for (int i = 0; i < m.ParameterCount; i++)
                {
                    if (p[i] == null)
                        continue;
                    if (
#if ENABLE_NEO_MODE
                        m.Parameters[i] is CLRType { IsNeoNullable: true } nullable
                            ? nullable.IsByRef || !(nullable.NeoNullableUnderlyingType is CLRType) || nullable.NeoNullableUnderlyingType.TypeForCLR != p[i].GetType() :
#endif
                        !m.Parameters[i].TypeForCLR.IsAssignableFrom(p[i].GetType()))
                    {
                        throw new ArgumentException("Parameter type mismatch");
                    }
                }
                return Invoke(m, instance, p);
            }
            return null;
        }

        /// <summary>
        /// Invoke a generic method
        /// </summary>
        /// <param name="type">Type's fullname</param>
        /// <param name="method">Method name</param>
        /// <param name="genericArguments">Generic Arguments</param>
        /// <param name="instance">Object Instance of the method</param>
        /// <param name="p">Parameters</param>
        /// <returns></returns>
        public object InvokeGenericMethod(string type, string method, IType[] genericArguments, object instance, params object[] p)
        {
            IType t = GetType(type);
            if (t == null)
                return null;
            var m = t.GetMethod(method, p.Length);

            if (m != null)
            {
                m = m.MakeGenericMethod(genericArguments);
                return Invoke(m, instance, p);
            }
            return null;
        }

        internal ILIntepreter RequestILIntepreter()
        {
            ILIntepreter inteptreter = null;
            lock (freeIntepreters)
            {
                if (freeIntepreters.Count > 0)
                {
                    inteptreter = freeIntepreters.Dequeue();
                    //Clear debug state, because it may be in ShouldBreak State
                    inteptreter.ClearDebugState();
                }
                else
                {
                    inteptreter = new ILIntepreter(this);
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
                    intepreters[inteptreter.GetHashCode()] = inteptreter;
                    debugService.ThreadStarted(inteptreter);
#endif
                }
            }

            return inteptreter;
        }

        internal void FreeILIntepreter(ILIntepreter inteptreter)
        {
            lock (freeIntepreters)
            {
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
                if (inteptreter.CurrentStepType != StepTypes.None)
                {
                    //We should resume all other threads if we are currently doing stepping operation
                    foreach (var i in intepreters)
                    {
                        if (i.Value != inteptreter)
                        {
                            i.Value.ClearDebugState();
                            i.Value.Resume();
                        }
                    }
                    inteptreter.ClearDebugState();
                }
#endif
#if ENABLE_NEO_MODE
                inteptreter.Stack.ClearTemporaryResults();
#endif
                inteptreter.Stack.ManagedStack.Clear();
                inteptreter.Stack.Frames.Clear();
                inteptreter.Stack.ClearAllocator();
                freeIntepreters.Enqueue(inteptreter);
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
                //debugService.ThreadEnded(inteptreter);
#endif

            }
        }

        /// <summary>
        /// Invokes a specific method
        /// </summary>
        /// <param name="m">Method</param>
        /// <param name="instance">object instance</param>
        /// <param name="p">Parameters</param>
        /// <returns></returns>
        public object Invoke(IMethod m, object instance, params object[] p)
        {
            object res = null;
            if (m is ILMethod)
            {
                ILIntepreter inteptreter = RequestILIntepreter();
                try
                {
                    res = inteptreter.Run((ILMethod)m, instance, p);
                }
                finally
                {
                    FreeILIntepreter(inteptreter);
                }
            }

            return res;
        }

        public InvocationContext BeginInvoke(IMethod m)
        {
            if (m is ILMethod)
            {
                ILIntepreter inteptreter = RequestILIntepreter();
#if ENABLE_NEO_MODE
                return new InvocationContext(this, inteptreter, (ILMethod)m);
#else
                return new InvocationContext(inteptreter, (ILMethod)m);
#endif
            }
            else
                throw new NotSupportedException("Cannot invoke CLRMethod");
        }
        

        bool IsInvalidMethodReference(MethodReference _ref)
        {
            if ((_ref.DeclaringType.Name == "Object" || _ref.DeclaringType.Name == "Attribute")
                    && _ref.Name == ".ctor"
                    && _ref.DeclaringType.Namespace == "System"
                    && _ref.ReturnType.Name == "Void"
                    && _ref.ReturnType.Namespace == "System")
            {
                return true;
            }
            return false;
        }

        internal void CacheException(Exception ex)
        {
            mapException[ex.GetHashCode()] = ex;
        }

        internal Exception GetException(int token)
        {
            if (mapException.TryGetValue(token, out var ex))
                return ex;
            return null;
        }

        internal void CacheMethod(IMethod m)
        {
            mapMethod[m.GetHashCode()] = m;
        }

        internal void CacheType(IType type)
        {
            mapTypeToken[type.GetHashCode()] = type;
        }

        internal void CacheType(IType type, TypeReference reference)
        {
            CacheType(type);
            mapTypeToken[reference.GetHashCode()] = type;
        }

        
        internal IMethod GetMethod(object token, ILType contextType, ILMethod contextMethod, out bool invalidToken)
        {
            string methodname = null;
            string typename = null;
            List<IType> paramList = null;
            int hashCode = token.GetHashCode();
            IMethod method;
            IType[] genericArguments = null;
            IType returnType;
            invalidToken = false;
            bool isConstructor = false;
            if (mapMethod.TryGetValue(hashCode, out method))
                return method;
            IType type = null;
            if (token is Mono.Cecil.MethodReference)
            {
                Mono.Cecil.MethodReference _ref = (token as Mono.Cecil.MethodReference);

                if(IsInvalidMethodReference(_ref))
                {
                    mapMethod[hashCode] = null;
                    return null;
                }
                
                methodname = _ref.Name;
                var typeDef = _ref.DeclaringType;
                type = GetType(typeDef, contextType, contextMethod);
                if (type == null)
                    throw new KeyNotFoundException("Cannot find type:" + typename);

                if (token is Mono.Cecil.MethodDefinition)
                {
                    var def = _ref as MethodDefinition;
                    isConstructor = def.IsConstructor;
                }
                else
                    isConstructor = methodname == ".ctor";

                if (_ref.IsGenericInstance)
                {
                    GenericInstanceMethod gim = (GenericInstanceMethod)_ref;
                    genericArguments = new IType[gim.GenericArguments.Count];
                    for (int i = 0; i < genericArguments.Length; i++)
                    {
                        if (gim.GenericArguments[i].ContainsGenericParameter)
                            invalidToken = true;
                        var gt = GetType(gim.GenericArguments[i], contextType, contextMethod);
                        if (gt == null)
                        {
                            gt = contextMethod.FindGenericArgument(gim.GenericArguments[i].Name);
                            if (gt == null)//This means it contains unresolved generic arguments, which means it's not searching the generic instance
                            {
                                genericArguments = null;
                                break;
                            }
                            else
                                genericArguments[i] = gt;
                        }
                        else
                            genericArguments[i] = gt;
                    }
                }
                if (!invalidToken && typeDef.IsGenericInstance)
                {
                    GenericInstanceType gim = (GenericInstanceType)typeDef;
                    for (int i = 0; i < gim.GenericArguments.Count; i++)
                    {
                        if (gim.GenericArguments[i].ContainsGenericParameter)
                        {
                            invalidToken = true;
                            break;
                        }
                    }
                }
#if ENABLE_NEO_MODE
                if (typeDef is ArrayType rectangular && rectangular.Rank > 1)
                {
                    method = CLRRedirections.BindRectangularArray(type, methodname, _ref.Parameters.Count);
                    invalidToken = typeDef.ContainsGenericParameter;
                    mapMethod[invalidToken ? method.GetHashCode() : hashCode] = method;
                    return method;
                }
                if (type is CLRType clr && clr.TypeForCLR == typeof(Nullable))
                {
                    var helper = BindNullableHelper(_ref, genericArguments);
                    if (helper != null)
                    {
                        if (!invalidToken)
                            mapMethod[hashCode] = helper;
                        return helper;
                    }
                }
#endif
                paramList = _ref.GetParamList(this, contextType, contextMethod, genericArguments);
                returnType = GetType(_ref.ReturnType, type, null);
                if (returnType == null)
                    returnType = GetType(_ref.ReturnType, contextType, null);
            }
            else
            {
                throw new NotImplementedException();
                //Mono.Cecil.GenericInstanceMethod gmethod = _def as Mono.Cecil.GenericInstanceMethod;
                //genlist = new MethodParamList(environment, gmethod);
            }

            if (isConstructor)
                method = type.GetConstructor(paramList);
            else
            {
#if ENABLE_NEO_MODE
                if (type is CLRType builder && genericArguments != null && token is GenericInstanceMethod asyncCall &&
                    Async.AsyncBuilderBinding.TryBind(builder, asyncCall, genericArguments, paramList, out var asyncMethod))
                    method = asyncMethod;
                else
#endif
                    method = type.GetMethod(methodname, paramList, genericArguments, returnType, true);
            }

            if (method == null)
            {
                if (isConstructor && contextType.FirstCLRBaseType != null && contextType.FirstCLRBaseType is CrossBindingAdaptor && type.TypeForCLR == ((CrossBindingAdaptor)contextType.FirstCLRBaseType).BaseCLRType)
                {
                    method = contextType.BaseType.GetConstructor(paramList);
                    if (method == null)
                        throw new KeyNotFoundException(string.Format("Cannot find method:{0} in type:{1}, token={2}", methodname, type.FullName, token));
                    invalidToken = true;
                    mapMethod[method.GetHashCode()] = method;
                }
                else
                    throw new KeyNotFoundException(string.Format("Cannot find method:{0} in type:{1}, token={2}", methodname, type.FullName, token));
            }
            if (!invalidToken)
                mapMethod[hashCode] = method;
            else
                mapMethod[method.GetHashCode()] = method;
            return method;
        }

        internal IMethod GetMethod(int tokenHash)
        {
            IMethod res;
            if (mapMethod.TryGetValue(tokenHash, out res))
                return res;

            return null;
        }

        internal long GetStaticFieldIndex(object token, IType contextType, IMethod contextMethod)
        {
            FieldReference f = token as FieldReference;
            var type = GetType(f.DeclaringType, contextType, contextMethod);

            if (type is ILType)
            {
                var it = type as ILType;
                int idx = it.GetFieldIndex(token);
                long res = 0;
                if (it.TypeReference.HasGenericParameters)
                {
                    mapTypeToken[type.GetHashCode()] = it;
                }

                res = ((long)type.GetHashCode() << 32) | (uint)idx;
                return res;
            }
            else
            {
                int idx = type.GetFieldIndex(token);
                long res = ((long)type.GetHashCode() << 32) | (uint)idx;

                return res;
            }
        }

#if ENABLE_NEO_MODE
        internal ILTypeFieldOffset GetFieldOffset(object token, IType contextType, IMethod contextMethod, out IType type, out IType fieldType)
        {
            FieldReference f = token as FieldReference;
            type = GetType(f.DeclaringType, contextType, contextMethod);
            fieldType = GetType(f.FieldType, type, contextMethod);
            if (!(type is ILType) && fieldType is CLRType { IsNeoNullable: true } nullable)
                throw nullable.UnsupportedNeoNullable($"field '{f.FullName}'");
            if (type is ILType it)
            {
                if (it.TypeReference.HasGenericParameters)
                {
                    mapTypeToken[type.GetHashCode()] = it;
                }
                return it.GetFieldOffset(token);
            }
            else if (type is CLRType clr && clr.StructStorage == StructStorage.Inline)
            {
                // Inline CLR value type: look up the field byte offset by field hash. This is
                // the same layout table computed at CLRType.InitializeFields time.
                int hash = clr.GetFieldIndex(token);
                int primOff = clr.GetFieldPrimitiveOffset(hash);
                int refOff = clr.GetFieldReferenceOffset(hash);
                return new ILTypeFieldOffset()
                {
                    PrimitiveOffset = primOff,
                    ReferenceOffset = refOff < 0 ? 0 : refOff,
                };
            }
            else
            {
                return new ILTypeFieldOffset() { PrimitiveOffset = type.GetFieldIndex(token) };
            }
        }

        internal ILTypeFieldOffset GetStaticFieldOffset(object token, IType contextType, IMethod contextMethod, out IType type, out IType fieldType)
        {
            FieldReference f = token as FieldReference;
            type = GetType(f.DeclaringType, contextType, contextMethod);
            fieldType = GetType(f.FieldType, type, contextMethod);
            if (!(type is ILType) && fieldType is CLRType { IsNeoNullable: true } nullable)
                throw nullable.UnsupportedNeoNullable($"static field '{f.FullName}'");
            if (type is ILType it)
            {
                if (it.TypeReference.HasGenericParameters)
                    mapTypeToken[type.GetHashCode()] = it;
                return it.GetStaticFieldOffset(it.GetFieldIndex(token));
            }

            return new ILTypeFieldOffset() { PrimitiveOffset = type.GetFieldIndex(token) };
        }

        internal int GetPrimitiveSize(IType fieldType)
        {
            if (fieldType == IntType)
            {
                return 4;
            }
            else if (fieldType == LongType)
            {
                return 8;
            }
            else if (fieldType == ShortType)
            {
                return 2;
            }
            else if (fieldType == ByteType)
            {
                return 1;
            }
            else if (fieldType == BoolType)
            {
                return 1;
            }
            else if (fieldType == FloatType)
            {
                return 4;
            }
            else if (fieldType == DoubleType)
            {
                return 8;
            }
            else if (fieldType == SByteType)
            {
                return 1;
            }
            else if (fieldType == UShortType)
            {
                return 2;
            }
            else if (fieldType == UIntType)
            {
                return 4;
            }
            else if (fieldType == ULongType)
            {
                return 8;
            }
            else if (fieldType == CharType)
            {
                return 4;
            }
            else if (fieldType == IntPtrType || fieldType == UIntPtrType)
            {
                return IntPtr.Size;
            }
            else
                throw new NotImplementedException();
        }
#endif

        // Negative tokens pack the complemented pool ID and the record index.
        // Publish a new snapshot only on the first binding of each assembly.
        internal long BindString(object token, int index)
        {
            if (!(token is IlcProtection pool)) return CacheString(token);
            uint record = (uint)pool.Literals[index];
            while (true)
            {
                var pools = Volatile.Read(ref literalPools);
                for (int i = pools.Length - 1; i >= 0; i--)
                    if (ReferenceEquals(pools[i], pool)) return ((long)~i << 32) | record;
                var next = new IlcProtection[pools.Length + 1];
                pools.CopyTo(next, 0);
                next[pools.Length] = pool;
                if (Interlocked.CompareExchange(ref literalPools, next, pools) == pools)
                    return ((long)~pools.Length << 32) | record;
            }
        }

        internal long CacheString(object token)
        {
            long oriHash = token.GetHashCode() & 0xFFFFFFFF;
            long hashCode = oriHash;
            string str = (string)token;
            lock (mapString)
            {
                bool isCollision = CheckStringCollision(hashCode, str);
                long cnt = 0;
                while (isCollision)
                {
                    cnt++;
                    hashCode = cnt << 32 | oriHash;
                    isCollision = CheckStringCollision(hashCode, str);
                }
                mapString[hashCode] = (string)token;
            }
            return hashCode;
        }

        bool CheckStringCollision(long hashCode, string newStr)
        {
            if (mapString.TryGetValue(hashCode, out var oldVal))
                return (string)oldVal != newStr;
            return false;
        }

        internal string GetString(long hashCode)
        {
            if (hashCode < 0)
            {
                var pool = Volatile.Read(ref literalPools)[~(int)(hashCode >> 32)];
                return pool.GetString(unchecked((int)hashCode));
            }
            return (string)mapString[hashCode];
        }

        public void RegisterCrossBindingAdaptor(CrossBindingAdaptor adaptor)
        {
            var bType = adaptor.BaseCLRType;

            if (bType != null)
            {
                if (!crossAdaptors.ContainsKey(bType))
                {
                    var t = adaptor.AdaptorType;
                    var res = GetType(t);
                    if (res == null)
                    {
                        res = new CLRType(t, this);
                        mapType[res.FullName] = res;
                        mapType[t.AssemblyQualifiedName] = res;
                        clrTypeMapping[t] = res;
                    }
                    adaptor.RuntimeType = res;
                    crossAdaptors[bType] = adaptor;
                }
                else
                    throw new Exception("Crossbinding Adapter for " + bType.FullName + " is already added.");
            }
            else
            {
                var bTypes = adaptor.BaseCLRTypes;
                var t = adaptor.AdaptorType;
                var res = GetType(t);
                if (res == null)
                {
                    res = new CLRType(t, this);
                    mapType[res.FullName] = res;
                    mapType[t.AssemblyQualifiedName] = res;
                    clrTypeMapping[t] = res;
                }
                adaptor.RuntimeType = res;

                foreach (var i in bTypes)
                {
                    if (!crossAdaptors.ContainsKey(i))
                    {
                        crossAdaptors[i] = adaptor;
                    }
                    else
                        throw new Exception("Crossbinding Adapter for " + i.FullName + " is already added.");
                }
            }
        }

        public void RegisterTypeStaticFieldAccessor(Type type, PatchGetFieldDelegate getter, PatchSetFieldDelegate setter)
        {
            CLRType clrType = GetType(type) as CLRType;
            clrType.GetStaticFieldCallback = getter;
            clrType.SetStaticFieldCallback = setter;
        }

        public unsafe int GetSizeInMemory(out List<TypeSizeInfo> detail)
        {
            int size = RuntimeStack.MAXIMAL_STACK_OBJECTS * sizeof(StackObject) * (intepreters.Count);
            detail = new List<TypeSizeInfo>();
            HashSet<object> traversed = new HashSet<object>();
            foreach(var i in LoadedTypes)
            {
                ILType type = i.Value as ILType;
                if(type != null)
                {
                    TypeSizeInfo info = new TypeSizeInfo();
                    info.Type = type;
                    info.StaticFieldSize = type.GetStaticFieldSizeInMemory(traversed);
                    info.MethodBodySize = type.GetMethodBodySizeInMemory();
                    info.TotalSize = info.StaticFieldSize + info.MethodBodySize;
                    size += info.TotalSize;
                    detail.Add(info);
                }
            }
            detail.Sort((a, b) => b.TotalSize - a.TotalSize);
            return size;
        }
    }
}
