using System;
using System.Runtime.CompilerServices;
using ILRuntimeTest.TestFramework;

namespace TestCases
{
    public static class NeoStep182Test
    {
        struct Aligned
        {
            public sbyte Narrow;
            public long Wide;
        }

        struct Inner
        {
            public string Text;
        }

        struct Outer
        {
            public int Number;
            public Inner Inner;
            public object Tail;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static T CopyAndClear<T>(int padding, T argument, ref T source, ref T destination)
        {
            destination = source;
            source = default;
            return padding == 0 ? argument : destination;
        }

        public static void NeoStep182SharedValueCopy()
        {
            object root = "tail";
            var value = new Outer { Number = 42, Inner = new Inner { Text = "nested" }, Tail = root };
            var destination = new Outer { Inner = new Inner { Text = "replaced" } };
            var returned = CopyAndClear(1, destination, ref value, ref destination);
            if (!object.Equals(value.Inner.Text, null) || !object.Equals(value.Tail, null) || value.Number != 0)
                throw new InvalidOperationException("Neo ordinary struct clear failed.");
            if (destination.Number != 42 || destination.Inner.Text != "nested" || !ReferenceEquals(destination.Tail, root))
                throw new InvalidOperationException("Neo ordinary struct copy to address failed.");
            if (returned.Inner.Text != "nested" || !ReferenceEquals(returned.Tail, root))
                throw new InvalidOperationException("Neo ordinary struct return lost a root.");

            var array = new Outer[2];
            array[0] = returned;
            CopyAndClear(1, default(Outer), ref array[0], ref array[1]);
            if (!object.Equals(array[0].Tail, null) || array[1].Inner.Text != "nested" ||
                !ReferenceEquals(array[1].Tail, root))
                throw new InvalidOperationException("Neo ordinary struct array address copy failed.");

            Outer? nullable = returned;
            Outer? nullableDestination = default;
            var nullableReturned = CopyAndClear(1, nullableDestination, ref nullable, ref nullableDestination);
            nullableDestination = null;
            if (nullable.HasValue || nullableReturned.Value.Inner.Text != "nested" || !ReferenceEquals(nullableReturned.Value.Tail, root))
                throw new InvalidOperationException("Neo Nullable byte or root copy failed.");
        }

        public static void NeoStep182NaturalAlignment()
        {
            const long wide = 0x1122334455667788L;
            Aligned? source = new Aligned { Narrow = -101, Wide = wide };
            Aligned? destination = null;
            var returned = CopyAndClear(1, destination, ref source, ref destination);
            if (source.HasValue || destination.Value.Wide != wide ||
                returned.Value.Narrow != -101 || returned.Value.Wide != wide)
                throw new InvalidOperationException("Neo Nullable narrow and 8-byte fields were corrupted.");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int ReadLocal(ref int? value) => value.GetValueOrDefault();

        public static void NeoStep182UnboxAnyIntoSameLocal()
        {
            object first = 1;
            object second = 2;
            int? value = null;
            for (int i = 0; i < 2; i++)
            {
                value = (int?)(i == 0 ? first : second);
                if (ReadLocal(ref value) != i + 1)
                    throw new InvalidOperationException("Neo unbox.any did not update the local.");
            }
        }

        public static void NeoStep182RawUnbox() => NeoStep18CLRHost.TestNullableUnboxInstructions();

        public static void NeoStep182BoxedPayloadCopy()
        {
            NeoStep182BoxedPayload? original = new NeoStep182BoxedPayload(7);
            var extracted = original.GetValueOrDefault();
            extracted.Set(99);
            if (extracted.Number != 99 || original.GetValueOrDefault().Number != 7)
                throw new InvalidOperationException("Neo Nullable boxed payloads shared mutable storage.");
        }
    }
}
