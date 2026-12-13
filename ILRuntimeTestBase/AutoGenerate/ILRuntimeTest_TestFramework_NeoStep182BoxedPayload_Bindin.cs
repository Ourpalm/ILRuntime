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
    unsafe class ILRuntimeTest_TestFramework_NeoStep182BoxedPayload_Binding
    {
        public static void Register(ILRuntime.Runtime.Enviorment.AppDomain app)
        {
            BindingFlags flag = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            MethodBase method;
            FieldInfo field;
            Type[] args;
            Type type = typeof(ILRuntimeTest.TestFramework.NeoStep182BoxedPayload);
            args = new Type[]{typeof(System.Int32)};
            method = type.GetMethod("Set", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, Set_0_Neo);
#else
            app.RegisterCLRMethodRedirection(method, Set_0);
#endif

            field = type.GetField("Number", flag);
            app.RegisterCLRFieldGetter(field, get_Number_0);
            app.RegisterCLRFieldSetter(field, set_Number_0);
            app.RegisterCLRFieldBinding(field, CopyToStack_Number_0, AssignFromStack_Number_0);

            app.RegisterCLRCreateDefaultInstance(type, () => new ILRuntimeTest.TestFramework.NeoStep182BoxedPayload());

            args = new Type[]{typeof(System.Int32)};
            method = type.GetConstructor(flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, Ctor_0_Neo);
#else
            app.RegisterCLRMethodRedirection(method, Ctor_0);
#endif

        }

        static void WriteBackInstance(ILRuntime.Runtime.Enviorment.AppDomain __domain, StackObject* ptr_of_this_method, AutoList __mStack, ref ILRuntimeTest.TestFramework.NeoStep182BoxedPayload instance_of_this_method)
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
                        var instance_of_arrayReference = __mStack[ptr_of_this_method->Value] as ILRuntimeTest.TestFramework.NeoStep182BoxedPayload[];
                        instance_of_arrayReference[ptr_of_this_method->ValueLow] = instance_of_this_method;
                    }
                    break;
            }
        }

#if ENABLE_NEO_MODE
        static void Set_0_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestFramework.NeoStep182BoxedPayload __copy = default;
            ref var instance_of_this_method = ref __intp.NeoBoundReceiver(__frameBase, __mStack, ref __copy, out bool __commit);
            __curPrim = 8;
            System.Int32 @number = (System.Int32)ILIntepreter.ReadNeoInt32(__frameBase, ref __curPrim);
            try
            {
            instance_of_this_method.Set(@number);
            }
            finally
            {
                if (__commit) __intp.WriteRef(__frameBase, __mStack, __copy);
            }
        }
#else
        static StackObject* Set_0(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 2;

            ptr_of_this_method = __esp - 1;
            System.Int32 @number = ptr_of_this_method->Value;

            ptr_of_this_method = __esp - 2;
            ptr_of_this_method = ILIntepreter.GetObjectAndResolveReference(ptr_of_this_method);
            ILRuntimeTest.TestFramework.NeoStep182BoxedPayload instance_of_this_method = (ILRuntimeTest.TestFramework.NeoStep182BoxedPayload)typeof(ILRuntimeTest.TestFramework.NeoStep182BoxedPayload).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)16);

            instance_of_this_method.Set(@number);

            ptr_of_this_method = __esp - 2;
            WriteBackInstance(__domain, ptr_of_this_method, __mStack, ref instance_of_this_method);

            __intp.Free(ptr_of_this_method);
            return __ret;
        }
#endif


        static object get_Number_0(ref object o)
        {
            return ((ILRuntimeTest.TestFramework.NeoStep182BoxedPayload)o).Number;
        }

        static StackObject* CopyToStack_Number_0(ref object o, ILIntepreter __intp, StackObject* __ret, AutoList __mStack)
        {
            var result_of_this_method = ((ILRuntimeTest.TestFramework.NeoStep182BoxedPayload)o).Number;
            __ret->ObjectType = ObjectTypes.Integer;
            __ret->Value = result_of_this_method;
            return __ret + 1;
        }

        static void set_Number_0(ref object o, object v)
        {
            ILRuntimeTest.TestFramework.NeoStep182BoxedPayload ins =(ILRuntimeTest.TestFramework.NeoStep182BoxedPayload)o;
            ins.Number = (System.Int32)v;
            o = ins;
        }

        static StackObject* AssignFromStack_Number_0(ref object o, ILIntepreter __intp, StackObject* ptr_of_this_method, AutoList __mStack)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            System.Int32 @Number = ptr_of_this_method->Value;
            ILRuntimeTest.TestFramework.NeoStep182BoxedPayload ins =(ILRuntimeTest.TestFramework.NeoStep182BoxedPayload)o;
            ins.Number = @Number;
            o = ins;
            return ptr_of_this_method;
        }


#if ENABLE_NEO_MODE
        static void Ctor_0_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            if (!isNewObj)
            {
                __method.Invoke(__intp, __frameBase, __mStack);
                return;
            }
            int __curPrim = 4;
            int __curRef = 0;
            System.Int32 @number = __intp.ReadNeoConstructorArgument<System.Int32>(__method, 0, __frameBase, __mStack, __retRefBase, ref __curPrim, ref __curRef);
            ILRuntimeTest.TestFramework.NeoStep182BoxedPayload result_of_this_method = new ILRuntimeTest.TestFramework.NeoStep182BoxedPayload(@number);
            __intp.WriteNeoConstructorResult(__method, __retDst, __mStack, __retRefBase, result_of_this_method);
        }
#else
        static StackObject* Ctor_0(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 1;
            ptr_of_this_method = __esp - 1;
            System.Int32 @number = ptr_of_this_method->Value;


            var result_of_this_method = new ILRuntimeTest.TestFramework.NeoStep182BoxedPayload(@number);

            if(!isNewObj)
            {
                __ret--;
                WriteBackInstance(__domain, __ret, __mStack, ref result_of_this_method);
                return __ret;
            }

            return ILIntepreter.PushObject(__ret, __mStack, result_of_this_method);
        }
#endif


    }
}
