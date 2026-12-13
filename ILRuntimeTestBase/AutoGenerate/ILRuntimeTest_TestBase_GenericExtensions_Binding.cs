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
    unsafe class ILRuntimeTest_TestBase_GenericExtensions_Binding
    {
        public static void Register(ILRuntime.Runtime.Enviorment.AppDomain app)
        {
            BindingFlags flag = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            MethodBase method;
            Type[] args;
            Type type = typeof(ILRuntimeTest.TestBase.GenericExtensions);
            Dictionary<string, List<MethodInfo>> genericMethods = new Dictionary<string, List<MethodInfo>>();
            List<MethodInfo> lst = null;                    
            foreach(var m in type.GetMethods())
            {
                if(m.IsGenericMethodDefinition)
                {
                    if (!genericMethods.TryGetValue(m.Name, out lst))
                    {
                        lst = new List<MethodInfo>();
                        genericMethods[m.Name] = lst;
                    }
                    lst.Add(m);
                }
            }
            args = new Type[]{typeof(ILRuntimeTest.TestBase.ExtensionClass)};
            if (genericMethods.TryGetValue("Method1", out lst))
            {
                foreach(var m in lst)
                {
                    if(m.MatchGenericParameters(args, typeof(void), typeof(ILRuntimeTest.TestBase.ExtensionClass), typeof(System.Action<System.Object>)))
                    {
                        method = m.MakeGenericMethod(args);
#if ENABLE_NEO_MODE
                        app.RegisterCLRMethodRedirectionNeo(method, Method1_0_Neo);
#else
                        app.RegisterCLRMethodRedirection(method, Method1_0);
#endif

                        break;
                    }
                }
            }
            args = new Type[]{typeof(ILRuntimeTest.TestBase.ExtensionClass)};
            if (genericMethods.TryGetValue("Method1", out lst))
            {
                foreach(var m in lst)
                {
                    if(m.MatchGenericParameters(args, typeof(void), typeof(ILRuntimeTest.TestBase.ExtensionClass), typeof(System.Action<ILRuntimeTest.TestBase.ExtensionClass, System.Object>)))
                    {
                        method = m.MakeGenericMethod(args);
#if ENABLE_NEO_MODE
                        app.RegisterCLRMethodRedirectionNeo(method, Method1_1_Neo);
#else
                        app.RegisterCLRMethodRedirection(method, Method1_1);
#endif

                        break;
                    }
                }
            }
            args = new Type[]{typeof(ILRuntimeTest.TestBase.ExtensionClass), typeof(System.Action<System.Exception>)};
            method = type.GetMethod("Method2", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, Method2_2_Neo);
#else
            app.RegisterCLRMethodRedirection(method, Method2_2);
#endif
            args = new Type[]{typeof(ILRuntimeTest.TestBase.ExtensionClass), typeof(System.Action<ILRuntimeTest.TestBase.ExtensionClass, System.Exception>)};
            method = type.GetMethod("Method2", flag, null, args, null);
#if ENABLE_NEO_MODE
            app.RegisterCLRMethodRedirectionNeo(method, Method2_3_Neo);
#else
            app.RegisterCLRMethodRedirection(method, Method2_3);
#endif
            args = new Type[]{typeof(System.ArgumentException)};
            if (genericMethods.TryGetValue("Method2", out lst))
            {
                foreach(var m in lst)
                {
                    if(m.MatchGenericParameters(args, typeof(void), typeof(ILRuntimeTest.TestBase.ExtensionClass), typeof(System.Action<System.ArgumentException>)))
                    {
                        method = m.MakeGenericMethod(args);
#if ENABLE_NEO_MODE
                        app.RegisterCLRMethodRedirectionNeo(method, Method2_4_Neo);
#else
                        app.RegisterCLRMethodRedirection(method, Method2_4);
#endif

                        break;
                    }
                }
            }
            args = new Type[]{typeof(System.ArgumentException)};
            if (genericMethods.TryGetValue("Method2", out lst))
            {
                foreach(var m in lst)
                {
                    if(m.MatchGenericParameters(args, typeof(void), typeof(ILRuntimeTest.TestBase.ExtensionClass), typeof(System.Action<ILRuntimeTest.TestBase.ExtensionClass, System.ArgumentException>)))
                    {
                        method = m.MakeGenericMethod(args);
#if ENABLE_NEO_MODE
                        app.RegisterCLRMethodRedirectionNeo(method, Method2_5_Neo);
#else
                        app.RegisterCLRMethodRedirection(method, Method2_5);
#endif

                        break;
                    }
                }
            }
            args = new Type[]{typeof(System.Int32)};
            if (genericMethods.TryGetValue("Method2", out lst))
            {
                foreach(var m in lst)
                {
                    if(m.MatchGenericParameters(args, typeof(void), typeof(ILRuntimeTest.TestBase.ExtensionClass<System.Int32>), typeof(System.Action<System.Exception>)))
                    {
                        method = m.MakeGenericMethod(args);
#if ENABLE_NEO_MODE
                        app.RegisterCLRMethodRedirectionNeo(method, Method2_6_Neo);
#else
                        app.RegisterCLRMethodRedirection(method, Method2_6);
#endif

                        break;
                    }
                }
            }
            args = new Type[]{typeof(System.Int32)};
            if (genericMethods.TryGetValue("Method2", out lst))
            {
                foreach(var m in lst)
                {
                    if(m.MatchGenericParameters(args, typeof(void), typeof(ILRuntimeTest.TestBase.ExtensionClass<System.Int32>), typeof(System.Action<ILRuntimeTest.TestBase.ExtensionClass<System.Int32>, System.Exception>)))
                    {
                        method = m.MakeGenericMethod(args);
#if ENABLE_NEO_MODE
                        app.RegisterCLRMethodRedirectionNeo(method, Method2_7_Neo);
#else
                        app.RegisterCLRMethodRedirection(method, Method2_7);
#endif

                        break;
                    }
                }
            }
            args = new Type[]{typeof(System.Int32), typeof(System.ArgumentException)};
            if (genericMethods.TryGetValue("Method2", out lst))
            {
                foreach(var m in lst)
                {
                    if(m.MatchGenericParameters(args, typeof(void), typeof(ILRuntimeTest.TestBase.ExtensionClass<System.Int32>), typeof(System.Action<System.ArgumentException>)))
                    {
                        method = m.MakeGenericMethod(args);
#if ENABLE_NEO_MODE
                        app.RegisterCLRMethodRedirectionNeo(method, Method2_8_Neo);
#else
                        app.RegisterCLRMethodRedirection(method, Method2_8);
#endif

                        break;
                    }
                }
            }
            args = new Type[]{typeof(System.Int32), typeof(System.ArgumentException)};
            if (genericMethods.TryGetValue("Method2", out lst))
            {
                foreach(var m in lst)
                {
                    if(m.MatchGenericParameters(args, typeof(void), typeof(ILRuntimeTest.TestBase.ExtensionClass<System.Int32>), typeof(System.Action<ILRuntimeTest.TestBase.ExtensionClass<System.Int32>, System.ArgumentException>)))
                    {
                        method = m.MakeGenericMethod(args);
#if ENABLE_NEO_MODE
                        app.RegisterCLRMethodRedirectionNeo(method, Method2_9_Neo);
#else
                        app.RegisterCLRMethodRedirection(method, Method2_9);
#endif

                        break;
                    }
                }
            }
            args = new Type[]{typeof(ILRuntimeTest.TestBase.ExtensionClass)};
            if (genericMethods.TryGetValue("Method3", out lst))
            {
                foreach(var m in lst)
                {
                    if(m.MatchGenericParameters(args, typeof(void), typeof(ILRuntimeTest.TestBase.ExtensionClass), typeof(System.Exception)))
                    {
                        method = m.MakeGenericMethod(args);
#if ENABLE_NEO_MODE
                        app.RegisterCLRMethodRedirectionNeo(method, Method3_10_Neo);
#else
                        app.RegisterCLRMethodRedirection(method, Method3_10);
#endif

                        break;
                    }
                }
            }
            args = new Type[]{typeof(ILRuntimeTest.TestBase.ExtensionClass<System.Int32>)};
            if (genericMethods.TryGetValue("Method3", out lst))
            {
                foreach(var m in lst)
                {
                    if(m.MatchGenericParameters(args, typeof(void), typeof(ILRuntimeTest.TestBase.ExtensionClass<System.Int32>), typeof(System.Exception)))
                    {
                        method = m.MakeGenericMethod(args);
#if ENABLE_NEO_MODE
                        app.RegisterCLRMethodRedirectionNeo(method, Method3_11_Neo);
#else
                        app.RegisterCLRMethodRedirection(method, Method3_11);
#endif

                        break;
                    }
                }
            }
            args = new Type[]{typeof(ILRuntimeTest.TestBase.SubExtensionClass)};
            if (genericMethods.TryGetValue("Method3", out lst))
            {
                foreach(var m in lst)
                {
                    if(m.MatchGenericParameters(args, typeof(void), typeof(ILRuntimeTest.TestBase.SubExtensionClass), typeof(System.Exception)))
                    {
                        method = m.MakeGenericMethod(args);
#if ENABLE_NEO_MODE
                        app.RegisterCLRMethodRedirectionNeo(method, Method3_12_Neo);
#else
                        app.RegisterCLRMethodRedirection(method, Method3_12);
#endif

                        break;
                    }
                }
            }
            args = new Type[]{typeof(ILRuntimeTest.TestBase.SubExtensionClass<System.Int32>)};
            if (genericMethods.TryGetValue("Method3", out lst))
            {
                foreach(var m in lst)
                {
                    if(m.MatchGenericParameters(args, typeof(void), typeof(ILRuntimeTest.TestBase.SubExtensionClass<System.Int32>), typeof(System.Exception)))
                    {
                        method = m.MakeGenericMethod(args);
#if ENABLE_NEO_MODE
                        app.RegisterCLRMethodRedirectionNeo(method, Method3_13_Neo);
#else
                        app.RegisterCLRMethodRedirection(method, Method3_13);
#endif

                        break;
                    }
                }
            }
            args = new Type[]{typeof(System.ArgumentException)};
            if (genericMethods.TryGetValue("Method3", out lst))
            {
                foreach(var m in lst)
                {
                    if(m.MatchGenericParameters(args, typeof(void), typeof(ILRuntimeTest.TestBase.ExtensionClass), typeof(System.ArgumentException)))
                    {
                        method = m.MakeGenericMethod(args);
#if ENABLE_NEO_MODE
                        app.RegisterCLRMethodRedirectionNeo(method, Method3_14_Neo);
#else
                        app.RegisterCLRMethodRedirection(method, Method3_14);
#endif

                        break;
                    }
                }
            }
            args = new Type[]{typeof(ILRuntimeTest.TestBase.ExtensionClass<System.Int32>), typeof(System.ArgumentException)};
            if (genericMethods.TryGetValue("Method3", out lst))
            {
                foreach(var m in lst)
                {
                    if(m.MatchGenericParameters(args, typeof(void), typeof(ILRuntimeTest.TestBase.ExtensionClass<System.Int32>), typeof(System.ArgumentException)))
                    {
                        method = m.MakeGenericMethod(args);
#if ENABLE_NEO_MODE
                        app.RegisterCLRMethodRedirectionNeo(method, Method3_15_Neo);
#else
                        app.RegisterCLRMethodRedirection(method, Method3_15);
#endif

                        break;
                    }
                }
            }
            args = new Type[]{typeof(ILRuntimeTest.TestBase.SubExtensionClass<System.Int32>), typeof(System.ArgumentException)};
            if (genericMethods.TryGetValue("Method3", out lst))
            {
                foreach(var m in lst)
                {
                    if(m.MatchGenericParameters(args, typeof(void), typeof(ILRuntimeTest.TestBase.SubExtensionClass<System.Int32>), typeof(System.ArgumentException)))
                    {
                        method = m.MakeGenericMethod(args);
#if ENABLE_NEO_MODE
                        app.RegisterCLRMethodRedirectionNeo(method, Method3_16_Neo);
#else
                        app.RegisterCLRMethodRedirection(method, Method3_16);
#endif

                        break;
                    }
                }
            }


        }


#if ENABLE_NEO_MODE
        static void Method1_0_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestBase.ExtensionClass @i = ILIntepreter.ReadNeoCLRReference<ILRuntimeTest.TestBase.ExtensionClass>(__frameBase, ref __curPrim, __mStack);
            System.Action<System.Object> @a = ILIntepreter.ReadNeoCLRReference<System.Action<System.Object>>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestBase.GenericExtensions.Method1<ILRuntimeTest.TestBase.ExtensionClass>(@i, @a);
        }
#else
        static StackObject* Method1_0(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 2;

            ptr_of_this_method = __esp - 1;
            System.Action<System.Object> @a = (System.Action<System.Object>)typeof(System.Action<System.Object>).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)8);
            __intp.Free(ptr_of_this_method);

            ptr_of_this_method = __esp - 2;
            ILRuntimeTest.TestBase.ExtensionClass @i = (ILRuntimeTest.TestBase.ExtensionClass)typeof(ILRuntimeTest.TestBase.ExtensionClass).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestBase.GenericExtensions.Method1<ILRuntimeTest.TestBase.ExtensionClass>(@i, @a);

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void Method1_1_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestBase.ExtensionClass @i = ILIntepreter.ReadNeoCLRReference<ILRuntimeTest.TestBase.ExtensionClass>(__frameBase, ref __curPrim, __mStack);
            System.Action<ILRuntimeTest.TestBase.ExtensionClass, System.Object> @a = ILIntepreter.ReadNeoCLRReference<System.Action<ILRuntimeTest.TestBase.ExtensionClass, System.Object>>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestBase.GenericExtensions.Method1<ILRuntimeTest.TestBase.ExtensionClass>(@i, @a);
        }
#else
        static StackObject* Method1_1(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 2;

            ptr_of_this_method = __esp - 1;
            System.Action<ILRuntimeTest.TestBase.ExtensionClass, System.Object> @a = (System.Action<ILRuntimeTest.TestBase.ExtensionClass, System.Object>)typeof(System.Action<ILRuntimeTest.TestBase.ExtensionClass, System.Object>).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)8);
            __intp.Free(ptr_of_this_method);

            ptr_of_this_method = __esp - 2;
            ILRuntimeTest.TestBase.ExtensionClass @i = (ILRuntimeTest.TestBase.ExtensionClass)typeof(ILRuntimeTest.TestBase.ExtensionClass).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestBase.GenericExtensions.Method1<ILRuntimeTest.TestBase.ExtensionClass>(@i, @a);

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void Method2_2_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestBase.ExtensionClass @i = ILIntepreter.ReadNeoCLRReference<ILRuntimeTest.TestBase.ExtensionClass>(__frameBase, ref __curPrim, __mStack);
            System.Action<System.Exception> @a = ILIntepreter.ReadNeoCLRReference<System.Action<System.Exception>>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestBase.GenericExtensions.Method2(@i, @a);
        }
#else
        static StackObject* Method2_2(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 2;

            ptr_of_this_method = __esp - 1;
            System.Action<System.Exception> @a = (System.Action<System.Exception>)typeof(System.Action<System.Exception>).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)8);
            __intp.Free(ptr_of_this_method);

            ptr_of_this_method = __esp - 2;
            ILRuntimeTest.TestBase.ExtensionClass @i = (ILRuntimeTest.TestBase.ExtensionClass)typeof(ILRuntimeTest.TestBase.ExtensionClass).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestBase.GenericExtensions.Method2(@i, @a);

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void Method2_3_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestBase.ExtensionClass @i = ILIntepreter.ReadNeoCLRReference<ILRuntimeTest.TestBase.ExtensionClass>(__frameBase, ref __curPrim, __mStack);
            System.Action<ILRuntimeTest.TestBase.ExtensionClass, System.Exception> @a = ILIntepreter.ReadNeoCLRReference<System.Action<ILRuntimeTest.TestBase.ExtensionClass, System.Exception>>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestBase.GenericExtensions.Method2(@i, @a);
        }
#else
        static StackObject* Method2_3(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 2;

            ptr_of_this_method = __esp - 1;
            System.Action<ILRuntimeTest.TestBase.ExtensionClass, System.Exception> @a = (System.Action<ILRuntimeTest.TestBase.ExtensionClass, System.Exception>)typeof(System.Action<ILRuntimeTest.TestBase.ExtensionClass, System.Exception>).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)8);
            __intp.Free(ptr_of_this_method);

            ptr_of_this_method = __esp - 2;
            ILRuntimeTest.TestBase.ExtensionClass @i = (ILRuntimeTest.TestBase.ExtensionClass)typeof(ILRuntimeTest.TestBase.ExtensionClass).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestBase.GenericExtensions.Method2(@i, @a);

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void Method2_4_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestBase.ExtensionClass @i = ILIntepreter.ReadNeoCLRReference<ILRuntimeTest.TestBase.ExtensionClass>(__frameBase, ref __curPrim, __mStack);
            System.Action<System.ArgumentException> @a = ILIntepreter.ReadNeoCLRReference<System.Action<System.ArgumentException>>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestBase.GenericExtensions.Method2<System.ArgumentException>(@i, @a);
        }
#else
        static StackObject* Method2_4(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 2;

            ptr_of_this_method = __esp - 1;
            System.Action<System.ArgumentException> @a = (System.Action<System.ArgumentException>)typeof(System.Action<System.ArgumentException>).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)8);
            __intp.Free(ptr_of_this_method);

            ptr_of_this_method = __esp - 2;
            ILRuntimeTest.TestBase.ExtensionClass @i = (ILRuntimeTest.TestBase.ExtensionClass)typeof(ILRuntimeTest.TestBase.ExtensionClass).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestBase.GenericExtensions.Method2<System.ArgumentException>(@i, @a);

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void Method2_5_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestBase.ExtensionClass @i = ILIntepreter.ReadNeoCLRReference<ILRuntimeTest.TestBase.ExtensionClass>(__frameBase, ref __curPrim, __mStack);
            System.Action<ILRuntimeTest.TestBase.ExtensionClass, System.ArgumentException> @a = ILIntepreter.ReadNeoCLRReference<System.Action<ILRuntimeTest.TestBase.ExtensionClass, System.ArgumentException>>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestBase.GenericExtensions.Method2<System.ArgumentException>(@i, @a);
        }
#else
        static StackObject* Method2_5(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 2;

            ptr_of_this_method = __esp - 1;
            System.Action<ILRuntimeTest.TestBase.ExtensionClass, System.ArgumentException> @a = (System.Action<ILRuntimeTest.TestBase.ExtensionClass, System.ArgumentException>)typeof(System.Action<ILRuntimeTest.TestBase.ExtensionClass, System.ArgumentException>).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)8);
            __intp.Free(ptr_of_this_method);

            ptr_of_this_method = __esp - 2;
            ILRuntimeTest.TestBase.ExtensionClass @i = (ILRuntimeTest.TestBase.ExtensionClass)typeof(ILRuntimeTest.TestBase.ExtensionClass).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestBase.GenericExtensions.Method2<System.ArgumentException>(@i, @a);

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void Method2_6_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestBase.ExtensionClass<System.Int32> @i = ILIntepreter.ReadNeoCLRReference<ILRuntimeTest.TestBase.ExtensionClass<System.Int32>>(__frameBase, ref __curPrim, __mStack);
            System.Action<System.Exception> @a = ILIntepreter.ReadNeoCLRReference<System.Action<System.Exception>>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestBase.GenericExtensions.Method2<System.Int32>(@i, @a);
        }
#else
        static StackObject* Method2_6(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 2;

            ptr_of_this_method = __esp - 1;
            System.Action<System.Exception> @a = (System.Action<System.Exception>)typeof(System.Action<System.Exception>).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)8);
            __intp.Free(ptr_of_this_method);

            ptr_of_this_method = __esp - 2;
            ILRuntimeTest.TestBase.ExtensionClass<System.Int32> @i = (ILRuntimeTest.TestBase.ExtensionClass<System.Int32>)typeof(ILRuntimeTest.TestBase.ExtensionClass<System.Int32>).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestBase.GenericExtensions.Method2<System.Int32>(@i, @a);

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void Method2_7_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestBase.ExtensionClass<System.Int32> @i = ILIntepreter.ReadNeoCLRReference<ILRuntimeTest.TestBase.ExtensionClass<System.Int32>>(__frameBase, ref __curPrim, __mStack);
            System.Action<ILRuntimeTest.TestBase.ExtensionClass<System.Int32>, System.Exception> @a = ILIntepreter.ReadNeoCLRReference<System.Action<ILRuntimeTest.TestBase.ExtensionClass<System.Int32>, System.Exception>>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestBase.GenericExtensions.Method2<System.Int32>(@i, @a);
        }
#else
        static StackObject* Method2_7(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 2;

            ptr_of_this_method = __esp - 1;
            System.Action<ILRuntimeTest.TestBase.ExtensionClass<System.Int32>, System.Exception> @a = (System.Action<ILRuntimeTest.TestBase.ExtensionClass<System.Int32>, System.Exception>)typeof(System.Action<ILRuntimeTest.TestBase.ExtensionClass<System.Int32>, System.Exception>).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)8);
            __intp.Free(ptr_of_this_method);

            ptr_of_this_method = __esp - 2;
            ILRuntimeTest.TestBase.ExtensionClass<System.Int32> @i = (ILRuntimeTest.TestBase.ExtensionClass<System.Int32>)typeof(ILRuntimeTest.TestBase.ExtensionClass<System.Int32>).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestBase.GenericExtensions.Method2<System.Int32>(@i, @a);

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void Method2_8_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestBase.ExtensionClass<System.Int32> @i = ILIntepreter.ReadNeoCLRReference<ILRuntimeTest.TestBase.ExtensionClass<System.Int32>>(__frameBase, ref __curPrim, __mStack);
            System.Action<System.ArgumentException> @a = ILIntepreter.ReadNeoCLRReference<System.Action<System.ArgumentException>>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestBase.GenericExtensions.Method2<System.Int32, System.ArgumentException>(@i, @a);
        }
#else
        static StackObject* Method2_8(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 2;

            ptr_of_this_method = __esp - 1;
            System.Action<System.ArgumentException> @a = (System.Action<System.ArgumentException>)typeof(System.Action<System.ArgumentException>).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)8);
            __intp.Free(ptr_of_this_method);

            ptr_of_this_method = __esp - 2;
            ILRuntimeTest.TestBase.ExtensionClass<System.Int32> @i = (ILRuntimeTest.TestBase.ExtensionClass<System.Int32>)typeof(ILRuntimeTest.TestBase.ExtensionClass<System.Int32>).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestBase.GenericExtensions.Method2<System.Int32, System.ArgumentException>(@i, @a);

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void Method2_9_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestBase.ExtensionClass<System.Int32> @i = ILIntepreter.ReadNeoCLRReference<ILRuntimeTest.TestBase.ExtensionClass<System.Int32>>(__frameBase, ref __curPrim, __mStack);
            System.Action<ILRuntimeTest.TestBase.ExtensionClass<System.Int32>, System.ArgumentException> @a = ILIntepreter.ReadNeoCLRReference<System.Action<ILRuntimeTest.TestBase.ExtensionClass<System.Int32>, System.ArgumentException>>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestBase.GenericExtensions.Method2<System.Int32, System.ArgumentException>(@i, @a);
        }
#else
        static StackObject* Method2_9(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 2;

            ptr_of_this_method = __esp - 1;
            System.Action<ILRuntimeTest.TestBase.ExtensionClass<System.Int32>, System.ArgumentException> @a = (System.Action<ILRuntimeTest.TestBase.ExtensionClass<System.Int32>, System.ArgumentException>)typeof(System.Action<ILRuntimeTest.TestBase.ExtensionClass<System.Int32>, System.ArgumentException>).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)8);
            __intp.Free(ptr_of_this_method);

            ptr_of_this_method = __esp - 2;
            ILRuntimeTest.TestBase.ExtensionClass<System.Int32> @i = (ILRuntimeTest.TestBase.ExtensionClass<System.Int32>)typeof(ILRuntimeTest.TestBase.ExtensionClass<System.Int32>).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestBase.GenericExtensions.Method2<System.Int32, System.ArgumentException>(@i, @a);

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void Method3_10_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestBase.ExtensionClass @i = ILIntepreter.ReadNeoCLRReference<ILRuntimeTest.TestBase.ExtensionClass>(__frameBase, ref __curPrim, __mStack);
            System.Exception @ex = ILIntepreter.ReadNeoCLRReference<System.Exception>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestBase.GenericExtensions.Method3<ILRuntimeTest.TestBase.ExtensionClass>(@i, @ex);
        }
#else
        static StackObject* Method3_10(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 2;

            ptr_of_this_method = __esp - 1;
            System.Exception @ex = (System.Exception)typeof(System.Exception).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);

            ptr_of_this_method = __esp - 2;
            ILRuntimeTest.TestBase.ExtensionClass @i = (ILRuntimeTest.TestBase.ExtensionClass)typeof(ILRuntimeTest.TestBase.ExtensionClass).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestBase.GenericExtensions.Method3<ILRuntimeTest.TestBase.ExtensionClass>(@i, @ex);

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void Method3_11_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestBase.ExtensionClass<System.Int32> @i = ILIntepreter.ReadNeoCLRReference<ILRuntimeTest.TestBase.ExtensionClass<System.Int32>>(__frameBase, ref __curPrim, __mStack);
            System.Exception @ex = ILIntepreter.ReadNeoCLRReference<System.Exception>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestBase.GenericExtensions.Method3<ILRuntimeTest.TestBase.ExtensionClass<System.Int32>>(@i, @ex);
        }
#else
        static StackObject* Method3_11(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 2;

            ptr_of_this_method = __esp - 1;
            System.Exception @ex = (System.Exception)typeof(System.Exception).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);

            ptr_of_this_method = __esp - 2;
            ILRuntimeTest.TestBase.ExtensionClass<System.Int32> @i = (ILRuntimeTest.TestBase.ExtensionClass<System.Int32>)typeof(ILRuntimeTest.TestBase.ExtensionClass<System.Int32>).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestBase.GenericExtensions.Method3<ILRuntimeTest.TestBase.ExtensionClass<System.Int32>>(@i, @ex);

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void Method3_12_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestBase.SubExtensionClass @i = ILIntepreter.ReadNeoCLRReference<ILRuntimeTest.TestBase.SubExtensionClass>(__frameBase, ref __curPrim, __mStack);
            System.Exception @ex = ILIntepreter.ReadNeoCLRReference<System.Exception>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestBase.GenericExtensions.Method3<ILRuntimeTest.TestBase.SubExtensionClass>(@i, @ex);
        }
#else
        static StackObject* Method3_12(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 2;

            ptr_of_this_method = __esp - 1;
            System.Exception @ex = (System.Exception)typeof(System.Exception).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);

            ptr_of_this_method = __esp - 2;
            ILRuntimeTest.TestBase.SubExtensionClass @i = (ILRuntimeTest.TestBase.SubExtensionClass)typeof(ILRuntimeTest.TestBase.SubExtensionClass).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestBase.GenericExtensions.Method3<ILRuntimeTest.TestBase.SubExtensionClass>(@i, @ex);

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void Method3_13_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestBase.SubExtensionClass<System.Int32> @i = ILIntepreter.ReadNeoCLRReference<ILRuntimeTest.TestBase.SubExtensionClass<System.Int32>>(__frameBase, ref __curPrim, __mStack);
            System.Exception @ex = ILIntepreter.ReadNeoCLRReference<System.Exception>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestBase.GenericExtensions.Method3<ILRuntimeTest.TestBase.SubExtensionClass<System.Int32>>(@i, @ex);
        }
#else
        static StackObject* Method3_13(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 2;

            ptr_of_this_method = __esp - 1;
            System.Exception @ex = (System.Exception)typeof(System.Exception).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);

            ptr_of_this_method = __esp - 2;
            ILRuntimeTest.TestBase.SubExtensionClass<System.Int32> @i = (ILRuntimeTest.TestBase.SubExtensionClass<System.Int32>)typeof(ILRuntimeTest.TestBase.SubExtensionClass<System.Int32>).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestBase.GenericExtensions.Method3<ILRuntimeTest.TestBase.SubExtensionClass<System.Int32>>(@i, @ex);

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void Method3_14_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestBase.ExtensionClass @i = ILIntepreter.ReadNeoCLRReference<ILRuntimeTest.TestBase.ExtensionClass>(__frameBase, ref __curPrim, __mStack);
            System.ArgumentException @ex = ILIntepreter.ReadNeoCLRReference<System.ArgumentException>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestBase.GenericExtensions.Method3<System.ArgumentException>(@i, @ex);
        }
#else
        static StackObject* Method3_14(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 2;

            ptr_of_this_method = __esp - 1;
            System.ArgumentException @ex = (System.ArgumentException)typeof(System.ArgumentException).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);

            ptr_of_this_method = __esp - 2;
            ILRuntimeTest.TestBase.ExtensionClass @i = (ILRuntimeTest.TestBase.ExtensionClass)typeof(ILRuntimeTest.TestBase.ExtensionClass).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestBase.GenericExtensions.Method3<System.ArgumentException>(@i, @ex);

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void Method3_15_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestBase.ExtensionClass<System.Int32> @i = ILIntepreter.ReadNeoCLRReference<ILRuntimeTest.TestBase.ExtensionClass<System.Int32>>(__frameBase, ref __curPrim, __mStack);
            System.ArgumentException @ex = ILIntepreter.ReadNeoCLRReference<System.ArgumentException>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestBase.GenericExtensions.Method3<ILRuntimeTest.TestBase.ExtensionClass<System.Int32>, System.ArgumentException>(@i, @ex);
        }
#else
        static StackObject* Method3_15(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 2;

            ptr_of_this_method = __esp - 1;
            System.ArgumentException @ex = (System.ArgumentException)typeof(System.ArgumentException).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);

            ptr_of_this_method = __esp - 2;
            ILRuntimeTest.TestBase.ExtensionClass<System.Int32> @i = (ILRuntimeTest.TestBase.ExtensionClass<System.Int32>)typeof(ILRuntimeTest.TestBase.ExtensionClass<System.Int32>).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestBase.GenericExtensions.Method3<ILRuntimeTest.TestBase.ExtensionClass<System.Int32>, System.ArgumentException>(@i, @ex);

            return __ret;
        }
#endif

#if ENABLE_NEO_MODE
        static void Method3_16_Neo(ILIntepreter __intp, byte* __frameBase, AutoList __mStack, CLRMethod __method, bool isNewObj, byte* __retDst, int __retRefBase)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            int __curPrim = 0;
            ILRuntimeTest.TestBase.SubExtensionClass<System.Int32> @i = ILIntepreter.ReadNeoCLRReference<ILRuntimeTest.TestBase.SubExtensionClass<System.Int32>>(__frameBase, ref __curPrim, __mStack);
            System.ArgumentException @ex = ILIntepreter.ReadNeoCLRReference<System.ArgumentException>(__frameBase, ref __curPrim, __mStack);
            ILRuntimeTest.TestBase.GenericExtensions.Method3<ILRuntimeTest.TestBase.SubExtensionClass<System.Int32>, System.ArgumentException>(@i, @ex);
        }
#else
        static StackObject* Method3_16(ILIntepreter __intp, StackObject* __esp, AutoList __mStack, CLRMethod __method, bool isNewObj)
        {
            ILRuntime.Runtime.Enviorment.AppDomain __domain = __intp.AppDomain;
            StackObject* ptr_of_this_method;
            StackObject* __ret = __esp - 2;

            ptr_of_this_method = __esp - 1;
            System.ArgumentException @ex = (System.ArgumentException)typeof(System.ArgumentException).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);

            ptr_of_this_method = __esp - 2;
            ILRuntimeTest.TestBase.SubExtensionClass<System.Int32> @i = (ILRuntimeTest.TestBase.SubExtensionClass<System.Int32>)typeof(ILRuntimeTest.TestBase.SubExtensionClass<System.Int32>).CheckCLRTypes(StackObject.ToObject(ptr_of_this_method, __domain, __mStack), (ILRuntime.CLR.Utils.Extensions.TypeFlags)0);
            __intp.Free(ptr_of_this_method);


            ILRuntimeTest.TestBase.GenericExtensions.Method3<ILRuntimeTest.TestBase.SubExtensionClass<System.Int32>, System.ArgumentException>(@i, @ex);

            return __ret;
        }
#endif



    }
}
