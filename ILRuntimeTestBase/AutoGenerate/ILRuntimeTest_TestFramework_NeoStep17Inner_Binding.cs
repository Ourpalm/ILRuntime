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
    unsafe class ILRuntimeTest_TestFramework_NeoStep17Inner_Binding
    {
        public static void Register(ILRuntime.Runtime.Enviorment.AppDomain app)
        {
            BindingFlags flag = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            FieldInfo field;
            Type[] args;
            Type type = typeof(ILRuntimeTest.TestFramework.NeoStep17Inner);

            field = type.GetField("Number", flag);
            app.RegisterCLRFieldGetter(field, get_Number_0);
            app.RegisterCLRFieldSetter(field, set_Number_0);
            app.RegisterCLRFieldBinding(field, CopyToStack_Number_0, AssignFromStack_Number_0);
            field = type.GetField("Text", flag);
            app.RegisterCLRFieldGetter(field, get_Text_1);
            app.RegisterCLRFieldSetter(field, set_Text_1);
            app.RegisterCLRFieldBinding(field, CopyToStack_Text_1, AssignFromStack_Text_1);

            app.RegisterCLRMemberwiseClone(type, PerformMemberwiseClone);

            app.RegisterCLRCreateDefaultInstance(type, () => new ILRuntimeTest.TestFramework.NeoStep17Inner());
            app.RegisterCLRCreateArrayInstance(type, s => new ILRuntimeTest.TestFramework.NeoStep17Inner[s]);


        }

        static void WriteBackInstance(ILRuntime.Runtime.Enviorment.AppDomain __domain, StackObject* ptr_of_this_method, AutoList __mStack, ref ILRuntimeTest.TestFramework.NeoStep17Inner instance_of_this_method)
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
                        var instance_of_arrayReference = __mStack[ptr_of_this_method->Value] as ILRuntimeTest.TestFramework.NeoStep17Inner[];
                        instance_of_arrayReference[ptr_of_this_method->ValueLow] = instance_of_this_method;
                    }
                    break;
            }
        }


        static object get_Number_0(ref object o)
        {
            return ((ILRuntimeTest.TestFramework.NeoStep17Inner)o).Number;
        }

        static StackObject* CopyToStack_Number_0(ref object o, ILIntepreter __intp, StackObject* __ret, AutoList __mStack)
        {
            var result_of_this_method = ((ILRuntimeTest.TestFramework.NeoStep17Inner)o).Number;
            __ret->ObjectType = ObjectTypes.Integer;
            __ret->Value = result_of_this_method;
            return __ret + 1;
        }

        static void set_Number_0(ref object o, object v)
        {
            ILRuntimeTest.TestFramework.NeoStep17Inner ins =(ILRuntimeTest.TestFramework.NeoStep17Inner)o;
            ins.Number = (System.Int32)v;
            o = ins;
        }

        static StackObject* AssignFromStack_Number_0(ref object o, ILIntepreter __intp, StackObject* ptr_of_this_method, AutoList __mStack)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            System.Int32 @Number = ptr_of_this_method->Value;
            ILRuntimeTest.TestFramework.NeoStep17Inner ins =(ILRuntimeTest.TestFramework.NeoStep17Inner)o;
            ins.Number = @Number;
            o = ins;
            return ptr_of_this_method;
        }

        static object get_Text_1(ref object o)
        {
            return ((ILRuntimeTest.TestFramework.NeoStep17Inner)o).Text;
        }

        static StackObject* CopyToStack_Text_1(ref object o, ILIntepreter __intp, StackObject* __ret, AutoList __mStack)
        {
            var result_of_this_method = ((ILRuntimeTest.TestFramework.NeoStep17Inner)o).Text;
            return ILIntepreter.PushObject(__ret, __mStack, result_of_this_method);
        }

        static void set_Text_1(ref object o, object v)
        {
            ILRuntimeTest.TestFramework.NeoStep17Inner ins =(ILRuntimeTest.TestFramework.NeoStep17Inner)o;
            ins.Text = (System.String)v;
            o = ins;
        }

        static StackObject* AssignFromStack_Text_1(ref object o, ILIntepreter __intp, StackObject* ptr_of_this_method, AutoList __mStack)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            System.String @Text = (System.String)typeof(System.String).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            ILRuntimeTest.TestFramework.NeoStep17Inner ins =(ILRuntimeTest.TestFramework.NeoStep17Inner)o;
            ins.Text = @Text;
            o = ins;
            return ptr_of_this_method;
        }


        static object PerformMemberwiseClone(ref object o)
        {
            var ins = new ILRuntimeTest.TestFramework.NeoStep17Inner();
            ins = (ILRuntimeTest.TestFramework.NeoStep17Inner)o;
            return ins;
        }


    }
}
