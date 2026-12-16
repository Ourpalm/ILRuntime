using System;
using ILRuntimeTest.TestFramework;
using System.Threading.Tasks;

namespace TestCases
{
    public static class NeoStep20Test
    {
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
