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
    unsafe class ILRuntimeTest_TestFramework_NeoStep19CLRHost_Binding
    {
        public static void Register(ILRuntime.Runtime.Enviorment.AppDomain app)
        {
            BindingFlags flag = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            MethodBase method;
            Type[] args;
            Type type = typeof(ILRuntimeTest.TestFramework.NeoStep19CLRHost);
            args = new Type[]{typeof(System.Int32)};
            method = type.GetMethod("Record", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, Record_0_Neo);
#else
            app.RegisterCLRMethodRedirection(method, Record_0);
#endif
            args = new Type[]{};
            method = type.GetMethod("Reset", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, Reset_1_Neo);
#else
            app.RegisterCLRMethodRedirection(method, Reset_1);
#endif
            args = new Type[]{};
            method = type.GetMethod("Trace", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, Trace_2_Neo);
#else
            app.RegisterCLRMethodRedirection(method, Trace_2);
#endif
            args = new Type[]{typeof(ILRuntime.Runtime.Enviorment.AppDomain)};
            method = type.GetMethod("CheckDelegateReuse", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, CheckDelegateReuse_3_Neo);
#else
            app.RegisterCLRMethodRedirection(method, CheckDelegateReuse_3);
#endif
            args = new Type[]{typeof(System.Func<System.Int32, System.Int32>), typeof(System.Int32).MakeByRefType(), typeof(System.Int32).MakeByRefType()};
            method = type.GetMethod("CallByRef", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, CallByRef_4_Neo);
#else
            app.RegisterCLRMethodRedirection(method, CallByRef_4);
#endif
            args = new Type[]{typeof(System.Int32)};
            method = type.GetMethod("Fail", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, Fail_5_Neo);
#else
            app.RegisterCLRMethodRedirection(method, Fail_5);
#endif
            args = new Type[]{typeof(ILRuntime.Runtime.Enviorment.AppDomain)};
            method = type.GetMethod("CheckMethodTokens", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, CheckMethodTokens_6_Neo);
#else
            app.RegisterCLRMethodRedirection(method, CheckMethodTokens_6);
#endif


        }


#if ENABLE_NEO_MODE
        static void Record_0_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            System.Int32 @value = (System.Int32)ILIntepreter.ReadNeoInt32(__frameBase, ref __curPrim);
            ILRuntimeTest.TestFramework.NeoStep19CLRHost.Record(@value);
        }
#else
        static StackObject* Record_0(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 1;

            ptr_of_this_method = __esp - 1;
            System.Int32 @value = ptr_of_this_method->Value;


            ILRuntimeTest.TestFramework.NeoStep19CLRHost.Record(@value);

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void Reset_1_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestFramework.NeoStep19CLRHost.Reset();
        }
#else
        static StackObject* Reset_1(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* __ret = __esp - 0;


            ILRuntimeTest.TestFramework.NeoStep19CLRHost.Reset();

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void Trace_2_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            var result_of_this_method = ILRuntimeTest.TestFramework.NeoStep19CLRHost.Trace();
            if (__retDst != null) *(int*)__retDst = (int)result_of_this_method;
        }
#else
        static StackObject* Trace_2(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* __ret = __esp - 0;


            var result_of_this_method = ILRuntimeTest.TestFramework.NeoStep19CLRHost.Trace();

            __ret->ObjectType = ObjectTypes.Integer;
            __ret->Value = result_of_this_method;
            return __ret + 1;
        }
#endif

#if ENABLE_NEO_MODE
        static void CheckDelegateReuse_3_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntime.Runtime.Enviorment.AppDomain @domain = ILIntepreter.ReadNeoCLRReference<ILRuntime.Runtime.Enviorment.AppDomain>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestFramework.NeoStep19CLRHost.CheckDelegateReuse(@domain);
        }
#else
        static StackObject* CheckDelegateReuse_3(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 1;

            ptr_of_this_method = __esp - 1;
            ILRuntime.Runtime.Enviorment.AppDomain @domain = (ILRuntime.Runtime.Enviorment.AppDomain)typeof(ILRuntime.Runtime.Enviorment.AppDomain).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestFramework.NeoStep19CLRHost.CheckDelegateReuse(@domain);

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void CallByRef_4_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            System.Func<System.Int32, System.Int32> @callback = ILIntepreter.ReadNeoCLRReference<System.Func<System.Int32, System.Int32>>(__frameBase, ref __curPrim, __mStack);
            int __refOffset2 = (__curPrim + 7) & ~7;
            __curPrim = __refOffset2 + 8;
            System.Int32 @value = __intp.ReadRef<System.Int32>(__frameBase + __refOffset2, __mStack);
            int __refOffset3 = (__curPrim + 7) & ~7;
            __curPrim = __refOffset3 + 8;
            System.Int32 @result = default(System.Int32);
            try
            {
            ILRuntimeTest.TestFramework.NeoStep19CLRHost.CallByRef(@callback, ref @value, out @result);
            }
            finally
            {
                __intp.WriteRef(__frameBase + __refOffset2, __mStack, @value);
                __intp.WriteRef(__frameBase + __refOffset3, __mStack, @result);
            }
        }
#else
        static StackObject* CallByRef_4(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 3;

            ptr_of_this_method = __esp - 1;
            System.Int32 @result = __intp.RetriveInt32(ptr_of_this_method, __mStack);

            ptr_of_this_method = __esp - 2;
            System.Int32 @value = __intp.RetriveInt32(ptr_of_this_method, __mStack);

            ptr_of_this_method = __esp - 3;
            System.Func<System.Int32, System.Int32> @callback = (System.Func<System.Int32, System.Int32>)typeof(System.Func<System.Int32, System.Int32>).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)8);


            ILRuntimeTest.TestFramework.NeoStep19CLRHost.CallByRef(@callback, ref @value, out @result);

            ptr_of_this_method = __esp - 1;
            switch(ptr_of_this_method->ObjectType)
            {
                case ObjectTypes.StackObjectReference:
                    {
                        var ___dst = ILIntepreter.ResolveReference(ptr_of_this_method);
                        ___dst->ObjectType = ObjectTypes.Integer;
                        ___dst->Value = @result;
                    }
                    break;
                case ObjectTypes.FieldReference:
                    {
                        var ___obj = __mStack[ptr_of_this_method->Value];
                        if(___obj is ILTypeInstance)
                        {
                            ((ILTypeInstance)___obj)[ptr_of_this_method->ValueLow] = @result;
                        }
                        else
                        {
                            var ___type = __domain.GetType(___obj.GetType()) as CLRType;
                            ___type.SetFieldValue(ptr_of_this_method->ValueLow, ref ___obj, @result);
                        }
                    }
                    break;
                case ObjectTypes.StaticFieldReference:
                    {
                        var ___type = __domain.GetType(ptr_of_this_method->Value);
                        if(___type is ILType)
                        {
                            ((ILType)___type).StaticInstance[ptr_of_this_method->ValueLow] = @result;
                        }
                        else
                        {
                            ((CLRType)___type).SetStaticFieldValue(ptr_of_this_method->ValueLow, @result);
                        }
                    }
                    break;
                 case ObjectTypes.ArrayReference:
                    {
                        var instance_of_arrayReference = __mStack[ptr_of_this_method->Value] as System.Int32[];
                        instance_of_arrayReference[ptr_of_this_method->ValueLow] = @result;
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
                        var instance_of_arrayReference = __mStack[ptr_of_this_method->Value] as System.Int32[];
                        instance_of_arrayReference[ptr_of_this_method->ValueLow] = @value;
                    }
                    break;
            }

            __intp.Free(ptr_of_this_method);
            ptr_of_this_method = __esp - 3;
            __intp.Free(ptr_of_this_method);
            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void Fail_5_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            System.Int32 @line = (System.Int32)ILIntepreter.ReadNeoInt32(__frameBase, ref __curPrim);
            ILRuntimeTest.TestFramework.NeoStep19CLRHost.Fail(@line);
        }
#else
        static StackObject* Fail_5(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 1;

            ptr_of_this_method = __esp - 1;
            System.Int32 @line = ptr_of_this_method->Value;


            ILRuntimeTest.TestFramework.NeoStep19CLRHost.Fail(@line);

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void CheckMethodTokens_6_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntime.Runtime.Enviorment.AppDomain @domain = ILIntepreter.ReadNeoCLRReference<ILRuntime.Runtime.Enviorment.AppDomain>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestFramework.NeoStep19CLRHost.CheckMethodTokens(@domain);
        }
#else
        static StackObject* CheckMethodTokens_6(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 1;

            ptr_of_this_method = __esp - 1;
            ILRuntime.Runtime.Enviorment.AppDomain @domain = (ILRuntime.Runtime.Enviorment.AppDomain)typeof(ILRuntime.Runtime.Enviorment.AppDomain).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestFramework.NeoStep19CLRHost.CheckMethodTokens(@domain);

            return __ret;
        }
#endif



    }
}
