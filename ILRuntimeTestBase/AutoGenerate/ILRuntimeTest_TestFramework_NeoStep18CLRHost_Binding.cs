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
    unsafe class ILRuntimeTest_TestFramework_NeoStep18CLRHost_Binding
    {
        public static void Register(ILRuntime.Runtime.Enviorment.AppDomain app)
        {
            BindingFlags flag = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            MethodBase method;
            Type[] args;
            Type type = typeof(ILRuntimeTest.TestFramework.NeoStep18CLRHost);
            args = new Type[]{typeof(System.Nullable<System.Int32>)};
            method = type.GetMethod("EchoNullableInt", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, EchoNullableInt_0_Neo);
#else
            app.RegisterCLRMethodRedirection(method, EchoNullableInt_0);
#endif
            args = new Type[]{typeof(System.Nullable<ILRuntimeTest.TestFramework.NeoStep18Payload>)};
            method = type.GetMethod("EchoNullableStruct", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, EchoNullableStruct_1_Neo);
#else
            app.RegisterCLRMethodRedirection(method, EchoNullableStruct_1);
#endif
            args = new Type[]{typeof(ILRuntimeTest.TestFramework.NeoStep18Payload)};
            method = type.GetMethod("CheckNullableHostInvocation", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, CheckNullableHostInvocation_2_Neo);
#else
            app.RegisterCLRMethodRedirection(method, CheckNullableHostInvocation_2);
#endif
            args = new Type[]{};
            method = type.GetMethod("CheckNullableRejections", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, CheckNullableRejections_3_Neo);
#else
            app.RegisterCLRMethodRedirection(method, CheckNullableRejections_3);
#endif
            args = new Type[]{};
            method = type.GetMethod("TestNullableUnboxInstructions", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, TestNullableUnboxInstructions_4_Neo);
#else
            app.RegisterCLRMethodRedirection(method, TestNullableUnboxInstructions_4);
#endif
            args = new Type[]{};
            method = type.GetMethod("TestRepeatedIlConstruction", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, TestRepeatedIlConstruction_5_Neo);
#else
            app.RegisterCLRMethodRedirection(method, TestRepeatedIlConstruction_5);
#endif


        }


#if ENABLE_NEO_MODE
        static void EchoNullableInt_0_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            int __curRef = 0;
            System.Nullable<System.Int32> @value = __intp.ReadNeoBoundNullableArgument<System.Int32>(__method, 0, __frameBase, __mStack, ref __curPrim, ref __curRef);
            var result_of_this_method = ILRuntimeTest.TestFramework.NeoStep18CLRHost.EchoNullableInt(@value);
            __intp.WriteNeoBoundNullableResult(__method, __retDst, __mStack, __retRefBase, result_of_this_method);
        }
#else
        static StackObject* EchoNullableInt_0(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 1;

            ptr_of_this_method = __esp - 1;
            System.Nullable<System.Int32> @value = (System.Nullable<System.Int32>)typeof(System.Nullable<System.Int32>).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)16);
            __intp.Free(ptr_of_this_method);


            var result_of_this_method = ILRuntimeTest.TestFramework.NeoStep18CLRHost.EchoNullableInt(@value);

            return ILIntepreter.PushObject(__ret, __mStack, result_of_this_method);
        }
#endif

#if ENABLE_NEO_MODE
        static void EchoNullableStruct_1_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            int __curRef = 0;
            System.Nullable<ILRuntimeTest.TestFramework.NeoStep18Payload> @value = __intp.ReadNeoBoundNullableArgument<ILRuntimeTest.TestFramework.NeoStep18Payload>(__method, 0, __frameBase, __mStack, ref __curPrim, ref __curRef);
            var result_of_this_method = ILRuntimeTest.TestFramework.NeoStep18CLRHost.EchoNullableStruct(@value);
            __intp.WriteNeoBoundNullableResult(__method, __retDst, __mStack, __retRefBase, result_of_this_method);
        }
#else
        static StackObject* EchoNullableStruct_1(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 1;

            ptr_of_this_method = __esp - 1;
            System.Nullable<ILRuntimeTest.TestFramework.NeoStep18Payload> @value = (System.Nullable<ILRuntimeTest.TestFramework.NeoStep18Payload>)typeof(System.Nullable<ILRuntimeTest.TestFramework.NeoStep18Payload>).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)16);
            __intp.Free(ptr_of_this_method);


            var result_of_this_method = ILRuntimeTest.TestFramework.NeoStep18CLRHost.EchoNullableStruct(@value);

            return ILIntepreter.PushObject(__ret, __mStack, result_of_this_method);
        }
#endif

#if ENABLE_NEO_MODE
        static void CheckNullableHostInvocation_2_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            int __curRef = 0;
            ILRuntimeTest.TestFramework.NeoStep18Payload @payload = __intp.ReadNeoBoundArgument<ILRuntimeTest.TestFramework.NeoStep18Payload>(__method, 0, __frameBase, __mStack, ref __curPrim, ref __curRef);
            ILRuntimeTest.TestFramework.NeoStep18CLRHost.CheckNullableHostInvocation(@payload);
        }
#else
        static StackObject* CheckNullableHostInvocation_2(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 1;

            ptr_of_this_method = __esp - 1;
            ILRuntimeTest.TestFramework.NeoStep18Payload @payload = (ILRuntimeTest.TestFramework.NeoStep18Payload)typeof(ILRuntimeTest.TestFramework.NeoStep18Payload).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)16);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestFramework.NeoStep18CLRHost.CheckNullableHostInvocation(@payload);

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void CheckNullableRejections_3_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestFramework.NeoStep18CLRHost.CheckNullableRejections();
        }
#else
        static StackObject* CheckNullableRejections_3(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* __ret = __esp - 0;


            ILRuntimeTest.TestFramework.NeoStep18CLRHost.CheckNullableRejections();

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void TestNullableUnboxInstructions_4_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestFramework.NeoStep18CLRHost.TestNullableUnboxInstructions();
        }
#else
        static StackObject* TestNullableUnboxInstructions_4(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* __ret = __esp - 0;


            ILRuntimeTest.TestFramework.NeoStep18CLRHost.TestNullableUnboxInstructions();

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void TestRepeatedIlConstruction_5_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestFramework.NeoStep18CLRHost.TestRepeatedIlConstruction();
        }
#else
        static StackObject* TestRepeatedIlConstruction_5(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* __ret = __esp - 0;


            ILRuntimeTest.TestFramework.NeoStep18CLRHost.TestRepeatedIlConstruction();

            return __ret;
        }
#endif



    }
}
