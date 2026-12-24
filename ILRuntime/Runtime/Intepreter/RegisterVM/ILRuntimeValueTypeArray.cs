#if ENABLE_NEO_MODE
using System;
using System.Runtime.CompilerServices;
using ILRuntime.CLR.TypeSystem;
using ILRuntime.Other;
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
using AutoList = System.Collections.Generic.List<object>;
#else
using AutoList = ILRuntime.Other.UncheckedList<object>;
#endif

namespace ILRuntime.Runtime.Intepreter
{
    // Preserve native rows until the outer array crosses the CLR boundary.
    internal sealed class ILRuntimeJaggedArray
    {
        internal readonly ILType RowType;
        object[] rows;
        internal int Length => rows.Length;
        internal ILRuntimeJaggedArray(ILType type, int length)
        {
            RowType = type;
            rows = new object[length];
        }

        public object this[int index]
        {
            get => rows[index];
            set
            {
                if (value is ILRuntimeValueTypeArray native && native.ArrayType != RowType)
                    throw new ArrayTypeMismatchException();
                rows[index] = rows is ILTypeInstance[][] && value is ILRuntimeValueTypeArray array ? array.Publish() : value;
            }
        }

        internal ILTypeInstance[][] Publish()
        {
            if (rows is ILTypeInstance[][] existing) return existing;
            var result = new ILTypeInstance[rows.Length][];
            for (int i = 0; i < rows.Length; ++i)
                result[i] = rows[i] is ILRuntimeValueTypeArray a ? a.Publish() : (ILTypeInstance[])rows[i];
            rows = result;
            return result;
        }
    }

    // The wrapper stays stable across publication. A managed address identifies
    // an element and a field offset, never a particular backing buffer.
    internal sealed unsafe class ILRuntimeValueTypeArray : ILIntepreter.NeoValueStorage
    {
        internal readonly ILType ArrayType;
        internal readonly NeoValueLayout Layout;
        internal readonly int Length;
        ILTypeInstance[] elements;
        internal static object Identity(object value) =>
            value is ILRuntimeValueTypeArray array && array.elements != null ? array.elements : value;
        int pins;

        internal static object Create(ILType type, int length)
        {
            var arrayType = (ILType)type.MakeArrayType(1);
            if (arrayType.UseClrArrayStorage) return AllocateElements(type, length);
            var array = new ILRuntimeValueTypeArray(type, arrayType, length);
            arrayType.RecordArray(exposed: false);
            return array;
        }

        ILRuntimeValueTypeArray(ILType type, ILType arrayType, int length)
            : base(type, type.NeoValueLayout, length)
        {
            ArrayType = arrayType;
            Layout = type.NeoValueLayout;
            Length = length;
        }

        // A live byref keeps its absolute byte offset across publication.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static object ResolveAddress(object owner, ref int offset)
        {
            if (owner is ILRuntimeValueTypeArray array && array.elements != null)
                return array.PublishedElement(ref offset);
            return owner;
        }

        ILTypeInstance PublishedElement(ref int offset)
        {
            int index = Math.DivRem(offset, Layout.Size, out int field);
            offset = field;
            return elements[index];
        }

        static ILTypeInstance[] AllocateElements(ILType type, int length)
        {
            var result = new ILTypeInstance[length];
            for (int i = 0; i < length; i++)
                result[i] = type.Instantiate(false);
            return result;
        }

        internal ILTypeInstance[] Publish()
        {
            lock (this)
            {
                if (elements != null) return elements;
                if (pins != 0) throw new InvalidOperationException("Cannot expose a fixed array to CLR.");
                var target = AllocateElements((ILType)Layout.Type, Length);
                for (int i = 0; i < Length; i++)
                    fixed (byte* dst = target[i].Primitives)
                        Load(i, dst, target[i].ManagedObjects, 0);
                elements = target;
                ReleaseStorage();
                ArrayType.RecordArray(exposed: true);
                return elements;
            }
        }

        internal byte[] BeginPin()
        {
            lock (this)
            {
                if (elements != null || Layout.ReferenceCount != 0)
                    throw new InvalidOperationException("Array has no pinnable native layout.");
                pins++;
                return Bytes;
            }
        }

        internal void EndPin()
        {
            lock (this) pins--;
        }

        internal void Check(int index)
        {
            if ((uint)index >= (uint)Length) throw new IndexOutOfRangeException();
        }

        Span<byte> ElementBytes(int i) => elements == null
            ? Bytes.AsSpan(checked(i * Layout.Size), Layout.Size) : elements[i].Primitives.AsSpan();
        AutoList Roots(int i) => elements == null ? References : elements[i].ManagedObjects;
        internal int RootBase(int i) => elements == null ? i * Layout.ReferenceCount : 0;

        internal void Load(int i, byte* dst, AutoList refs, int root)
        {
            Check(i);
            fixed (byte* src = ElementBytes(i))
                ILIntepreter.CopyNeoValue(Layout, src, Roots(i), RootBase(i), dst, refs, root);
        }

        internal void Store(int i, byte* src, AutoList refs, int root)
        {
            Check(i);
            fixed (byte* dst = ElementBytes(i))
                ILIntepreter.CopyNeoValue(Layout, src, refs, root, dst, Roots(i), RootBase(i));
        }

        static void ValidateRange(int length, int start, int count)
        {
            if (start < 0 || count < 0) throw new ArgumentOutOfRangeException();
            if (start > length - count) throw new ArgumentException();
        }

        internal void Clear(int start, int count)
        {
            if (start < 0 || count < 0 || start > Length - count) throw new IndexOutOfRangeException();
            for (int i = start; i < start + count; i++)
                fixed (byte* dst = ElementBytes(i))
                    ILIntepreter.ClearNeoValue(dst, Layout.Size, Roots(i), RootBase(i), Layout.ReferenceCount);
        }

        internal static void Copy(object source, int start, object target, int offset, int count)
        {
            var src = source as ILRuntimeValueTypeArray;
            var dst = target as ILRuntimeValueTypeArray;
            var from = source as ILTypeInstance[];
            var to = target as ILTypeInstance[];
            if (src == null && from == null || dst == null && to == null) throw new ArrayTypeMismatchException();
            ValidateRange(src?.Length ?? from.Length, start, count);
            ValidateRange(dst?.Length ?? to.Length, offset, count);
            if (count == 0) return;
            var layout = src?.Layout ?? from[start].Type.NeoValueLayout;
            if (layout.Type != (dst?.Layout.Type ?? to[offset].Type)) throw new ArrayTypeMismatchException();
            bool backwards = Identity(source) == Identity(target) && offset > start;
            for (int j = 0; j < count; j++)
            {
                int index = backwards ? count - 1 - j : j;
                int i = start + index, k = offset + index;
                fixed (byte* input = src != null ? src.ElementBytes(i) : from[i].Primitives.AsSpan())
                fixed (byte* output = dst != null ? dst.ElementBytes(k) : to[k].Primitives.AsSpan())
                    ILIntepreter.CopyNeoValue(layout, input, src != null ? src.Roots(i) : from[i].ManagedObjects,
                        src?.RootBase(i) ?? 0, output, dst != null ? dst.Roots(k) : to[k].ManagedObjects, dst?.RootBase(k) ?? 0);
            }
        }
    }
}
#endif
