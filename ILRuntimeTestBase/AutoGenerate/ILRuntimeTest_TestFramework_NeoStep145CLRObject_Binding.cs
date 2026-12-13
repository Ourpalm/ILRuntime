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
    unsafe class ILRuntimeTest_TestFramework_NeoStep145CLRObject_Binding
    {
        public static void Register(ILRuntime.Runtime.Enviorment.AppDomain app)
        {
            BindingFlags flag = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            MethodBase method;
            Type[] args;
            Type type = typeof(ILRuntimeTest.TestFramework.NeoStep145CLRObject);
            args = new Type[]{};
            method = type.GetMethod("get_Small", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, get_Small_0_Neo);
#else
            app.RegisterCLRMethodRedirection(method, get_Small_0);
#endif
            args = new Type[]{};
            method = type.GetMethod("get_Wide", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, get_Wide_1_Neo);
#else
            app.RegisterCLRMethodRedirection(method, get_Wide_1);
#endif
            args = new Type[]{};
            method = type.GetMethod("get_Narrow", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, get_Narrow_2_Neo);
#else
            app.RegisterCLRMethodRedirection(method, get_Narrow_2);
#endif
            args = new Type[]{};
            method = type.GetMethod("get_Real", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, get_Real_3_Neo);
#else
            app.RegisterCLRMethodRedirection(method, get_Real_3);
#endif
            args = new Type[]{};
            method = type.GetMethod("get_Text", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, get_Text_4_Neo);
#else
            app.RegisterCLRMethodRedirection(method, get_Text_4);
#endif
            args = new Type[]{};
            method = type.GetMethod("get_Reference", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, get_Reference_5_Neo);
#else
            app.RegisterCLRMethodRedirection(method, get_Reference_5);
#endif
            args = new Type[]{};
            method = type.GetMethod("get_Flag", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, get_Flag_6_Neo);
#else
            app.RegisterCLRMethodRedirection(method, get_Flag_6);
#endif
            args = new Type[]{};
            method = type.GetMethod("get_Character", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, get_Character_7_Neo);
#else
            app.RegisterCLRMethodRedirection(method, get_Character_7);
#endif

            args = new Type[]{typeof(System.Byte), typeof(System.Int64), typeof(System.Int16), typeof(System.Double), typeof(System.String), typeof(System.Object), typeof(System.Boolean), typeof(System.Char)};
            method = type.GetConstructor(flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, Ctor_0_Neo);
#else
            app.RegisterCLRMethodRedirection(method, Ctor_0);
#endif
            args = new Type[]{typeof(System.Int32), typeof(System.Exception)};
            method = type.GetConstructor(flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, Ctor_1_Neo);
#else
            app.RegisterCLRMethodRedirection(method, Ctor_1);
#endif

        }


#if ENABLE_NEO_MODE
        static void get_Small_0_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestFramework.NeoStep145CLRObject instance_of_this_method = ILIntepreter.ReadNeoCLRReference<ILRuntimeTest.TestFramework.NeoStep145CLRObject>(__frameBase, ref __curPrim, __mStack);
            var result_of_this_method = instance_of_this_method.Small;
            if (__retDst != null) *(int*)__retDst = (byte)result_of_this_method;
        }
#else
        static StackObject* get_Small_0(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 1;

            ptr_of_this_method = __esp - 1;
            ILRuntimeTest.TestFramework.NeoStep145CLRObject instance_of_this_method = (ILRuntimeTest.TestFramework.NeoStep145CLRObject)typeof(ILRuntimeTest.TestFramework.NeoStep145CLRObject).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);

            var result_of_this_method = instance_of_this_method.Small;

            __ret->ObjectType = ObjectTypes.Integer;
            __ret->Value = result_of_this_method;
            return __ret + 1;
        }
#endif

#if ENABLE_NEO_MODE
        static void get_Wide_1_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestFramework.NeoStep145CLRObject instance_of_this_method = ILIntepreter.ReadNeoCLRReference<ILRuntimeTest.TestFramework.NeoStep145CLRObject>(__frameBase, ref __curPrim, __mStack);
            var result_of_this_method = instance_of_this_method.Wide;
            if (__retDst != null) *(long*)__retDst = (long)result_of_this_method;
        }
#else
        static StackObject* get_Wide_1(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 1;

            ptr_of_this_method = __esp - 1;
            ILRuntimeTest.TestFramework.NeoStep145CLRObject instance_of_this_method = (ILRuntimeTest.TestFramework.NeoStep145CLRObject)typeof(ILRuntimeTest.TestFramework.NeoStep145CLRObject).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);

            var result_of_this_method = instance_of_this_method.Wide;

            __ret->ObjectType = ObjectTypes.Long;
            *(long*)&__ret->Value = result_of_this_method;
            return __ret + 1;
        }
#endif

#if ENABLE_NEO_MODE
        static void get_Narrow_2_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestFramework.NeoStep145CLRObject instance_of_this_method = ILIntepreter.ReadNeoCLRReference<ILRuntimeTest.TestFramework.NeoStep145CLRObject>(__frameBase, ref __curPrim, __mStack);
            var result_of_this_method = instance_of_this_method.Narrow;
            if (__retDst != null) *(int*)__retDst = (short)result_of_this_method;
        }
#else
        static StackObject* get_Narrow_2(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 1;

            ptr_of_this_method = __esp - 1;
            ILRuntimeTest.TestFramework.NeoStep145CLRObject instance_of_this_method = (ILRuntimeTest.TestFramework.NeoStep145CLRObject)typeof(ILRuntimeTest.TestFramework.NeoStep145CLRObject).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);

            var result_of_this_method = instance_of_this_method.Narrow;

            __ret->ObjectType = ObjectTypes.Integer;
            __ret->Value = result_of_this_method;
            return __ret + 1;
        }
#endif

#if ENABLE_NEO_MODE
        static void get_Real_3_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestFramework.NeoStep145CLRObject instance_of_this_method = ILIntepreter.ReadNeoCLRReference<ILRuntimeTest.TestFramework.NeoStep145CLRObject>(__frameBase, ref __curPrim, __mStack);
            var result_of_this_method = instance_of_this_method.Real;
            if (__retDst != null) *(double*)__retDst = (double)result_of_this_method;
        }
#else
        static StackObject* get_Real_3(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 1;

            ptr_of_this_method = __esp - 1;
            ILRuntimeTest.TestFramework.NeoStep145CLRObject instance_of_this_method = (ILRuntimeTest.TestFramework.NeoStep145CLRObject)typeof(ILRuntimeTest.TestFramework.NeoStep145CLRObject).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);

            var result_of_this_method = instance_of_this_method.Real;

            __ret->ObjectType = ObjectTypes.Double;
            *(double*)&__ret->Value = result_of_this_method;
            return __ret + 1;
        }
#endif

#if ENABLE_NEO_MODE
        static void get_Text_4_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestFramework.NeoStep145CLRObject instance_of_this_method = ILIntepreter.ReadNeoCLRReference<ILRuntimeTest.TestFramework.NeoStep145CLRObject>(__frameBase, ref __curPrim, __mStack);
            var result_of_this_method = instance_of_this_method.Text;
            if (__retDst != null) ILIntepreter.WriteNeoCLRReference(__retDst, __mStack, __retRefBase, result_of_this_method);
        }
#else
        static StackObject* get_Text_4(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 1;

            ptr_of_this_method = __esp - 1;
            ILRuntimeTest.TestFramework.NeoStep145CLRObject instance_of_this_method = (ILRuntimeTest.TestFramework.NeoStep145CLRObject)typeof(ILRuntimeTest.TestFramework.NeoStep145CLRObject).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);

            var result_of_this_method = instance_of_this_method.Text;

            return ILIntepreter.PushObject(__ret, __mStack, result_of_this_method);
        }
#endif

#if ENABLE_NEO_MODE
        static void get_Reference_5_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestFramework.NeoStep145CLRObject instance_of_this_method = ILIntepreter.ReadNeoCLRReference<ILRuntimeTest.TestFramework.NeoStep145CLRObject>(__frameBase, ref __curPrim, __mStack);
            var result_of_this_method = instance_of_this_method.Reference;
            if (__retDst != null) ILIntepreter.WriteNeoCLRReference(__retDst, __mStack, __retRefBase, result_of_this_method);
        }
#else
        static StackObject* get_Reference_5(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 1;

            ptr_of_this_method = __esp - 1;
            ILRuntimeTest.TestFramework.NeoStep145CLRObject instance_of_this_method = (ILRuntimeTest.TestFramework.NeoStep145CLRObject)typeof(ILRuntimeTest.TestFramework.NeoStep145CLRObject).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);

            var result_of_this_method = instance_of_this_method.Reference;

            object obj_result_of_this_method = result_of_this_method;
            if(obj_result_of_this_method is CrossBindingAdaptorType)
            {    
                return ILIntepreter.PushObject(__ret, __mStack, ((CrossBindingAdaptorType)obj_result_of_this_method).ILInstance, true);
            }
            return ILIntepreter.PushObject(__ret, __mStack, result_of_this_method, true);
        }
#endif

#if ENABLE_NEO_MODE
        static void get_Flag_6_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestFramework.NeoStep145CLRObject instance_of_this_method = ILIntepreter.ReadNeoCLRReference<ILRuntimeTest.TestFramework.NeoStep145CLRObject>(__frameBase, ref __curPrim, __mStack);
            var result_of_this_method = instance_of_this_method.Flag;
            if (__retDst != null) *(int*)__retDst = result_of_this_method ? 1 : 0;
        }
#else
        static StackObject* get_Flag_6(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 1;

            ptr_of_this_method = __esp - 1;
            ILRuntimeTest.TestFramework.NeoStep145CLRObject instance_of_this_method = (ILRuntimeTest.TestFramework.NeoStep145CLRObject)typeof(ILRuntimeTest.TestFramework.NeoStep145CLRObject).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);

            var result_of_this_method = instance_of_this_method.Flag;

            __ret->ObjectType = ObjectTypes.Integer;
            __ret->Value = result_of_this_method ? 1 : 0;
            return __ret + 1;
        }
#endif

#if ENABLE_NEO_MODE
        static void get_Character_7_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestFramework.NeoStep145CLRObject instance_of_this_method = ILIntepreter.ReadNeoCLRReference<ILRuntimeTest.TestFramework.NeoStep145CLRObject>(__frameBase, ref __curPrim, __mStack);
            var result_of_this_method = instance_of_this_method.Character;
            if (__retDst != null) *(int*)__retDst = (char)result_of_this_method;
        }
#else
        static StackObject* get_Character_7(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 1;

            ptr_of_this_method = __esp - 1;
            ILRuntimeTest.TestFramework.NeoStep145CLRObject instance_of_this_method = (ILRuntimeTest.TestFramework.NeoStep145CLRObject)typeof(ILRuntimeTest.TestFramework.NeoStep145CLRObject).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);

            var result_of_this_method = instance_of_this_method.Character;

            __ret->ObjectType = ObjectTypes.Integer;
            __ret->Value = (int)result_of_this_method;
            return __ret + 1;
        }
#endif


#if ENABLE_NEO_MODE
        static void Ctor_0_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = isNewObj ? 4 : 0;
            System.Byte @small = ILIntepreter.ReadNeoUInt8(__frameBase, ref __curPrim);
            System.Int64 @wide = ILIntepreter.ReadNeoInt64(__frameBase, ref __curPrim);
            System.Int16 @narrow = ILIntepreter.ReadNeoInt16(__frameBase, ref __curPrim);
            System.Double @real = ILIntepreter.ReadNeoDouble(__frameBase, ref __curPrim);
            System.String @text = ILIntepreter.ReadNeoCLRReference<System.String>(__frameBase, ref __curPrim, __mStack);
            System.Object @reference = ILIntepreter.ReadNeoCLRReference<System.Object>(__frameBase, ref __curPrim, __mStack);
            System.Boolean @flag = ILIntepreter.ReadNeoBoolean(__frameBase, ref __curPrim);
            System.Char @character = ILIntepreter.ReadNeoChar(__frameBase, ref __curPrim);
            ILRuntimeTest.TestFramework.NeoStep145CLRObject result_of_this_method = new ILRuntimeTest.TestFramework.NeoStep145CLRObject(@small, @wide, @narrow, @real, @text, @reference, @flag, @character);
            if (__retDst != null) ILIntepreter.WriteNeoCLRReference(__retDst, __mStack, __retRefBase, result_of_this_method);
        }
#else
        static StackObject* Ctor_0(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 8;
            ptr_of_this_method = __esp - 1;
            System.Char @character = (char)ptr_of_this_method->Value;

            ptr_of_this_method = __esp - 2;
            System.Boolean @flag = ptr_of_this_method->Value == 1;

            ptr_of_this_method = __esp - 3;
            System.Object @reference = (System.Object)typeof(System.Object).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);

            ptr_of_this_method = __esp - 4;
            System.String @text = (System.String)typeof(System.String).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);

            ptr_of_this_method = __esp - 5;
            System.Double @real = *(double*)&ptr_of_this_method->Value;

            ptr_of_this_method = __esp - 6;
            System.Int16 @narrow = (short)ptr_of_this_method->Value;

            ptr_of_this_method = __esp - 7;
            System.Int64 @wide = *(long*)&ptr_of_this_method->Value;

            ptr_of_this_method = __esp - 8;
            System.Byte @small = (byte)ptr_of_this_method->Value;


            if(!isNewObj)
            {
                ptr_of_this_method = __esp - 9;
                ILRuntimeTest.TestFramework.NeoStep145CLRObject __this = (ILRuntimeTest.TestFramework.NeoStep145CLRObject)typeof(ILRuntimeTest.TestFramework.NeoStep145CLRObject).CheckCLRTypes(__intp.RetriveObject(ptr_of_this_method, __mStack));
                __intp.Free(ptr_of_this_method);
                if(__this is CrossBindingAdaptorType)
                    return __esp - 9;
            }
            var result_of_this_method = new ILRuntimeTest.TestFramework.NeoStep145CLRObject(@small, @wide, @narrow, @real, @text, @reference, @flag, @character);

            return ILIntepreter.PushObject(__ret, __mStack, result_of_this_method);
        }
#endif

#if ENABLE_NEO_MODE
        static void Ctor_1_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = isNewObj ? 4 : 0;
            System.Int32 @fail = (System.Int32)ILIntepreter.ReadNeoInt32(__frameBase, ref __curPrim);
            System.Exception @exception = ILIntepreter.ReadNeoCLRReference<System.Exception>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestFramework.NeoStep145CLRObject result_of_this_method = new ILRuntimeTest.TestFramework.NeoStep145CLRObject(@fail, @exception);
            if (__retDst != null) ILIntepreter.WriteNeoCLRReference(__retDst, __mStack, __retRefBase, result_of_this_method);
        }
#else
        static StackObject* Ctor_1(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 2;
            ptr_of_this_method = __esp - 1;
            System.Exception @exception = (System.Exception)typeof(System.Exception).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);

            ptr_of_this_method = __esp - 2;
            System.Int32 @fail = ptr_of_this_method->Value;


            if(!isNewObj)
            {
                ptr_of_this_method = __esp - 3;
                ILRuntimeTest.TestFramework.NeoStep145CLRObject __this = (ILRuntimeTest.TestFramework.NeoStep145CLRObject)typeof(ILRuntimeTest.TestFramework.NeoStep145CLRObject).CheckCLRTypes(__intp.RetriveObject(ptr_of_this_method, __mStack));
                __intp.Free(ptr_of_this_method);
                if(__this is CrossBindingAdaptorType)
                    return __esp - 3;
            }
            var result_of_this_method = new ILRuntimeTest.TestFramework.NeoStep145CLRObject(@fail, @exception);

            return ILIntepreter.PushObject(__ret, __mStack, result_of_this_method);
        }
#endif


    }
}
