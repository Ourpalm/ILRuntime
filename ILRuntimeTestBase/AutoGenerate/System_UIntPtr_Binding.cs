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
    unsafe class System_UIntPtr_Binding
    {
        public static void Register(ILRuntime.Runtime.Enviorment.AppDomain app)
        {
            BindingFlags flag = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            MethodBase method;
            FieldInfo field;
            Type[] args;
            Type type = typeof(System.UIntPtr);
            args = new Type[]{typeof(System.UIntPtr), typeof(System.Int32)};
            method = type.GetMethod("Add", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, Add_0_Neo);
#else
            app.RegisterCLRMethodRedirection(method, Add_0);
#endif
            args = new Type[]{typeof(System.UIntPtr), typeof(System.UIntPtr)};
            method = type.GetMethod("op_Inequality", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, op_Inequality_1_Neo);
#else
            app.RegisterCLRMethodRedirection(method, op_Inequality_1);
#endif

            field = type.GetField("Zero", flag);
            app.RegisterCLRFieldGetter(field, get_Zero_0);
            app.RegisterCLRFieldBinding(field, CopyToStack_Zero_0, null);


        }

        static System.UIntPtr GetInstance(ILRuntime.Runtime.Enviorment.AppDomain __domain, StackObject* ptr_of_this_method, AutoList __mStack)
        {
            ptr_of_this_method = ILIntepreter.GetObjectAndResolveReference(ptr_of_this_method);
            System.UIntPtr instance_of_this_method;
            switch(ptr_of_this_method->ObjectType)
            {
                case ObjectTypes.FieldReference:
                    {
                        var instance_of_fieldReference = __mStack[ptr_of_this_method->Value];
                        if(instance_of_fieldReference is ILTypeInstance)
                        {
                            instance_of_this_method = (System.UIntPtr)typeof(System.UIntPtr).CheckCLRTypes(((ILTypeInstance)instance_of_fieldReference)[ptr_of_this_method->ValueLow]);
                        }
                        else
                        {
                            var t = __domain.GetType(instance_of_fieldReference.GetType()) as CLRType;
                            instance_of_this_method = (System.UIntPtr)t.GetFieldValue(ptr_of_this_method->ValueLow, instance_of_fieldReference);
                        }
                    }
                    break;
                case ObjectTypes.StaticFieldReference:
                    {
                        var t = __domain.GetType(ptr_of_this_method->Value);
                        if(t is ILType)
                        {
                            instance_of_this_method = (System.UIntPtr)typeof(System.UIntPtr).CheckCLRTypes(((ILType)t).StaticInstance[ptr_of_this_method->ValueLow]);
                        }
                        else
                        {
                            instance_of_this_method = (System.UIntPtr)((CLRType)t).GetFieldValue(ptr_of_this_method->ValueLow, null);
                        }
                    }
                    break;
                case ObjectTypes.ArrayReference:
                    {
                        var instance_of_arrayReference = __mStack[ptr_of_this_method->Value] as System.UIntPtr[];
                        instance_of_this_method = instance_of_arrayReference[ptr_of_this_method->ValueLow];                        
                    }
                    break;
                default:
                    instance_of_this_method = (System.UIntPtr)StackObject.ToObject(ptr_of_this_method, __domain, __mStack);
                    break;
            }
            return instance_of_this_method;
        }

#if ENABLE_NEO_MODE
        static void Add_0_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            System.UIntPtr @pointer = IntPtr.Size == 8 ? (System.UIntPtr)ILIntepreter.ReadNeoUInt64(__frameBase, ref __curPrim) : (System.UIntPtr)ILIntepreter.ReadNeoUInt32(__frameBase, ref __curPrim);
            System.Int32 @offset = (System.Int32)ILIntepreter.ReadNeoInt32(__frameBase, ref __curPrim);
            var result_of_this_method = System.UIntPtr.Add(@pointer, @offset);
            if (__retDst != null) *(UIntPtr*)__retDst = result_of_this_method;
        }
#else
        static StackObject* Add_0(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 2;

            ptr_of_this_method = __esp - 1;
            System.Int32 @offset = ptr_of_this_method->Value;

            ptr_of_this_method = __esp - 2;
            System.UIntPtr @pointer = (System.UIntPtr)StackObject.ToObject(ptr_of_this_method, __domain, __mStack);


            var result_of_this_method = System.UIntPtr.Add(@pointer, @offset);

            return ILIntepreter.PushObject(__ret, __mStack, result_of_this_method);
        }
#endif

#if ENABLE_NEO_MODE
        static void op_Inequality_1_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            System.UIntPtr @value1 = IntPtr.Size == 8 ? (System.UIntPtr)ILIntepreter.ReadNeoUInt64(__frameBase, ref __curPrim) : (System.UIntPtr)ILIntepreter.ReadNeoUInt32(__frameBase, ref __curPrim);
            System.UIntPtr @value2 = IntPtr.Size == 8 ? (System.UIntPtr)ILIntepreter.ReadNeoUInt64(__frameBase, ref __curPrim) : (System.UIntPtr)ILIntepreter.ReadNeoUInt32(__frameBase, ref __curPrim);
            var result_of_this_method = @value1 != @value2;
            if (__retDst != null) *(int*)__retDst = result_of_this_method ? 1 : 0;
        }
#else
        static StackObject* op_Inequality_1(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 2;

            ptr_of_this_method = __esp - 1;
            System.UIntPtr @value2 = (System.UIntPtr)StackObject.ToObject(ptr_of_this_method, __domain, __mStack);

            ptr_of_this_method = __esp - 2;
            System.UIntPtr @value1 = (System.UIntPtr)StackObject.ToObject(ptr_of_this_method, __domain, __mStack);


            var result_of_this_method = value1 != value2;

            __ret->ObjectType = ObjectTypes.Integer;
            __ret->Value = result_of_this_method ? 1 : 0;
            return __ret + 1;
        }
#endif


        static object get_Zero_0(ref object o)
        {
            return System.UIntPtr.Zero;
        }

        static StackObject* CopyToStack_Zero_0(ref object o, ILIntepreter __intp, StackObject* __ret, AutoList __mStack)
        {
            var result_of_this_method = System.UIntPtr.Zero;
            return ILIntepreter.PushObject(__ret, __mStack, result_of_this_method);
        }



    }
}
