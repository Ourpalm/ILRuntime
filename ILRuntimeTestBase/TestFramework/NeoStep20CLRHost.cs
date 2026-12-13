using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace ILRuntimeTest.TestFramework
{
    public interface INeoCursor<T>
    {
        bool MoveNext();
        T Current { get; }
        void Dispose();
    }

    public struct NeoCounter : INeoCursor<int>
    {
        int value;
        public bool MoveNext() => ++value <= 10;
        public int Current => value;
        public void Dispose() => value = -1;
    }

    [AsyncMethodBuilder(typeof(HostBuilder<>))]
    public readonly struct HostValueTask<T>
    {
        readonly Task<T> task;
        public HostValueTask(Task<T> task) => this.task = task;
        public HostAwaiter<T> GetAwaiter() => new HostAwaiter<T>(task);
    }

    public readonly struct HostAwaiter<T> : INotifyCompletion
    {
        readonly Task<T> task;
        public HostAwaiter(Task<T> task) => this.task = task;
        public bool IsCompleted => task.IsCompleted;
        public void OnCompleted(Action continuation) => task.GetAwaiter().OnCompleted(continuation);
        public T GetResult() => task.GetAwaiter().GetResult();
    }

    public sealed class HostCompletionSource<T>
    {
        readonly TaskCompletionSource<T> source = new TaskCompletionSource<T>();
        public HostValueTask<T> Task => new HostValueTask<T>(source.Task);
        public void Complete(T result) => source.SetResult(result);
    }

    public struct HostBuilder<T>
    {
        AsyncTaskMethodBuilder<T> inner;
        int started;
        public static HostBuilder<T> Create() => new HostBuilder<T> { inner = AsyncTaskMethodBuilder<T>.Create() };
        public HostValueTask<T> Task => new HostValueTask<T>(inner.Task);
        public void Start<S>(ref S state) where S : IAsyncStateMachine
        {
            started = 1;
            inner.Start(ref state);
        }
        public void SetResult(T value)
        {
            if (started != 1) throw new InvalidOperationException("Detached builder");
            inner.SetResult(value);
        }
        public void SetException(Exception error) => inner.SetException(error);
        public void SetStateMachine(IAsyncStateMachine state) => inner.SetStateMachine(state);
        public void AwaitOnCompleted<A, S>(ref A awaiter, ref S state)
            where A : INotifyCompletion where S : IAsyncStateMachine => inner.AwaitOnCompleted(ref awaiter, ref state);
        public void AwaitUnsafeOnCompleted<A, S>(ref A awaiter, ref S state)
            where A : ICriticalNotifyCompletion where S : IAsyncStateMachine => inner.AwaitUnsafeOnCompleted(ref awaiter, ref state);
    }

    public static class NeoStep20CLRHost
    {
        public static int Finish(HostCompletionSource<int> source, HostValueTask<int> task)
        {
            if (task.GetAwaiter().IsCompleted) throw new Exception("Expected suspension");
            Task.Run(() => source.Complete(41)).GetAwaiter().GetResult();
            return task.GetAwaiter().GetResult();
        }

        public static void Verify(Task task, bool cancel)
        {
            if (cancel ? !task.IsCanceled : !(task.Exception?.InnerException is InvalidOperationException))
                throw new Exception("Unexpected task state", task.Exception);
        }
    }
}
