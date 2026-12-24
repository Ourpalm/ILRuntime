using System;
using ILRuntimeTest.TestFramework;

namespace TestCases
{
    public static class NeoRectangularArrayTest
    {
        static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        static void Increment(ref int value) => value++;

        static readonly int[,] cells = new int[4, 8];

        public static void NeoRectLoop()
        {
            int sum = 0;
            var buffer = cells;
            for (int i = 0; i < 32; i++)
            {
                int row = i >> 3, column = i & 7;
                buffer[row, column] = i;
                buffer[row, column]++;
                sum += buffer[row, column];
            }
            Check(sum == 528, "loop");
        }

        public static void NeoRectPrimitive()
        {
            var values = new int[2, 3];
            ref int cell = ref values[1, 0];
            cell = 5;
            values[1, 0]++;
            Increment(ref cell);
            Check(cell == 7 && values[1, 0] == 7 && values[0, 2] == 0, "alias");
            var wide = new long[2, 1];
            wide[1, 0] = 0x123456789L;
            wide[1, 0]++;
            Check(wide[1, 0] == 0x12345678AL, "wide");
            var small = new short[1, 2, 3];
            small[0, 1, 2] = -3;
            small[0, 1, 2]++;
            Check(small[0, 1, 2] == -2, "short");
            var flags = new bool[1, 2];
            flags[0, 1] = true;
            Check(flags[0, 1] && !flags[0, 0], "bool");
            var high = new int[1, 1, 2, 2, 2];
            high[0, 0, 1, 1, 0] = 5;
            high[0, 0, 1, 1, 0]++;
            Increment(ref high[0, 0, 1, 1, 0]);
            Check(high[0, 0, 1, 1, 0] == 7, "rank five");
        }

        public static void NeoRectBounds()
        {
            int[,] values = new int[2, 3];
            int negative = -1;
            try { _ = new int[negative, 2]; throw new Exception("negative size"); }
            catch (OverflowException) { }
            try { values[0, 3] = 4; throw new Exception("column overflow"); }
            catch (IndexOutOfRangeException) { }
            try { Increment(ref values[1, -1]); throw new Exception("column underflow"); }
            catch (IndexOutOfRangeException) { }
            try { _ = values[2, 0]; throw new Exception("row overflow"); }
            catch (IndexOutOfRangeException) { }
            values = new int[2, 0];
            Check(values.Length == 0 && values.GetLength(0) == 2, "empty");
            try { values[0, 0] = 1; throw new Exception("empty access"); }
            catch (IndexOutOfRangeException) { }
            values = null;
            try { _ = values[0, 0]; throw new Exception("null access"); }
            catch (NullReferenceException) { }
        }

        struct Item
        {
            public int Number;
            public string Text;
            public void Add() => Number++;
        }

        public static void NeoRectStruct()
        {
            var items = new Item[2, 2];
            ref Item cell = ref items[1, 0];
            Check(cell.Number == 0 && cell.Text == null, "default");
            items[1, 0] = new Item { Number = 7, Text = "entry" };
            cell.Add();
            Item copy = items[1, 0];
            copy.Number = -1;
            Check(cell.Number == 8 && copy.Text == "entry" && items[1, 0].Text == "entry", "struct copy");
            items[1, 0] = default;
            Check(cell.Number == 0 && cell.Text == null, "clear");
        }

        sealed class Entry { public int Value; }
        sealed class OtherEntry { }

        static void Replace(ref object target) => target = new OtherEntry();

        public static void NeoRectReferences()
        {
            var objects = new Entry[2, 2];
            ref Entry slot = ref objects[1, 1];
            var entry = new Entry { Value = 7 };
            slot = entry;
            Check(objects[1, 1] == entry && slot.Value == 7, "object identity");
            objects[1, 1] = null;
            Check(slot == null, "object clear");
            object[,] erased = objects;
            erased[1, 0] = entry;
            Check(objects[1, 0] == entry, "covariant hotfix write");
            try { erased[0, 1] = new OtherEntry(); throw new Exception("erased store"); }
            catch (ArrayTypeMismatchException) { }
            try { Replace(ref erased[0, 1]); throw new Exception("covariant address"); }
            catch (ArrayTypeMismatchException) { }
            object[,] strings = new string[1, 2];
            strings[0, 1] = "abc";
            Check((string)strings[0, 1] == "abc", "covariant load");
            try { strings[0, 0] = new object(); throw new Exception("covariant store"); }
            catch (ArrayTypeMismatchException) { }
        }

        static T RoundTrip<T>(T value)
        {
            var items = new T[2, 2];
            items[1, 1] = value;
            return items[1, 1];
        }

        public static void NeoRectGeneric()
        {
            Check(RoundTrip(17) == 17 && RoundTrip("abc") == "abc", "generic");
            Check(RoundTrip(new Item { Text = "item" }).Text == "item", "generic struct");
        }

        public static void NeoRectNullable()
        {
            var items = new int?[2, 2];
            ref int? slot = ref items[1, 0];
            Check(!slot.HasValue, "nullable default");
            items[1, 0] = 19;
            Check(slot.Value == 19 && items[1, 0].GetValueOrDefault() == 19, "nullable value");
            Check(NeoStep18CLRHost.NullableMatrix(items) == items && items[0, 1] == 23, "nullable host");
            slot = null;
            Check(!items[1, 0].HasValue, "nullable clear");
        }

        public static void NeoRectInterop()
        {
            var values = NeoStep18CLRHost.BoundedMatrix();
            Check(values.Rank == 2 && values.LongLength == 4 && values.GetLongLength(1) == 2, "shape");
            Check(values.GetLowerBound(0) == -1 && values.GetUpperBound(1) == 4, "bounds");
            values[-1, 4] = 12;
            Increment(ref values[-1, 4]);
            Check(NeoStep18CLRHost.CheckMatrix(values) == values && values[0, 3] == 7, "identity and bounds");
            var amounts = new decimal[1, 2];
            amounts[0, 1] = 1.5m;
            amounts[0, 1] += 2m;
            Check(amounts[0, 1] == 3.5m, "decimal");
            var payloads = new NeoStep18Payload[2, 2];
            payloads[1, 1] = new NeoStep18Payload { Number = 10, Text = "clr" };
            payloads[1, 1].Number++;
            var copy = payloads[1, 1];
            Check(copy.Number == 11 && copy.Text == "clr", "CLR struct field");
        }

        enum Code : short { Ready = -7 }

        public static void NeoRectEnum()
        {
            var codes = new Code[2, 3];
            codes[1, 2] = Code.Ready;
            Check(codes[1, 2] == Code.Ready, "enum");
            var days = new DayOfWeek[2, 2];
            days[1, 1] = DayOfWeek.Friday;
            Check(days[1, 1] == DayOfWeek.Friday, "CLR enum");
        }

        public static void NeoRectNested()
        {
            var nested = new int[2, 2][];
            nested[1, 1] = new[] { 12, 23 };
            Check(nested[1, 1][1] == 23, "jagged element");
            var tuples = new (int Id, string Text)[1, 2];
            tuples[0, 1] = (9, "tuple");
            Check(tuples[0, 1].Id == 9 && tuples[0, 1].Text == "tuple", "tuple");
        }

        public static void NeoRectRankLimit()
        {
            var values = new int[1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1];
            ref int item = ref values[0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
            item = 31;
            Check(values.Rank == 32 && values[0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0] == 31, "rank limit");
        }
    }
}
