#if ENABLE_NEO_MODE
using System;

namespace TestCases
{
    public static class NeoDefaultInterfaceTest
    {
        interface ICounter
        {
            int Value { get; set; }
            int Next() => ++Value;
            int Twice => Value * 2;
            int Sum(int a, int b, int c) => Value + a + b + c;
        }

        class Counter : ICounter
        {
            public int Value { get; set; }
        }

        struct ValueCounter : ICounter
        {
            public int Value { get; set; }
        }

        public static void DefaultPropertyAndDelegate()
        {
            ICounter counter = new Counter { Value = 10 };
            Func<int> next = counter.Next;
            if (next() != 11 || counter.Twice != 22)
                throw new Exception("Default member dispatch");
        }

        static int Advance<T>(ref T counter) where T : ICounter => counter.Next();

        static int Sum<T>(ref T counter, int count) where T : ICounter
        {
            int sum = 0;
            try
            {
                for (int i = 0; i < count; ++i) sum += counter.Sum(i, 2, 3);
            }
            finally { sum++; }
            return sum;
        }

        public static void DefaultStructCopy()
        {
            var value = new ValueCounter { Value = 5 };
            if (Advance(ref value) != 6 || value.Value != 5)
                throw new Exception("Constrained default must mutate a boxed copy");
            if (Sum(ref value, 2) != 22) throw new Exception("Constrained arguments");
            ICounter boxed = value;
            if (boxed.Next() != 6 || boxed.Value != 6 || value.Value != 5)
                throw new Exception("Boxed default must mutate the existing box");
            var reference = new Counter();
            if (Advance(ref reference) != 1 || reference.Value != 1)
                throw new Exception("Constrained reference");
        }

        interface IBase { int Read() => 1; }
        interface ILeft : IBase { int IBase.Read() => 2; }
        interface IRight : IBase { int IBase.Read() => 3; }
        interface IBoth : ILeft, IRight { int IBase.Read() => 4; }
        class Derived : IBoth { }
        class Explicit : Derived, IBase { int IBase.Read() => 5; }
        class Implicit : IBoth { public int Read() => 6; }
        interface IOther { int Read() => 7; }
        class Separate : IBase, IOther { int IOther.Read() => 8; }
        interface IRequired : IBase { abstract int IBase.Read(); }
        class Required : IRequired { public int Read() => 9; }

        public static void DefaultMostSpecific()
        {
            IBase value = new Derived();
            Func<int> read = value.Read;
            if (value.Read() != 4 || read() != 4 ||
                ((IBase)new Explicit()).Read() != 5 || ((IBase)new Implicit()).Read() != 6)
                throw new Exception("Interface precedence");
            var separate = new Separate();
            if (((IBase)separate).Read() != 1 || ((IOther)separate).Read() != 8 ||
                ((IBase)new Required()).Read() != 9)
                throw new Exception("Distinct interface slots");
        }

        interface IIdentity<T> { T Echo(T value) => value; }
        class Identity : IIdentity<int> { }
        interface IGeneric { T Echo<T>(T value) => value; }
        class Generic : IGeneric { }
        class GenericOverride : IGeneric { public T Echo<T>(T value) => default; }
        interface IReplace<T> : IIdentity<T> { T IIdentity<T>.Echo(T value) => default; }
        class Replacement : IReplace<int> { }

        public static void DefaultClosedInterface()
        {
            IIdentity<int> value = new Identity();
            if (value.Echo(42) != 42) throw new Exception("Closed interface");
            value = new Replacement();
            if (value.Echo(42) != 0) throw new Exception("Closed override");
            IGeneric generic = new Generic();
            if (generic.Echo(42) != 42 || generic.Echo("abc") != "abc")
                throw new Exception("Generic default method");
            generic = new GenericOverride();
            if (generic.Echo(42) != 0 || generic.Echo(1) != 0)
                throw new Exception("Generic class implementation");
        }
    }
}
#endif
