using System;
using System.Runtime.CompilerServices;
using ILRuntimeTest.TestBase;
using ILRuntimeTest.TestFramework;

namespace TestCases
{
    public static class NeoStep18Test
    {
        sealed class TupleItem : TestClass3 { }

        public static void NeoStep18ClrBaseArrayAdaptor()
        {
            var item = new TupleItem();
            var items = new TestClass3[1];
            items[0] = item;
            Check(ReferenceEquals(items[0], item));
            object[] objects = items;
            try
            {
                objects[0] = new object();
                throw new Exception("CLR base array accepted an incompatible object");
            }
            catch (ArrayTypeMismatchException) { }
            Check(ReferenceEquals(items[0], item));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static (TupleItem[] items, int count) MakeArrayTuple(TupleItem[] items) => (items, items.Length);

        public static void NeoStep18ArrayTupleAdaptor()
        {
            NeoStep18CLRHost.RegisterArrayTupleConstructor();
            var first = new TupleItem();
            var items = new[] { first, null };
            var (result, count) = MakeArrayTuple(items);
            Check(count == 2 && ReferenceEquals(result, items));
            Check(ReferenceEquals(result[0], first) && result[1] == null);
            var second = new TupleItem();
            result[1] = second;
            Check(ReferenceEquals(items[1], second));
            Check(MakeArrayTuple(new TupleItem[0]).count == 0);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static ValueTuple<TestClass3, int> MakeTuple(TestClass3 item) => new ValueTuple<TestClass3, int>(item, 37);

        public static void NeoStep18TupleAdaptor()
        {
            NeoStep18CLRHost.RegisterTupleConstructor();
            var item = new TupleItem();
            var tuple = MakeTuple(item);
            Check(ReferenceEquals(tuple.Item1, item) && tuple.Item2 == 37);
            Check(MakeTuple(null).Item1 == null);
        }

        struct Nested
        {
            public int Number;
            public string Text;
        }

        struct Value
        {
            public Nested Inner;
            public string Text;

            [MethodImpl(MethodImplOptions.NoInlining)]
            public Value(ref int count, string text, Exception failure)
            {
                Inner = default(Nested);
                Assign(ref Inner, ref count, text);
                Text = text;
                if (failure != null)
                    throw failure;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Assign(ref Nested nested, ref int count, string text)
        {
            nested.Number = ++count;
            nested.Text = text;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Check(bool condition)
        {
            if (!condition)
                throw new Exception("Step 18 assertion failed.");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static Value Construct(ref int count, string text, Exception failure)
        {
            return new Value(ref count, text, failure);
        }

        public static void NeoStep18IlValueAndRollback()
        {
            int count = 1;
            var value = Construct(ref count, "original", null);
            var failure = new ArgumentException("constructor");
            try
            {
                value = Construct(ref count, "discarded", failure);
                Check(false);
            }
            catch (ArgumentException caught)
            {
                Check(ReferenceEquals(caught, failure));
            }
            Check(count == 3 && value.Inner.Number == 2 && value.Inner.Text == "original" && value.Text == "original");
            value = Construct(ref count, "retried", null);
            Check(count == 4 && value.Inner.Number == 4 && value.Inner.Text == "retried" && value.Text == "retried");
        }

        public static void NeoStep18IlNewobjZeroesEachTime()
        {
            NeoStep18CLRHost.TestRepeatedIlConstruction();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static DateTime ConstructDate(int year)
        {
            return new DateTime(year, 2, 3);
        }

        public static void NeoStep18ClrBoxedAndBinder()
        {
            var date = ConstructDate(2020);
            Check(date.Year == 2020 && date.Month == 2 && date.Day == 3);
            CheckVector(new TestVector3(1.5f, 2.5f, 3.5f));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void CheckVector(TestVector3 value)
        {
            Check(value.X == 1.5f && value.Y == 2.5f && value.Z == 3.5f);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static NeoStep18ClrValue ConstructClrValue(string prefix, NeoStep18Payload payload, ref int count)
        {
            return new NeoStep18ClrValue(prefix, payload, ref count);
        }

        public static void NeoStep18ClrInlineArgumentsAndResult()
        {
            NeoStep18Payload payload = default;
            payload.Number = 4;
            payload.Text = "payload";
            int count = 3;
            var value = ConstructClrValue("inline-", payload, ref count);
            Check(count == 7 && value.Payload.Number == 7 && value.Payload.Text == "inline-payload");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static NeoStep18RedirectedValue ConstructRedirected(int number, string text, Exception failure)
        {
            return new NeoStep18RedirectedValue(number, text, failure);
        }

        public static void NeoStep18RedirectionRollback()
        {
            NeoStep18RedirectedValue.Register(TestSession.LastSession.Appdomain);
            var value = ConstructRedirected(1, "original", null);
            var failure = new ArgumentException("redirected constructor");
            for (int i = 0; i < 3; i++)
            {
                try
                {
                    value = ConstructRedirected(2, "discarded", failure);
                    Check(false);
                }
                catch (ArgumentException caught)
                {
                    Check(ReferenceEquals(caught, failure));
                }
                Check(value.Number == 1 && value.Text == "original");
            }
            value = ConstructRedirected(3, "retried", null);
            Check(value.Number == 3 && value.Text == "retried");
        }
    }
}
