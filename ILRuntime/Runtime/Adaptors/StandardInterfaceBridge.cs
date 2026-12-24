#if ENABLE_NEO_MODE
using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Threading.Tasks.Sources;
using ILRuntime.Runtime.Enviorment;
using ILRuntime.Runtime.Intepreter;

namespace ILRuntime.Runtime.Adapters
{
    // Allocate only when a CLR signature actually requires an interface.
    internal abstract class StandardInterfaceBridge : CrossBindingAdaptorType
    {
        static readonly ConditionalWeakTable<ILTypeInstance, List<StandardInterfaceBridge>> cache =
            new ConditionalWeakTable<ILTypeInstance, List<StandardInterfaceBridge>>();

        public ILTypeInstance ILInstance { get; private set; }

        // A borrowed struct awaiter is already a private value copy. Its adapter
        // is passed to the host builder once, so it needs no identity cache.
        internal static INotifyCompletion WrapAwaiterCopy(ILTypeInstance copy, Type contract)
        {
            if (contract == typeof(ICriticalNotifyCompletion)) return new CriticalNotifier { ILInstance = copy };
            if (contract == typeof(INotifyCompletion)) return new Notifier { ILInstance = copy };
            throw new ArgumentException($"Invalid awaiter contract {contract}.");
        }

        internal static object Convert(ILTypeInstance instance, Type contract)
        {
            var domain = instance.Type.AppDomain;
            if (!instance.Type.CanAssignTo(domain.GetType(contract)))
                throw new InvalidCastException($"{instance.Type.FullName} does not implement {contract}.");
            var bridges = cache.GetOrCreateValue(instance);
            lock (bridges)
            {
                foreach (var existing in bridges)
                    if (contract.IsInstanceOfType(existing)) return existing;

                Type selected = contract;
                // Prefer the most specific implemented iterator contract for inherited calls.
                for (var type = instance.Type; type != null; type = type.BaseType as CLR.TypeSystem.ILType)
                    if (type.Implements != null)
                        foreach (var implemented in type.Implements)
                            if (implemented is CLR.TypeSystem.CLRType clr && selected != clr.TypeForCLR &&
                                selected.IsAssignableFrom(clr.TypeForCLR) && CanPromoteTo(clr.TypeForCLR))
                                selected = clr.TypeForCLR;

                var bridge = CreateBridge(selected);
                bridge.ILInstance = instance;
                bridges.Add(bridge);
                return bridge;
            }
        }

        static bool CanPromoteTo(Type contract)
        {
            // ICriticalNotifyCompletion is the only non-generic derived standard contract.
            return contract == typeof(ICriticalNotifyCompletion) ||
                (contract.IsConstructedGenericType && OpenBridge(contract.GetGenericTypeDefinition()) != null);
        }

        static StandardInterfaceBridge CreateBridge(Type contract)
        {
            if (contract == typeof(IDisposable)) return new Disposable();
            if (contract == typeof(IAsyncDisposable)) return new AsyncDisposable();
            if (contract == typeof(IAsyncStateMachine)) return new StateMachine();
            if (contract == typeof(IValueTaskSource)) return new CompletionSource();
            if (contract == typeof(IComparable)) return new Comparable();
            if (contract == typeof(IEnumerable)) return new Sequence();
            if (contract == typeof(IEnumerator)) return new Cursor();
            if (contract == typeof(INotifyCompletion)) return new Notifier();
            if (contract == typeof(ICriticalNotifyCompletion)) return new CriticalNotifier();
            if (!contract.IsConstructedGenericType)
                throw new NotSupportedException($"No CLR bridge for {contract}.");

            // Match the actual closed interface after variance resolution. An IL iterator
            // can yield CLR values, so the iterator's own type cannot determine T.
            if (GenericFactories.ByContract.TryGetValue(contract, out var create)) return create();

            var open = OpenBridge(contract.GetGenericTypeDefinition()) ??
                throw new NotSupportedException($"No CLR bridge for {contract}.");
            return (StandardInterfaceBridge)Activator.CreateInstance(open.MakeGenericType(contract.GetGenericArguments()));
        }

        // Keep closed constructors visible to IL2CPP. Initialize this table only for generic bridges.
        static class GenericFactories
        {
            internal static readonly Dictionary<Type, Func<StandardInterfaceBridge>> ByContract =
                new Dictionary<Type, Func<StandardInterfaceBridge>>(35);

            static GenericFactories()
            {
                Add<ILTypeInstance>();
                Add<int>();
                Add<string>();
                Add<object>();
                Add<bool>();
            }

            static void Add<T>()
            {
                ByContract.Add(typeof(IEnumerable<T>), () => new Sequence<T>());
                ByContract.Add(typeof(IEnumerator<T>), () => new Cursor<T>());
                ByContract.Add(typeof(IAsyncEnumerable<T>), () => new AsyncSequence<T>());
                ByContract.Add(typeof(IAsyncEnumerator<T>), () => new AsyncCursor<T>());
                ByContract.Add(typeof(IValueTaskSource<T>), () => new CompletionSource<T>());
                ByContract.Add(typeof(IEquatable<T>), () => new Equatable<T>());
                ByContract.Add(typeof(IComparable<T>), () => new Comparable<T>());
            }
        }

        static Type OpenBridge(Type definition)
        {
            return definition == typeof(IEnumerable<>) ? typeof(Sequence<>) :
                definition == typeof(IValueTaskSource<>) ? typeof(CompletionSource<>) :
                definition == typeof(IEquatable<>) ? typeof(Equatable<>) :
                definition == typeof(IComparable<>) ? typeof(Comparable<>) :
                definition == typeof(IEnumerator<>) ? typeof(Cursor<>) :
                definition == typeof(IAsyncEnumerable<>) ? typeof(AsyncSequence<>) :
                definition == typeof(IAsyncEnumerator<>) ? typeof(AsyncCursor<>) : null;
        }

        protected object Call(Type contract, string name, params object[] arguments)
        {
            var type = ILInstance.Type;
            var domain = type.AppDomain;
            var member = domain.GetType(contract).GetMethod(name, arguments.Length);
            return domain.Invoke(type.ResolveNeoContract(member), ILInstance, arguments);
        }

        protected T Result<T>(Type contract, string name, params object[] arguments)
        {
            object result = Call(contract, name, arguments);
            return (T)CLR.Utils.Extensions.ToNeoCLRReference(typeof(T), result);
        }

        sealed class StateMachine : StandardInterfaceBridge, IAsyncStateMachine
        {
            public void MoveNext() => Call(typeof(IAsyncStateMachine), nameof(MoveNext));
            public void SetStateMachine(IAsyncStateMachine stateMachine) =>
                Call(typeof(IAsyncStateMachine), nameof(SetStateMachine), stateMachine);
        }
        sealed class Comparable : StandardInterfaceBridge, IComparable
        {
            public int CompareTo(object other) => (int)Call(typeof(IComparable), nameof(CompareTo), other);
        }
        sealed class Comparable<T> : StandardInterfaceBridge, IComparable<T>
        {
            public int CompareTo(T other) => (int)Call(typeof(IComparable<T>), nameof(CompareTo), other);
        }
        sealed class Equatable<T> : StandardInterfaceBridge, IEquatable<T>
        {
            public bool Equals(T other) => (bool)Call(typeof(IEquatable<T>), nameof(Equals), other);
        }
        sealed class CompletionSource : StandardInterfaceBridge, IValueTaskSource
        {
            public void GetResult(short token) => Call(typeof(IValueTaskSource), nameof(GetResult), token);
            public ValueTaskSourceStatus GetStatus(short token) =>
                (ValueTaskSourceStatus)Call(typeof(IValueTaskSource), nameof(GetStatus), token);
            public void OnCompleted(Action<object> continuation, object state, short token, ValueTaskSourceOnCompletedFlags flags) =>
                Call(typeof(IValueTaskSource), nameof(OnCompleted), continuation, state, token, flags);
        }
        sealed class CompletionSource<T> : StandardInterfaceBridge, IValueTaskSource<T>
        {
            public T GetResult(short token) => Result<T>(typeof(IValueTaskSource<T>), nameof(GetResult), token);
            public ValueTaskSourceStatus GetStatus(short token) =>
                (ValueTaskSourceStatus)Call(typeof(IValueTaskSource<T>), nameof(GetStatus), token);
            public void OnCompleted(Action<object> continuation, object state, short token, ValueTaskSourceOnCompletedFlags flags) =>
                Call(typeof(IValueTaskSource<T>), nameof(OnCompleted), continuation, state, token, flags);
        }
        sealed class Disposable : StandardInterfaceBridge, IDisposable
        {
            public void Dispose() => Call(typeof(IDisposable), nameof(Dispose));
        }
        class AsyncDisposable : StandardInterfaceBridge, IAsyncDisposable
        {
            public ValueTask DisposeAsync() => (ValueTask)Call(typeof(IAsyncDisposable), nameof(DisposeAsync));
        }
        class Cursor : StandardInterfaceBridge, IEnumerator
        {
            public object Current => Call(typeof(IEnumerator), "get_Current");
            public bool MoveNext() => (bool)Call(typeof(IEnumerator), nameof(MoveNext));
            public void Reset() => Call(typeof(IEnumerator), nameof(Reset));
        }
        sealed class Cursor<T> : Cursor, IEnumerator<T>
        {
            T IEnumerator<T>.Current => Result<T>(typeof(IEnumerator<T>), "get_Current");
            public void Dispose() => Call(typeof(IDisposable), nameof(Dispose));
        }
        class Sequence : StandardInterfaceBridge, IEnumerable
        {
            public IEnumerator GetEnumerator() => Result<IEnumerator>(typeof(IEnumerable), nameof(GetEnumerator));
        }
        sealed class Sequence<T> : Sequence, IEnumerable<T>
        {
            IEnumerator<T> IEnumerable<T>.GetEnumerator() =>
                Result<IEnumerator<T>>(typeof(IEnumerable<T>), nameof(GetEnumerator));
        }
        sealed class AsyncSequence<T> : StandardInterfaceBridge, IAsyncEnumerable<T>
        {
            public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken token) =>
                Result<IAsyncEnumerator<T>>(typeof(IAsyncEnumerable<T>), nameof(GetAsyncEnumerator), token);
        }
        sealed class AsyncCursor<T> : AsyncDisposable, IAsyncEnumerator<T>
        {
            public T Current => Result<T>(typeof(IAsyncEnumerator<T>), "get_Current");
            public ValueTask<bool> MoveNextAsync() => (ValueTask<bool>)Call(typeof(IAsyncEnumerator<T>), nameof(MoveNextAsync));
        }
        class Notifier : StandardInterfaceBridge, INotifyCompletion
        {
            protected void Register(Type contract, string name, Action continuation)
            {
                var type = ILInstance.Type;
                var domain = type.AppDomain;
                var method = type.ResolveNeoContract(domain.GetType(contract).GetMethod(name, 1));
                var vm = domain.RequestILIntepreter();
                try
                {
                    int anchor = vm.Stack.ManagedStack.Count;
                    using var frame = ILIntepreter.InvocationFrame.Begin(vm, method, 0, type.IsValueType ? ILInstance : null);
                    if (type.IsValueType) frame.PushByRefSlot(anchor, 0);
                    else frame.PushObject(ILInstance);
                    frame.PushObject(continuation);
                    frame.Execute(out _);
                }
                finally { domain.FreeILIntepreter(vm); }
            }

            public void OnCompleted(Action continuation) => Register(typeof(INotifyCompletion), nameof(OnCompleted), continuation);
        }
        sealed class CriticalNotifier : Notifier, ICriticalNotifyCompletion
        {
            public void UnsafeOnCompleted(Action continuation) => Register(typeof(ICriticalNotifyCompletion), nameof(UnsafeOnCompleted), continuation);
        }
    }
}
#endif
