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
    unsafe class ILRuntimeTest_TestFramework_NeoStep14CLRHost_Binding
    {
        public static void Register(ILRuntime.Runtime.Enviorment.AppDomain app)
        {
            BindingFlags flag = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            MethodBase method;
            Type[] args;
            Type type = typeof(ILRuntimeTest.TestFramework.NeoStep14CLRHost);
            args = new Type[]{typeof(System.Boolean)};
            method = type.GetMethod("CreateException", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, CreateException_0_Neo);
#else
            app.RegisterCLRMethodRedirection(method, CreateException_0);
#endif
            args = new Type[]{typeof(System.Object), typeof(System.Object)};
            method = type.GetMethod("AssertSame", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, AssertSame_1_Neo);
#else
            app.RegisterCLRMethodRedirection(method, AssertSame_1);
#endif
            args = new Type[]{typeof(ILRuntime.Runtime.Enviorment.AppDomain), typeof(System.String)};
            method = type.GetMethod("Test", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, Test_2_Neo);
#else
            app.RegisterCLRMethodRedirection(method, Test_2);
#endif
            args = new Type[]{typeof(System.Exception)};
            method = type.GetMethod("ThrowFromCLR", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, ThrowFromCLR_3_Neo);
#else
            app.RegisterCLRMethodRedirection(method, ThrowFromCLR_3);
#endif


        }


#if ENABLE_NEO_MODE
        static void CreateException_0_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            System.Boolean @argument = ILIntepreter.ReadNeoBoolean(__frameBase, ref __curPrim);
            var result_of_this_method = ILRuntimeTest.TestFramework.NeoStep14CLRHost.CreateException(@argument);
            if (__retDst != null) ILIntepreter.WriteNeoCLRReference(__retDst, __mStack, __retRefBase, result_of_this_method);
        }
#else
        static StackObject* CreateException_0(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 1;

            ptr_of_this_method = __esp - 1;
            System.Boolean @argument = ptr_of_this_method->Value == 1;


            var result_of_this_method = ILRuntimeTest.TestFramework.NeoStep14CLRHost.CreateException(@argument);

            return ILIntepreter.PushObject(__ret, __mStack, result_of_this_method);
        }
#endif

#if ENABLE_NEO_MODE
        static void AssertSame_1_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            System.Object @expected = ILIntepreter.ReadNeoCLRReference<System.Object>(__frameBase, ref __curPrim, __mStack);
            System.Object @actual = ILIntepreter.ReadNeoCLRReference<System.Object>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestFramework.NeoStep14CLRHost.AssertSame(@expected, @actual);
        }
#else
        static StackObject* AssertSame_1(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 2;

            ptr_of_this_method = __esp - 1;
            System.Object @actual = (System.Object)typeof(System.Object).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);

            ptr_of_this_method = __esp - 2;
            System.Object @expected = (System.Object)typeof(System.Object).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestFramework.NeoStep14CLRHost.AssertSame(@expected, @actual);

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void Test_2_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntime.Runtime.Enviorment.AppDomain @app = ILIntepreter.ReadNeoCLRReference<ILRuntime.Runtime.Enviorment.AppDomain>(__frameBase, ref __curPrim, __mStack);
            System.String @name = ILIntepreter.ReadNeoCLRReference<System.String>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestFramework.NeoStep14CLRHost.Test(@app, @name);
        }
#else
        static StackObject* Test_2(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 2;

            ptr_of_this_method = __esp - 1;
            System.String @name = (System.String)typeof(System.String).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);

            ptr_of_this_method = __esp - 2;
            ILRuntime.Runtime.Enviorment.AppDomain @app = (ILRuntime.Runtime.Enviorment.AppDomain)typeof(ILRuntime.Runtime.Enviorment.AppDomain).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestFramework.NeoStep14CLRHost.Test(@app, @name);

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void ThrowFromCLR_3_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            System.Exception @exception = ILIntepreter.ReadNeoCLRReference<System.Exception>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestFramework.NeoStep14CLRHost.ThrowFromCLR(@exception);
        }
#else
        static StackObject* ThrowFromCLR_3(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 1;

            ptr_of_this_method = __esp - 1;
            System.Exception @exception = (System.Exception)typeof(System.Exception).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestFramework.NeoStep14CLRHost.ThrowFromCLR(@exception);

            return __ret;
        }
#endif



    }
}
