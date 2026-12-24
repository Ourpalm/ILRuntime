using System;
using System.Collections.Generic;
using ILRuntimeTest.TestFramework;
using System.Threading.Tasks;

namespace TestCases
{
    public static class NeoStep20Test
    {
        static int disposed;

        struct Counter : IEnumerator<int>
        {
            public int Current { get; private set; }
            object System.Collections.IEnumerator.Current => Current;
            public bool MoveNext() => ++Current <= 3;
            public void Reset() => Current = 0;
            public void Dispose() => Current = -1;
        }

        static int ReadCounter<T>(ref T items) where T : struct, IEnumerator<int>
        {
            int sum = 0;
            while (items.MoveNext()) sum += items.Current;
            items.Dispose();
            return sum;
        }

        public static void NeoStep20Enumerator()
        {
            var items = new Counter();
            if (ReadCounter(ref items) != 6 || items.Current != -1) throw new Exception("struct enumerator copy");
            IEnumerator<int> boxed = new Counter();
            if (!boxed.MoveNext() || boxed.Current != 1) throw new Exception("boxed counter");
            boxed.Reset();
            if (boxed.Current != 0) throw new Exception("reset");
        }

        static IEnumerable<string> Words()
        {
            yield return "one";
        }

        sealed class Entry { }

        static IEnumerable<Entry> Entries(Entry item)
        {
            yield return item;
        }

        static IEnumerable<decimal> Prices()
        {
            yield return 12.5m;
        }

        public static void NeoStep20HotfixElementBridge()
        {
            var entry = new Entry();
            NeoStep18CLRHost.CheckSequenceBridge(Entries(entry), entry);
        }

        public static void NeoStep20CovariantBridge()
        {
            var words = Words();
            NeoStep18CLRHost.CheckStringBridge(words, words);
        }

        public static void NeoStep20DecimalBridge() => NeoStep18CLRHost.CheckDecimalBridge(Prices());

        public static void NeoStep20CovariantYield()
        {
            IEnumerable<object> words = Words();
            int count = 0;
            foreach (object word in words)
            {
                if ((string)word != "one") throw new Exception("covariant Current");
                count++;
            }
            if (count != 1) throw new Exception("covariant enumerator");
        }

        static IEnumerable<int> BrokenSequence()
        {
            try
            {
                yield return 1;
                throw new InvalidOperationException("iterator error");
            }
            finally { disposed++; }
        }

        public static void NeoStep20IteratorFault()
        {
            disposed = 0;
            var cursor = BrokenSequence().GetEnumerator();
            if (!cursor.MoveNext() || disposed != 0) throw new Exception("premature cleanup");
            try { cursor.MoveNext(); throw new Exception("missing iterator exception"); }
            catch (InvalidOperationException) { }
            if (disposed != 1) throw new Exception("fault cleanup");
        }

        struct LocalAwaiter : System.Runtime.CompilerServices.INotifyCompletion
        {
            public static Action Resume;
            public bool IsCompleted => false;
            public LocalAwaiter GetAwaiter() => this;
            public void OnCompleted(Action continuation) => Resume = continuation;
            public int GetResult() => 16;
        }

        static async Task<int> WaitLocally() => await new LocalAwaiter();

        sealed class CriticalAwaiter : System.Runtime.CompilerServices.ICriticalNotifyCompletion
        {
            public Action Resume;
            public bool IsCompleted => false;
            public CriticalAwaiter GetAwaiter() => this;
            public void OnCompleted(Action continuation) => throw new Exception("wrong await path");
            public void UnsafeOnCompleted(Action continuation) => Resume = continuation;
            public int GetResult() => 18;
        }

        static async Task<int> WaitCritical(CriticalAwaiter awaiter) => await awaiter;

        public static void NeoStep20CriticalAwaiter()
        {
            var awaiter = new CriticalAwaiter();
            var task = WaitCritical(awaiter);
            if (task.IsFaulted) task.GetAwaiter().GetResult();
            if (task.IsCompleted || awaiter.Resume == null) throw new Exception("critical registration");
            awaiter.Resume();
            if (!task.IsCompleted || task.GetAwaiter().GetResult() != 18) throw new Exception("critical resume");
        }

        public static void NeoStep20LocalAwaiter()
        {
            var task = WaitLocally();
            if (task.IsFaulted) task.GetAwaiter().GetResult();
            if (task.IsCompleted || LocalAwaiter.Resume == null) throw new Exception("local awaiter registration");
            LocalAwaiter.Resume();
            LocalAwaiter.Resume = null;
            if (!task.IsCompleted || task.GetAwaiter().GetResult() != 16) throw new Exception("local awaiter resume");
        }

        static IEnumerable<int> Numbers()
        {
            try
            {
                yield return 3;
                yield return 4;
            }
            finally { disposed++; }
        }

        public static void NeoStep20Yield()
        {
            disposed = 0;
            var values = Numbers();
            foreach (int value in values)
                if (value == 3) break;
            if (disposed != 1) throw new Exception("early exit");
            int sum = 0;
            foreach (int value in values) sum += value;
            if (sum != 7 || disposed != 2) throw new Exception("repeat enumeration");
        }

        public static void NeoStep20YieldToHost()
        {
            disposed = 0;
            var values = Numbers();
            if (NeoStep18CLRHost.SumSequence(values, values) != 7 || disposed != 1)
                throw new Exception("host enumeration");
        }

        static async IAsyncEnumerable<int> AsyncNumbers(Task gate)
        {
            try
            {
                yield return 1;
                await gate;
                yield return 2;
            }
            finally { disposed++; }
        }

        static async Task<int> Collect(Task gate)
        {
            int sum = 0;
            await foreach (int value in AsyncNumbers(gate)) sum += value;
            return sum;
        }

        public static void NeoStep20AsyncYield()
        {
            disposed = 0;
            var probe = AsyncNumbers(Task.CompletedTask).GetAsyncEnumerator();
            if (!probe.MoveNextAsync().Result || probe.Current != 1) throw new Exception("first yield");
            probe.DisposeAsync().GetAwaiter().GetResult();
            if (disposed != 1) throw new Exception("early dispose");
            disposed = 0;
            var gate = new TaskCompletionSource<bool>();
            var result = Collect(gate.Task);
            if (result.IsFaulted) result.GetAwaiter().GetResult();
            if (result.IsCompleted) throw new Exception("missing suspension");
            gate.SetResult(true);
            if (result.GetAwaiter().GetResult() != 3 || disposed != 1) throw new Exception("async enumeration");
            var cancel = new TaskCompletionSource<bool>();
            var cancelled = Collect(cancel.Task);
            cancel.SetCanceled();
            try
            {
                cancelled.GetAwaiter().GetResult();
                throw new Exception("missing cancellation");
            }
            catch (OperationCanceledException)
            {
                if (disposed != 2) throw new Exception("cancellation cleanup");
            }
        }
        struct Cursor : INeoCursor<int>
        {
            int index;
            bool INeoCursor<int>.MoveNext() => ++index <= 10;
            public int Current => index;
            public void Dispose() => index = -1;
        }

        static int Sum<T>(ref T cursor) where T : struct, INeoCursor<int>
        {
            int sum = 0;
            while (cursor.MoveNext()) sum += cursor.Current;
            cursor.Dispose();
            return sum;
        }

        public static void NeoStep20Constrained()
        {
            var cursor = new Cursor();
            var copy = cursor;
            if (Sum(ref cursor) != 55 || cursor.Current != -1 || copy.Current != 0)
                throw new Exception("constrained");
        }

        class BaseCursor : INeoCursor<int>
        {
            public virtual bool MoveNext() => false;
            public int Current => 1;
            public void Dispose() { }
        }

        sealed class DerivedCursor : BaseCursor
        {
            public override bool MoveNext() => true;
        }

        public static void NeoStep20Inherited()
        {
            INeoCursor<int> cursor = new DerivedCursor();
            if (!cursor.MoveNext() || cursor.Current != 1) throw new Exception("inherited");
        }

        public static void NeoStep20ClrConstrained()
        {
            var counter = new NeoCounter();
            if (Sum(ref counter) != 55 || counter.Current != -1) throw new Exception("CLR constrained");
        }

        public static void NeoStep20Boxed()
        {
            INeoCursor<int> cursor = new Cursor();
            if (!cursor.MoveNext() || cursor.Current != 1) throw new Exception("boxed");
        }

        public static void NeoStep20Counter()
        {
            var counter = new NeoCounter();
            int sum = 0;
            while (counter.MoveNext()) sum += counter.Current;
            counter.Dispose();
            if (sum != 55 || counter.Current != -1) throw new Exception("counter");
        }

        static async HostValueTask<int> Custom(HostValueTask<int> task) => await task + 1;

        public static void NeoStep20Custom()
        {
            var source = new HostCompletionSource<int>();
            if (NeoStep20CLRHost.Finish(source, Custom(source.Task)) != 42) throw new Exception("custom");
        }

        static async Task Fail(Task gate, bool cancel)
        {
            await gate;
            if (cancel) throw new OperationCanceledException();
            throw new InvalidOperationException();
        }

        public static void NeoStep20Failure()
        {
            NeoStep20CLRHost.Verify(Fail(Task.CompletedTask, false), false);
            var gate = new TaskCompletionSource<int>();
            var task = Fail(gate.Task, true);
            gate.SetResult(1);
            NeoStep20CLRHost.Verify(task, true);
            gate = new TaskCompletionSource<int>();
            task = Fail(gate.Task, false);
            gate.SetResult(1);
            NeoStep20CLRHost.Verify(task, false);
        }

        static async ValueTask Wait(Task gate) => await gate;
        static async ValueTask<int> Nested(Task gate, string label)
        {
            await Wait(gate);
            return await Increment(label.Length);
        }

        sealed class Connection
        {
            public int Resumed;

            public async void WaitForConnection(Task<bool> connected)
            {
                if (await connected) Resumed++;
            }
        }

        public static void NeoStep20AsyncVoidConnection()
        {
            var connection = new Connection();
            var gate = new TaskCompletionSource<bool>();
            connection.WaitForConnection(gate.Task);
            if (connection.Resumed != 0) throw new Exception("resumed before connection");
            gate.SetResult(true);
            if (connection.Resumed != 1) throw new Exception("connection continuation lost");
        }

        public static void NeoStep20Concurrent()
        {
            var a = new TaskCompletionSource<int>();
            var b = new TaskCompletionSource<int>();
            var first = Nested(a.Task, "one");
            var second = Nested(b.Task, "second");
            b.SetResult(0);
            if (second.GetAwaiter().GetResult() != 7 || first.IsCompleted)
                throw new Exception("pending state machines aliased");
            a.SetResult(0);
            if (first.GetAwaiter().GetResult() != 4) throw new Exception("stale state");
        }

        public static void NeoStep20Nested()
        {
            var gate = new TaskCompletionSource<int>();
            var task = Nested(gate.Task, "test");
            gate.SetResult(0);
            if (task.GetAwaiter().GetResult() != 5) throw new Exception("nested");
        }

        static async Task<int> TaskIncrement(int x)
        {
            await Task.CompletedTask;
            return x + 1;
        }

        public static void NeoStep20TaskSync()
        {
            if (TaskIncrement(41).GetAwaiter().GetResult() != 42) throw new Exception("task");
        }

        public static void NeoStep20LongCounter()
        {
            var counter = new NeoCounter();
            int sum = 0;
            for (int i = 0; i < 100; i++)
            {
                counter.MoveNext();
                sum += counter.Current;
            }
            if (sum != 5050) throw new Exception("counter sum");
        }

        static async ValueTask<int> Increment(int x)
        {
            await Task.CompletedTask;
            return x + 1;
        }

        public static void NeoStep20Sync()
        {
            if (Increment(41).GetAwaiter().GetResult() != 42) throw new Exception("sync");
        }

        static async Task<int> Twice(Task<int> first, Task<int> second)
        {
            int value = await first;
            return value + await second;
        }

        public static void NeoStep20OneSuspension()
        {
            var first = new TaskCompletionSource<int>();
            var second = new TaskCompletionSource<int>();
            second.SetResult(12);
            var task = Twice(first.Task, second.Task);
            first.SetResult(30);
            if (task.GetAwaiter().GetResult() != 42) throw new Exception("one suspension");
        }

        public static void NeoStep20Resume()
        {
            var a = new TaskCompletionSource<int>();
            var b = new TaskCompletionSource<int>();
            var task = Twice(a.Task, b.Task);
            if (task.IsCompleted) throw new Exception("early");
            a.SetResult(30);
            b.SetResult(12);
            if (task.GetAwaiter().GetResult() != 42) throw new Exception("resume");
        }
    }
}
