using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ILRuntimeTest;
using ILRuntimeTest.TestFramework;
using ILRuntime.Runtime.CLRBinding;

namespace TestCases
{
    // Each entry returns the number of operations in one checked batch.
    static class HotfixPerformance
    {
        const int Count = 500000;
        const long IndexSum = (long)Count * (Count - 1) / 2;
        const int AsyncCount = 2000;

        sealed class VectorOwner
        {
            public TestVector3 Bound;
            public UnboundBenchmarkVector Unbound;
            public BlittableBenchmarkVector Blittable;
            public AutoInlineBenchmarkVector AutoInline;
        }

        [ILRuntimeTest(IsPerformanceTest = true)]
        public static int BoundVectorField()
        {
            var owner = new VectorOwner();
            for (int i = 0; i < Count; i++)
                owner.Bound.X++;
            return CheckVector(owner.Bound.X, Count);
        }

        [SkipCLRBindingGeneration]
        [ILRuntimeTest(IsPerformanceTest = true)]
        public static int UnboundVectorField()
        {
            var owner = new VectorOwner();
            for (int i = 0; i < Count; i++)
                owner.Unbound.X++;
            return CheckVector(owner.Unbound.X, Count);
        }

        [ILRuntimeTest(IsPerformanceTest = true)]
        public static int BoundVectorMethod()
        {
            var owner = new VectorOwner();
            owner.Bound.X = 3;
            owner.Bound.Y = 4;
            for (int i = 0; i < Count; i++)
                owner.Bound.Normalize();
            return CheckVector(owner.Bound.X, 0.6f);
        }

        [SkipCLRBindingGeneration]
        [ILRuntimeTest(IsPerformanceTest = true)]
        public static int UnboundVectorMethod()
        {
            var owner = new VectorOwner();
            owner.Unbound.X = 3;
            owner.Unbound.Y = 4;
            for (int i = 0; i < Count; i++)
                owner.Unbound.Normalize();
            return CheckVector(owner.Unbound.X, 0.6f);
        }

        [SkipCLRBindingGeneration]
        [ILRuntimeTest(IsPerformanceTest = true)]
        public static int BlittableVectorField()
        {
            var owner = new VectorOwner();
            for (int i = 0; i < Count; i++)
                owner.Blittable.X++;
            return CheckVector(owner.Blittable.X, Count);
        }

        [SkipCLRBindingGeneration]
        [ILRuntimeTest(IsPerformanceTest = true)]
        public static int BlittableVectorMethod()
        {
            var owner = new VectorOwner();
            owner.Blittable.X = 3;
            owner.Blittable.Y = 4;
            for (int i = 0; i < Count; i++)
                owner.Blittable.Normalize();
            return CheckVector(owner.Blittable.X, 0.6f);
        }

        [SkipCLRBindingGeneration]
        [ILRuntimeTest(IsPerformanceTest = true)]
        public static int AutoInlineVectorField()
        {
            var owner = new VectorOwner();
            for (int i = 0; i < Count; i++)
                owner.AutoInline.X++;
            return CheckVector(owner.AutoInline.X, Count);
        }

        static int CheckVector(float actual, float expected)
        {
            if (actual != expected)
                throw new InvalidOperationException($"Expected {expected}, got {actual}");
            return Count;
        }

        interface ICounter
        {
            void Increment();
        }

        sealed class Counter : ICounter
        {
            public int Value;
            public Counter(int value) { Value = value; }
            public void Increment() { Value++; }
            public void Add(int amount) { Value += amount; }
        }

        interface ISkill
        {
            int Tick(int regen, int cost);
        }

        sealed class Skill : ISkill
        {
            public int Energy;
            public int Cooldown;
            public int Casts;

            public int Tick(int regen, int cost)
            {
                Energy += regen;
                if (Energy > 12)
                    Energy = 12;
                if (Cooldown > 0)
                    Cooldown--;
                if (Cooldown == 0 && Energy >= cost)
                {
                    Energy -= cost;
                    Cooldown = 4;
                    Casts++;
                }
                return Energy;
            }
        }

        static int CheckSkill(Skill skill, int total)
        {
            // Four ticks per cast. Energy sums to 12, then 20, then 5+7+10+4 per cycle.
            Check(skill.Energy, 4);
            Check(skill.Cooldown, 4);
            Check(skill.Casts, Count / 4);
            return Check(total, 12 + 20 + (Count / 4 - 2) * 26);
        }

        sealed class Fibonacci
        {
            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
            public int Calculate(int n)
            {
                if (n < 2)
                    return n;
                return Calculate(n - 1) + Calculate(n - 2);
            }
        }

        struct Position
        {
            public int X, Y, Z;
            public void Move() { X += Y + Z; }
        }

        static Position Move(Position p)
        {
            p.Move();
            return p;
        }

        static void MoveRef(ref Position p) => p.Move();

        static async ValueTask<int> IncrementAsync(int value)
        {
            await Task.CompletedTask;
            return value + 1;
        }

        static async ValueTask<int> ResumeAsync(Task<int> gate) => await gate + 1;

        static int Check(long actual, long expected, int iterations = Count)
        {
            if (actual != expected)
                throw new InvalidOperationException($"Expected {expected}, got {actual}");
            return iterations;
        }

        [ILRuntimeTest(IsPerformanceTest = true)]
        public static int Loop()
        {
            int value = 0;
            for (int i = 0; i < Count; i++)
            {
                value++;
            }
            return Check(value, Count);
        }

        [ILRuntimeTest(IsPerformanceTest = true)]
        public static int CreateInstance()
        {
            int value = 0;
            for (int i = 0; i < Count; i++)
            {
                value = new Counter(value + 1).Value;
            }
            return Check(value, Count);
        }

        [ILRuntimeTest(IsPerformanceTest = true)]
        public static int InstanceField()
        {
            var counter = new Counter(0);
            for (int i = 0; i < Count; i++)
            {
                counter.Value++;
            }
            return Check(counter.Value, Count);
        }

        [ILRuntimeTest(IsPerformanceTest = true)]
        public static int InstanceCall()
        {
            var counter = new Counter(0);
            for (int i = 0; i < Count; i++)
            {
                counter.Increment();
            }
            return Check(counter.Value, Count);
        }

        [ILRuntimeTest(IsPerformanceTest = true)]
        public static int ComplexInstanceCall()
        {
            var skill = new Skill();
            int total = 0;
            for (int i = 0; i < Count; i++)
                total += skill.Tick(1 + (i & 3), 8);
            return CheckSkill(skill, total);
        }

        [ILRuntimeTest(IsPerformanceTest = true)]
        public static int ComplexInterfaceCall()
        {
            var skill = new Skill();
            ISkill target = skill;
            int total = 0;
            for (int i = 0; i < Count; i++)
                total += target.Tick(1 + (i & 3), 8);
            return CheckSkill(skill, total);
        }

        [ILRuntimeTest(IsPerformanceTest = true)]
        public static int RecursiveFibonacci()
        {
            // Count all calls including the root and leaves: C(n) = 2 * F(n + 1) - 1.
            const int calls = 2 * 317811 - 1;
            return Check(new Fibonacci().Calculate(27), 196418, calls);
        }

        [ILRuntimeTest(IsPerformanceTest = true)]
        public static int InterfaceCall()
        {
            var counter = new Counter(0);
            ICounter target = counter;
            for (int i = 0; i < Count; i++)
            {
                target.Increment();
            }
            return Check(counter.Value, Count);
        }

        [ILRuntimeTest(IsPerformanceTest = true)]
        public static int StructMethod()
        {
            var p = new Position { Y = 1, Z = 2 };
            for (int i = 0; i < Count; i++)
            {
                p.Move();
            }
            return Check(p.X, 3 * Count);
        }

        [ILRuntimeTest(IsPerformanceTest = true)]
        public static int StructByValue()
        {
            var p = new Position { Y = 1, Z = 2 };
            for (int i = 0; i < Count; i++)
            {
                p = Move(p);
            }
            return Check(p.X, 3 * Count);
        }

        [ILRuntimeTest(IsPerformanceTest = true)]
        public static int StructByRef()
        {
            var p = new Position { Y = 1, Z = 2 };
            for (int i = 0; i < Count; i++)
            {
                MoveRef(ref p);
            }
            return Check(p.X, 3 * Count);
        }

        [ILRuntimeTest(IsPerformanceTest = true)]
        public static int IntArray()
        {
            var values = new int[256];
            long total = 0;
            for (int i = 0; i < Count; i++)
            {
                values[i & 255] = i;
                total += values[i & 255];
            }
            return Check(total, IndexSum);
        }

        [ILRuntimeTest(IsPerformanceTest = true)]
        public static int StructArray()
        {
            var values = new Position[256];
            long total = 0;
            for (int i = 0; i < Count; i++)
            {
                values[i & 255].X = i;
                total += values[i & 255].X;
            }
            return Check(total, IndexSum);
        }

        [ILRuntimeTest(IsPerformanceTest = true)]
        public static int BoxStruct()
        {
            var p = new Position { Y = 1, Z = 2 };
            int total = 0;
            for (int i = 0; i < Count; i++)
            {
                object boxed = p;
                total += ((Position)boxed).Y;
            }
            return Check(total, Count);
        }

        [ILRuntimeTest(IsPerformanceTest = true)]
        public static int ClrCall()
        {
            long total = 0;
            for (int i = 0; i < Count; i++)
            {
                total += Math.Abs(-i);
            }
            return Check(total, IndexSum);
        }

        [ILRuntimeTest(IsPerformanceTest = true)]
        public static int DelegateToClr()
        {
            Func<int, int> abs = Math.Abs;
            long total = 0;
            for (int i = 0; i < Count; i++)
            {
                total += abs(-i);
            }
            return Check(total, IndexSum);
        }

        [ILRuntimeTest(IsPerformanceTest = true)]
        public static int DelegateFromClr()
        {
            var counter = new Counter(0);
            var values = new int[100];
            for (int j = 0; j < values.Length; j++) values[j] = 1;
            Action<int> add = counter.Add;
            for (int i = 0; i < Count / 100; i++)
            {
                Array.ForEach(values, add);
            }
            return Check(counter.Value, Count);
        }

        [ILRuntimeTest(IsPerformanceTest = true)]
        public static int DictionaryLookup()
        {
            var map = new Dictionary<int, Counter>();
            for (int j = 0; j < 256; j++) map.Add(j, new Counter(1));
            int total = 0;
            for (int i = 0; i < Count; i++)
            {
                total += map[i & 255].Value;
            }
            return Check(total, Count);
        }

        [ILRuntimeTest(IsPerformanceTest = true)]
        public static int ValueTaskCompleted()
        {
            int value = 0;
            for (int i = 0; i < AsyncCount; i++)
            {
                value = IncrementAsync(value).GetAwaiter().GetResult();
            }
            return Check(value, AsyncCount, AsyncCount);
        }

        [ILRuntimeTest(IsPerformanceTest = true)]
        public static int ValueTaskResume()
        {
            int value = 0;
            for (int i = 0; i < AsyncCount; i++)
            {
                var gate = new TaskCompletionSource<int>();
                var pending = ResumeAsync(gate.Task);
                gate.SetResult(value);
                value = pending.GetAwaiter().GetResult();
            }
            return Check(value, AsyncCount, AsyncCount);
        }
    }
}
