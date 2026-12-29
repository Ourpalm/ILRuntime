using System;

namespace Example
{
    public class ExternalBase : Exception, IDisposable
    {
        public int Code;
        public override string ToString() => "external";
        void IDisposable.Dispose() { }
    }
    public sealed class Derived : ExternalBase
    {
        public static string Describe(object value) => value.ToString();
    }
    public enum Flavor { Lime = 11, Plum = 17 }

    public static class Counter<T>
    {
        static int value;
        static Counter() { value = 10; }
        public static int Next() => ++value;
    }

    public static class Failing
    {
        public static int Value;
        static Failing() { throw new InvalidOperationException("fixture initializer"); }
        public static int Read() => Value;
    }

    [Obsolete("fixture attribute")]
    public static class Data
    {
        public static readonly int[] Values = { 4, 8, 15, 16, 23, 42 };
        public static int Runs;
        public static int Property { get; set; }
        static Data() { Runs++; }
        public static int Read(int index = 2)
        {
            var local = new int[] { 7, 11, 13, 17, 19 };
            return Values[index] + local[index] + Runs;
        }
        public static string Secret() => "uninvoked-literal-7ac8";
        public static int Counts() => Counter<int>.Next() * 100 + Counter<string>.Next();
        public static int EnumValue(Flavor value) => (int)value;
        public static int Dispatch()
        {
            IValue child = new Child { Number = 9 };
            return child.Value();
        }
    }

    public interface IValue { int Value(); }
    public class Parent { public virtual int Value() => 3; }
    public sealed class Child : Parent, IValue
    {
        public int Number;
        public string Label;
        public static long Total;
        public override int Value() => Number;
        public class Nested<T> { public T Item; }
        public static T Identity<T>(T value) => value;
        public static int Sum(int a, int b) => a + b;
        public static int DebugLeaf(int number)
        {
#line 701 "DebugFixture.cs"
            int doubled = number * 2;
            doubled += number;
            return doubled + 1;
        }
#line default
        public static int DebugCaller(int input)
        {
#line 711 "DebugFixture.cs"
            int first = DebugLeaf(input);
            return first + DebugLeaf(input + 1);
        }
#line default
        public static int DebugThrow(int number)
        {
#line 721 "DebugFixture.cs"
            throw new InvalidOperationException(number.ToString());
        }
#line default
        public static Type TypeOfChild() => typeof(Child);
        public static Type SameType() => typeof(Child);
        public static int Twice(Child value) => Identity(value.Number) + Identity(value.Number);
        public static string NameOfField() => "Number";
        public static string SameLiteral() => "Number";
        public static long Min() => long.MinValue;
        public static long Max() => long.MaxValue;
        public static float Single() => -1234.125f;
        public static double NegativeZero() => -0.0;
        public static int[,] Matrix(ref int[,] values) => values;
        public static int Select(int i)
        {
            try
            {
                switch (i)
                {
                    case 0: return Identity(5);
                    case 1: return Identity("text").Length;
                    case 2: return 7;
                    case 3: return 10;
                    default: throw new ArgumentException();
                }
            }
            catch (ArgumentException) { return -1; }
        }
    }
}
