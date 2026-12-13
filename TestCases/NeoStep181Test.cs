using System;
using System.Runtime.CompilerServices;
using ILRuntimeTest.TestFramework;

namespace TestCases
{
    public static class NeoStep181Test
    {
        enum Small : byte { First = 1, Second = 2 }

        struct Payload : IEquatable<Payload>, IComparable<Payload>
        {
            public string Text;
            public int Number;

            public bool Equals(Payload other) => Number == other.Number;
            public int CompareTo(Payload other)
            {
                if (Number == -999)
                    throw new InvalidOperationException("Comparer failure.");
                int comparison = Number - other.Number + Text.Length - other.Text.Length;
                Number = -1;
                return comparison;
            }
            public override bool Equals(object other) =>
                other is Payload value && Number == value.Number && Text == value.Text;
            public override int GetHashCode() => Number;
            public override string ToString() => Text;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Check(bool condition, string scenario)
        {
            if (!condition)
                throw new Exception("Step 18.1: " + scenario);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int? Construct(int value) => new int?(value);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int? Assign(int value)
        {
            int? nullable = value;
            return nullable;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static T Generic<T>(T value) => value;

        public static void NeoStep181ConstructionAndAccess()
        {
            int? empty = default;
            int? zero = Construct(0);
            int? value = Assign(123);
            Check(!empty.HasValue && zero.HasValue && zero.Value == 0, "empty and present zero");
            Check((empty ?? 17) == 17 && (zero ?? 17) == 0, "coalescing");
            Check(empty.GetValueOrDefault() == 0 && empty.GetValueOrDefault(8) == 8, "defaults");
            Check((int)value == 123, "explicit conversion");
            Check(Generic((byte?)255).Value == 255, "closed generic Nullable return and narrow payload");
            Check(Generic((short?)short.MinValue).Value == short.MinValue, "signed narrow payload");
            try
            {
                Check(empty.Value == -1, "Value should throw");
            }
            catch (InvalidOperationException)
            {
                Check(true, "Value rejected an absent input");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static T MovePayload<T>(ref T source, out T copy)
        {
            copy = source;
            source = default;
            return copy;
        }

        public static void NeoStep181CopyAndFrameReferences()
        {
            Payload? original = new Payload { Number = 19, Text = "held" };
            var result = MovePayload(ref original, out var copy);
            Check(!original.HasValue && original.GetValueOrDefault().Text == null, "cleared payload");
            Check(copy.Value.Text == "held" && result.Value.Number == 19, "copied payload");
            copy = new Payload { Number = 4, Text = "new" };
            Check(result.Value.Text == "held", "snapshot");
            Check(original.GetValueOrDefault(copy.Value).Text == "new", "fallback copies the managed payload");
            Check(result.GetValueOrDefault(copy.Value).Text == "held", "present payload takes precedence over the fallback");
            Check(SomeDate().GetValueOrDefault().Year == 2024, "boxed CLR payload");
            DateTime? emptyDate = null;
            Check(emptyDate.GetValueOrDefault().Ticks == 0, "default boxed CLR payload");
            Check(emptyDate.GetValueOrDefault(SomeDate().Value).Year == 2024, "boxed CLR fallback");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static DateTime? SomeDate() => new DateTime(2024, 1, 2);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static object Box<T>(T value) => value;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static T Unbox<T>(object value) => (T)value;

        public static void NeoStep181BoxingAndTypeChecks()
        {
            object zero = Box<int?>(0);
            object empty = Box<int?>(null);
            Check(zero is int && empty == null, "public box representation");
            Check(Unbox<int?>(zero).Value == 0 && !Unbox<int?>(empty).HasValue, "unbox.any");
            Check((zero as int?).HasValue && !(Box<long?>(0) as int?).HasValue, "isinst");
            try
            {
                Unbox<int?>(Box<long?>(5));
                Check(false, "wrong boxed type should throw");
            }
            catch (InvalidCastException) { }

            var kind = Unbox<Small?>(Box<Small?>(Small.Second));
            Check(kind.Value == Small.Second, "enum identity");
            var payload = Unbox<Payload?>(Box<Payload?>(new Payload { Number = 3, Text = "box" }));
            Check(payload.Value.Text == "box", "interpreted struct identity");
        }

        public static void NeoStep181MembersAndComparers()
        {
            int? none = null;
            int? five = 5;
            Check(none.Equals(null) && none.GetHashCode() == 0 && none.ToString() == "", "absent object members");
            Check(five.Equals(5) && five.GetHashCode() == 5 && five.ToString() == "5", "present object members");
            Check(Nullable.Compare(none, five) < 0 && Nullable.Compare(five, none) > 0, "null ordering");
            Check(Nullable.Compare(five, (int?)7) < 0 && Nullable.Equals(five, (int?)5), "CLR comparer");
            double? nan = double.NaN;
            Check(Nullable.Compare(nan, nan) == 0 && Nullable.Equals(nan, nan), "floating-point comparer semantics");
            Payload? first = new Payload { Number = 2, Text = "first" };
            Payload? second = new Payload { Number = 2, Text = "second" };
            Check(Nullable.Compare(first, second) == -1, "generic IL comparator reads both payloads");
            Check(first.Value.Number == 2, "comparer receives a copy of this");
            Check(Nullable.Equals(first, second), "generic IL equality");
            Check(!first.Equals(Box(second)) && first.ToString() == "first" && first.GetHashCode() == 2,
                "IL object overrides");
            try
            {
                Nullable.Compare((Payload?)new Payload { Number = -999, Text = "throws" }, second);
                Check(false, "comparer should throw");
            }
            catch (InvalidOperationException) { }
            Check(Nullable.Compare(first, second) == -1, "comparer frame is reusable after an exception");

            DateTime? date = new DateTime(2024, 1, 2);
            DateTime? later = new DateTime(2024, 1, 3);
            Check(Nullable.Compare(date, later) < 0 && Nullable.Equals(date, date), "boxed CLR comparer");
            TestVector3? vector = new TestVector3(1, 2, 3);
            Check(Nullable.Equals(vector, vector) && !Nullable.Equals(vector, (TestVector3?)new TestVector3(1, 2, 4)),
                "inline CLR equality comparer");
        }

        public static void NeoStep181UnderlyingType()
        {
            Check(Nullable.GetUnderlyingType(typeof(int?)) == typeof(int), "CLR underlying type");
            Check(Nullable.GetUnderlyingType(typeof(Payload?)) == typeof(Payload), "logical underlying type");
            Check(Nullable.GetUnderlyingType(typeof(Nullable<>)) == null, "open definition");
            try
            {
                Nullable.GetUnderlyingType(null);
                Check(false, "null type should throw");
            }
            catch (ArgumentNullException) { }
        }

        static int? ReturnHostInt(int? value) => value;
        static NeoStep18Payload? ReturnHostStruct(NeoStep18Payload? value) => value;

        public static void NeoStep181ClrBoundary()
        {
            Check(NeoStep18CLRHost.EchoNullableInt(null) == null, "CLR empty int round trip");
            Check(NeoStep18CLRHost.EchoNullableInt(0).Value == 0, "CLR present int round trip");
            NeoStep18Payload payload = default;
            payload.Text = "CLR";
            payload.Number = 24;
            var echoed = NeoStep18CLRHost.EchoNullableStruct(payload);
            Check(echoed.Value.Text == "CLR" && echoed.Value.Number == 24, "CLR inline payload round trip");
            Check(!NeoStep18CLRHost.EchoNullableStruct(null).HasValue, "CLR empty struct round trip");
            NeoStep18CLRHost.CheckNullableHostInvocation(payload);
        }

        struct UnsupportedField
        {
            public int? Value;
        }

        [ILRuntime.Runtime.CLRBinding.SkipCLRBindingGeneration]
        static object CreateNullableArray() => new int?[1];

        [ILRuntime.Runtime.CLRBinding.SkipCLRBindingGeneration]
        static int? StoreNullableField()
        {
            var value = new UnsupportedField { Value = 4 };
            return value.Value;
        }

        [ILRuntime.Runtime.CLRBinding.SkipCLRBindingGeneration]
        static void InvokeNullableRef()
        {
            int? value = 4;
            NeoStep18CLRHost.UnsupportedNullableRef(ref value);
        }

        [ILRuntime.Runtime.CLRBinding.SkipCLRBindingGeneration]
        static int InvokeNestedNullable() => NeoStep18CLRHost.UnsupportedNestedNullable(null);

        public static void NeoStep181UnsupportedStorageAndSignatures()
        {
            NeoStep18CLRHost.CheckNullableRejections();
        }
    }
}
