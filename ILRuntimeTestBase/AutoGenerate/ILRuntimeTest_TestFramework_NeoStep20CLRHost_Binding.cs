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
    unsafe class ILRuntimeTest_TestFramework_NeoStep20CLRHost_Binding
    {
        public static void Register(ILRuntime.Runtime.Enviorment.AppDomain app)
        {
            BindingFlags flag = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            MethodBase method;
            Type[] args;
            Type type = typeof(ILRuntimeTest.TestFramework.NeoStep20CLRHost);
            args = new Type[]{typeof(ILRuntimeTest.TestFramework.HostCompletionSource<System.Int32>), typeof(ILRuntimeTest.TestFramework.HostValueTask<System.Int32>)};
            method = type.GetMethod("Finish", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, Finish_0_Neo);
#else
            app.RegisterCLRMethodRedirection(method, Finish_0);
#endif
            args = new Type[]{typeof(System.Threading.Tasks.Task), typeof(System.Boolean)};
            method = type.GetMethod("Verify", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, Verify_1_Neo);
#else
            app.RegisterCLRMethodRedirection(method, Verify_1);
#endif


        }


#if ENABLE_NEO_MODE
        static void Finish_0_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            int __curRef = 0;
            ILRuntimeTest.TestFramework.HostCompletionSource<System.Int32> @source = __intp.ReadNeoBoundArgument<ILRuntimeTest.TestFramework.HostCompletionSource<System.Int32>>(__method, 0, __frameBase, __mStack, ref __curPrim, ref __curRef);
            ILRuntimeTest.TestFramework.HostValueTask<System.Int32> @task = __intp.ReadNeoBoundArgument<ILRuntimeTest.TestFramework.HostValueTask<System.Int32>>(__method, 1, __frameBase, __mStack, ref __curPrim, ref __curRef);
            var result_of_this_method = ILRuntimeTest.TestFramework.NeoStep20CLRHost.Finish(@source, @task);
            if (__retDst != null) *(int*)__retDst = (int)result_of_this_method;
        }
#else
        static StackObject* Finish_0(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 2;

            ptr_of_this_method = __esp - 1;
            ILRuntimeTest.TestFramework.HostValueTask<System.Int32> @task = (ILRuntimeTest.TestFramework.HostValueTask<System.Int32>)typeof(ILRuntimeTest.TestFramework.HostValueTask<System.Int32>).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)16);
            __intp.Free(ptr_of_this_method);

            ptr_of_this_method = __esp - 2;
            ILRuntimeTest.TestFramework.HostCompletionSource<System.Int32> @source = (ILRuntimeTest.TestFramework.HostCompletionSource<System.Int32>)typeof(ILRuntimeTest.TestFramework.HostCompletionSource<System.Int32>).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            var result_of_this_method = ILRuntimeTest.TestFramework.NeoStep20CLRHost.Finish(@source, @task);

            __ret->ObjectType = ObjectTypes.Integer;
            __ret->Value = result_of_this_method;
            return __ret + 1;
        }
#endif

#if ENABLE_NEO_MODE
        static void Verify_1_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            System.Threading.Tasks.Task @task = ILIntepreter.ReadNeoCLRReference<System.Threading.Tasks.Task>(__frameBase, ref __curPrim, __mStack);
            System.Boolean @cancel = ILIntepreter.ReadNeoBoolean(__frameBase, ref __curPrim);
            ILRuntimeTest.TestFramework.NeoStep20CLRHost.Verify(@task, @cancel);
        }
#else
        static StackObject* Verify_1(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 2;

            ptr_of_this_method = __esp - 1;
            System.Boolean @cancel = ptr_of_this_method->Value == 1;

            ptr_of_this_method = __esp - 2;
            System.Threading.Tasks.Task @task = (System.Threading.Tasks.Task)typeof(System.Threading.Tasks.Task).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestFramework.NeoStep20CLRHost.Verify(@task, @cancel);

            return __ret;
        }
#endif



    }
}
