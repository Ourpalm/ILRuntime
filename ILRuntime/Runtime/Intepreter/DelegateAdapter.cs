using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ILRuntime.CLR.TypeSystem;
using ILRuntime.CLR.Method;
using ILRuntime.Runtime;
using ILRuntime.Runtime.Stack;
using ILRuntime.Other;
using ILRuntime.Runtime.Enviorment;
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
using AutoList = System.Collections.Generic.List<object>;
#else
using AutoList = ILRuntime.Other.UncheckedList<object>;
#endif
namespace ILRuntime.Runtime.Intepreter
{
    #region Functions
    class FunctionDelegateAdapter<TResult> : DelegateAdapter
    {
        Func<TResult> action;

        static InvocationTypes[] pTypes;
        static FunctionDelegateAdapter()
        {
            pTypes = new InvocationTypes[]
            {
                InvocationContext.GetInvocationType<TResult>(),
            };
        }
        public FunctionDelegateAdapter()
        {

        }

        private FunctionDelegateAdapter(Enviorment.AppDomain appdomain, ILTypeInstance instance, ILMethod method)
            : base(appdomain, instance, method)
        {
            action = InvokeILMethod;
        }

        public override Type NativeDelegateType
        {
            get
            {
                return typeof(Func<TResult>);
            }
        }
        public override Delegate Delegate
        {
            get
            {
                return action;
            }
        }

        unsafe TResult InvokeILMethod()
        {
            var ctx = BeginInvoke();
            try
            {
#if ENABLE_NEO_MODE
                if ((method.HasThis || method.IsExtend) && instance != null)
                    ctx.PushObject(instance);
                return InvokeNeoChain<TResult, ValueTuple>(ref ctx, true, pTypes[0], default, null);
#else
                var esp = ILInvoke(ctx.Intepreter, ctx.ESP, ctx.ManagedStack);
                ctx.SetInvoked(esp); 
                return ctx.ReadResult<TResult>(pTypes[0]);
#endif
            }
            finally
            {
                ctx.Dispose();
            }
        }

        public override IDelegateAdapter Instantiate(Enviorment.AppDomain appdomain, ILTypeInstance instance, ILMethod method)
        {
            return new FunctionDelegateAdapter<TResult>(appdomain, instance, method);
        }

        public override IDelegateAdapter Clone()
        {
            var res = new FunctionDelegateAdapter<TResult>(appdomain, instance, method);
            res.isClone = true;
            return res;
        }

        public override void Combine(Delegate dele)
        {
            action += (Func<TResult>)dele;
        }

        public override void Remove(Delegate dele)
        {
            action -= (Func<TResult>)dele;
        }
    }

    class FunctionDelegateAdapter<T1, TResult> : DelegateAdapter
    {
        Func<T1, TResult> action;

        static InvocationTypes[] pTypes;
        static FunctionDelegateAdapter()
        {
            pTypes = new InvocationTypes[]
            {
                InvocationContext.GetInvocationType<T1>(),
                InvocationContext.GetInvocationType<TResult>(),
            };
        }
        public FunctionDelegateAdapter()
        {

        }

        private FunctionDelegateAdapter(Enviorment.AppDomain appdomain, ILTypeInstance instance, ILMethod method)
            : base(appdomain, instance, method)
        {
            action = InvokeILMethod;
        }
        public override Type NativeDelegateType
        {
            get
            {
                return typeof(Func<T1, TResult>);
            }
        }
        public override Delegate Delegate
        {
            get
            {
                return action;
            }
        }

        unsafe TResult InvokeILMethod(T1 p1)
        {
            var ctx = BeginInvoke();
            try
            {
#if ENABLE_NEO_MODE
                if ((method.HasThis || method.IsExtend) && instance != null)
                    ctx.PushObject(instance);
#endif
                ctx.PushParameter(pTypes[0], p1);

#if ENABLE_NEO_MODE
                return InvokeNeoChain<TResult, T1>(ref ctx, true, pTypes[1], p1, PushOne);
#else
                var esp = ILInvoke(ctx.Intepreter, ctx.ESP, ctx.ManagedStack);
                ctx.SetInvoked(esp);
                return ctx.ReadResult<TResult>(pTypes[1]);
#endif
            }
            finally
            {
                ctx.Dispose();
            }
        }

        public override IDelegateAdapter Instantiate(Enviorment.AppDomain appdomain, ILTypeInstance instance, ILMethod method)
        {
            return new FunctionDelegateAdapter<T1, TResult>(appdomain, instance, method);
        }

        public override IDelegateAdapter Clone()
        {
            var res = new FunctionDelegateAdapter<T1, TResult>(appdomain, instance, method);
            res.isClone = true;
            return res;
        }

        public override void Combine(Delegate dele)
        {
            action += (Func<T1, TResult>)dele;
        }

        public override void Remove(Delegate dele)
        {
            action -= (Func<T1, TResult>)dele;
        }
    }

    class FunctionDelegateAdapter<T1, T2, TResult> : DelegateAdapter
    {
        Func<T1, T2, TResult> action;

        static InvocationTypes[] pTypes;
        static FunctionDelegateAdapter()
        {
            pTypes = new InvocationTypes[]
            {
                InvocationContext.GetInvocationType<T1>(),
                InvocationContext.GetInvocationType<T2>(),
                InvocationContext.GetInvocationType<TResult>(),
            };
        }
        public FunctionDelegateAdapter()
        {

        }

        private FunctionDelegateAdapter(Enviorment.AppDomain appdomain, ILTypeInstance instance, ILMethod method)
            : base(appdomain, instance, method)
        {
            action = InvokeILMethod;
        }
        public override Type NativeDelegateType
        {
            get
            {
                return typeof(Func<T1, T2, TResult>);
            }
        }
        public override Delegate Delegate
        {
            get
            {
                return action;
            }
        }

        unsafe TResult InvokeILMethod(T1 p1, T2 p2)
        {
            var ctx = BeginInvoke();
            try
            {
#if ENABLE_NEO_MODE
                if ((method.HasThis || method.IsExtend) && instance != null)
                    ctx.PushObject(instance);
#endif
                ctx.PushParameter(pTypes[0], p1);
                ctx.PushParameter(pTypes[1], p2);

#if ENABLE_NEO_MODE
                return InvokeNeoChain<TResult, (T1, T2)>(ref ctx, true, pTypes[2], (p1, p2), PushTwo);
#else
                var esp = ILInvoke(ctx.Intepreter, ctx.ESP, ctx.ManagedStack);
                ctx.SetInvoked(esp);
                return ctx.ReadResult<TResult>(pTypes[2]);
#endif
            }
            finally
            {
                ctx.Dispose();
            }
        }

        public override IDelegateAdapter Instantiate(Enviorment.AppDomain appdomain, ILTypeInstance instance, ILMethod method)
        {
            return new FunctionDelegateAdapter<T1, T2, TResult>(appdomain, instance, method);
        }

        public override IDelegateAdapter Clone()
        {
            var res = new FunctionDelegateAdapter<T1, T2, TResult>(appdomain, instance, method);
            res.isClone = true;
            return res;
        }

        public override void Combine(Delegate dele)
        {
            action += (Func<T1, T2, TResult>)dele;
        }

        public override void Remove(Delegate dele)
        {
            action -= (Func<T1, T2, TResult>)dele;
        }
    }

    class FunctionDelegateAdapter<T1, T2, T3, TResult> : DelegateAdapter
    {
        Func<T1, T2, T3, TResult> action;

        static InvocationTypes[] pTypes;

        static FunctionDelegateAdapter()
        {
            pTypes = new InvocationTypes[]
            {
                InvocationContext.GetInvocationType<T1>(),
                InvocationContext.GetInvocationType<T2>(),
                InvocationContext.GetInvocationType<T3>(),
                InvocationContext.GetInvocationType<TResult>(),
            };
        }
        public FunctionDelegateAdapter()
        {

        }

        private FunctionDelegateAdapter(Enviorment.AppDomain appdomain, ILTypeInstance instance, ILMethod method)
            : base(appdomain, instance, method)
        {
            action = InvokeILMethod;
        }
        public override Type NativeDelegateType
        {
            get
            {
                return typeof(Func<T1, T2, T3, TResult>);
            }
        }
        public override Delegate Delegate
        {
            get
            {
                return action;
            }
        }

        unsafe TResult InvokeILMethod(T1 p1, T2 p2, T3 p3)
        {
            var ctx = BeginInvoke();
            try
            {
#if ENABLE_NEO_MODE
                if ((method.HasThis || method.IsExtend) && instance != null)
                    ctx.PushObject(instance);
#endif
                ctx.PushParameter(pTypes[0], p1);
                ctx.PushParameter(pTypes[1], p2);
                ctx.PushParameter(pTypes[2], p3);

#if ENABLE_NEO_MODE
                return InvokeNeoChain<TResult, (T1, T2, T3)>(ref ctx, true, pTypes[3], (p1, p2, p3), PushThree);
#else
                var esp = ILInvoke(ctx.Intepreter, ctx.ESP, ctx.ManagedStack);
                ctx.SetInvoked(esp);
                return ctx.ReadResult<TResult>(pTypes[3]);
#endif
            }
            finally
            {
                ctx.Dispose();
            }
        }

        public override IDelegateAdapter Instantiate(Enviorment.AppDomain appdomain, ILTypeInstance instance, ILMethod method)
        {
            return new FunctionDelegateAdapter<T1, T2, T3, TResult>(appdomain, instance, method);
        }

        public override IDelegateAdapter Clone()
        {
            var res = new FunctionDelegateAdapter<T1, T2, T3, TResult>(appdomain, instance, method);
            res.isClone = true;
            return res;
        }
        public override void Combine(Delegate dele)
        {
            action += (Func<T1, T2, T3, TResult>)dele;
        }

        public override void Remove(Delegate dele)
        {
            action -= (Func<T1, T2, T3, TResult>)dele;
        }
    }

    class FunctionDelegateAdapter<T1, T2, T3, T4, TResult> : DelegateAdapter
    {
        Func<T1, T2, T3, T4, TResult> action;

        static InvocationTypes[] pTypes;

        static FunctionDelegateAdapter()
        {
            pTypes = new InvocationTypes[]
            {
                InvocationContext.GetInvocationType<T1>(),
                InvocationContext.GetInvocationType<T2>(),
                InvocationContext.GetInvocationType<T3>(),
                InvocationContext.GetInvocationType<T4>(),
                InvocationContext.GetInvocationType<TResult>(),
            };
        }
        public FunctionDelegateAdapter()
        {

        }

        private FunctionDelegateAdapter(Enviorment.AppDomain appdomain, ILTypeInstance instance, ILMethod method)
            : base(appdomain, instance, method)
        {
            action = InvokeILMethod;
        }
        public override Type NativeDelegateType
        {
            get
            {
                return typeof(Func<T1, T2, T3, T4, TResult>);
            }
        }
        public override Delegate Delegate
        {
            get
            {
                return action;
            }
        }

        unsafe TResult InvokeILMethod(T1 p1, T2 p2, T3 p3, T4 p4)
        {
            var ctx = BeginInvoke();
            try
            {
#if ENABLE_NEO_MODE
                if ((method.HasThis || method.IsExtend) && instance != null)
                    ctx.PushObject(instance);
#endif
                ctx.PushParameter(pTypes[0], p1);
                ctx.PushParameter(pTypes[1], p2);
                ctx.PushParameter(pTypes[2], p3);
                ctx.PushParameter(pTypes[3], p4);

#if ENABLE_NEO_MODE
                return InvokeNeoChain<TResult, (T1, T2, T3, T4)>(ref ctx, true, pTypes[4], (p1, p2, p3, p4), PushFour);
#else
                var esp = ILInvoke(ctx.Intepreter, ctx.ESP, ctx.ManagedStack);
                ctx.SetInvoked(esp);
                return ctx.ReadResult<TResult>(pTypes[4]);
#endif
            }
            finally
            {
                ctx.Dispose();
            }
        }

        public override IDelegateAdapter Instantiate(Enviorment.AppDomain appdomain, ILTypeInstance instance, ILMethod method)
        {
            return new FunctionDelegateAdapter<T1, T2, T3, T4, TResult>(appdomain, instance, method);
        }

        public override IDelegateAdapter Clone()
        {
            var res = new FunctionDelegateAdapter<T1, T2, T3, T4, TResult>(appdomain, instance, method);
            res.isClone = true;
            return res;
        }

        public override void Combine(Delegate dele)
        {
            action += (Func<T1, T2, T3, T4, TResult>)dele;
        }

        public override void Remove(Delegate dele)
        {
            action -= (Func<T1, T2, T3, T4, TResult>)dele;
        }
    }
    #endregion

    #region Methods
    class MethodDelegateAdapter<T1> : DelegateAdapter
    {
        Action<T1> action;
        static InvocationTypes pType;

        static MethodDelegateAdapter()
        {
            pType = InvocationContext.GetInvocationType<T1>();
        }

        public MethodDelegateAdapter()
        {
            
        }

        private MethodDelegateAdapter(Enviorment.AppDomain appdomain, ILTypeInstance instance, ILMethod method)
            : base(appdomain, instance, method)
        {
            action = InvokeILMethod;
        }

        public override Type NativeDelegateType
        {
            get
            {
                return typeof(Action<T1>);
            }
        }
        public override Delegate Delegate
        {
            get
            {
                return action;
            }
        }

        unsafe void InvokeILMethod(T1 p1)
        {
            var ctx = BeginInvoke();
            try
            {
#if ENABLE_NEO_MODE
                if ((method.HasThis || method.IsExtend) && instance != null)
                    ctx.PushObject(instance);
#endif
                ctx.PushParameter(pType, p1);
#if ENABLE_NEO_MODE
                InvokeNeoChain<object, T1>(ref ctx, false, default, p1, PushOne);
#else
                ILInvoke(ctx.Intepreter, ctx.ESP, ctx.ManagedStack);
#endif
            }
            finally
            {
                ctx.Dispose();
            }
        }

        public override IDelegateAdapter Instantiate(Enviorment.AppDomain appdomain, ILTypeInstance instance, ILMethod method)
        {
            return new MethodDelegateAdapter<T1>(appdomain, instance, method);
        }

        public override IDelegateAdapter Clone()
        {
            var res = new MethodDelegateAdapter<T1>(appdomain, instance, method);
            res.isClone = true;
            return res;
        }

        public override void Combine(Delegate dele)
        {
            action += (Action<T1>)dele;
        }

        public override void Remove(Delegate dele)
        {
            action -= (Action<T1>)dele;
        }
    }

    class MethodDelegateAdapter<T1, T2> : DelegateAdapter
    {
        Action<T1, T2> action;

        static InvocationTypes[] pTypes;

        static MethodDelegateAdapter()
        {
            pTypes = new InvocationTypes[]
            {
                InvocationContext.GetInvocationType<T1>(),
                InvocationContext.GetInvocationType<T2>(),
            };
        }
        public MethodDelegateAdapter()
        {

        }

        private MethodDelegateAdapter(Enviorment.AppDomain appdomain, ILTypeInstance instance, ILMethod method)
            : base(appdomain, instance, method)
        {
            action = InvokeILMethod;
        }
        public override Type NativeDelegateType
        {
            get
            {
                return typeof(Action<T1, T2>);
            }
        }
        public override Delegate Delegate
        {
            get
            {
                return action;
            }
        }

        unsafe void InvokeILMethod(T1 p1, T2 p2)
        {
            var ctx = BeginInvoke();
            try
            {
#if ENABLE_NEO_MODE
                if ((method.HasThis || method.IsExtend) && instance != null)
                    ctx.PushObject(instance);
#endif
                ctx.PushParameter(pTypes[0], p1);
                ctx.PushParameter(pTypes[1], p2);
#if ENABLE_NEO_MODE
                InvokeNeoChain<object, (T1, T2)>(ref ctx, false, default, (p1, p2), PushTwo);
#else
                ILInvoke(ctx.Intepreter, ctx.ESP, ctx.ManagedStack);
#endif
            }
            finally
            {
                ctx.Dispose();
            }
        }

        public override IDelegateAdapter Instantiate(Enviorment.AppDomain appdomain, ILTypeInstance instance, ILMethod method)
        {
            return new MethodDelegateAdapter<T1, T2>(appdomain, instance, method);
        }

        public override IDelegateAdapter Clone()
        {
            var res = new MethodDelegateAdapter<T1, T2>(appdomain, instance, method);
            res.isClone = true;
            return res;
        }

        public override void Combine(Delegate dele)
        {
            action += (Action<T1, T2>)dele;
        }

        public override void Remove(Delegate dele)
        {
            action -= (Action<T1, T2>)dele;
        }
    }

    class MethodDelegateAdapter<T1, T2, T3> : DelegateAdapter
    {
        Action<T1, T2, T3> action;

        static InvocationTypes[] pTypes;

        static MethodDelegateAdapter()
        {
            pTypes = new InvocationTypes[]
            {
                InvocationContext.GetInvocationType<T1>(),
                InvocationContext.GetInvocationType<T2>(),
                InvocationContext.GetInvocationType<T3>(),
            };
        }
        public MethodDelegateAdapter()
        {

        }

        private MethodDelegateAdapter(Enviorment.AppDomain appdomain, ILTypeInstance instance, ILMethod method)
            : base(appdomain, instance, method)
        {
            action = InvokeILMethod;
        }
        public override Type NativeDelegateType
        {
            get
            {
                return typeof(Action<T1, T2, T3>);
            }
        }
        public override Delegate Delegate
        {
            get
            {
                return action;
            }
        }

        unsafe void InvokeILMethod(T1 p1, T2 p2, T3 p3)
        {
            var ctx = BeginInvoke();
            try
            {
#if ENABLE_NEO_MODE
                if ((method.HasThis || method.IsExtend) && instance != null)
                    ctx.PushObject(instance);
#endif
                ctx.PushParameter(pTypes[0], p1);
                ctx.PushParameter(pTypes[1], p2);
                ctx.PushParameter(pTypes[2], p3);
#if ENABLE_NEO_MODE
                InvokeNeoChain<object, (T1, T2, T3)>(ref ctx, false, default, (p1, p2, p3), PushThree);
#else
                ILInvoke(ctx.Intepreter, ctx.ESP, ctx.ManagedStack);
#endif
            }
            finally
            {
                ctx.Dispose();
            }
        }

        public override IDelegateAdapter Instantiate(Enviorment.AppDomain appdomain, ILTypeInstance instance, ILMethod method)
        {
            return new MethodDelegateAdapter<T1, T2, T3>(appdomain, instance, method);
        }

        public override IDelegateAdapter Clone()
        {
            var res = new MethodDelegateAdapter<T1, T2, T3>(appdomain, instance, method);
            res.isClone = true;
            return res;
        }

        public override void Combine(Delegate dele)
        {
            action += (Action<T1, T2, T3>)dele;
        }

        public override void Remove(Delegate dele)
        {
            action -= (Action<T1, T2, T3>)dele;
        }
    }

    class MethodDelegateAdapter<T1, T2, T3, T4> : DelegateAdapter
    {
        Action<T1, T2, T3, T4> action;

        static InvocationTypes[] pTypes;

        static MethodDelegateAdapter()
        {
            pTypes = new InvocationTypes[]
            {
                InvocationContext.GetInvocationType<T1>(),
                InvocationContext.GetInvocationType<T2>(),
                InvocationContext.GetInvocationType<T3>(),
                InvocationContext.GetInvocationType<T4>(),
            };
        }
        public MethodDelegateAdapter()
        {

        }

        private MethodDelegateAdapter(Enviorment.AppDomain appdomain, ILTypeInstance instance, ILMethod method)
            : base(appdomain, instance, method)
        {
            action = InvokeILMethod;
        }
        public override Type NativeDelegateType
        {
            get
            {
                return typeof(Action<T1, T2, T3, T4>);
            }
        }
        public override Delegate Delegate
        {
            get
            {
                return action;
            }
        }

        unsafe void InvokeILMethod(T1 p1, T2 p2, T3 p3, T4 p4)
        {
            var ctx = BeginInvoke();
            try
            {
#if ENABLE_NEO_MODE
                if ((method.HasThis || method.IsExtend) && instance != null)
                    ctx.PushObject(instance);
#endif
                ctx.PushParameter(pTypes[0], p1);
                ctx.PushParameter(pTypes[1], p2);
                ctx.PushParameter(pTypes[2], p3);
                ctx.PushParameter(pTypes[3], p4);
#if ENABLE_NEO_MODE
                InvokeNeoChain<object, (T1, T2, T3, T4)>(ref ctx, false, default, (p1, p2, p3, p4), PushFour);
#else
                ILInvoke(ctx.Intepreter, ctx.ESP, ctx.ManagedStack);
#endif
            }
            finally
            {
                ctx.Dispose();
            }
        }

        public override IDelegateAdapter Instantiate(Enviorment.AppDomain appdomain, ILTypeInstance instance, ILMethod method)
        {
            return new MethodDelegateAdapter<T1, T2, T3, T4>(appdomain, instance, method);
        }

        public override IDelegateAdapter Clone()
        {
            var res = new MethodDelegateAdapter<T1, T2, T3, T4>(appdomain, instance, method);
            res.isClone = true;
            return res;
        }

        public override void Combine(Delegate dele)
        {
            action += (Action<T1, T2, T3, T4>)dele;
        }

        public override void Remove(Delegate dele)
        {
            action -= (Action<T1, T2, T3, T4>)dele;
        }
    }

#if NET_4_6 || NET_STANDARD_2_0
    class MethodDelegateAdapter<T1, T2, T3, T4, T5> : DelegateAdapter
    {
        Action<T1, T2, T3, T4, T5> action;

        static InvocationTypes[] pTypes;

        static MethodDelegateAdapter()
        {
            pTypes = new InvocationTypes[]
            {
                InvocationContext.GetInvocationType<T1>(),
                InvocationContext.GetInvocationType<T2>(),
                InvocationContext.GetInvocationType<T3>(),
                InvocationContext.GetInvocationType<T4>(),
                InvocationContext.GetInvocationType<T5>(),
            };
        }
        public MethodDelegateAdapter()
        {

        }

        private MethodDelegateAdapter(Enviorment.AppDomain appdomain, ILTypeInstance instance, ILMethod method)
            : base(appdomain, instance, method)
        {
            action = InvokeILMethod;
        }
        public override Type NativeDelegateType
        {
            get
            {
                return typeof(Action<T1, T2, T3, T4, T5>);
            }
        }
        public override Delegate Delegate
        {
            get
            {
                return action;
            }
        }

        unsafe void InvokeILMethod(T1 p1, T2 p2, T3 p3, T4 p4, T5 p5)
        {
            var ctx = BeginInvoke();
            try
            {
#if ENABLE_NEO_MODE
                if ((method.HasThis || method.IsExtend) && instance != null)
                    ctx.PushObject(instance);
#endif
                ctx.PushParameter(pTypes[0], p1);
                ctx.PushParameter(pTypes[1], p2);
                ctx.PushParameter(pTypes[2], p3);
                ctx.PushParameter(pTypes[3], p4);
                ctx.PushParameter(pTypes[4], p5);
#if ENABLE_NEO_MODE
                InvokeNeoChain<object, (T1, T2, T3, T4, T5)>(ref ctx, false, default, (p1, p2, p3, p4, p5), PushFive);
#else
                ILInvoke(ctx.Intepreter, ctx.ESP, ctx.ManagedStack);
#endif
            }
            finally
            {
                ctx.Dispose();
            }
        }

        public override IDelegateAdapter Instantiate(Enviorment.AppDomain appdomain, ILTypeInstance instance, ILMethod method)
        {
            return new MethodDelegateAdapter<T1, T2, T3, T4, T5>(appdomain, instance, method);
        }

        public override IDelegateAdapter Clone()
        {
            var res = new MethodDelegateAdapter<T1, T2, T3, T4, T5>(appdomain, instance, method);
            res.isClone = true;
            return res;
        }

        public override void Combine(Delegate dele)
        {
            action += (Action<T1, T2, T3, T4, T5>)dele;
        }

        public override void Remove(Delegate dele)
        {
            action -= (Action<T1, T2, T3, T4, T5>)dele;
        }
    }
#endif

    class MethodDelegateAdapter : DelegateAdapter
    {
        Action action;
        
        public MethodDelegateAdapter()
        {

        }

        protected MethodDelegateAdapter(Enviorment.AppDomain appdomain, ILTypeInstance instance, ILMethod method)
            : base(appdomain, instance, method)
        {
            action = InvokeILMethod;
        }
        public override Type NativeDelegateType
        {
            get
            {
                return typeof(Action);
            }
        }
        public override Delegate Delegate
        {
            get
            {
                return action;
            }
        }

        unsafe void InvokeILMethod()
        {
            var ctx = BeginInvoke();
            try
            {
#if ENABLE_NEO_MODE
                if ((method.HasThis || method.IsExtend) && instance != null)
                    ctx.PushObject(instance);
                InvokeNeoChain<object, ValueTuple>(ref ctx, false, default, default, null);
#else
                ILInvoke(ctx.Intepreter, ctx.ESP, ctx.ManagedStack);
#endif
            }
            finally
            {
                ctx.Dispose();
            }
        }

        public override IDelegateAdapter Instantiate(Enviorment.AppDomain appdomain, ILTypeInstance instance, ILMethod method)
        {
            return new MethodDelegateAdapter(appdomain, instance, method);
        }

        public override IDelegateAdapter Clone()
        {
            var res = new MethodDelegateAdapter(appdomain, instance, method);
            res.isClone = true;
            return res;
        }

        public override void Combine(Delegate dele)
        {
            action += (Action)dele;
        }

        public override void Remove(Delegate dele)
        {
            action -= (Action)dele;
        }
    }

    class DummyDelegateAdapter : DelegateAdapter
    {
        public DummyDelegateAdapter()
        {

        }

        protected DummyDelegateAdapter(Enviorment.AppDomain appdomain, ILTypeInstance instance, ILMethod method)
            : base(appdomain, instance, method)
        {
            
        }
        public override Type NativeDelegateType
        {
            get
            {
                ThrowAdapterNotFound(method);
                return null;
            }
        }
        public override Delegate Delegate
        {
            get
            {
                ThrowAdapterNotFound(method);
                return null;
            }
        }

        void InvokeILMethod()
        {
            if (method.HasThis)
                appdomain.Invoke(method, instance, null);
            else
                appdomain.Invoke(method, null, null);
        }

        public override IDelegateAdapter Instantiate(Enviorment.AppDomain appdomain, ILTypeInstance instance, ILMethod method)
        {
            return new DummyDelegateAdapter(appdomain, instance, method);
        }

        public override IDelegateAdapter Clone()
        {
            var res = new DummyDelegateAdapter(appdomain, instance, method);
            res.isClone = true;
            return res;
        }

        public override void Combine(Delegate dele)
        {
            ThrowAdapterNotFound(method);
        }

        public override void Remove(Delegate dele)
        {
            ThrowAdapterNotFound(method);
        }
    }
    #endregion

    abstract class DelegateAdapter : ILTypeInstance, IDelegateAdapter
    {
        protected ILMethod method;
        protected ILTypeInstance instance;
        protected Enviorment.AppDomain appdomain;
        Dictionary<Type, Delegate> converters;
        IDelegateAdapter next;
        DelegateAdapter original;

        protected bool isClone;

        public abstract Delegate Delegate { get; }

        public abstract Type NativeDelegateType { get; }

        public IDelegateAdapter Next { get { return next; } }

        public ILTypeInstance Instance { get { return instance; } }

        public ILMethod Method { get { return method; } }

        internal DelegateAdapter Last
        {
            get
            {
                var entry = this;
                while (entry.next != null)
                    entry = (DelegateAdapter)entry.next;
                return entry;
            }
        }

        protected DelegateAdapter() { }

        protected DelegateAdapter(Enviorment.AppDomain appdomain, ILTypeInstance instance, ILMethod method)
        {
            this.appdomain = appdomain;
            this.instance = instance;
            this.method = method;
            CLRInstance = this;
        }

        public override bool IsValueType
        {
            get
            {
                return false;
            }
        }

        public unsafe InvocationContext BeginInvoke()
        {
            var ctx = appdomain.BeginInvoke(method);
#if !ENABLE_NEO_MODE
            *ctx.ESP = default(StackObject);
            ctx.ESP++;//required to simulate delegate invocation
#endif
            return ctx;
        }

#if ENABLE_NEO_MODE
        protected delegate void PushArguments<T>(ref InvocationContext ctx, T args);

        protected static void PushOne<T>(ref InvocationContext ctx, T value)
            => ctx.PushParameter(InvocationContext.GetInvocationType<T>(), value);

        protected static void PushTwo<A, B>(ref InvocationContext ctx, (A, B) args)
        {
            PushOne(ref ctx, args.Item1);
            PushOne(ref ctx, args.Item2);
        }

        protected static void PushThree<A, B, C>(ref InvocationContext ctx, (A, B, C) args)
        {
            PushTwo(ref ctx, (args.Item1, args.Item2));
            PushOne(ref ctx, args.Item3);
        }

        protected static void PushFour<A, B, C, D>(ref InvocationContext ctx, (A, B, C, D) args)
        {
            PushThree(ref ctx, (args.Item1, args.Item2, args.Item3));
            PushOne(ref ctx, args.Item4);
        }

        protected static void PushFive<A, B, C, D, E>(ref InvocationContext ctx, (A, B, C, D, E) args)
        {
            PushFour(ref ctx, (args.Item1, args.Item2, args.Item3, args.Item4));
            PushOne(ref ctx, args.Item5);
        }

        protected TResult InvokeNeoChain<TResult, TArgs>(ref InvocationContext ctx, bool hasResult,
            InvocationTypes retType, TArgs arguments, PushArguments<TArgs> push)
        {
            // Keep the CLR arguments in their original types across all entries.
            ctx.Invoke();
            for (var entry = (DelegateAdapter)next; entry != null; entry = (DelegateAdapter)entry.next)
            {
                if (ctx.Domain == entry.appdomain)
                    ctx.AdvanceDelegate(entry.method);
                else
                {
                    ctx.Dispose();
                    ctx = entry.BeginInvoke();
                }
                if (entry.method.HasThis || entry.instance != null && entry.method.IsExtend)
                    ctx.PushObject(entry.instance);
                push?.Invoke(ref ctx, arguments);
                ctx.Invoke();
            }
            return hasResult ? ctx.ReadResult<TResult>(retType) : default;
        }
#endif

        public unsafe StackObject* ILInvoke(ILIntepreter intp, StackObject* esp, AutoList mStack)
        {
            var ebp = esp;
            esp = ILInvokeSub(intp, esp, mStack);
            return ClearStack(intp, esp, ebp, mStack);
        }

        unsafe StackObject* ILInvokeSub(ILIntepreter intp, StackObject* esp, AutoList mStack)
        {
#if ENABLE_NEO_MODE
            // Neo delegates dispatch through InvokeNeoChain on InvokeILMethod call sites, so
            // this StackObject-based path is unreachable in Neo mode.
            throw new NotSupportedException("Neo mode: DelegateAdapter.ILInvokeSub is not used; delegate dispatch goes through InvokeNeoChain.");
#else
            var ebp = esp;
            bool unhandled;
            if (method.HasThis)
                esp = ILIntepreter.PushObject(esp, mStack, instance);
            int paramCnt = method.ParameterCount;
            if (method.IsExtend && instance != null)
            {
                esp = ILIntepreter.PushObject(esp, mStack, instance);
                paramCnt--;
            }
            bool useRegister = method.ShouldUseRegisterVM;
            for (int i = paramCnt; i > 0; i--)
            {
                intp.CopyToStack(esp, Minus(ebp, i), mStack);
                if (esp->ObjectType < ObjectTypes.Object && useRegister)
                    mStack.Add(null);
                esp++;
            }
            StackObject* ret;
            if (useRegister)
                ret = intp.ExecuteR(method, esp, out unhandled);
            else
                ret = intp.Execute(method, esp, out unhandled);
            if (next != null)
            {
                if (method.ReturnType != appdomain.VoidType)
                {
                    intp.Free(ret - 1);//Return value for multicast delegate doesn't make sense, only return the last one's value
                }
                DelegateAdapter n = (DelegateAdapter)next;
                ret = n.ILInvokeSub(intp, ebp, mStack);

            }
            return ret;
#endif
        }

        unsafe StackObject* ClearStack(ILIntepreter intp, StackObject* esp, StackObject* ebp, AutoList mStack)
        {
            int paramCnt = method.ParameterCount;
            if (method.IsExtend && instance != null)//如果是拓展方法，退一位
            {
                paramCnt--;
            }
            object retObj = null;
            StackObject retSObj = StackObject.Null;
            bool hasReturn = method.ReturnType != appdomain.VoidType;
            if (hasReturn)
            {
                var ret = esp - 1;
                retSObj = *ret;
                if(ret->ObjectType>= ObjectTypes.Object)
                {
                    retObj = mStack[ret->Value];
                    if(retObj == null)
                    {
                        retSObj.ObjectType = ObjectTypes.Null;
                        retSObj.Value = -1;
                        retSObj.ValueLow = 0;
                    }

                    intp.Free(ret);
                }
            }
            for (int i = 1; i <= paramCnt; i++)
            {
                intp.Free(ebp - i);
            }
            var returnVal = Minus(ebp, paramCnt + 1);
            intp.Free(returnVal);//Free delegateInstance
            if (hasReturn)
            {
                *returnVal = retSObj;
                if(retObj != null)
                {
                    returnVal->Value = mStack.Count;
                    mStack.Add(retObj);
                }
                returnVal++;
            }
            return returnVal;
        }

        public abstract IDelegateAdapter Instantiate(Enviorment.AppDomain appdomain, ILTypeInstance instance, ILMethod method);

        public new abstract IDelegateAdapter Clone();

        public bool IsClone
        {
            get
            {
                return isClone;
            }
        }

        public virtual void Combine(IDelegateAdapter adapter)
        {
            if (next != null)
                next.Combine(adapter);
            else
                next = adapter;
        }

        public abstract void Combine(Delegate dele);

        public virtual void Remove(IDelegateAdapter adapter)
        {
            if (next != null)
            {
                if (next.Equals(adapter))
                {
                    next = ((DelegateAdapter)next).next;
                }
                else
                    next.Remove(adapter);
            }
        }

        public abstract void Remove(Delegate dele);

        bool SameEntry(DelegateAdapter other)
        {
            return ReferenceEquals(instance, other.instance) && method == other.method;
        }

        static DelegateAdapter CopyEntries(DelegateAdapter first, DelegateAdapter skip, DelegateAdapter resume,
            DelegateAdapter append)
        {
            DelegateAdapter head = null, tail = null;
            for (var entry = first; entry != null || append != null;)
            {
                if (entry == null)
                {
                    entry = append;
                    append = null;
                }
                if (skip != null && entry == skip)
                {
                    entry = resume;
                    continue;
                }
                var copy = (DelegateAdapter)entry.Clone();
                copy.original = entry.original ?? entry;
                if (tail == null)
                    head = copy;
                else
                    tail.next = copy;
                tail = copy;
                entry = (DelegateAdapter)entry.next;
            }
            return head;
        }

        Delegate ToNativeInvocationList(Type type)
        {
            Delegate result = null;
            for (var entry = this; entry != null; entry = (DelegateAdapter)entry.next)
                result = System.Delegate.Combine(result, (entry.original ?? entry).GetConvertor(type));
            return result;
        }

        internal static object CombineDelegates(object left, object right)
        {
            if (left == null || right == null)
                return left ?? right;
            if (left is DelegateAdapter first && right is DelegateAdapter second)
                return CopyEntries(first, null, null, second);
            if (left is DelegateAdapter adapter)
                left = adapter.ToNativeInvocationList(right.GetType());
            if (right is DelegateAdapter rightAdapter)
                right = rightAdapter.ToNativeInvocationList(left.GetType());
            return System.Delegate.Combine((Delegate)left, (Delegate)right);
        }

        internal static object RemoveDelegates(object left, object right)
        {
            if (left == null || right == null)
                return left;
            if (left is DelegateAdapter first && right is DelegateAdapter second)
            {
                DelegateAdapter match = null, resume = null;
                for (var start = first; start != null; start = (DelegateAdapter)start.next)
                {
                    var source = start;
                    var value = second;
                    while (source != null && value != null && source.SameEntry(value))
                    {
                        source = (DelegateAdapter)source.next;
                        value = (DelegateAdapter)value.next;
                    }
                    if (value == null)
                    {
                        match = start;
                        resume = source;
                    }
                }
                return match == null ? left : CopyEntries(first, match, resume, null);
            }
            var nativeLeft = left is DelegateAdapter adapter ? adapter.ToNativeInvocationList(right.GetType()) : (Delegate)left;
            var nativeRight = right is DelegateAdapter rightAdapter ? rightAdapter.ToNativeInvocationList(nativeLeft.GetType()) : (Delegate)right;
            var result = System.Delegate.Remove(nativeLeft, nativeRight);
            return ReferenceEquals(result, nativeLeft) ? left : result;
        }

        internal static bool DelegatesEqual(object left, object right)
        {
            if (ReferenceEquals(left, right))
                return true;
            if (left is DelegateAdapter adapter)
                return right is DelegateAdapter other ? SameChain(adapter, other) : adapter.Equals(right as Delegate);
            if (right is DelegateAdapter rightAdapter)
                return rightAdapter.Equals(left as Delegate);
            return (Delegate)left == (Delegate)right;
        }

        public virtual bool Equals(IDelegateAdapter adapter)
        {
            // Subscription handles identify a single entry even after more callbacks are appended.
            return adapter is DelegateAdapter other && SameEntry(other);
        }

        static bool SameChain(DelegateAdapter left, DelegateAdapter right)
        {
            while (!ReferenceEquals(left, right))
            {
                if (left == null || right == null || !left.SameEntry(right))
                    return false;
                left = (DelegateAdapter)left.next;
                right = (DelegateAdapter)right.next;
            }
            return true;
        }

        public override bool Equals(object obj)
        {
            return obj is DelegateAdapter other && SameChain(this, other);
        }

        public virtual bool Equals(Delegate dele)
        {
            if (dele == null)
                return false;
            var type = dele.GetType();
            var single = original ?? this;
            return type == NativeDelegateType || single.converters?.ContainsKey(type) == true
                ? ToNativeInvocationList(type) == dele
                : Delegate == dele;
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 0;
                for (var entry = this; entry != null; entry = (DelegateAdapter)entry.next)
                    hash = (hash * 397) ^ entry.method.GetHashCode() ^
                        (entry.instance == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(entry.instance));
                return hash;
            }
        }

        public override string ToString()
        {
            return method.ToString();
        }

        public override bool CanAssignTo(IType type)
        {
            if (type.IsDelegate)
            {
                var method_count = method.IsExtend ? method.ParameterCount - 1 : method.ParameterCount;
                var im = type.GetMethod("Invoke", method_count);
                if (im == null)
                {
                    return false;
                }
                var ret_type = im.ReturnType;
                if (im.ReturnType != appdomain.VoidType && type.IsGenericInstance)
                {
                    ret_type = type.GenericArguments[im.ParameterCount].Value;
                }
                if (im.IsDelegateInvoke)
                {
                    if (im.ParameterCount == method_count && method.ReturnType.CanAssignTo(ret_type))
                    {

                        for (int i = 0; i < im.ParameterCount; i++)
                        {
                            var index = method.IsExtend ? i + 1 : i;
                            if (im.Parameters[i] != method.Parameters[index] && (!(im is CLRMethod) || (im.Parameters[i].TypeForCLR != method.Parameters[index].TypeForCLR)))
                                return false;
                        }

                        return true;
                    }
                    else
                        return false;
                }
                else
                    return false;
            }
            else
                return false;
        }

        public Delegate GetConvertor(Type type)
        {
            if (type.IsAssignableFrom(NativeDelegateType))
                return Delegate;
            if (converters == null)
                converters = new Dictionary<System.Type, Delegate>(new ByReferenceKeyComparer<Type>());
            Delegate res;
            if (converters.TryGetValue(type, out res))
                return res;
            else
            {
                res = appdomain.DelegateManager.ConvertToDelegate(type, this);
                converters[type] = res;
                return res;
            }
        }

        unsafe StackObject* Minus(StackObject* a, int b)
        {
            return (StackObject*)((long)a - sizeof(StackObject) * b);
        }

        public static void ThrowAdapterNotFound(IMethod method)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("Cannot find Delegate Adapter for:");
            sb.Append(method.ToString());
            string clsName, rName;
            bool isByRef;
            if (method.ReturnType.Name != "Void" || method.ParameterCount > 0)
            {
                sb.AppendLine(", Please add following code:");
                if (method.ReturnType.Name == "Void")
                {
                    sb.Append("appdomain.DelegateManager.RegisterMethodDelegate<");
                    bool first = true;
                    foreach(var i in method.Parameters)
                    {
                        if (first)
                        {
                            first = false;
                        }
                        else
                        {
                            sb.Append(", ");
                        }
                        i.TypeForCLR.GetClassName(out clsName, out rName, out isByRef);
                        sb.Append(rName);                        
                    }
                    sb.AppendLine(">();");
                }
                else
                {
                    sb.Append("appdomain.DelegateManager.RegisterFunctionDelegate<");
                    bool first = true;
                    foreach (var i in method.Parameters)
                    {
                        if (first)
                        {
                            first = false;
                        }
                        else
                        {
                            sb.Append(", ");
                        }
                        i.TypeForCLR.GetClassName(out clsName, out rName, out isByRef);
                        sb.Append(rName);
                    }
                    if (!first)
                        sb.Append(", ");
                    method.ReturnType.TypeForCLR.GetClassName(out clsName, out rName, out isByRef);
                    sb.Append(rName);
                    sb.AppendLine(">();");
                }
            }
            throw new KeyNotFoundException(sb.ToString());
        }
    }

    public unsafe interface IDelegateAdapter
    {        
        Type NativeDelegateType { get; }
        Delegate Delegate { get; }
        IDelegateAdapter Next { get; }
        ILTypeInstance Instance { get; }
        ILMethod Method { get; }

        InvocationContext BeginInvoke();
        StackObject* ILInvoke(ILIntepreter intp, StackObject* esp, AutoList mStack);
        IDelegateAdapter Instantiate(Enviorment.AppDomain appdomain, ILTypeInstance instance, ILMethod method);
        bool IsClone { get; }
        IDelegateAdapter Clone();
        Delegate GetConvertor(Type type);
        void Combine(IDelegateAdapter adapter);
        void Combine(Delegate dele);
        void Remove(IDelegateAdapter adapter);
        void Remove(Delegate dele);
        bool Equals(IDelegateAdapter adapter);
        bool Equals(Delegate dele);
    }
}
