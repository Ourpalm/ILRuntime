#if ENABLE_NEO_MODE
using System.Runtime.CompilerServices;
using ILRuntime.CLR.Method;
using ILRuntime.CLR.TypeSystem;
using ILRuntime.Runtime.Intepreter;

namespace ILRuntime.Runtime.Async
{
    internal sealed class AsyncTargets
    {
        internal readonly ILType Type;
        internal readonly ILMethod Move, Set;
        internal readonly NeoValueLayout Layout;

        internal AsyncTargets(ILType type)
        {
            Type = type;
            var contract = type.AppDomain.GetType(typeof(IAsyncStateMachine));
            Move = type.ResolveNeoContract(contract.GetMethod("MoveNext", 0));
            Set = type.ResolveNeoContract(contract.GetMethod("SetStateMachine", 1));
            if (type.IsValueType) Layout = type.NeoValueLayout;
        }
    }

    // Only Start borrows the active frame. Await calls receive a durable owner.
    public readonly struct ILAsyncStateMachine : IAsyncStateMachine
    {
        readonly AsyncTargets targets;
        readonly object owner;
        readonly ILIntepreter caller;
        readonly int offset, callee;

        internal ILAsyncStateMachine(AsyncTargets targets, object owner, ILIntepreter caller, int offset, int callee)
        {
            this.targets = targets;
            this.owner = owner;
            this.caller = caller;
            this.offset = offset;
            this.callee = callee;
        }

        public void MoveNext() => Invoke(targets.Move, null);
        public void SetStateMachine(IAsyncStateMachine stateMachine) => Invoke(targets.Set, stateMachine);

        void Invoke(ILMethod method, IAsyncStateMachine argument)
        {
            var domain = targets.Type.AppDomain;
            var vm = caller ?? domain.RequestILIntepreter();
            try
            {
                int anchor = owner == null ? -1 : vm.Stack.ManagedStack.Count;
                using (var frame = ILIntepreter.InvocationFrame.Begin(vm, method, callee, targets.Type.IsValueType ? owner : null))
                {
                    if (targets.Type.IsValueType) frame.PushByRefSlot(anchor, offset);
                    else frame.PushObject(owner);
                    if (method == targets.Set) frame.PushObject(argument);
                    frame.Execute(out _);
                }
            }
            finally
            {
                if (caller == null) domain.FreeILIntepreter(vm);
            }
        }
    }
}
#endif
