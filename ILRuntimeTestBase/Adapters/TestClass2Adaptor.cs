using System;
using ILRuntime.CLR.Method;
using ILRuntime.Runtime.Enviorment;
using ILRuntime.Runtime.Intepreter;

namespace ILRuntimeTest
{
    public class TestClass2Adapter : CrossBindingAdaptor
    {
        public override Type BaseCLRType
        {
            get
            {
                return typeof(ILRuntimeTest.TestFramework.TestClass2);
            }
        }

        public override Type AdaptorType
        {
            get
            {
                return typeof(Adapter);
            }
        }

        public override object CreateCLRInstance(ILRuntime.Runtime.Enviorment.AppDomain appdomain, ILTypeInstance instance)
        {
            return new Adapter(appdomain, instance);
        }

        public class Adapter : ILRuntimeTest.TestFramework.TestClass2, CrossBindingAdaptorType
        {
            CrossBindingMethodInfo mVMethod1_0 = new CrossBindingMethodInfo("VMethod1");
            CrossBindingFunctionInfo<System.Boolean> mVMethod2_1 = new CrossBindingFunctionInfo<System.Boolean>("VMethod2");
            class VMethod3_2Info : CrossBindingMethodInfo
            {
                static Type[] pTypes = new Type[] { typeof(System.Int32).MakeByRefType() };

                public VMethod3_2Info()
                    : base("VMethod3")
                {

                }

                protected override Type ReturnType { get { return null; } }

                protected override Type[] Parameters { get { return pTypes; } }
                public void Invoke(ILTypeInstance instance, ref System.Int32 arg)
                {
                    EnsureMethod(instance);

                    if (method != null)
                    {
                        invoking = true;
                        try
                        {
                            using (var ctx = domain.BeginInvoke(method))
                            {
#if ENABLE_NEO_MODE
                                var __ref0 = ctx.PutRef(0, arg);
#else
                                ctx.PushInteger(arg);
#endif
                                ctx.PushObject(instance);
#if ENABLE_NEO_MODE
                                ctx.PushReference(__ref0);
#else
                                ctx.PushReference(0);
#endif
                                ctx.Invoke();
#if ENABLE_NEO_MODE
                                arg = ctx.ReadRef(__ref0);
#else
                                arg = ctx.ReadInteger(0);
#endif
                            }
                        }
                        finally
                        {
                            invoking = false;
                        }
                    }
                }

                public override void Invoke(ILTypeInstance instance)
                {
                    throw new NotSupportedException();
                }
            }
            VMethod3_2Info mVMethod3_2 = new VMethod3_2Info();
            class Mixed_3Info : CrossBindingMethodInfo
            {
                static Type[] pTypes = new Type[] {typeof(System.Single).MakeByRefType(), typeof(System.Int32).MakeByRefType(), typeof(System.String).MakeByRefType(), typeof(System.DayOfWeek).MakeByRefType(), typeof(ILRuntimeTest.TestFramework.NeoStep13cCLRHost.Pair).MakeByRefType()};

                public Mixed_3Info()
                    : base("Mixed")
                {

                }

                protected override Type ReturnType { get { return typeof(System.Int32); } }

                protected override Type[] Parameters { get { return pTypes; } }
                public System.Int32 Invoke(ILTypeInstance instance, ref System.Single number, ref System.Int32 count, out System.String text, ref System.DayOfWeek day, ref ILRuntimeTest.TestFramework.NeoStep13cCLRHost.Pair pair)
                {
                    EnsureMethod(instance);
                    text = default;

                    if (method != null)
                    {
                        invoking = true;
                        System.Int32 __res = default(System.Int32);
                        try
                        {
                            using (var ctx = domain.BeginInvoke(method))
                            {
#if ENABLE_NEO_MODE
                                var __ref0 = ctx.PutRef(0, number);
#else
                                ctx.PushFloat(number);
#endif
#if ENABLE_NEO_MODE
                                var __ref1 = ctx.PutRef(1, count);
#else
                                ctx.PushInteger(count);
#endif
#if ENABLE_NEO_MODE
                                var __ref2 = ctx.PutRef(2, text);
#else
                                ctx.PushObject(text);
#endif
#if ENABLE_NEO_MODE
                                var __ref3 = ctx.PutRef(3, day);
#else
                                ctx.PushInteger((System.Int32)day);
#endif
#if ENABLE_NEO_MODE
                                var __ref4 = ctx.PutRef(4, pair);
#else
                                ctx.PushObject(pair);
#endif
                                ctx.PushObject(instance);
#if ENABLE_NEO_MODE
                                ctx.PushReference(__ref0);
#else
                                ctx.PushReference(0);
#endif
#if ENABLE_NEO_MODE
                                ctx.PushReference(__ref1);
#else
                                ctx.PushReference(1);
#endif
#if ENABLE_NEO_MODE
                                ctx.PushReference(__ref2);
#else
                                ctx.PushReference(2);
#endif
#if ENABLE_NEO_MODE
                                ctx.PushReference(__ref3);
#else
                                ctx.PushReference(3);
#endif
#if ENABLE_NEO_MODE
                                ctx.PushReference(__ref4);
#else
                                ctx.PushReference(4);
#endif
                                ctx.Invoke();
                             __res = ctx.ReadInteger();
#if ENABLE_NEO_MODE
                                number = ctx.ReadRef(__ref0);
#else
                                number = ctx.ReadFloat(0);
#endif
#if ENABLE_NEO_MODE
                                count = ctx.ReadRef(__ref1);
#else
                                count = ctx.ReadInteger(1);
#endif
#if ENABLE_NEO_MODE
                                text = ctx.ReadRef(__ref2);
#else
                                text = ctx.ReadObject<System.String>(2);
#endif
#if ENABLE_NEO_MODE
                                day = ctx.ReadRef(__ref3);
#else
                                day = (System.DayOfWeek)ctx.ReadInteger(3);
#endif
#if ENABLE_NEO_MODE
                                pair = ctx.ReadRef(__ref4);
#else
                                pair = ctx.ReadObject<ILRuntimeTest.TestFramework.NeoStep13cCLRHost.Pair>(4);
#endif
                            }
                        }
                        finally
                        {
                            invoking = false;
                        }
                       return __res;
                    }
                    else throw new MissingMethodException("Mixed");
                }

                public override void Invoke(ILTypeInstance instance)
                {
                    throw new NotSupportedException();
                }
            }
            Mixed_3Info mMixed_3 = new Mixed_3Info();
            CrossBindingMethodInfo mAbMethod1_3 = new CrossBindingMethodInfo("AbMethod1");
            CrossBindingFunctionInfo<System.Int32, System.Single> mAbMethod2_4 = new CrossBindingFunctionInfo<System.Int32, System.Single>("AbMethod2");

            bool isInvokingToString;
            ILTypeInstance instance;
            ILRuntime.Runtime.Enviorment.AppDomain appdomain;

            public Adapter()
            {

            }

            public Adapter(ILRuntime.Runtime.Enviorment.AppDomain appdomain, ILTypeInstance instance)
            {
                this.appdomain = appdomain;
                this.instance = instance;
            }

            public ILTypeInstance ILInstance { get { return instance; } }

            public override void VMethod1()
            {
                if (mVMethod1_0.CheckShouldInvokeBase(this.instance))
                    base.VMethod1();
                else
                    mVMethod1_0.Invoke(this.instance);
            }

            public override System.Boolean VMethod2()
            {
                if (mVMethod2_1.CheckShouldInvokeBase(this.instance))
                    return base.VMethod2();
                else
                    return mVMethod2_1.Invoke(this.instance);
            }

            public override void VMethod3(ref System.Int32 arg)
            {
                if (mVMethod3_2.CheckShouldInvokeBase(this.instance))
                    base.VMethod3(ref arg);
                else
                    mVMethod3_2.Invoke(this.instance, ref arg);
            }

            public override System.Int32 Mixed(ref System.Single number, ref System.Int32 count, out System.String text, ref System.DayOfWeek day, ref ILRuntimeTest.TestFramework.NeoStep13cCLRHost.Pair pair)
            {
                if (mMixed_3.CheckShouldInvokeBase(this.instance))
                    return base.Mixed(ref number, ref count, out text, ref day, ref pair);
                else
                    return mMixed_3.Invoke(this.instance, ref number, ref count, out text, ref day, ref pair);
            }

            protected override void AbMethod1()
            {
                mAbMethod1_3.Invoke(this.instance);
            }

            public override System.Single AbMethod2(System.Int32 arg1)
            {
                return mAbMethod2_4.Invoke(this.instance, arg1);
            }

            public override string ToString()
            {
                IMethod m = appdomain.ObjectType.GetMethod("ToString", 0);
                m = instance.Type.GetVirtualMethod(m);
                if (m == null || m is ILMethod)
                {
                    if (!isInvokingToString)
                    {
                        isInvokingToString = true;
                        try
                        {
                            return instance.ToString();
                        }
                        finally
                        {
                            isInvokingToString = false;
                        }
                    }
                    else
                        return instance.Type.FullName;
                }
                else
                    return instance.Type.FullName;
            }
        }
    }

    public class IDisposableAdapter : CrossBindingAdaptor
    {
        public override Type BaseCLRType
        {
            get
            {
                return typeof(System.IDisposable);
            }
        }

        public override Type AdaptorType
        {
            get
            {
                return typeof(Adapter);
            }
        }

        public override object CreateCLRInstance(ILRuntime.Runtime.Enviorment.AppDomain appdomain, ILTypeInstance instance)
        {
            return new Adapter(appdomain, instance);
        }

        public class Adapter : System.IDisposable, CrossBindingAdaptorType
        {
            CrossBindingMethodInfo mDispose_0 = new CrossBindingMethodInfo("Dispose");
            ILTypeInstance instance;
            ILRuntime.Runtime.Enviorment.AppDomain appdomain;

            public Adapter()
            {

            }

            public Adapter(ILRuntime.Runtime.Enviorment.AppDomain appdomain, ILTypeInstance instance)
            {
                this.appdomain = appdomain;
                this.instance = instance;
            }

            public ILTypeInstance ILInstance { get { return instance; } }

            public void Dispose()
            {
                mDispose_0.Invoke(this.instance);
            }

            public override string ToString()
            {
                IMethod m = appdomain.ObjectType.GetMethod("ToString", 0);
                m = instance.Type.GetVirtualMethod(m);
                if (m == null || m is ILMethod)
                {
                    return instance.ToString();
                }
                else
                    return instance.Type.FullName;
            }
        }
    }
}
