using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;

using ILRuntime.CLR.TypeSystem;
using ILRuntime.CLR.Method;
using ILRuntime.Runtime;
using ILRuntime.Runtime.Enviorment;
using ILRuntime.Runtime.Intepreter;
using ILRuntime.Runtime.Stack;
using ILRuntime.Reflection;
using ILRuntime.CLR.Utils;
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
using AutoList = System.Collections.Generic.List<object>;
#else
using AutoList = ILRuntime.Other.UncheckedList<object>;
#endif
namespace ILRuntime.Runtime.Generated
{
    [ILRuntimePatchIgnore]
    unsafe class System_Runtime_CompilerServices_AsyncVoidMethodBuilder_Binding
    {
        public static void Register(ILRuntime.Runtime.Enviorment.AppDomain app)
        {
            BindingFlags flag = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            MethodBase method;
            Type[] args;
            Type type = typeof(System.Runtime.CompilerServices.AsyncVoidMethodBuilder);
            args = new Type[]{};
            method = type.GetMethod("Create", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, Create_0_Neo);
#else
            app.RegisterCLRMethodRedirection(method, Create_0);
#endif
            Dictionary<string, List<MethodInfo>> genericMethods = new Dictionary<string, List<MethodInfo>>();
            List<MethodInfo> lst = null;                    
            foreach(var m in type.GetMethods())
            {
                if(m.IsGenericMethodDefinition)
                {
                    if (!genericMethods.TryGetValue(m.Name, out lst))
                    {
                        lst = new List<MethodInfo>();
                        genericMethods[m.Name] = lst;
                    }
                    lst.Add(m);
                }
            }
#if ENABLE_NEO_MODE
            args = new Type[]{typeof(ILRuntime.Runtime.Async.ILAsyncStateMachine)};
            if (genericMethods.TryGetValue("Start", out lst))
            {
                foreach(var m in lst)
                {
                    if(m.MatchGenericParameters(args, typeof(void), typeof(ILRuntime.Runtime.Async.ILAsyncStateMachine).MakeByRefType()))
                    {
                        method = m.MakeGenericMethod(args);
#if ENABLE_NEO_MODE
                        app.RegisterCLRMethodRedirectionNeo(method, Start_1_Neo);
#else
                        app.RegisterCLRMethodRedirection(method, Start_1);
#endif

                        break;
                    }
                }
            }
#endif
#if ENABLE_NEO_MODE
            args = new Type[]{typeof(System.Runtime.CompilerServices.TaskAwaiter), typeof(ILRuntime.Runtime.Async.ILAsyncStateMachine)};
            if (genericMethods.TryGetValue("AwaitUnsafeOnCompleted", out lst))
            {
                foreach(var m in lst)
                {
                    if(m.MatchGenericParameters(args, typeof(void), typeof(System.Runtime.CompilerServices.TaskAwaiter).MakeByRefType(), typeof(ILRuntime.Runtime.Async.ILAsyncStateMachine).MakeByRefType()))
                    {
                        method = m.MakeGenericMethod(args);
#if ENABLE_NEO_MODE
                        app.RegisterCLRMethodRedirectionNeo(method, AwaitUnsafeOnCompleted_2_Neo);
#else
                        app.RegisterCLRMethodRedirection(method, AwaitUnsafeOnCompleted_2);
#endif

                        break;
                    }
                }
            }
#endif
            args = new Type[]{typeof(System.Exception)};
            method = type.GetMethod("SetException", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, SetException_3_Neo);
#else
            app.RegisterCLRMethodRedirection(method, SetException_3);
#endif
            args = new Type[]{};
            method = type.GetMethod("SetResult", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, SetResult_4_Neo);
#else
            app.RegisterCLRMethodRedirection(method, SetResult_4);
#endif
#if ENABLE_NEO_MODE
            args = new Type[]{typeof(System.Runtime.CompilerServices.TaskAwaiter<System.Int32>), typeof(ILRuntime.Runtime.Async.ILAsyncStateMachine)};
            if (genericMethods.TryGetValue("AwaitUnsafeOnCompleted", out lst))
            {
                foreach(var m in lst)
                {
                    if(m.MatchGenericParameters(args, typeof(void), typeof(System.Runtime.CompilerServices.TaskAwaiter<System.Int32>).MakeByRefType(), typeof(ILRuntime.Runtime.Async.ILAsyncStateMachine).MakeByRefType()))
                    {
                        method = m.MakeGenericMethod(args);
#if ENABLE_NEO_MODE
                        app.RegisterCLRMethodRedirectionNeo(method, AwaitUnsafeOnCompleted_5_Neo);
#else
                        app.RegisterCLRMethodRedirection(method, AwaitUnsafeOnCompleted_5);
#endif

                        break;
                    }
                }
            }
#endif
#if ENABLE_NEO_MODE
            args = new Type[]{typeof(System.Runtime.CompilerServices.TaskAwaiter<ILRuntime.Runtime.Intepreter.ILTypeInstance>), typeof(ILRuntime.Runtime.Async.ILAsyncStateMachine)};
            if (genericMethods.TryGetValue("AwaitUnsafeOnCompleted", out lst))
            {
                foreach(var m in lst)
                {
                    if(m.MatchGenericParameters(args, typeof(void), typeof(System.Runtime.CompilerServices.TaskAwaiter<ILRuntime.Runtime.Intepreter.ILTypeInstance>).MakeByRefType(), typeof(ILRuntime.Runtime.Async.ILAsyncStateMachine).MakeByRefType()))
                    {
                        method = m.MakeGenericMethod(args);
#if ENABLE_NEO_MODE
                        app.RegisterCLRMethodRedirectionNeo(method, AwaitUnsafeOnCompleted_6_Neo);
#else
                        app.RegisterCLRMethodRedirection(method, AwaitUnsafeOnCompleted_6);
#endif

                        break;
                    }
                }
            }
#endif

            app.RegisterCLRCreateDefaultInstance(type, () => new System.Runtime.CompilerServices.AsyncVoidMethodBuilder());


        }

        static void WriteBackInstance(ILRuntime.Runtime.Enviorment.AppDomain __domain, StackObject* ptr_of_this_method, AutoList __mStack, ref System.Runtime.CompilerServices.AsyncVoidMethodBuilder instance_of_this_method)
        {
            ptr_of_this_method = ILIntepreter.GetObjectAndResolveReference(ptr_of_this_method);
            switch(ptr_of_this_method->ObjectType)
            {
                case ObjectTypes.Object:
                    {
                        __mStack[ptr_of_this_method->Value] = instance_of_this_method;
                    }
                    break;
                case ObjectTypes.FieldReference:
                    {
                        var ___obj = __mStack[ptr_of_this_method->Value];
                        if(___obj is ILTypeInstance)
                        {
                            ((ILTypeInstance)___obj)[ptr_of_this_method->ValueLow] = instance_of_this_method;
                        }
                        else
                        {
                            var t = __domain.GetType(___obj.GetType()) as CLRType;
                            t.SetFieldValue(ptr_of_this_method->ValueLow, ref ___obj, instance_of_this_method);
                        }
                    }
                    break;
                case ObjectTypes.StaticFieldReference:
                    {
                        var t = __domain.GetType(ptr_of_this_method->Value);
                        if(t is ILType)
                        {
                            ((ILType)t).StaticInstance[ptr_of_this_method->ValueLow] = instance_of_this_method;
                        }
                        else
                        {
                            ((CLRType)t).SetStaticFieldValue(ptr_of_this_method->ValueLow, instance_of_this_method);
                        }
                    }
                    break;
                 case ObjectTypes.ArrayReference:
                    {
                        var instance_of_arrayReference = __mStack[ptr_of_this_method->Value] as System.Runtime.CompilerServices.AsyncVoidMethodBuilder[];
                        instance_of_arrayReference[ptr_of_this_method->ValueLow] = instance_of_this_method;
                    }
                    break;
            }
        }

#if ENABLE_NEO_MODE
        static void Create_0_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            var result_of_this_method = System.Runtime.CompilerServices.AsyncVoidMethodBuilder.Create();
            if (__retDst != null) __intp.WriteNeoStructResult(__method, __retDst, __mStack, __retRefBase, result_of_this_method);
        }
#else
        static StackObject* Create_0(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* __ret = __esp - 0;


            var result_of_this_method = System.Runtime.CompilerServices.AsyncVoidMethodBuilder.Create();

            return ILIntepreter.PushObject(__ret, __mStack, result_of_this_method);
        }
#endif

#if ENABLE_NEO_MODE
        static void Start_1_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ref var builder = ref __intp.NeoReceiver<System.Runtime.CompilerServices.AsyncVoidMethodBuilder>(__frameBase, __mStack);
            var state = ILRuntime.Runtime.Async.AsyncBuilderBinding.GetStateMachine(__intp, __method, __frameBase + 8, __mStack);
            builder.Start(ref state);
        }
#endif

#if ENABLE_NEO_MODE
        static void AwaitUnsafeOnCompleted_2_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ref var builder = ref __intp.NeoReceiver<System.Runtime.CompilerServices.AsyncVoidMethodBuilder>(__frameBase, __mStack);
            var state = ILRuntime.Runtime.Async.AsyncBuilderBinding.GetStateMachine(__intp, __method, __frameBase + 16, __mStack);
            ref var awaiter = ref __intp.NeoReceiver<System.Runtime.CompilerServices.TaskAwaiter>(__frameBase + 8, __mStack);
            builder.AwaitUnsafeOnCompleted(ref awaiter, ref state);
        }
#endif

#if ENABLE_NEO_MODE
        static void SetException_3_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            System.Runtime.CompilerServices.AsyncVoidMethodBuilder __copy = default;
            ref var instance_of_this_method = ref __intp.NeoBoundReceiver(__frameBase, __mStack, ref __copy, out bool __commit);
            __curPrim = 8;
            System.Exception @exception = ILIntepreter.ReadNeoCLRReference<System.Exception>(__frameBase, ref __curPrim, __mStack);
            try
            {
            instance_of_this_method.SetException(@exception);
            }
            finally
            {
                if (__commit) __intp.WriteRef(__frameBase, __mStack, __copy);
            }
        }
#else
        static StackObject* SetException_3(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 2;

            ptr_of_this_method = __esp - 1;
            System.Exception @exception = (System.Exception)typeof(System.Exception).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);

            ptr_of_this_method = __esp - 2;
            ptr_of_this_method = ILIntepreter.GetObjectAndResolveReference(ptr_of_this_method);
            System.Runtime.CompilerServices.AsyncVoidMethodBuilder instance_of_this_method = (System.Runtime.CompilerServices.AsyncVoidMethodBuilder)typeof(System.Runtime.CompilerServices.AsyncVoidMethodBuilder).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)16);

            instance_of_this_method.SetException(@exception);

            ptr_of_this_method = __esp - 2;
            WriteBackInstance(__domain, ptr_of_this_method, __mStack, ref instance_of_this_method);

            __intp.Free(ptr_of_this_method);
            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void SetResult_4_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            System.Runtime.CompilerServices.AsyncVoidMethodBuilder __copy = default;
            ref var instance_of_this_method = ref __intp.NeoBoundReceiver(__frameBase, __mStack, ref __copy, out bool __commit);
            __curPrim = 8;
            try
            {
            instance_of_this_method.SetResult();
            }
            finally
            {
                if (__commit) __intp.WriteRef(__frameBase, __mStack, __copy);
            }
        }
#else
        static StackObject* SetResult_4(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 1;

            ptr_of_this_method = __esp - 1;
            ptr_of_this_method = ILIntepreter.GetObjectAndResolveReference(ptr_of_this_method);
            System.Runtime.CompilerServices.AsyncVoidMethodBuilder instance_of_this_method = (System.Runtime.CompilerServices.AsyncVoidMethodBuilder)typeof(System.Runtime.CompilerServices.AsyncVoidMethodBuilder).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)16);

            instance_of_this_method.SetResult();

            ptr_of_this_method = __esp - 1;
            WriteBackInstance(__domain, ptr_of_this_method, __mStack, ref instance_of_this_method);

            __intp.Free(ptr_of_this_method);
            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void AwaitUnsafeOnCompleted_5_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ref var builder = ref __intp.NeoReceiver<System.Runtime.CompilerServices.AsyncVoidMethodBuilder>(__frameBase, __mStack);
            var state = ILRuntime.Runtime.Async.AsyncBuilderBinding.GetStateMachine(__intp, __method, __frameBase + 16, __mStack);
            ref var awaiter = ref __intp.NeoReceiver<System.Runtime.CompilerServices.TaskAwaiter<System.Int32>>(__frameBase + 8, __mStack);
            builder.AwaitUnsafeOnCompleted(ref awaiter, ref state);
        }
#endif

#if ENABLE_NEO_MODE
        static void AwaitUnsafeOnCompleted_6_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ref var builder = ref __intp.NeoReceiver<System.Runtime.CompilerServices.AsyncVoidMethodBuilder>(__frameBase, __mStack);
            var state = ILRuntime.Runtime.Async.AsyncBuilderBinding.GetStateMachine(__intp, __method, __frameBase + 16, __mStack);
            ref var awaiter = ref __intp.NeoReceiver<System.Runtime.CompilerServices.TaskAwaiter<ILRuntime.Runtime.Intepreter.ILTypeInstance>>(__frameBase + 8, __mStack);
            builder.AwaitUnsafeOnCompleted(ref awaiter, ref state);
        }
#endif



    }
}
