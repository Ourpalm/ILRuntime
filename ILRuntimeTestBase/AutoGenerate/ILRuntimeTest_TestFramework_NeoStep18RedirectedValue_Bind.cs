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
    unsafe class ILRuntimeTest_TestFramework_NeoStep18RedirectedValue_Binding
    {
        public static void Register(ILRuntime.Runtime.Enviorment.AppDomain app)
        {
            BindingFlags flag = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            MethodBase method;
            FieldInfo field;
            Type[] args;
            Type type = typeof(ILRuntimeTest.TestFramework.NeoStep18RedirectedValue);
            args = new Type[]{typeof(ILRuntime.Runtime.Enviorment.AppDomain)};
            method = type.GetMethod("Register", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, Register_0_Neo);
#else
            app.RegisterCLRMethodRedirection(method, Register_0);
#endif

            field = type.GetField("Number", flag);
            app.RegisterCLRFieldGetter(field, get_Number_0);
            app.RegisterCLRFieldSetter(field, set_Number_0);
            app.RegisterCLRFieldBinding(field, CopyToStack_Number_0, AssignFromStack_Number_0);
            field = type.GetField("Text", flag);
            app.RegisterCLRFieldGetter(field, get_Text_1);
            app.RegisterCLRFieldSetter(field, set_Text_1);
            app.RegisterCLRFieldBinding(field, CopyToStack_Text_1, AssignFromStack_Text_1);

            app.RegisterCLRCreateDefaultInstance(type, () => new ILRuntimeTest.TestFramework.NeoStep18RedirectedValue());

            args = new Type[]{typeof(System.Int32), typeof(System.String), typeof(System.Exception)};
            method = type.GetConstructor(flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, Ctor_0_Neo);
#else
            app.RegisterCLRMethodRedirection(method, Ctor_0);
#endif

        }

        static void WriteBackInstance(ILRuntime.Runtime.Enviorment.AppDomain __domain, StackObject* ptr_of_this_method, AutoList __mStack, ref ILRuntimeTest.TestFramework.NeoStep18RedirectedValue instance_of_this_method)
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
                        var instance_of_arrayReference = __mStack[ptr_of_this_method->Value] as ILRuntimeTest.TestFramework.NeoStep18RedirectedValue[];
                        instance_of_arrayReference[ptr_of_this_method->ValueLow] = instance_of_this_method;
                    }
                    break;
            }
        }

#if ENABLE_NEO_MODE
        static void Register_0_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntime.Runtime.Enviorment.AppDomain @app = ILIntepreter.ReadNeoCLRReference<ILRuntime.Runtime.Enviorment.AppDomain>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestFramework.NeoStep18RedirectedValue.Register(@app);
        }
#else
        static StackObject* Register_0(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 1;

            ptr_of_this_method = __esp - 1;
            ILRuntime.Runtime.Enviorment.AppDomain @app = (ILRuntime.Runtime.Enviorment.AppDomain)typeof(ILRuntime.Runtime.Enviorment.AppDomain).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestFramework.NeoStep18RedirectedValue.Register(@app);

            return __ret;
        }
#endif


        static object get_Number_0(ref object o)
        {
            return ((ILRuntimeTest.TestFramework.NeoStep18RedirectedValue)o).Number;
        }

        static StackObject* CopyToStack_Number_0(ref object o, ILIntepreter __intp, StackObject* __ret, AutoList __mStack)
        {
            var result_of_this_method = ((ILRuntimeTest.TestFramework.NeoStep18RedirectedValue)o).Number;
            __ret->ObjectType = ObjectTypes.Integer;
            __ret->Value = result_of_this_method;
            return __ret + 1;
        }

        static void set_Number_0(ref object o, object v)
        {
            ILRuntimeTest.TestFramework.NeoStep18RedirectedValue ins =(ILRuntimeTest.TestFramework.NeoStep18RedirectedValue)o;
            ins.Number = (System.Int32)v;
            o = ins;
        }

        static StackObject* AssignFromStack_Number_0(ref object o, ILIntepreter __intp, StackObject* ptr_of_this_method, AutoList __mStack)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            System.Int32 @Number = ptr_of_this_method->Value;
            ILRuntimeTest.TestFramework.NeoStep18RedirectedValue ins =(ILRuntimeTest.TestFramework.NeoStep18RedirectedValue)o;
            ins.Number = @Number;
            o = ins;
            return ptr_of_this_method;
        }

        static object get_Text_1(ref object o)
        {
            return ((ILRuntimeTest.TestFramework.NeoStep18RedirectedValue)o).Text;
        }

        static StackObject* CopyToStack_Text_1(ref object o, ILIntepreter __intp, StackObject* __ret, AutoList __mStack)
        {
            var result_of_this_method = ((ILRuntimeTest.TestFramework.NeoStep18RedirectedValue)o).Text;
            return ILIntepreter.PushObject(__ret, __mStack, result_of_this_method);
        }

        static void set_Text_1(ref object o, object v)
        {
            ILRuntimeTest.TestFramework.NeoStep18RedirectedValue ins =(ILRuntimeTest.TestFramework.NeoStep18RedirectedValue)o;
            ins.Text = (System.String)v;
            o = ins;
        }

        static StackObject* AssignFromStack_Text_1(ref object o, ILIntepreter __intp, StackObject* ptr_of_this_method, AutoList __mStack)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            System.String @Text = (System.String)typeof(System.String).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            ILRuntimeTest.TestFramework.NeoStep18RedirectedValue ins =(ILRuntimeTest.TestFramework.NeoStep18RedirectedValue)o;
            ins.Text = @Text;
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
            System.String @text = __intp.ReadNeoConstructorArgument<System.String>(__method, 1, __frameBase, __mStack, __retRefBase, ref __curPrim, ref __curRef);
            System.Exception @failure = __intp.ReadNeoConstructorArgument<System.Exception>(__method, 2, __frameBase, __mStack, __retRefBase, ref __curPrim, ref __curRef);
            ILRuntimeTest.TestFramework.NeoStep18RedirectedValue result_of_this_method = new ILRuntimeTest.TestFramework.NeoStep18RedirectedValue(@number, @text, @failure);
            __intp.WriteNeoConstructorResult(__method, __retDst, __mStack, __retRefBase, result_of_this_method);
        }
#else
        static StackObject* Ctor_0(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 3;
            ptr_of_this_method = __esp - 1;
            System.Exception @failure = (System.Exception)typeof(System.Exception).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);

            ptr_of_this_method = __esp - 2;
            System.String @text = (System.String)typeof(System.String).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);

            ptr_of_this_method = __esp - 3;
            System.Int32 @number = ptr_of_this_method->Value;


            var result_of_this_method = new ILRuntimeTest.TestFramework.NeoStep18RedirectedValue(@number, @text, @failure);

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
