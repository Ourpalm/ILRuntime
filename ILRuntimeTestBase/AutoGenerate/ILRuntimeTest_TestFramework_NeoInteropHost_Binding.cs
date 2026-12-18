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
    unsafe class ILRuntimeTest_TestFramework_NeoInteropHost_Binding
    {
        public static void Register(ILRuntime.Runtime.Enviorment.AppDomain app)
        {
            BindingFlags flag = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            MethodBase method;
            Type[] args;
            Type type = typeof(ILRuntimeTest.TestFramework.NeoInteropHost);
            args = new Type[]{typeof(System.Object), typeof(System.Type).MakeByRefType(), typeof(System.Action).MakeByRefType(), typeof(ILRuntimeTest.TestFramework.TestClass2).MakeByRefType()};
            method = type.GetMethod("Bound", flag, null, args, null);
            app.RegisterCLRMethodRedirection(method, Bound_0);
            args = new Type[]{typeof(ILRuntimeTest.TestFramework.InteropByte), typeof(ILRuntimeTest.TestFramework.InteropByte), typeof(ILRuntimeTest.TestFramework.InteropShort), typeof(ILRuntimeTest.TestFramework.InteropShort), typeof(ILRuntimeTest.TestFramework.InteropLong), typeof(System.Int32)};
            method = type.GetMethod("EnumSlots", flag, null, args, null);
            app.RegisterCLRMethodRedirection(method, EnumSlots_1);


        }


#if ENABLE_NEO_MODE
        static void Bound_0(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            System.Object @boxed = ILIntepreter.ReadNeoCLRReference<System.Object>(__frameBase, ref __curPrim, __mStack);
            int __refOffset2 = (__curPrim + 7) & ~7;
            __curPrim = __refOffset2 + 8;
            System.Type @byRef = __intp.ReadRef<System.Type>(__frameBase + __refOffset2, __mStack);
            int __refOffset3 = (__curPrim + 7) & ~7;
            __curPrim = __refOffset3 + 8;
            System.Action @callback = __intp.ReadRef<System.Action>(__frameBase + __refOffset3, __mStack);
            int __refOffset4 = (__curPrim + 7) & ~7;
            __curPrim = __refOffset4 + 8;
            ILRuntimeTest.TestFramework.TestClass2 @instance = __intp.ReadRef<ILRuntimeTest.TestFramework.TestClass2>(__frameBase + __refOffset4, __mStack);
            try
            {
            ILRuntimeTest.TestFramework.NeoInteropHost.Bound(@boxed, ref @byRef, ref @callback, ref @instance);
            }
            finally
            {
                __intp.WriteRef(__frameBase + __refOffset2, __mStack, @byRef);
                __intp.WriteRef(__frameBase + __refOffset3, __mStack, @callback);
                __intp.WriteRef(__frameBase + __refOffset4, __mStack, @instance);
            }
        }
#else
        static StackObject* Bound_0(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 4;

            ptr_of_this_method = __esp - 1;
            ILRuntimeTest.TestFramework.TestClass2 @instance = (ILRuntimeTest.TestFramework.TestClass2)typeof(ILRuntimeTest.TestFramework.TestClass2).CheckCLRTypes(__intp.RetriveObject(ptr_of_this_method, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);

            ptr_of_this_method = __esp - 2;
            System.Action @callback = (System.Action)typeof(System.Action).CheckCLRTypes(__intp.RetriveObject(ptr_of_this_method, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)8);

            ptr_of_this_method = __esp - 3;
            System.Type @byRef = (System.Type)typeof(System.Type).CheckCLRTypes(__intp.RetriveObject(ptr_of_this_method, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);

            ptr_of_this_method = __esp - 4;
            System.Object @boxed = (System.Object)typeof(System.Object).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);


            ILRuntimeTest.TestFramework.NeoInteropHost.Bound(@boxed, ref @byRef, ref @callback, ref @instance);

            ptr_of_this_method = __esp - 1;
            switch(ptr_of_this_method->ObjectType)
            {
                case ObjectTypes.StackObjectReference:
                    {
                        var ___dst = ILIntepreter.ResolveReference(ptr_of_this_method);
                        object ___obj = @instance;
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
                            ((ILTypeInstance)___obj)[ptr_of_this_method->ValueLow] = @instance;
                        }
                        else
                        {
                            var ___type = __domain.GetType(___obj.GetType()) as CLRType;
                            ___type.SetFieldValue(ptr_of_this_method->ValueLow, ref ___obj, @instance);
                        }
                    }
                    break;
                case ObjectTypes.StaticFieldReference:
                    {
                        var ___type = __domain.GetType(ptr_of_this_method->Value);
                        if(___type is ILType)
                        {
                            ((ILType)___type).StaticInstance[ptr_of_this_method->ValueLow] = @instance;
                        }
                        else
                        {
                            ((CLRType)___type).SetStaticFieldValue(ptr_of_this_method->ValueLow, @instance);
                        }
                    }
                    break;
                 case ObjectTypes.ArrayReference:
                    {
                        var instance_of_arrayReference = __mStack[ptr_of_this_method->Value] as ILRuntimeTest.TestFramework.TestClass2[];
                        instance_of_arrayReference[ptr_of_this_method->ValueLow] = @instance;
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
                        object ___obj = @callback;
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
                            ((ILTypeInstance)___obj)[ptr_of_this_method->ValueLow] = @callback;
                        }
                        else
                        {
                            var ___type = __domain.GetType(___obj.GetType()) as CLRType;
                            ___type.SetFieldValue(ptr_of_this_method->ValueLow, ref ___obj, @callback);
                        }
                    }
                    break;
                case ObjectTypes.StaticFieldReference:
                    {
                        var ___type = __domain.GetType(ptr_of_this_method->Value);
                        if(___type is ILType)
                        {
                            ((ILType)___type).StaticInstance[ptr_of_this_method->ValueLow] = @callback;
                        }
                        else
                        {
                            ((CLRType)___type).SetStaticFieldValue(ptr_of_this_method->ValueLow, @callback);
                        }
                    }
                    break;
                 case ObjectTypes.ArrayReference:
                    {
                        var instance_of_arrayReference = __mStack[ptr_of_this_method->Value] as System.Action[];
                        instance_of_arrayReference[ptr_of_this_method->ValueLow] = @callback;
                    }
                    break;
            }

            __intp.Free(ptr_of_this_method);
            ptr_of_this_method = __esp - 3;
            switch(ptr_of_this_method->ObjectType)
            {
                case ObjectTypes.StackObjectReference:
                    {
                        var ___dst = ILIntepreter.ResolveReference(ptr_of_this_method);
                        object ___obj = @byRef;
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
                            ((ILTypeInstance)___obj)[ptr_of_this_method->ValueLow] = @byRef;
                        }
                        else
                        {
                            var ___type = __domain.GetType(___obj.GetType()) as CLRType;
                            ___type.SetFieldValue(ptr_of_this_method->ValueLow, ref ___obj, @byRef);
                        }
                    }
                    break;
                case ObjectTypes.StaticFieldReference:
                    {
                        var ___type = __domain.GetType(ptr_of_this_method->Value);
                        if(___type is ILType)
                        {
                            ((ILType)___type).StaticInstance[ptr_of_this_method->ValueLow] = @byRef;
                        }
                        else
                        {
                            ((CLRType)___type).SetStaticFieldValue(ptr_of_this_method->ValueLow, @byRef);
                        }
                    }
                    break;
                 case ObjectTypes.ArrayReference:
                    {
                        var instance_of_arrayReference = __mStack[ptr_of_this_method->Value] as System.Type[];
                        instance_of_arrayReference[ptr_of_this_method->ValueLow] = @byRef;
                    }
                    break;
            }

            __intp.Free(ptr_of_this_method);
            ptr_of_this_method = __esp - 4;
            __intp.Free(ptr_of_this_method);
            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void EnumSlots_1(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestFramework.InteropByte @first = (ILRuntimeTest.TestFramework.InteropByte)ILIntepreter.ReadNeoUInt8(__frameBase, ref __curPrim);
            ILRuntimeTest.TestFramework.InteropByte @second = (ILRuntimeTest.TestFramework.InteropByte)ILIntepreter.ReadNeoUInt8(__frameBase, ref __curPrim);
            ILRuntimeTest.TestFramework.InteropShort @third = (ILRuntimeTest.TestFramework.InteropShort)ILIntepreter.ReadNeoInt16(__frameBase, ref __curPrim);
            ILRuntimeTest.TestFramework.InteropShort @fourth = (ILRuntimeTest.TestFramework.InteropShort)ILIntepreter.ReadNeoInt16(__frameBase, ref __curPrim);
            ILRuntimeTest.TestFramework.InteropLong @wide = (ILRuntimeTest.TestFramework.InteropLong)ILIntepreter.ReadNeoInt64(__frameBase, ref __curPrim);
            System.Int32 @tail = (System.Int32)ILIntepreter.ReadNeoInt32(__frameBase, ref __curPrim);
            var result_of_this_method = ILRuntimeTest.TestFramework.NeoInteropHost.EnumSlots(@first, @second, @third, @fourth, @wide, @tail);
            if (__retDst != null) *(long*)__retDst = (long)result_of_this_method;
        }
#else
        static StackObject* EnumSlots_1(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 6;

            ptr_of_this_method = __esp - 1;
            System.Int32 @tail = ptr_of_this_method->Value;

            ptr_of_this_method = __esp - 2;
            ILRuntimeTest.TestFramework.InteropLong @wide = (ILRuntimeTest.TestFramework.InteropLong)typeof(ILRuntimeTest.TestFramework.InteropLong).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)20);
            __intp.Free(ptr_of_this_method);

            ptr_of_this_method = __esp - 3;
            ILRuntimeTest.TestFramework.InteropShort @fourth = (ILRuntimeTest.TestFramework.InteropShort)typeof(ILRuntimeTest.TestFramework.InteropShort).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)20);
            __intp.Free(ptr_of_this_method);

            ptr_of_this_method = __esp - 4;
            ILRuntimeTest.TestFramework.InteropShort @third = (ILRuntimeTest.TestFramework.InteropShort)typeof(ILRuntimeTest.TestFramework.InteropShort).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)20);
            __intp.Free(ptr_of_this_method);

            ptr_of_this_method = __esp - 5;
            ILRuntimeTest.TestFramework.InteropByte @second = (ILRuntimeTest.TestFramework.InteropByte)typeof(ILRuntimeTest.TestFramework.InteropByte).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)20);
            __intp.Free(ptr_of_this_method);

            ptr_of_this_method = __esp - 6;
            ILRuntimeTest.TestFramework.InteropByte @first = (ILRuntimeTest.TestFramework.InteropByte)typeof(ILRuntimeTest.TestFramework.InteropByte).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)20);
            __intp.Free(ptr_of_this_method);


            var result_of_this_method = ILRuntimeTest.TestFramework.NeoInteropHost.EnumSlots(@first, @second, @third, @fourth, @wide, @tail);

            return ILIntepreter.PushObject(__ret, __mStack, result_of_this_method);
        }
#endif



    }
}
