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
    unsafe class ILRuntimeTest_TestFramework_NeoStep13BInlineWithReference_Binding
    {
        public static void Register(ILRuntime.Runtime.Enviorment.AppDomain app)
        {
            BindingFlags flag = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            FieldInfo field;
            Type[] args;
            Type type = typeof(ILRuntimeTest.TestFramework.NeoStep13BInlineWithReference);

            field = type.GetField("Prefix", flag);
            app.RegisterCLRFieldGetter(field, get_Prefix_0);
            app.RegisterCLRFieldSetter(field, set_Prefix_0);
            app.RegisterCLRFieldBinding(field, CopyToStack_Prefix_0, AssignFromStack_Prefix_0);
            field = type.GetField("Reference", flag);
            app.RegisterCLRFieldGetter(field, get_Reference_1);
            app.RegisterCLRFieldSetter(field, set_Reference_1);
            app.RegisterCLRFieldBinding(field, CopyToStack_Reference_1, AssignFromStack_Reference_1);
            field = type.GetField("Suffix", flag);
            app.RegisterCLRFieldGetter(field, get_Suffix_2);
            app.RegisterCLRFieldSetter(field, set_Suffix_2);
            app.RegisterCLRFieldBinding(field, CopyToStack_Suffix_2, AssignFromStack_Suffix_2);

            app.RegisterCLRMemberwiseClone(type, PerformMemberwiseClone);

            app.RegisterCLRCreateDefaultInstance(type, () => new ILRuntimeTest.TestFramework.NeoStep13BInlineWithReference());


        }

        static void WriteBackInstance(ILRuntime.Runtime.Enviorment.AppDomain __domain, StackObject* ptr_of_this_method, AutoList __mStack, ref ILRuntimeTest.TestFramework.NeoStep13BInlineWithReference instance_of_this_method)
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
                        var instance_of_arrayReference = __mStack[ptr_of_this_method->Value] as ILRuntimeTest.TestFramework.NeoStep13BInlineWithReference[];
                        instance_of_arrayReference[ptr_of_this_method->ValueLow] = instance_of_this_method;
                    }
                    break;
            }
        }


        static object get_Prefix_0(ref object o)
        {
            return ((ILRuntimeTest.TestFramework.NeoStep13BInlineWithReference)o).Prefix;
        }

        static StackObject* CopyToStack_Prefix_0(ref object o, ILIntepreter __intp, StackObject* __ret, AutoList __mStack)
        {
            var result_of_this_method = ((ILRuntimeTest.TestFramework.NeoStep13BInlineWithReference)o).Prefix;
            __ret->ObjectType = ObjectTypes.Integer;
            __ret->Value = result_of_this_method;
            return __ret + 1;
        }

        static void set_Prefix_0(ref object o, object v)
        {
            ILRuntimeTest.TestFramework.NeoStep13BInlineWithReference ins =(ILRuntimeTest.TestFramework.NeoStep13BInlineWithReference)o;
            ins.Prefix = (System.Int32)v;
            o = ins;
        }

        static StackObject* AssignFromStack_Prefix_0(ref object o, ILIntepreter __intp, StackObject* ptr_of_this_method, AutoList __mStack)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            System.Int32 @Prefix = ptr_of_this_method->Value;
            ILRuntimeTest.TestFramework.NeoStep13BInlineWithReference ins =(ILRuntimeTest.TestFramework.NeoStep13BInlineWithReference)o;
            ins.Prefix = @Prefix;
            o = ins;
            return ptr_of_this_method;
        }

        static object get_Reference_1(ref object o)
        {
            return ((ILRuntimeTest.TestFramework.NeoStep13BInlineWithReference)o).Reference;
        }

        static StackObject* CopyToStack_Reference_1(ref object o, ILIntepreter __intp, StackObject* __ret, AutoList __mStack)
        {
            var result_of_this_method = ((ILRuntimeTest.TestFramework.NeoStep13BInlineWithReference)o).Reference;
            return ILIntepreter.PushObject(__ret, __mStack, result_of_this_method);
        }

        static void set_Reference_1(ref object o, object v)
        {
            ILRuntimeTest.TestFramework.NeoStep13BInlineWithReference ins =(ILRuntimeTest.TestFramework.NeoStep13BInlineWithReference)o;
            ins.Reference = (System.String)v;
            o = ins;
        }

        static StackObject* AssignFromStack_Reference_1(ref object o, ILIntepreter __intp, StackObject* ptr_of_this_method, AutoList __mStack)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            System.String @Reference = (System.String)typeof(System.String).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            ILRuntimeTest.TestFramework.NeoStep13BInlineWithReference ins =(ILRuntimeTest.TestFramework.NeoStep13BInlineWithReference)o;
            ins.Reference = @Reference;
            o = ins;
            return ptr_of_this_method;
        }

        static object get_Suffix_2(ref object o)
        {
            return ((ILRuntimeTest.TestFramework.NeoStep13BInlineWithReference)o).Suffix;
        }

        static StackObject* CopyToStack_Suffix_2(ref object o, ILIntepreter __intp, StackObject* __ret, AutoList __mStack)
        {
            var result_of_this_method = ((ILRuntimeTest.TestFramework.NeoStep13BInlineWithReference)o).Suffix;
            __ret->ObjectType = ObjectTypes.Long;
            *(long*)&__ret->Value = result_of_this_method;
            return __ret + 1;
        }

        static void set_Suffix_2(ref object o, object v)
        {
            ILRuntimeTest.TestFramework.NeoStep13BInlineWithReference ins =(ILRuntimeTest.TestFramework.NeoStep13BInlineWithReference)o;
            ins.Suffix = (System.Int64)v;
            o = ins;
        }

        static StackObject* AssignFromStack_Suffix_2(ref object o, ILIntepreter __intp, StackObject* ptr_of_this_method, AutoList __mStack)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            System.Int64 @Suffix = *(long*)&ptr_of_this_method->Value;
            ILRuntimeTest.TestFramework.NeoStep13BInlineWithReference ins =(ILRuntimeTest.TestFramework.NeoStep13BInlineWithReference)o;
            ins.Suffix = @Suffix;
            o = ins;
            return ptr_of_this_method;
        }


        static object PerformMemberwiseClone(ref object o)
        {
            var ins = new ILRuntimeTest.TestFramework.NeoStep13BInlineWithReference();
            ins = (ILRuntimeTest.TestFramework.NeoStep13BInlineWithReference)o;
            return ins;
        }


    }
}
