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
    unsafe class ILRuntimeTest_TestFramework_NeoStep17CLRHost_Binding
    {
        public static void Register(ILRuntime.Runtime.Enviorment.AppDomain app)
        {
            BindingFlags flag = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            MethodBase method;
            FieldInfo field;
            Type[] args;
            Type type = typeof(ILRuntimeTest.TestFramework.NeoStep17CLRHost);
            args = new Type[]{typeof(System.Int32).MakeByRefType(), typeof(System.String).MakeByRefType()};
            method = type.GetMethod("Change", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, Change_0_Neo);
#else
            app.RegisterCLRMethodRedirection(method, Change_0);
#endif
            args = new Type[]{typeof(ILRuntimeTest.TestFramework.NeoStep17Inner).MakeByRefType()};
            method = type.GetMethod("ChangeStruct", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, ChangeStruct_1_Neo);
#else
            app.RegisterCLRMethodRedirection(method, ChangeStruct_1);
#endif
            args = new Type[]{typeof(System.Byte).MakeByRefType(), typeof(System.Int16).MakeByRefType()};
            method = type.GetMethod("ChangeNarrow", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, ChangeNarrow_2_Neo);
#else
            app.RegisterCLRMethodRedirection(method, ChangeNarrow_2);
#endif
            args = new Type[]{};
            method = type.GetMethod("CheckDanglingReturn", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, CheckDanglingReturn_3_Neo);
#else
            app.RegisterCLRMethodRedirection(method, CheckDanglingReturn_3);
#endif

            field = type.GetField("Value", flag);
            app.RegisterCLRFieldGetter(field, get_Value_0);
            app.RegisterCLRFieldSetter(field, set_Value_0);
            app.RegisterCLRFieldBinding(field, CopyToStack_Value_0, AssignFromStack_Value_0);
            field = type.GetField("Number", flag);
            app.RegisterCLRFieldGetter(field, get_Number_1);
            app.RegisterCLRFieldSetter(field, set_Number_1);
            app.RegisterCLRFieldBinding(field, CopyToStack_Number_1, AssignFromStack_Number_1);
            field = type.GetField("Text", flag);
            app.RegisterCLRFieldGetter(field, get_Text_2);
            app.RegisterCLRFieldSetter(field, set_Text_2);
            app.RegisterCLRFieldBinding(field, CopyToStack_Text_2, AssignFromStack_Text_2);
            field = type.GetField("StaticNumber", flag);
            app.RegisterCLRFieldGetter(field, get_StaticNumber_3);
            app.RegisterCLRFieldSetter(field, set_StaticNumber_3);
            app.RegisterCLRFieldBinding(field, CopyToStack_StaticNumber_3, AssignFromStack_StaticNumber_3);

            args = new Type[]{};
            method = type.GetConstructor(flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, Ctor_0_Neo);
#else
            app.RegisterCLRMethodRedirection(method, Ctor_0);
#endif

        }


#if ENABLE_NEO_MODE
        static void Change_0_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            int __refOffset1 = (__curPrim + 7) & ~7;
            __curPrim = __refOffset1 + 8;
            System.Int32 @number = __intp.ReadRef<System.Int32>(__frameBase + __refOffset1, __mStack);
            int __refOffset2 = (__curPrim + 7) & ~7;
            __curPrim = __refOffset2 + 8;
            System.String @text = default(System.String);
            try
            {
            ILRuntimeTest.TestFramework.NeoStep17CLRHost.Change(ref @number, out @text);
            }
            finally
            {
                __intp.WriteRef(__frameBase + __refOffset1, __mStack, @number);
                __intp.WriteRef(__frameBase + __refOffset2, __mStack, @text);
            }
        }
#else
        static StackObject* Change_0(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 2;

            ptr_of_this_method = __esp - 1;
            System.String @text = (System.String)typeof(System.String).CheckCLRTypes(__intp.RetriveObject(ptr_of_this_method, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);

            ptr_of_this_method = __esp - 2;
            System.Int32 @number = __intp.RetriveInt32(ptr_of_this_method, __mStack);


            ILRuntimeTest.TestFramework.NeoStep17CLRHost.Change(ref @number, out @text);

            ptr_of_this_method = __esp - 1;
            switch(ptr_of_this_method->ObjectType)
            {
                case ObjectTypes.StackObjectReference:
                    {
                        var ___dst = ILIntepreter.ResolveReference(ptr_of_this_method);
                        object ___obj = @text;
                        if (___dst->ObjectType >= ObjectTypes.Object)
                        {
                            if (___obj is CrossBindingAdaptorType)
                                ___obj = ((CrossBindingAdaptorType)___obj).ILInstance;
                            __mStack[___dst->Value] = ___obj;
                        }
                        else
                        {
                            ILIntepreter.UnboxObject(___dst, ___obj, __mStack, __domain);
                        }
                    }
                    break;
                case ObjectTypes.FieldReference:
                    {
                        var ___obj = __mStack[ptr_of_this_method->Value];
                        if(___obj is ILTypeInstance)
                        {
                            ((ILTypeInstance)___obj)[ptr_of_this_method->ValueLow] = @text;
                        }
                        else
                        {
                            var ___type = __domain.GetType(___obj.GetType()) as CLRType;
                            ___type.SetFieldValue(ptr_of_this_method->ValueLow, ref ___obj, @text);
                        }
                    }
                    break;
                case ObjectTypes.StaticFieldReference:
                    {
                        var ___type = __domain.GetType(ptr_of_this_method->Value);
                        if(___type is ILType)
                        {
                            ((ILType)___type).StaticInstance[ptr_of_this_method->ValueLow] = @text;
                        }
                        else
                        {
                            ((CLRType)___type).SetStaticFieldValue(ptr_of_this_method->ValueLow, @text);
                        }
                    }
                    break;
                 case ObjectTypes.ArrayReference:
                    {
                        var instance_of_arrayReference = __mStack[ptr_of_this_method->Value] as System.String[];
                        instance_of_arrayReference[ptr_of_this_method->ValueLow] = @text;
                    }
                    break;
            }

            __intp.Free(ptr_of_this_method);
            ptr_of_this_method = __esp - 2;
            switch(ptr_of_this_method->ObjectType)
            {
                case ObjectTypes.StackObjectReference:
                    {
                        var ___dst = ILIntepreter.ResolveReference(ptr_of_this_method);
                        ___dst->ObjectType = ObjectTypes.Integer;
                        ___dst->Value = @number;
                    }
                    break;
                case ObjectTypes.FieldReference:
                    {
                        var ___obj = __mStack[ptr_of_this_method->Value];
                        if(___obj is ILTypeInstance)
                        {
                            ((ILTypeInstance)___obj)[ptr_of_this_method->ValueLow] = @number;
                        }
                        else
                        {
                            var ___type = __domain.GetType(___obj.GetType()) as CLRType;
                            ___type.SetFieldValue(ptr_of_this_method->ValueLow, ref ___obj, @number);
                        }
                    }
                    break;
                case ObjectTypes.StaticFieldReference:
                    {
                        var ___type = __domain.GetType(ptr_of_this_method->Value);
                        if(___type is ILType)
                        {
                            ((ILType)___type).StaticInstance[ptr_of_this_method->ValueLow] = @number;
                        }
                        else
                        {
                            ((CLRType)___type).SetStaticFieldValue(ptr_of_this_method->ValueLow, @number);
                        }
                    }
                    break;
                 case ObjectTypes.ArrayReference:
                    {
                        var instance_of_arrayReference = __mStack[ptr_of_this_method->Value] as System.Int32[];
                        instance_of_arrayReference[ptr_of_this_method->ValueLow] = @number;
                    }
                    break;
            }

            __intp.Free(ptr_of_this_method);
            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void ChangeStruct_1_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            int __refOffset1 = (__curPrim + 7) & ~7;
            __curPrim = __refOffset1 + 8;
            ILRuntimeTest.TestFramework.NeoStep17Inner @value = __intp.ReadRef<ILRuntimeTest.TestFramework.NeoStep17Inner>(__frameBase + __refOffset1, __mStack);
            try
            {
            ILRuntimeTest.TestFramework.NeoStep17CLRHost.ChangeStruct(ref @value);
            }
            finally
            {
                __intp.WriteRef(__frameBase + __refOffset1, __mStack, @value);
            }
        }
#else
        static StackObject* ChangeStruct_1(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 1;

            ptr_of_this_method = __esp - 1;
            ILRuntimeTest.TestFramework.NeoStep17Inner @value = (ILRuntimeTest.TestFramework.NeoStep17Inner)typeof(ILRuntimeTest.TestFramework.NeoStep17Inner).CheckCLRTypes(__intp.RetriveObject(ptr_of_this_method, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)16);


            ILRuntimeTest.TestFramework.NeoStep17CLRHost.ChangeStruct(ref @value);

            ptr_of_this_method = __esp - 1;
            switch(ptr_of_this_method->ObjectType)
            {
                case ObjectTypes.StackObjectReference:
                    {
                        var ___dst = ILIntepreter.ResolveReference(ptr_of_this_method);
                        object ___obj = @value;
                        if (___dst->ObjectType >= ObjectTypes.Object)
                        {
                            if (___obj is CrossBindingAdaptorType)
                                ___obj = ((CrossBindingAdaptorType)___obj).ILInstance;
                            __mStack[___dst->Value] = ___obj;
                        }
                        else
                        {
                            ILIntepreter.UnboxObject(___dst, ___obj, __mStack, __domain);
                        }
                    }
                    break;
                case ObjectTypes.FieldReference:
                    {
                        var ___obj = __mStack[ptr_of_this_method->Value];
                        if(___obj is ILTypeInstance)
                        {
                            ((ILTypeInstance)___obj)[ptr_of_this_method->ValueLow] = @value;
                        }
                        else
                        {
                            var ___type = __domain.GetType(___obj.GetType()) as CLRType;
                            ___type.SetFieldValue(ptr_of_this_method->ValueLow, ref ___obj, @value);
                        }
                    }
                    break;
                case ObjectTypes.StaticFieldReference:
                    {
                        var ___type = __domain.GetType(ptr_of_this_method->Value);
                        if(___type is ILType)
                        {
                            ((ILType)___type).StaticInstance[ptr_of_this_method->ValueLow] = @value;
                        }
                        else
                        {
                            ((CLRType)___type).SetStaticFieldValue(ptr_of_this_method->ValueLow, @value);
                        }
                    }
                    break;
                 case ObjectTypes.ArrayReference:
                    {
                        var instance_of_arrayReference = __mStack[ptr_of_this_method->Value] as ILRuntimeTest.TestFramework.NeoStep17Inner[];
                        instance_of_arrayReference[ptr_of_this_method->ValueLow] = @value;
                    }
                    break;
            }

            __intp.Free(ptr_of_this_method);
            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void ChangeNarrow_2_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            int __refOffset1 = (__curPrim + 7) & ~7;
            __curPrim = __refOffset1 + 8;
            System.Byte @value = __intp.ReadRef<System.Byte>(__frameBase + __refOffset1, __mStack);
            int __refOffset2 = (__curPrim + 7) & ~7;
            __curPrim = __refOffset2 + 8;
            System.Int16 @other = __intp.ReadRef<System.Int16>(__frameBase + __refOffset2, __mStack);
            try
            {
            ILRuntimeTest.TestFramework.NeoStep17CLRHost.ChangeNarrow(ref @value, ref @other);
            }
            finally
            {
                __intp.WriteRef(__frameBase + __refOffset1, __mStack, @value);
                __intp.WriteRef(__frameBase + __refOffset2, __mStack, @other);
            }
        }
#else
        static StackObject* ChangeNarrow_2(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 2;

            ptr_of_this_method = __esp - 1;
            System.Int16 @other = (System.Int16)__intp.RetriveInt32(ptr_of_this_method, __mStack);

            ptr_of_this_method = __esp - 2;
            System.Byte @value = (System.Byte)__intp.RetriveInt32(ptr_of_this_method, __mStack);


            ILRuntimeTest.TestFramework.NeoStep17CLRHost.ChangeNarrow(ref @value, ref @other);

            ptr_of_this_method = __esp - 1;
            switch(ptr_of_this_method->ObjectType)
            {
                case ObjectTypes.StackObjectReference:
                    {
                        var ___dst = ILIntepreter.ResolveReference(ptr_of_this_method);
                        ___dst->ObjectType = ObjectTypes.Integer;
                        ___dst->Value = @other;
                    }
                    break;
                case ObjectTypes.FieldReference:
                    {
                        var ___obj = __mStack[ptr_of_this_method->Value];
                        if(___obj is ILTypeInstance)
                        {
                            ((ILTypeInstance)___obj)[ptr_of_this_method->ValueLow] = @other;
                        }
                        else
                        {
                            var ___type = __domain.GetType(___obj.GetType()) as CLRType;
                            ___type.SetFieldValue(ptr_of_this_method->ValueLow, ref ___obj, @other);
                        }
                    }
                    break;
                case ObjectTypes.StaticFieldReference:
                    {
                        var ___type = __domain.GetType(ptr_of_this_method->Value);
                        if(___type is ILType)
                        {
                            ((ILType)___type).StaticInstance[ptr_of_this_method->ValueLow] = @other;
                        }
                        else
                        {
                            ((CLRType)___type).SetStaticFieldValue(ptr_of_this_method->ValueLow, @other);
                        }
                    }
                    break;
                 case ObjectTypes.ArrayReference:
                    {
                        var instance_of_arrayReference = __mStack[ptr_of_this_method->Value] as System.Int16[];
                        instance_of_arrayReference[ptr_of_this_method->ValueLow] = @other;
                    }
                    break;
            }

            __intp.Free(ptr_of_this_method);
            ptr_of_this_method = __esp - 2;
            switch(ptr_of_this_method->ObjectType)
            {
                case ObjectTypes.StackObjectReference:
                    {
                        var ___dst = ILIntepreter.ResolveReference(ptr_of_this_method);
                        ___dst->ObjectType = ObjectTypes.Integer;
                        ___dst->Value = @value;
                    }
                    break;
                case ObjectTypes.FieldReference:
                    {
                        var ___obj = __mStack[ptr_of_this_method->Value];
                        if(___obj is ILTypeInstance)
                        {
                            ((ILTypeInstance)___obj)[ptr_of_this_method->ValueLow] = @value;
                        }
                        else
                        {
                            var ___type = __domain.GetType(___obj.GetType()) as CLRType;
                            ___type.SetFieldValue(ptr_of_this_method->ValueLow, ref ___obj, @value);
                        }
                    }
                    break;
                case ObjectTypes.StaticFieldReference:
                    {
                        var ___type = __domain.GetType(ptr_of_this_method->Value);
                        if(___type is ILType)
                        {
                            ((ILType)___type).StaticInstance[ptr_of_this_method->ValueLow] = @value;
                        }
                        else
                        {
                            ((CLRType)___type).SetStaticFieldValue(ptr_of_this_method->ValueLow, @value);
                        }
                    }
                    break;
                 case ObjectTypes.ArrayReference:
                    {
                        var instance_of_arrayReference = __mStack[ptr_of_this_method->Value] as System.Byte[];
                        instance_of_arrayReference[ptr_of_this_method->ValueLow] = @value;
                    }
                    break;
            }

            __intp.Free(ptr_of_this_method);
            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void CheckDanglingReturn_3_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestFramework.NeoStep17CLRHost.CheckDanglingReturn();
        }
#else
        static StackObject* CheckDanglingReturn_3(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* __ret = __esp - 0;


            ILRuntimeTest.TestFramework.NeoStep17CLRHost.CheckDanglingReturn();

            return __ret;
        }
#endif


        static object get_Value_0(ref object o)
        {
            return ((ILRuntimeTest.TestFramework.NeoStep17CLRHost)o).Value;
        }

        static StackObject* CopyToStack_Value_0(ref object o, ILIntepreter __intp, StackObject* __ret, AutoList __mStack)
        {
            var result_of_this_method = ((ILRuntimeTest.TestFramework.NeoStep17CLRHost)o).Value;
            return ILIntepreter.PushObject(__ret, __mStack, result_of_this_method);
        }

        static void set_Value_0(ref object o, object v)
        {
            ((ILRuntimeTest.TestFramework.NeoStep17CLRHost)o).Value = (ILRuntimeTest.TestFramework.NeoStep17Outer)v;
        }

        static StackObject* AssignFromStack_Value_0(ref object o, ILIntepreter __intp, StackObject* ptr_of_this_method, AutoList __mStack)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            ILRuntimeTest.TestFramework.NeoStep17Outer @Value = (ILRuntimeTest.TestFramework.NeoStep17Outer)typeof(ILRuntimeTest.TestFramework.NeoStep17Outer).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)16);
            ((ILRuntimeTest.TestFramework.NeoStep17CLRHost)o).Value = @Value;
            return ptr_of_this_method;
        }

        static object get_Number_1(ref object o)
        {
            return ((ILRuntimeTest.TestFramework.NeoStep17CLRHost)o).Number;
        }

        static StackObject* CopyToStack_Number_1(ref object o, ILIntepreter __intp, StackObject* __ret, AutoList __mStack)
        {
            var result_of_this_method = ((ILRuntimeTest.TestFramework.NeoStep17CLRHost)o).Number;
            __ret->ObjectType = ObjectTypes.Integer;
            __ret->Value = result_of_this_method;
            return __ret + 1;
        }

        static void set_Number_1(ref object o, object v)
        {
            ((ILRuntimeTest.TestFramework.NeoStep17CLRHost)o).Number = (System.Int32)v;
        }

        static StackObject* AssignFromStack_Number_1(ref object o, ILIntepreter __intp, StackObject* ptr_of_this_method, AutoList __mStack)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            System.Int32 @Number = ptr_of_this_method->Value;
            ((ILRuntimeTest.TestFramework.NeoStep17CLRHost)o).Number = @Number;
            return ptr_of_this_method;
        }

        static object get_Text_2(ref object o)
        {
            return ((ILRuntimeTest.TestFramework.NeoStep17CLRHost)o).Text;
        }

        static StackObject* CopyToStack_Text_2(ref object o, ILIntepreter __intp, StackObject* __ret, AutoList __mStack)
        {
            var result_of_this_method = ((ILRuntimeTest.TestFramework.NeoStep17CLRHost)o).Text;
            return ILIntepreter.PushObject(__ret, __mStack, result_of_this_method);
        }

        static void set_Text_2(ref object o, object v)
        {
            ((ILRuntimeTest.TestFramework.NeoStep17CLRHost)o).Text = (System.String)v;
        }

        static StackObject* AssignFromStack_Text_2(ref object o, ILIntepreter __intp, StackObject* ptr_of_this_method, AutoList __mStack)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            System.String @Text = (System.String)typeof(System.String).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            ((ILRuntimeTest.TestFramework.NeoStep17CLRHost)o).Text = @Text;
            return ptr_of_this_method;
        }

        static object get_StaticNumber_3(ref object o)
        {
            return ILRuntimeTest.TestFramework.NeoStep17CLRHost.StaticNumber;
        }

        static StackObject* CopyToStack_StaticNumber_3(ref object o, ILIntepreter __intp, StackObject* __ret, AutoList __mStack)
        {
            var result_of_this_method = ILRuntimeTest.TestFramework.NeoStep17CLRHost.StaticNumber;
            __ret->ObjectType = ObjectTypes.Integer;
            __ret->Value = result_of_this_method;
            return __ret + 1;
        }

        static void set_StaticNumber_3(ref object o, object v)
        {
            ILRuntimeTest.TestFramework.NeoStep17CLRHost.StaticNumber = (System.Int32)v;
        }

        static StackObject* AssignFromStack_StaticNumber_3(ref object o, ILIntepreter __intp, StackObject* ptr_of_this_method, AutoList __mStack)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            System.Int32 @StaticNumber = ptr_of_this_method->Value;
            ILRuntimeTest.TestFramework.NeoStep17CLRHost.StaticNumber = @StaticNumber;
            return ptr_of_this_method;
        }


#if ENABLE_NEO_MODE
        static void Ctor_0_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = isNewObj ? 4 : 0;
            ILRuntimeTest.TestFramework.NeoStep17CLRHost result_of_this_method = new ILRuntimeTest.TestFramework.NeoStep17CLRHost();
            if (__retDst != null) ILIntepreter.WriteNeoCLRReference(__retDst, __mStack, __retRefBase, result_of_this_method);
        }
#else
        static StackObject* Ctor_0(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* __ret = __esp - 0;

            if(!isNewObj)
            {
                StackObject* ptr_of_this_method = __esp - 1;
                ILRuntimeTest.TestFramework.NeoStep17CLRHost __this = (ILRuntimeTest.TestFramework.NeoStep17CLRHost)typeof(ILRuntimeTest.TestFramework.NeoStep17CLRHost).CheckCLRTypes(__intp.RetriveObject(ptr_of_this_method, __mStack));
                __intp.Free(ptr_of_this_method);
                if(__this is CrossBindingAdaptorType)
                    return __esp - 1;
            }
            var result_of_this_method = new ILRuntimeTest.TestFramework.NeoStep17CLRHost();

            return ILIntepreter.PushObject(__ret, __mStack, result_of_this_method);
        }
#endif


    }
}
