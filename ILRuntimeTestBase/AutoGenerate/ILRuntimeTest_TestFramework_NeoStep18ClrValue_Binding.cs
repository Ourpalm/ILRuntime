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
    unsafe class ILRuntimeTest_TestFramework_NeoStep18ClrValue_Binding
    {
        public static void Register(ILRuntime.Runtime.Enviorment.AppDomain app)
        {
            BindingFlags flag = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            MethodBase method;
            FieldInfo field;
            Type[] args;
            Type type = typeof(ILRuntimeTest.TestFramework.NeoStep18ClrValue);

            field = type.GetField("Payload", flag);
            app.RegisterCLRFieldGetter(field, get_Payload_0);
            app.RegisterCLRFieldSetter(field, set_Payload_0);
            app.RegisterCLRFieldBinding(field, CopyToStack_Payload_0, AssignFromStack_Payload_0);

            app.RegisterCLRCreateDefaultInstance(type, () => new ILRuntimeTest.TestFramework.NeoStep18ClrValue());

            args = new Type[]{typeof(System.String), typeof(ILRuntimeTest.TestFramework.NeoStep18Payload), typeof(System.Int32).MakeByRefType()};
            method = type.GetConstructor(flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, Ctor_0_Neo);
#else
            app.RegisterCLRMethodRedirection(method, Ctor_0);
#endif

        }

        static void WriteBackInstance(ILRuntime.Runtime.Enviorment.AppDomain __domain, StackObject* ptr_of_this_method, AutoList __mStack, ref ILRuntimeTest.TestFramework.NeoStep18ClrValue instance_of_this_method)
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
                        var instance_of_arrayReference = __mStack[ptr_of_this_method->Value] as ILRuntimeTest.TestFramework.NeoStep18ClrValue[];
                        instance_of_arrayReference[ptr_of_this_method->ValueLow] = instance_of_this_method;
                    }
                    break;
            }
        }


        static object get_Payload_0(ref object o)
        {
            return ((ILRuntimeTest.TestFramework.NeoStep18ClrValue)o).Payload;
        }

        static StackObject* CopyToStack_Payload_0(ref object o, ILIntepreter __intp, StackObject* __ret, AutoList __mStack)
        {
            var result_of_this_method = ((ILRuntimeTest.TestFramework.NeoStep18ClrValue)o).Payload;
            return ILIntepreter.PushObject(__ret, __mStack, result_of_this_method);
        }

        static void set_Payload_0(ref object o, object v)
        {
            ILRuntimeTest.TestFramework.NeoStep18ClrValue ins =(ILRuntimeTest.TestFramework.NeoStep18ClrValue)o;
            ins.Payload = (ILRuntimeTest.TestFramework.NeoStep18Payload)v;
            o = ins;
        }

        static StackObject* AssignFromStack_Payload_0(ref object o, ILIntepreter __intp, StackObject* ptr_of_this_method, AutoList __mStack)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            ILRuntimeTest.TestFramework.NeoStep18Payload @Payload = (ILRuntimeTest.TestFramework.NeoStep18Payload)typeof(ILRuntimeTest.TestFramework.NeoStep18Payload).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)16);
            ILRuntimeTest.TestFramework.NeoStep18ClrValue ins =(ILRuntimeTest.TestFramework.NeoStep18ClrValue)o;
            ins.Payload = @Payload;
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
            System.String @prefix = __intp.ReadNeoConstructorArgument<System.String>(__method, 0, __frameBase, __mStack, __retRefBase, ref __curPrim, ref __curRef);
            ILRuntimeTest.TestFramework.NeoStep18Payload @payload = __intp.ReadNeoConstructorArgument<ILRuntimeTest.TestFramework.NeoStep18Payload>(__method, 1, __frameBase, __mStack, __retRefBase, ref __curPrim, ref __curRef);
            int __refOffset3 = (__curPrim + 7) & ~7;
            __curPrim = __refOffset3 + 8;
            System.Int32 @count = __intp.ReadRef<System.Int32>(__frameBase + __refOffset3, __mStack);
            try
            {
            ILRuntimeTest.TestFramework.NeoStep18ClrValue result_of_this_method = new ILRuntimeTest.TestFramework.NeoStep18ClrValue(@prefix, @payload, ref @count);
            __intp.WriteNeoConstructorResult(__method, __retDst, __mStack, __retRefBase, result_of_this_method);
            }
            finally
            {
                __intp.WriteRef(__frameBase + __refOffset3, __mStack, @count);
            }
        }
#else
        static StackObject* Ctor_0(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 3;
            ptr_of_this_method = __esp - 1;
            System.Int32 @count = __intp.RetriveInt32(ptr_of_this_method, __mStack);

            ptr_of_this_method = __esp - 2;
            ILRuntimeTest.TestFramework.NeoStep18Payload @payload = (ILRuntimeTest.TestFramework.NeoStep18Payload)typeof(ILRuntimeTest.TestFramework.NeoStep18Payload).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)16);

            ptr_of_this_method = __esp - 3;
            System.String @prefix = (System.String)typeof(System.String).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);


            var result_of_this_method = new ILRuntimeTest.TestFramework.NeoStep18ClrValue(@prefix, @payload, ref @count);

            ptr_of_this_method = __esp - 1;
            switch(ptr_of_this_method->ObjectType)
            {
                case ObjectTypes.StackObjectReference:
                    {
                        var ___dst = ILIntepreter.ResolveReference(ptr_of_this_method);
                        ___dst->ObjectType = ObjectTypes.Integer;
                        ___dst->Value = @count;
                    }
                    break;
                case ObjectTypes.FieldReference:
                    {
                        var ___obj = __mStack[ptr_of_this_method->Value];
                        if(___obj is ILTypeInstance)
                        {
                            ((ILTypeInstance)___obj)[ptr_of_this_method->ValueLow] = count;
                        }
                        else
                        {
                            var t = __domain.GetType(___obj.GetType()) as CLRType;
                            t.SetFieldValue(ptr_of_this_method->ValueLow, ref ___obj, count);
                        }
                    }
                    break;
                case ObjectTypes.StaticFieldReference:
                    {
                        var t = __domain.GetType(ptr_of_this_method->Value);
                        if(t is ILType)
                        {
                            ((ILType)t).StaticInstance[ptr_of_this_method->ValueLow] = count;
                        }
                        else
                        {
                            ((CLRType)t).SetStaticFieldValue(ptr_of_this_method->ValueLow, count);
                        }
                    }
                    break;
                 case ObjectTypes.ArrayReference:
                    {
                        var instance_of_arrayReference = __mStack[ptr_of_this_method->Value] as System.Int32[];
                        instance_of_arrayReference[ptr_of_this_method->ValueLow] = count;
                    }
                    break;
            }

            __intp.Free(ptr_of_this_method);
            ptr_of_this_method = __esp - 2;
            __intp.FreeStackValueType(ptr_of_this_method);
            __intp.Free(ptr_of_this_method);
            ptr_of_this_method = __esp - 3;
            __intp.Free(ptr_of_this_method);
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
