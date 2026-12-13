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
    unsafe class ILRuntimeTest_TestFramework_NeoStep13cCLRHost_Binding
    {
        public static void Register(ILRuntime.Runtime.Enviorment.AppDomain app)
        {
            BindingFlags flag = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            MethodBase method;
            Type[] args;
            Type type = typeof(ILRuntimeTest.TestFramework.NeoStep13cCLRHost);
            args = new Type[]{typeof(ILRuntime.Runtime.Enviorment.AppDomain)};
            method = type.GetMethod("TestBeginInvokeAddInts", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, TestBeginInvokeAddInts_0_Neo);
#else
            app.RegisterCLRMethodRedirection(method, TestBeginInvokeAddInts_0);
#endif
            args = new Type[]{typeof(ILRuntime.Runtime.Enviorment.AppDomain)};
            method = type.GetMethod("TestBeginInvokeAddLongs", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, TestBeginInvokeAddLongs_1_Neo);
#else
            app.RegisterCLRMethodRedirection(method, TestBeginInvokeAddLongs_1);
#endif
            args = new Type[]{typeof(ILRuntime.Runtime.Enviorment.AppDomain)};
            method = type.GetMethod("TestBeginInvokeMixedFloats", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, TestBeginInvokeMixedFloats_2_Neo);
#else
            app.RegisterCLRMethodRedirection(method, TestBeginInvokeMixedFloats_2);
#endif
            args = new Type[]{typeof(ILRuntime.Runtime.Enviorment.AppDomain)};
            method = type.GetMethod("TestBeginInvokeStringParam", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, TestBeginInvokeStringParam_3_Neo);
#else
            app.RegisterCLRMethodRedirection(method, TestBeginInvokeStringParam_3);
#endif
            args = new Type[]{typeof(ILRuntime.Runtime.Enviorment.AppDomain)};
            method = type.GetMethod("TestBeginInvokeVoid", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, TestBeginInvokeVoid_4_Neo);
#else
            app.RegisterCLRMethodRedirection(method, TestBeginInvokeVoid_4);
#endif
            args = new Type[]{typeof(ILRuntime.Runtime.Enviorment.AppDomain)};
            method = type.GetMethod("TestPushReferenceIncrement", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, TestPushReferenceIncrement_5_Neo);
#else
            app.RegisterCLRMethodRedirection(method, TestPushReferenceIncrement_5);
#endif
            args = new Type[]{typeof(ILRuntime.Runtime.Enviorment.AppDomain)};
            method = type.GetMethod("TestEnumReadResult", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, TestEnumReadResult_6_Neo);
#else
            app.RegisterCLRMethodRedirection(method, TestEnumReadResult_6);
#endif
            args = new Type[]{typeof(ILRuntime.Runtime.Enviorment.AppDomain)};
            method = type.GetMethod("TestReflectionInvokeStatic", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, TestReflectionInvokeStatic_7_Neo);
#else
            app.RegisterCLRMethodRedirection(method, TestReflectionInvokeStatic_7);
#endif
            args = new Type[]{typeof(ILRuntime.Runtime.Enviorment.AppDomain)};
            method = type.GetMethod("TestReflectionInvokeInstance", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, TestReflectionInvokeInstance_8_Neo);
#else
            app.RegisterCLRMethodRedirection(method, TestReflectionInvokeInstance_8);
#endif


        }


#if ENABLE_NEO_MODE
        static void TestBeginInvokeAddInts_0_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntime.Runtime.Enviorment.AppDomain @app = ILIntepreter.ReadNeoCLRReference<ILRuntime.Runtime.Enviorment.AppDomain>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestFramework.NeoStep13cCLRHost.TestBeginInvokeAddInts(@app);
        }
#else
        static StackObject* TestBeginInvokeAddInts_0(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 1;

            ptr_of_this_method = __esp - 1;
            ILRuntime.Runtime.Enviorment.AppDomain @app = (ILRuntime.Runtime.Enviorment.AppDomain)typeof(ILRuntime.Runtime.Enviorment.AppDomain).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestFramework.NeoStep13cCLRHost.TestBeginInvokeAddInts(@app);

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void TestBeginInvokeAddLongs_1_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntime.Runtime.Enviorment.AppDomain @app = ILIntepreter.ReadNeoCLRReference<ILRuntime.Runtime.Enviorment.AppDomain>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestFramework.NeoStep13cCLRHost.TestBeginInvokeAddLongs(@app);
        }
#else
        static StackObject* TestBeginInvokeAddLongs_1(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 1;

            ptr_of_this_method = __esp - 1;
            ILRuntime.Runtime.Enviorment.AppDomain @app = (ILRuntime.Runtime.Enviorment.AppDomain)typeof(ILRuntime.Runtime.Enviorment.AppDomain).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestFramework.NeoStep13cCLRHost.TestBeginInvokeAddLongs(@app);

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void TestBeginInvokeMixedFloats_2_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntime.Runtime.Enviorment.AppDomain @app = ILIntepreter.ReadNeoCLRReference<ILRuntime.Runtime.Enviorment.AppDomain>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestFramework.NeoStep13cCLRHost.TestBeginInvokeMixedFloats(@app);
        }
#else
        static StackObject* TestBeginInvokeMixedFloats_2(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 1;

            ptr_of_this_method = __esp - 1;
            ILRuntime.Runtime.Enviorment.AppDomain @app = (ILRuntime.Runtime.Enviorment.AppDomain)typeof(ILRuntime.Runtime.Enviorment.AppDomain).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestFramework.NeoStep13cCLRHost.TestBeginInvokeMixedFloats(@app);

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void TestBeginInvokeStringParam_3_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntime.Runtime.Enviorment.AppDomain @app = ILIntepreter.ReadNeoCLRReference<ILRuntime.Runtime.Enviorment.AppDomain>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestFramework.NeoStep13cCLRHost.TestBeginInvokeStringParam(@app);
        }
#else
        static StackObject* TestBeginInvokeStringParam_3(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 1;

            ptr_of_this_method = __esp - 1;
            ILRuntime.Runtime.Enviorment.AppDomain @app = (ILRuntime.Runtime.Enviorment.AppDomain)typeof(ILRuntime.Runtime.Enviorment.AppDomain).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestFramework.NeoStep13cCLRHost.TestBeginInvokeStringParam(@app);

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void TestBeginInvokeVoid_4_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntime.Runtime.Enviorment.AppDomain @app = ILIntepreter.ReadNeoCLRReference<ILRuntime.Runtime.Enviorment.AppDomain>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestFramework.NeoStep13cCLRHost.TestBeginInvokeVoid(@app);
        }
#else
        static StackObject* TestBeginInvokeVoid_4(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 1;

            ptr_of_this_method = __esp - 1;
            ILRuntime.Runtime.Enviorment.AppDomain @app = (ILRuntime.Runtime.Enviorment.AppDomain)typeof(ILRuntime.Runtime.Enviorment.AppDomain).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestFramework.NeoStep13cCLRHost.TestBeginInvokeVoid(@app);

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void TestPushReferenceIncrement_5_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntime.Runtime.Enviorment.AppDomain @app = ILIntepreter.ReadNeoCLRReference<ILRuntime.Runtime.Enviorment.AppDomain>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestFramework.NeoStep13cCLRHost.TestPushReferenceIncrement(@app);
        }
#else
        static StackObject* TestPushReferenceIncrement_5(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 1;

            ptr_of_this_method = __esp - 1;
            ILRuntime.Runtime.Enviorment.AppDomain @app = (ILRuntime.Runtime.Enviorment.AppDomain)typeof(ILRuntime.Runtime.Enviorment.AppDomain).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestFramework.NeoStep13cCLRHost.TestPushReferenceIncrement(@app);

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void TestEnumReadResult_6_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntime.Runtime.Enviorment.AppDomain @app = ILIntepreter.ReadNeoCLRReference<ILRuntime.Runtime.Enviorment.AppDomain>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestFramework.NeoStep13cCLRHost.TestEnumReadResult(@app);
        }
#else
        static StackObject* TestEnumReadResult_6(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 1;

            ptr_of_this_method = __esp - 1;
            ILRuntime.Runtime.Enviorment.AppDomain @app = (ILRuntime.Runtime.Enviorment.AppDomain)typeof(ILRuntime.Runtime.Enviorment.AppDomain).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestFramework.NeoStep13cCLRHost.TestEnumReadResult(@app);

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void TestReflectionInvokeStatic_7_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntime.Runtime.Enviorment.AppDomain @app = ILIntepreter.ReadNeoCLRReference<ILRuntime.Runtime.Enviorment.AppDomain>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestFramework.NeoStep13cCLRHost.TestReflectionInvokeStatic(@app);
        }
#else
        static StackObject* TestReflectionInvokeStatic_7(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 1;

            ptr_of_this_method = __esp - 1;
            ILRuntime.Runtime.Enviorment.AppDomain @app = (ILRuntime.Runtime.Enviorment.AppDomain)typeof(ILRuntime.Runtime.Enviorment.AppDomain).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestFramework.NeoStep13cCLRHost.TestReflectionInvokeStatic(@app);

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void TestReflectionInvokeInstance_8_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntime.Runtime.Enviorment.AppDomain @app = ILIntepreter.ReadNeoCLRReference<ILRuntime.Runtime.Enviorment.AppDomain>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestFramework.NeoStep13cCLRHost.TestReflectionInvokeInstance(@app);
        }
#else
        static StackObject* TestReflectionInvokeInstance_8(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 1;

            ptr_of_this_method = __esp - 1;
            ILRuntime.Runtime.Enviorment.AppDomain @app = (ILRuntime.Runtime.Enviorment.AppDomain)typeof(ILRuntime.Runtime.Enviorment.AppDomain).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestFramework.NeoStep13cCLRHost.TestReflectionInvokeInstance(@app);

            return __ret;
        }
#endif



    }
}
