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

        sealed class FormationData
        {
            private readonly int? _scenarioHeroStar;
            public FormationData(int? star) => _scenarioHeroStar = star;
            public int? Star => _scenarioHeroStar;
            public int Display => _scenarioHeroStar ?? -1;
        }

        struct FieldStorage
        {
            public int? Value;
            public static int? Shared;
            public Payload? Data;
        }

        [ILRuntime.Runtime.CLRBinding.SkipCLRBindingGeneration]
        static object CreateUnmappableNullableArray() => new Payload?[1];

        static void SetItem(ref int? value, int? next) => value = next;

        static readonly int?[] buffer = new int?[1];

        static void AccessElements(int iterations)
        {
            var items = buffer;
            for (int i = 0; i < iterations; i++)
            {
                items[0] = i;
                int? item = items[0];
                if (!items[0].HasValue || item.Value != i) throw new Exception("array loop");
                items[0] = null;
            }
        }

        public static void NeoNullableArrayOnce() => AccessElements(1);
        public static void NeoNullableArrayLoop() => AccessElements(100);

        public static void NeoNullableArrays()
        {
            var values = new int?[3];
            Check(!values[0].HasValue && values[0].GetValueOrDefault(8) == 8, "empty element");
            values[1] = 0;
            Check(values[1].HasValue && values[1].Value == 0, "zero element");
            ref int? alias = ref values[1];
            SetItem(ref alias, 42);
            Check(values[1].Value == 42 && alias.GetValueOrDefault() == 42, "write through ref");
            Check(ReferenceEquals(values, NeoStep18CLRHost.UpdateNullableItems(values)) && alias.Value == 17, "CLR alias");
            Check(values.GetType() == typeof(int?[]), "array type");
            alias = null;
            Check(!values[1].HasValue, "clear through ref");
            var payloads = new NeoStep18Payload?[2];
            payloads[0] = new NeoStep18Payload { Text = "array", Number = 9 };
            payloads[1] = payloads[0];
            payloads[0] = null;
            Check(payloads[1].Value.Text == "array" && payloads[1].Value.Number == 9, "struct element");
            var days = new DayOfWeek?[1];
            days[0] = DayOfWeek.Monday;
            Check(days[0].Value == DayOfWeek.Monday, "enum element");
            var small = new sbyte?[] { -12, null };
            Check(small[0].GetValueOrDefault(4) == -12 && small[1].GetValueOrDefault(4) == 4, "signed elements");
            try
            {
                values[values.Length] = 0;
                throw new Exception("missing bounds check");
            }
            catch (IndexOutOfRangeException) { }
        }

        public static void NeoNullableReadonlyField()
        {
            var empty = new FormationData(null);
            var zero = new FormationData(0);
            var full = new FormationData(4);
            Check(!empty.Star.HasValue && empty.Display == -1, "empty readonly field");
            Check(zero.Star.HasValue && zero.Display == 0, "zero readonly field");
            Check(full.Star.Value == 4 && full.Display == 4, "readonly field");
        }

        public static void NeoNullableFieldCopy()
        {
            var value = new FieldStorage { Value = 4 };
            FieldStorage.Shared = value.Value;
            value.Value = null;
            Check(!value.Value.HasValue && FieldStorage.Shared.Value == 4, "independent fields");
            FieldStorage.Shared = null;
            Check(!FieldStorage.Shared.HasValue, "clear static field");
            value.Data = new Payload { Text = "star", Number = 7 };
            var copy = value;
            value.Data = null;
            Check(!value.Data.HasValue && copy.Data.Value.Text == "star" && copy.Data.Value.Number == 7,
                "copy nullable field with references");
        }

        [ILRuntime.Runtime.CLRBinding.SkipCLRBindingGeneration]
        static void InvokeNullableRef()
        {
            int? value = 4;
            NeoStep18CLRHost.UnsupportedNullableRef(ref value);
        }

        [ILRuntime.Runtime.CLRBinding.SkipCLRBindingGeneration]
        static Type MakeUnmappableGeneric() => typeof(Func<Payload?>);

        public static void NeoNullableGenericDelegate()
        {
            Check(typeof(Func<int, long?>).GetGenericArguments()[1] == typeof(long?), "nullable Func result");
            var callback = NeoStep18CLRHost.NullableCallback();
            Check(!callback(-1).HasValue && callback(42).Value == 42, "nullable Func invocation");
        }

        public static void NeoNullableGenericList()
        {
            var values = new System.Collections.Generic.List<int?> { null, 0, 42 };
            var result = NeoStep18CLRHost.EchoNullableList(values);
            Check(!result[0].HasValue && result[1].Value == 0 && result[2].Value == 42, "nullable list");
        }

        public static void NeoNullableGenericMethod()
        {
            Check(NeoStep18CLRHost.EchoGeneric<int?>(4).Value == 4, "generic value");
            Check(!NeoStep18CLRHost.EchoGeneric<int?>(null).HasValue, "generic null");
        }

        public static void NeoStep181UnsupportedStorageAndSignatures()
        {
            NeoStep18CLRHost.CheckNullableRejections();
        }
    }
}
