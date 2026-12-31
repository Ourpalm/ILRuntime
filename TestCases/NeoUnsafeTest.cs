using System;
using System.Runtime.InteropServices;
using ILRuntimeTest.TestFramework;

namespace TestCases
{
    public static unsafe class NeoUnsafeTest
    {
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct Packet { public byte Tag; public int Number; }

        [StructLayout(LayoutKind.Explicit, Size = 12)]
        struct Union
        {
            [FieldOffset(0)] public float Real;
            [FieldOffset(0)] public int Bits;
            [FieldOffset(8)] public int Tail;
        }

        struct Counter { public int Value; }
        struct Published { public int Value; }
        struct Tracked { public object Item; }
        struct Nested { public byte Prefix; public Packet Packet; }
        struct Boundary { public int Value; }
        struct Escape { public int Value; }

        static int SizeOfValue<T>() where T : unmanaged => sizeof(T);

        struct NativePair
        {
            public int Tag;
            public IntPtr Signed;
            public UIntPtr Unsigned;
        }

        struct NativeEnvelope
        {
            public uint Header;
            public NativePair Pair;
        }

        static void WritePointers(ref IntPtr signed, ref UIntPtr unsigned)
        {
            signed = new IntPtr(-7);
            unsigned = new UIntPtr(0x80000001u);
            if (signed != new IntPtr(-7) || unsigned != new UIntPtr(0x80000001u))
                throw new Exception("native integer indirect read");
        }

        public static void NeoUnsafeNativeSlots()
        {
            if (SizeOfValue<IntPtr>() != IntPtr.Size || SizeOfValue<UIntPtr>() != UIntPtr.Size)
                throw new Exception("standalone native integer sizeof");
            if (sizeof(NativePair) != 24 || sizeof(NativeEnvelope) != 32)
                throw new Exception("native integer VM struct size");
            var signedArray = new IntPtr[2];
            var unsignedArray = new UIntPtr[2];
            WritePointers(ref signedArray[1], ref unsignedArray[1]);
            if (signedArray[1] != new IntPtr(-7) || unsignedArray[1] != new UIntPtr(0x80000001u))
                throw new Exception("native integer array writeback");
            var values = new NativeEnvelope[2];
            values[0].Pair.Tag = 17;
            values[1].Header = 19;
            values[1].Pair.Tag = 23;
            WritePointers(ref values[1].Pair.Signed, ref values[1].Pair.Unsigned);
            fixed (NativeEnvelope* first = values)
            {
                byte* second = (byte*)first + 32;
                if (first->Pair.Tag != 17 || *(uint*)second != 19 || *(int*)(second + 8) != 23)
                    throw new Exception("native integer VM offsets or stride");
                long signed = *(long*)(second + 16);
                ulong unsigned = *(ulong*)(second + 24);
                if (signed != -7L || unsigned != 0x80000001UL)
                    throw new Exception($"native integer writeback: {signed}, {unsigned}");
            }
        }

        static IntPtr EchoPointer(int before, IntPtr pointer, uint after)
        {
            if (before != -1 || after != 0x80000001u)
                throw new Exception("native integer argument alignment");
            return pointer;
        }

        public static void NeoUnsafeNativeClrLayout()
        {
            NeoStep18CLRHost.NativeEnvelope value = default;
            value.Header = 19;
            value.Pair.Tag = 23;
            WritePointers(ref value.Pair.Signed, ref value.Pair.Unsigned);
            value = NeoStep18CLRHost.CheckNativeEnvelope(value);
            byte* vm = (byte*)&value;
            if (sizeof(NeoStep18CLRHost.NativeEnvelope) != 32 || *(uint*)vm != 19 ||
                *(int*)(vm + 8) != 23 || *(long*)(vm + 16) != -11 || *(ulong*)(vm + 24) != 0xffffffffUL)
                throw new Exception("CLR to VM native integer layout");
        }

        public static void NeoUnsafeNativeWidth()
        {
            if (sizeof(IntPtr) != IntPtr.Size || sizeof(UIntPtr) != UIntPtr.Size)
                throw new Exception("platform sizeof folded by producer");
            byte* bytes = stackalloc byte[16];
            *(long*)bytes = 0;
            *(long*)(bytes + 8) = 0;
            IntPtr* raw = (IntPtr*)bytes;
            raw[1] = new IntPtr(123);
            raw[0] = new IntPtr(-9);
            if (*(int*)(bytes + IntPtr.Size) != 123 || raw[1] != new IntPtr(123))
                throw new Exception("native pointer stride or store width");
            NativePair pair = default;
            pair.Signed = EchoPointer(-1, raw[0], 0x80000001u);
            pair.Unsigned = new UIntPtr(0xffffffffu);
            byte* vm = (byte*)&pair;
            if (*(long*)(vm + 8) != -9 || *(ulong*)(vm + 16) != 0xffffffffUL)
                throw new Exception("native pointer load or argument extension");
        }

        public static void NeoUnsafeGenericSize()
        {
            if (SizeOfValue<Packet>() != sizeof(Packet) || SizeOfValue<int>() != 4 ||
                SizeOfValue<Union>() != sizeof(Union) || SizeOfValue<Packet>() != 5)
                throw new Exception("generic sizeof");
        }

        static int Increment(int* data, int index)
        {
            data[index] += 7;
            return data[index];
        }

        public static void NeoUnsafeIndices()
        {
            int* p = stackalloc int[8];
            for (int i = 0; i < 8; i++) p[i] = i;
            int** address = &p;
            if (Increment(*address, 5) != 12 || p[5] != 12 || p[4] != 4)
                throw new Exception("pointer index");
        }

        public static void NeoUnsafeNested()
        {
            Nested n = default;
            Nested* p = &n;
            p->Packet = new Packet { Number = 12 };
            if (sizeof(Nested) != 6 || p->Packet.Number != 12 || *(int*)((byte*)p + 2) != 12)
                throw new Exception("nested layout");
        }

        public static void NeoUnsafeHalf()
        {
            var data = new Boundary[12][];
            for (int i = 0; i < 12; i++) data[i] = new Boundary[1];
            for (int i = 0; i < 6; i++)
            {
                NeoStep18CLRHost.EchoGeneric<Array>(data[i]);
                NeoStep18CLRHost.EchoGeneric<Array>(data[i]);
            }
            var next = new Boundary[1];
            Array view = next;
            if (view.Length != 1 || view.Rank != 1 || view.GetLength(0) != 1 || view.GetUpperBound(0) != 0)
                throw new Exception("array dimensions");
            Array.Copy(data[9], next, 1);
            Array.Clear(next, 0, 1);
            fixed (Boundary* p = next) p->Value = 3;
            if (next[0].Value != 3) throw new Exception("half");
        }

        public static void NeoUnsafeUnwind()
        {
            var a = new Escape[2];
            try
            {
                fixed (Escape* p = a)
                {
                    p->Value = 7;
                    throw new ArgumentException();
                }
            }
            catch (ArgumentException) { }
            if (((Escape[])NeoStep18CLRHost.EchoGeneric<Array>(a))[0].Value != 7)
                throw new Exception("pin unwind");
        }
        struct Root { public int Value; public object Item; }
        struct NestedRoot { public object Tag; public Root Inner; }

        public static void NeoUnsafeNestedArrayByRef()
        {
            var a = new NestedRoot[3];
            a[0].Inner.Item = "first";
            a[2].Tag = "tag";
            ref Root inner = ref a[2].Inner;
            ref object item = ref inner.Item;
            ref int number = ref inner.Value;
            number = 17;
            item = "before";
            if (a[2].Inner.Value != 17 || (string)a[2].Inner.Item != "before")
                throw new Exception("flat element alias");
            var view = (NestedRoot[])NeoStep18CLRHost.EchoGeneric<Array>(a);
            number++;
            item = "after";
            if (view[2].Inner.Value != 18 || (string)view[2].Inner.Item != "after" ||
                (string)view[2].Tag != "tag" || (string)view[0].Inner.Item != "first")
                throw new Exception("published element alias");
        }

        public static void NeoUnsafeLocal()
        {
            int n = 40;
            int* p = &n;
            *p += 2;
            if (n != 42 || *(int*)(ulong)p != 42) throw new Exception("native pointer");
        }

        public static void NeoUnsafeLayout()
        {
            if (sizeof(Packet) != 5 || sizeof(Union) != 12) throw new Exception("size");
            Union u = default;
            Union* p = &u;
            p->Real = 1;
            p->Tail = 11;
            if (u.Bits != 1065353216 || u.Tail != 11) throw new Exception("union");
        }

        static int Stack(int n)
        {
            Packet* data = stackalloc Packet[n];
            data[1].Number = 17;
            data[0] = data[1];
            return data[0].Number + (int)((byte*)(data + 1) - (byte*)data);
        }

        public static void NeoUnsafeStack()
        {
            if (Stack(3) != 22) throw new Exception("stackalloc");
        }

        public static void NeoUnsafeFixedPrimitive()
        {
            var a = new int[3];
            fixed (int* p = a) p[2] = 11;
            if (a[2] != 11) throw new Exception("primitive fixed");
        }

        public static void NeoUnsafePointerAndIntSlots()
        {
            // On x86 the address and the result of ldind.i4 both occupy four bytes.
            var data = new[] { 13, 29, 47 };
            fixed (int* p = data)
            {
                int sum = p[1] + p[2];
                if (sum != 76) throw new Exception("native pointer load");
            }
        }

        public static void NeoUnsafeClrStruct()
        {
            var data = new BlittableBenchmarkVector[3];
            fixed (BlittableBenchmarkVector* p = &data[1])
            {
                p[1].Z = 37;
                if (data[2].Z != 37) throw new Exception("CLR struct element");
            }
        }

        public static void NeoUnsafePInvokeBlittableRef()
        {
            var source = new BlittableBenchmarkVector { X = 1.25f, Y = -2.5f, Z = 37 };
            BlittableBenchmarkVector destination = default;
            UIntPtr bytes = (UIntPtr)(uint)sizeof(BlittableBenchmarkVector);
            IntPtr result = NeoNativeMethods.IsWindows
                ? NeoNativeMethods.MoveWindows(ref destination, ref source, bytes)
                : NeoNativeMethods.MoveUnix(ref destination, ref source, bytes);
            if (result == IntPtr.Zero || destination.X != 1.25f || destination.Y != -2.5f || destination.Z != 37)
                throw new Exception("P/Invoke did not write back the blittable vector");
        }

        public static void NeoUnsafePInvokeFixed()
        {
            var data = new Packet[4];
            data[0].Number = 11;
            data[3].Number = 99;
            Packet* source = stackalloc Packet[2];
            source[0] = new Packet { Tag = 1, Number = 123456 };
            source[1] = new Packet { Tag = 2, Number = -789 };
            fixed (Packet* p = data)
            {
                IntPtr destination = (IntPtr)(long)(p + 1);
                IntPtr input = (IntPtr)(long)source;
                UIntPtr bytes = (UIntPtr)(uint)(2 * sizeof(Packet));
                IntPtr result = NeoNativeMethods.IsWindows
                    ? NeoNativeMethods.MoveWindows(destination, input, bytes)
                    : NeoNativeMethods.MoveUnix(destination, input, bytes);
                if (result != destination || p[1].Tag != 1 || data[1].Number != 123456 ||
                    p[2].Tag != 2 || data[2].Number != -789)
                    throw new Exception("P/Invoke lost pointer identity or packed array writes");
            }
            if (data[0].Number != 11 || data[3].Number != 99)
                throw new Exception("P/Invoke overwrote adjacent elements");
        }

        public static void NeoUnsafeString()
        {
            fixed (char* p = "Neo")
                if (p[2] != 'o') throw new Exception("string");
        }

        public static void NeoUnsafeFixedPacket()
        {
            var a = new Packet[3];
            ref Packet alias = ref a[1];
            fixed (Packet* p = a)
            {
                p[1].Number = 13;
                if (alias.Number != 13 || a[1].Number != 13) throw new Exception("alias");
                a[1] = new Packet { Number = 8 };
                if (p[1].Number != 8) throw new Exception("replace");
            }
            var returned = NeoStep18CLRHost.EchoGeneric<Array>(a);
            alias.Number = 22;
            if (!ReferenceEquals(returned, a) || ((Packet[])returned)[1].Number != 22)
                throw new Exception("CLR identity");
        }

        public static void NeoUnsafeArrayCopy()
        {
            var a = new Root[3];
            a[0].Item = "x";
            a[1].Value = 23;
            Array.Copy(a, 0, a, 1, 2);
            Array.Clear(a, 0, 1);
            if (a[0].Item != null || (string)a[1].Item != "x" || a[2].Value != 23)
                throw new Exception("copy and clear");
        }

        static void ExpectRejected(Counter[] a)
        {
            try
            {
                fixed (Counter* p = a) p->Value = 4;
            }
            catch (InvalidOperationException) { return; }
            throw new Exception("CLR-layout fixed accepted");
        }

        public static void NeoUnsafeThreshold()
        {
            var arrays = new Counter[11][];
            for (int i = 0; i < 10; i++)
                arrays[i] = new Counter[1];
            for (int i = 0; i < 6; i++)
            {
                NeoStep18CLRHost.EchoGeneric<Array>(arrays[i]);
                NeoStep18CLRHost.EchoGeneric<Array>(arrays[i]);
            }
            arrays[10] = new Counter[1];
            fixed (Counter* p = arrays[10]) p->Value = 13;
            ExpectRejected(arrays[0]);
            for (int i = 0; i < 15; i++) ExpectRejected(new Counter[1]);
            var raw = new Counter[2];
            Array.Copy(arrays[10], raw, 1);
            Array.Copy(raw, 0, raw, 1, 1);
            Array.Clear(raw, 0, 1);
            Array.Copy(raw, 1, arrays[10], 0, 1);
            if (raw[0].Value != 0 || raw[1].Value != 13 || arrays[10][0].Value != 13)
                throw new Exception("mixed layout copy");
        }

        public static void NeoUnsafePinConflict()
        {
            var a = new Published[1];
            bool failed = false;
            fixed (Published* p = a)
            {
                p->Value = 54;
                try { NeoStep18CLRHost.EchoGeneric<Array>(a); }
                catch (InvalidOperationException) { failed = true; }
            }
            if (!failed || NeoStep18CLRHost.EchoGeneric<Array>(a).Length != 1)
                throw new Exception("pin conflict");
        }

        public static Array StressArray(int length, object marker, bool publish)
        {
            var data = new Tracked[length];
            data[0].Item = marker;
            return publish ? data : null;
        }
    }
}
