using System;
using System.Runtime.CompilerServices;
using ILRuntimeTest.TestFramework;

namespace TestCases
{
    static class NeoHeapDispatchTest
    {
        interface IValue
        {
            int Read();
        }

        class Parent
        {
            public int Number;
            public virtual int Read() => Number;
        }

        sealed class Child : Parent, IValue
        {
            public sbyte Small;
            public ushort Code;
            public long Wide;
            public float Ratio;
            public double Distance;
            public Parent Link;
            public override int Read() => Number + 1;
        }

        class FinalValue : IValue
        {
            public int Read() => 42;
        }

        sealed class NonInlineValue : IValue
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            public int Read() => 43;
        }

        public static void HeapFields()
        {
            var child = new Child
            {
                Number = 42, Small = -3, Code = 65535, Wide = 1L << 40,
                Ratio = 0.5f, Distance = -1.25, Link = new Parent { Number = 10 }
            };
            if (child.Number != 42 || child.Small != -3 || child.Code != 65535 ||
                child.Wide != 1L << 40 || child.Ratio != 0.5f || child.Distance != -1.25 ||
                child.Link.Number != 10)
                throw new InvalidOperationException("Incorrect IL heap field value");
            child.Link = null;
            if (child.Link != null) throw new InvalidOperationException("Reference field was not cleared");
        }

        public static void DispatchTargets()
        {
            var child = new Child { Number = 5 };
            Parent parent = child;
            IValue contract = child;
            if (child.Read() != 6 || parent.Read() != 6 || contract.Read() != 6 ||
                new FinalValue().Read() != 42 || new NonInlineValue().Read() != 43)
                throw new InvalidOperationException("Incorrect virtual call target");
        }

        // Neither method reads this, so only the call-site check can throw.
        public static void NullFinalReceiver()
        {
            int result;
            try { result = ((FinalValue)null).Read(); }
            catch (NullReferenceException)
            {
                if (!NeoDispatchTestHost.ChecksDevirtualizedReceiver) throw;
                return;
            }
            if (NeoDispatchTestHost.ChecksDevirtualizedReceiver || result != 42)
                throw new InvalidOperationException("Unexpected inlined null receiver behavior");
        }

        public static void NullNonInlineReceiver()
        {
            int result;
            try { result = ((NonInlineValue)null).Read(); }
            catch (NullReferenceException)
            {
                if (!NeoDispatchTestHost.ChecksDevirtualizedReceiver) throw;
                return;
            }
            if (NeoDispatchTestHost.ChecksDevirtualizedReceiver || result != 43)
                throw new InvalidOperationException("Unexpected non-inlined null receiver behavior");
        }

        [ILRuntimeTest.ILRuntimeTest(ExpectException = typeof(NullReferenceException))]
        public static int NullHeapField() => ((Child)null).Number;
    }
}
