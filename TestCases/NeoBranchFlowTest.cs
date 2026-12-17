using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace TestCases
{
    public static class NeoBranchFlowTest
    {
        sealed class Node
        {
            public int Id;
            public Node Next;

            [MethodImpl(MethodImplOptions.NoInlining)]
            public int Read() => Id;
        }

        struct Record
        {
            public Node Owner;
            public long Stamp;
        }

        static void Check(long actual, long expected, int path)
        {
            if (actual != expected)
                throw new Exception($"Path {path}: expected {expected}, got {actual}");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static Node Make(int id) => new Node { Id = id };

        // Each bit independently controls one branch. The expected table is
        // indexed directly so the oracle does not repeat the tested branches.
        static int Cross(Node a, Node b, Node c, bool preferA)
        {
            Node first;
            if (preferA && a != null) first = a;
            else if (b != null) first = b;
            else first = c ?? Make(4);

            if (first == a || (c != null && first != b))
                return first.Read() * 10 + (b ?? Make(5)).Read();
            return first.Read() * 10 + (a ?? c ?? Make(6)).Read();
        }

        public static void NeoBranchCross()
        {
            int[] expected = { 46, 41, 26, 21, 35, 35, 23, 21, 46, 15, 26, 12, 35, 15, 23, 12 };
            for (int i = 0; i < expected.Length; i++)
                Check(Cross((i & 1) != 0 ? Make(1) : null, (i & 2) != 0 ? Make(2) : null,
                    (i & 4) != 0 ? Make(3) : null, i >= 8), expected[i], i);
        }

        static long Walk(Node[] nodes, int limit)
        {
            long result = 0;
            for (int i = 0; i < nodes.Length; i++)
            {
                if (i == limit) break;
                var n = nodes[i];
                if (n == null) continue;
                do
                {
                    result = result * 10 + (n.Next != null ? n.Next.Read() : n.Read());
                    n = n.Next;
                } while (n != null);
            }
            return result;
        }

        public static void NeoBranchLoops()
        {
            var a = Make(1);
            a.Next = Make(2);
            a.Next.Next = Make(3);
            Node[] nodes = { null, a, Make(4), null, a.Next, Make(5) };
            long[] expected = { 0, 0, 233, 2334, 2334, 233433, 2334335 };
            for (int i = 0; i < expected.Length; i++)
                Check(Walk(nodes, i), expected[i], i);
        }

        static int Recover(Node n, bool fail, ref int trace)
        {
            try
            {
                trace = 1;
                if (fail) throw new InvalidOperationException();
                return (n ?? Make(7)).Read();
            }
            catch (InvalidOperationException)
            {
                trace = trace * 10 + 2;
                return n != null ? n.Read() + 10 : 17;
            }
            finally
            {
                trace = trace * 10 + (n?.Read() ?? 3);
            }
        }

        public static void NeoBranchExceptionExit()
        {
            int[] values = { 7, 9, 17, 19 };
            int[] traces = { 13, 19, 123, 129 };
            for (int i = 0; i < 4; i++)
            {
                int trace = 0;
                Check(Recover((i & 1) != 0 ? Make(9) : null, i >= 2, ref trace), values[i], i);
                Check(trace, traces[i], i);
            }
        }

        static T Choose<T>(bool left, T a, T b) => left ? a : b;

        public static void NeoBranchGenericStruct()
        {
            var a = new Record { Owner = Make(1), Stamp = 0x123456789L };
            var b = new Record { Owner = Make(2), Stamp = -0x234567891L };
            var x = Choose(true, a, b);
            var y = Choose(false, a, b);
            Check(x.Stamp, 0x123456789L, 0);
            Check(y.Stamp, -0x234567891L, 1);
            if (x.Owner != a.Owner || y.Owner != b.Owner)
                throw new Exception("Wrong embedded reference");
            x.Stamp = 0;
            Check(a.Stamp, 0x123456789L, 2);
        }

        static int Mark(int digit, ref int log)
        {
            log = log * 10 + digit;
            return digit;
        }

        static int Evaluate(Node n, bool first, ref int log)
        {
            return Mark(1, ref log) * 100 + (n ?? Make(Mark(2, ref log))).Read() * 10
                + (first ? Mark(3, ref log) : Mark(4, ref log));
        }

        public static void NeoBranchEvaluationOrder()
        {
            int[] results = { 124, 194, 123, 193 };
            int[] logs = { 124, 14, 123, 13 };
            for (int i = 0; i < 4; i++)
            {
                int log = 0;
                Check(Evaluate((i & 1) != 0 ? Make(9) : null, i >= 2, ref log), results[i], i);
                Check(log, logs[i], i);
            }
        }

        static double Mixed(bool wide, bool positive, Node n, double scale)
        {
            long bias = wide ? 0x100000000L : -0x200000000L;
            return bias + (positive ? scale : -scale) * (n ?? Make(3)).Read();
        }

        public static void NeoBranchMixedWidths()
        {
            double[] expected =
            {
                -8589934599.5, 4294967288.5, -8589934584.5, 4294967303.5,
                -8589934604.5, 4294967283.5, -8589934579.5, 4294967308.5
            };
            for (int i = 0; i < expected.Length; i++)
            {
                double value = Mixed((i & 1) != 0, (i & 2) != 0, i >= 4 ? Make(5) : null, 2.5);
                if (value != expected[i]) throw new Exception($"Mixed widths path {i}: {value}");
            }
        }

        static long NullableId(Node n, long? alternate)
            => n?.Next?.Read() ?? alternate ?? -1L;

        public static void NeoBranchNullable()
        {
            var root = Make(1);
            Check(NullableId(null, null), -1, 0);
            Check(NullableId(root, 0x100000003L), 0x100000003L, 1);
            root.Next = Make(0);
            Check(NullableId(root, 42L), 0, 2);
            root.Next.Id = -12;
            Check(NullableId(root, null), -12, 3);
        }

        static void Update(bool left, int[] a, int[] b, Node n)
        {
            ref int slot = ref (left ? ref a[1] : ref b[0]);
            slot += (n ?? Make(7)).Read();
        }

        public static void NeoBranchArrayAlias()
        {
            int[] a = { 10, 20 };
            int[] b = { 30, 40 };
            Update(true, a, b, null);
            Update(false, a, b, Make(11));
            Check(a[0], 10, 0);
            Check(a[1], 27, 1);
            Check(b[0], 41, 2);
            Check(b[1], 40, 3);
            Update(false, a, a, Make(5));
            Check(a[0], 15, 4);
            Check(a[1], 27, 5);
        }

        static int Dispatch(int code, Node n)
        {
            int trace = 0;
            switch (code)
            {
                case 0:
                    trace = 1;
                    goto case 2;
                case 1:
                    trace = 2;
                    goto case 3;
                case 2:
                    trace = trace * 10 + (n?.Read() ?? 3);
                    if (n == null) goto default;
                    goto case 3;
                case 3:
                    return trace * 10 + (n ?? Make(4)).Read();
                default:
                    return trace * 10 + 5;
            }
        }

        public static void NeoBranchSwitchEdges()
        {
            int[] empty = { 135, 24, 35, 4, 5 };
            int[] present = { 199, 29, 99, 9, 5 };
            for (int i = 0; i < empty.Length; i++)
            {
                Check(Dispatch(i, null), empty[i], i);
                Check(Dispatch(i, Make(9)), present[i], i);
            }
        }

        static async Task<int> ConditionalAwait(Node n, Task<int> left, Task<int> right)
        {
            int before = (n ?? Make(7)).Read();
            int result = n == null ? await left : await right;
            return before * 10000 + result * 100 + (n?.Read() ?? 3);
        }

        public static void NeoBranchAwaitArms()
        {
            var node = Make(9);
            var left = new TaskCompletionSource<int>();
            var right = new TaskCompletionSource<int>();
            var a = ConditionalAwait(null, left.Task, right.Task);
            var b = ConditionalAwait(node, left.Task, right.Task);
            node.Id = 11;
            left.SetResult(12);
            if (!a.IsCompleted || b.IsCompleted) throw new Exception("Wrong await arm");
            Check(a.GetAwaiter().GetResult(), 71203, 0);
            right.SetResult(34);
            if (!b.IsCompleted) throw new Exception("Missing right arm");
            Check(b.GetAwaiter().GetResult(), 93411, 1);
            Check(ConditionalAwait(node, left.Task, right.Task).GetAwaiter().GetResult(), 113411, 2);
        }

        static async Task<int> Send(int id, Task<int> gate)
        {
            int reply = await gate;
            return id * 1000 + reply;
        }

        static Task<int> Abort(Node current, Node training, Task<int> gate)
        {
            int id = training != null ? training.Read() : current.Read();
            return Send(id, gate);
        }

        public static void NeoBranchAsyncArguments()
        {
            var current = Make(100);
            var training = Make(201);
            var a = new TaskCompletionSource<int>();
            var b = new TaskCompletionSource<int>();
            var first = Abort(current, null, a.Task);
            var second = Abort(current, training, b.Task);
            current.Id = training.Id = 0;
            if (first.IsCompleted || second.IsCompleted) throw new Exception("Premature completion");
            b.SetResult(12);
            if (!second.IsCompleted || first.IsCompleted) throw new Exception("Wrong continuation");
            Check(second.GetAwaiter().GetResult(), 201012, 1);
            a.SetResult(34);
            if (!first.IsCompleted) throw new Exception("Missing continuation");
            Check(first.GetAwaiter().GetResult(), 100034, 0);
            Check(Abort(Make(111), null, a.Task).GetAwaiter().GetResult(), 111034, 2);
        }
    }
}
