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
