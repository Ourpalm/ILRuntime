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

        struct LocalPairItem { public int Value; }

        public static void NeoStep18TupleValueCopy()
        {
            var pair = (Item: new LocalPairItem { Value = 12 }, Text: "a");
            var copy = pair;
            copy.Item.Value++;
            Check(pair.Item.Value == 12 && copy.Item.Value == 13 && copy.Text == "a");
            (int Id, int Number)? entry = (7, 8);
            Check(entry.Value.Id == 7 && entry.Value.Number == 8);
        }

        public static void NeoStep18LanguageValues()
        {
            var pair = (Id: 3, Name: "x");
            var copy = pair;
            copy.Id++;
            if (pair.Id != 3 || copy.Id != 4 || copy.Name != "x") throw new Exception("tuple");
            int[] values = { 1, 2, 3, 4 };
            Index end = ^1;
            Range range = 1..end;
            var cut = values[range];
            if (cut.Length != 2 || cut[0] != 2 || values[end] != 4) throw new Exception("range");
            var offsets = range.GetOffsetAndLength(values.Length);
            Check(offsets.Offset == 1 && offsets.Length == 2 && end.IsFromEnd && end.Value == 1);
            var fields = (1, "second", 3, 4, 5, 6, 7, 8, 9);
            Check(fields.Item2 == "second" && fields.Item9 == 9);
            var nested = (first: (2, "text"), last: 4);
            var duplicates = new[] { nested };
            Check(duplicates[0].first.Item2 == "text" && duplicates[0].last == 4);
            Check(pair.Equals((3, "x")) && pair.GetHashCode() == (3, "x").GetHashCode());
            decimal price = 12.5m;
            Check(price * pair.Id == 37.5m);
        }

        static Span<int> Mid(Span<int> source) => source.Slice(1, 2);

        static readonly int[] sliceItems = { 1, 2, 3, 4 };

        public static void NeoStep18SpanLoop()
        {
            int sum = 0;
            Span<int> items = sliceItems;
            for (int i = 0; i < 32; i++)
            {
                var slice = items.Slice(1, 2);
                sum += slice.Length + slice[1];
                foreach (int item in slice) sum += item;
            }
            Check(sum == 320);
        }

        public static void NeoStep18IndexLoop()
        {
            int sum = 0;
            for (int i = 0; i < 32; i++)
            {
                Index start = Index.FromStart(i);
                var range = new Range(start, Index.FromEnd(1));
                sum += range.Start.Value + range.End.GetOffset(33);
            }
            Check(sum == 1520);
        }

        public static void NeoStep18IndexMembers()
        {
            Index first = 1;
            Check(Index.Start.Value == 0 && Index.End.IsFromEnd && first.GetOffset(3) == 1);
            Check(Range.All.Start.Value == 0 && Range.All.End.IsFromEnd);
            Check(Range.StartAt(first).Start.Value == 1 && Range.EndAt(first).End.Value == 1);
            try { Index.FromEnd(-1); throw new Exception("negative index"); }
            catch (ArgumentOutOfRangeException) { }
            try { new Range(3, 1).GetOffsetAndLength(4); throw new Exception("invalid range"); }
            catch (ArgumentOutOfRangeException) { }
        }

        public static void NeoStep18SpanOverloads()
        {
            int[] data = { 1, 2, 3 };
            var all = new Span<int>(data);
            ReadOnlySpan<int> first = new ReadOnlySpan<int>(data, 0, 1);
            ReadOnlySpan<int> full = new ReadOnlySpan<int>(data);
            ReadOnlySpan<int> implicitView = data;
            Check(all.Length == 3 && first[0] == 1 && full.Slice(2)[0] == 3);
            Check(implicitView.Slice(1, 1)[0] == 2 && !all.IsEmpty && ReadOnlySpan<int>.Empty.IsEmpty);
            Check(data.AsSpan(1).Length == 2 && data.AsSpan(1, 1)[0] == 2);
            Check("abc".AsSpan()[0] == 'a' && "abc".AsSpan(1)[0] == 'b');
            var chars = new char[2];
            Check("abc".AsSpan(1).TryCopyTo(chars) && chars[0] == 'b' && chars[1] == 'c');
            try { all.CopyTo(data.AsSpan(2)); throw new Exception("short copy"); }
            catch (ArgumentException) { }
            object[] objects = new string[] { "s" };
            ReadOnlySpan<object> readOnly = objects;
            Check(readOnly.Length == 1);
            try { new Span<object>(objects); throw new Exception("covariant write"); }
            catch (ArrayTypeMismatchException) { }
        }

        public static void NeoStep18Spans()
        {
            int[] items = { 1, 2, 3, 4 };
            Span<int> span = items;
            span[1] = 6;
            var middle = Mid(span);
            if (middle[1] != 3 || middle[0] != 6) throw new Exception("span return");
            ReadOnlySpan<int> part = span.Slice(1, 2);
            int sum = 0;
            foreach (int item in part) sum += item;
            if (sum != 9 || items[1] != 6) throw new Exception("span");
            var tail = new Span<int>(items, 1, 3);
            tail.Slice(1)[0] = 8;
            if (items[2] != 8 || tail.Length != 3) throw new Exception("span constructor");
            var word = "abc".AsSpan(1, 2);
            if (word[1] != 'c') throw new Exception("string span");
            var buffer = items.AsSpan();
            buffer.Slice(0, 3).CopyTo(buffer.Slice(1));
            if (items[1] != 1 || items[2] != 6 || items[3] != 8) throw new Exception("overlapping slice");
            if (buffer.TryCopyTo(Span<int>.Empty)) throw new Exception("short copy");
            buffer.Slice(1, 2).Clear();
            if (items[1] != 0 || items[2] != 0) throw new Exception("clear");
            try { tail.Slice(4); throw new Exception("span range"); }
            catch (ArgumentOutOfRangeException) { }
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
