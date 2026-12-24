#if ENABLE_NEO_MODE
using System;
using System.Runtime.CompilerServices;
using ILRuntime.CLR.Method;
using ILRuntime.CLR.TypeSystem;
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
using AutoList = System.Collections.Generic.List<object>;
#else
using AutoList = ILRuntime.Other.UncheckedList<object>;
#endif

namespace ILRuntime.Runtime.Intepreter
{
    public unsafe partial class ILIntepreter
    {
        // The owner lives in the reference region. No managed interior pointer escapes a call.
        struct SpanView
        {
            internal int Start;
            internal int Length;
        }

        static void StoreView(byte* destination, AutoList roots, int root, object owner, SpanView view)
        {
            CommitNeoReferenceResult(destination, roots, root, owner);
            Unsafe.WriteUnaligned(destination + 4, view);
        }

        static SpanView SliceView(SpanView view, int start, int length)
        {
            if ((uint)start > (uint)view.Length || (uint)length > (uint)(view.Length - start))
                throw new ArgumentOutOfRangeException();
            return new SpanView { Start = view.Start + start, Length = length };
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte ViewReceiver(ILIntepreter vm, byte* frame, AutoList refs, int size)
        {
            // Length and cursor movement do not need to locate the managed owner.
            ref byte receiver = ref vm.ResolveNeoValueAddress(*(int*)frame, *(int*)(frame + 4), size, 0,
                refs, out _, out _);
            if (Unsafe.IsNullRef(ref receiver)) throw new InvalidProgramException("Invalid span receiver.");
            return ref receiver;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte ViewReceiver(ILIntepreter vm, byte* frame, AutoList refs, int size, out object owner)
        {
            ref byte receiver = ref vm.ResolveNeoValueAddress(*(int*)frame, *(int*)(frame + 4), size, 1,
                refs, out var roots, out int index);
            if (Unsafe.IsNullRef(ref receiver)) throw new InvalidProgramException("Invalid span receiver.");
            owner = roots[index];
            return ref receiver;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static SpanView ReadView(ILIntepreter vm, byte* frame, AutoList refs, out object owner)
        {
            ref byte receiver = ref ViewReceiver(vm, frame, refs, 12, out owner);
            return Unsafe.ReadUnaligned<SpanView>(ref Unsafe.Add(ref receiver, 4));
        }

        static void InitializeView(ILIntepreter vm, byte* frame, AutoList refs, bool newObject,
            byte* result, int root, object owner, SpanView view)
        {
            if (newObject)
            {
                if (result != null) StoreView(result, refs, root, owner, view);
                return;
            }
            ref byte dest = ref vm.ResolveNeoValueAddress(*(int*)frame, *(int*)(frame + 4), 12, 1,
                refs, out var roots, out int target);
            if (Unsafe.IsNullRef(ref dest)) throw new InvalidProgramException("Invalid span destination.");
            fixed (byte* ptr = &dest) StoreView(ptr, roots, target, owner, view);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Array ReadArray(byte* args, AutoList refs) => *(int*)args < 0 ? null : (Array)refs[*(int*)args];

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Array WritableArray(byte* args, AutoList refs, CLRMethod method)
        {
            Array array = ReadArray(args, refs);
            if (array != null && array.GetType() != method.SpanArrayType)
                throw new ArrayTypeMismatchException();
            return array;
        }

        internal static void UnsupportedSpanMember(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            throw new NotSupportedException(method.ToString());
        }

        internal static void SpanEmpty(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            if (result != null) StoreView(result, refs, root, null, default);
        }

        internal static void SpanToReadOnly(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            if (result != null)
                StoreView(result, refs, root, refs[vm.NeoRedirectArgumentRefBase], Unsafe.ReadUnaligned<SpanView>(frame + 4));
        }

        internal static void ConstructSpan(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            byte* args = frame + (newObject ? 4 : 8);
            var array = WritableArray(args, refs, method);
            var view = new SpanView { Length = array?.Length ?? 0 };
            InitializeView(vm, frame, refs, newObject, result, root, array, view);
        }

        internal static void ConstructSpanSegment(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            byte* args = frame + (newObject ? 4 : 8);
            var array = WritableArray(args, refs, method);
            var view = new SpanView { Length = array?.Length ?? 0 };
            view = SliceView(view, *(int*)(args + 4), *(int*)(args + 8));
            InitializeView(vm, frame, refs, newObject, result, root, array, view);
        }

        internal static void ArrayToSpan(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            var array = WritableArray(frame, refs, method);
            if (result != null) StoreView(result, refs, root, array, new SpanView { Length = array?.Length ?? 0 });
        }

        internal static void ConstructReadOnlySpan(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            byte* args = frame + (newObject ? 4 : 8);
            var array = ReadArray(args, refs);
            var view = new SpanView { Length = array?.Length ?? 0 };
            InitializeView(vm, frame, refs, newObject, result, root, array, view);
        }

        internal static void ConstructReadOnlySpanSegment(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            byte* args = frame + (newObject ? 4 : 8);
            var array = ReadArray(args, refs);
            var view = new SpanView { Length = array?.Length ?? 0 };
            view = SliceView(view, *(int*)(args + 4), *(int*)(args + 8));
            InitializeView(vm, frame, refs, newObject, result, root, array, view);
        }

        internal static void ArrayToReadOnlySpan(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            var array = ReadArray(frame, refs);
            if (result != null) StoreView(result, refs, root, array, new SpanView { Length = array?.Length ?? 0 });
        }

        internal static void StringAsSpan(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            var source = *(int*)frame < 0 ? null : (string)refs[*(int*)frame];
            var view = new SpanView { Length = source?.Length ?? 0 };
            if (result != null) StoreView(result, refs, root, source, view);
        }

        internal static void StringAsSpanFrom(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            var source = *(int*)frame < 0 ? null : (string)refs[*(int*)frame];
            var view = new SpanView { Length = source?.Length ?? 0 };
            int start = *(int*)(frame + 4);
            view = SliceView(view, start, view.Length - start);
            if (result != null) StoreView(result, refs, root, source, view);
        }

        internal static void StringAsSpanSegment(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            var source = *(int*)frame < 0 ? null : (string)refs[*(int*)frame];
            var view = new SpanView { Length = source?.Length ?? 0 };
            int start = *(int*)(frame + 4);
            view = SliceView(view, start, *(int*)(frame + 8));
            if (result != null) StoreView(result, refs, root, source, view);
        }

        internal static void ArrayAsSpan(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            var source = WritableArray(frame, refs, method);
            var view = new SpanView { Length = source?.Length ?? 0 };
            if (result != null) StoreView(result, refs, root, source, view);
        }

        internal static void ArrayAsSpanFrom(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            var source = WritableArray(frame, refs, method);
            var view = new SpanView { Length = source?.Length ?? 0 };
            int start = *(int*)(frame + 4);
            view = SliceView(view, start, view.Length - start);
            if (result != null) StoreView(result, refs, root, source, view);
        }

        internal static void ArrayAsSpanSegment(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            var source = WritableArray(frame, refs, method);
            var view = new SpanView { Length = source?.Length ?? 0 };
            int start = *(int*)(frame + 4);
            view = SliceView(view, start, *(int*)(frame + 8));
            if (result != null) StoreView(result, refs, root, source, view);
        }

        internal static void SpanLength(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            ref byte receiver = ref ViewReceiver(vm, frame, refs, 12);
            if (result != null) *(int*)result = Unsafe.ReadUnaligned<int>(ref Unsafe.Add(ref receiver, 8));
        }

        internal static void SpanIsEmpty(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            ref byte receiver = ref ViewReceiver(vm, frame, refs, 12);
            if (result != null) *(int*)result = Unsafe.ReadUnaligned<int>(ref Unsafe.Add(ref receiver, 8)) == 0 ? 1 : 0;
        }

        internal static void SpanClear(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            var view = ReadView(vm, frame, refs, out var owner);
            if (view.Length != 0) Array.Clear((Array)owner, view.Start, view.Length);
        }

        static bool CopyView(ILIntepreter vm, byte* frame, AutoList refs)
        {
            var source = ReadView(vm, frame, refs, out var owner);
            var destination = Unsafe.ReadUnaligned<SpanView>(frame + 12);
            if (source.Length > destination.Length) return false;
            if (source.Length == 0) return true;
            var array = (Array)refs[vm.NeoRedirectArgumentRefBase];
            if (owner is string text)
                text.CopyTo(source.Start, (char[])array, destination.Start, source.Length);
            else
                Array.Copy((Array)owner, source.Start, array, destination.Start, source.Length);
            return true;
        }

        internal static void SpanCopyTo(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            if (!CopyView(vm, frame, refs)) throw new ArgumentException("Destination is too short.");
        }

        internal static void SpanTryCopyTo(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            bool fits = CopyView(vm, frame, refs);
            if (result != null) *(int*)result = fits ? 1 : 0;
        }

        internal static void SpanSliceFrom(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            var view = ReadView(vm, frame, refs, out var owner);
            int start = *(int*)(frame + 8);
            var part = SliceView(view, start, view.Length - start);
            if (result != null) StoreView(result, refs, root, owner, part);
        }

        internal static void SpanSlice(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            var view = ReadView(vm, frame, refs, out var owner);
            int start = *(int*)(frame + 8);
            var part = SliceView(view, start, *(int*)(frame + 12));
            if (result != null) StoreView(result, refs, root, owner, part);
        }

        internal static void SpanGetEnumerator(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            var view = ReadView(vm, frame, refs, out var owner);
            if (result == null) return;
            StoreView(result, refs, root, owner, view);
            *(int*)(result + 12) = -1;
        }

        internal static void SpanMoveNext(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            ref byte receiver = ref ViewReceiver(vm, frame, refs, 16);
            ref int position = ref Unsafe.As<byte, int>(ref Unsafe.Add(ref receiver, 12));
            bool more = position + 1 < Unsafe.ReadUnaligned<int>(ref Unsafe.Add(ref receiver, 8));
            if (more) position++;
            if (result != null) *(int*)result = more ? 1 : 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void WriteElementAddress(SpanView view, int index, object owner, AutoList refs, byte* result, int root)
        {
            if ((uint)index >= (uint)view.Length) throw new IndexOutOfRangeException();
            if (result == null) return;
            refs[root] = owner;
            *(int*)result = root;
            *(int*)(result + 4) = view.Start + index;
        }

        internal static void SpanItem(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            var view = ReadView(vm, frame, refs, out var owner);
            WriteElementAddress(view, *(int*)(frame + 8), owner, refs, result, root);
        }

        internal static void SpanCurrent(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            ref byte receiver = ref ViewReceiver(vm, frame, refs, 16, out var owner);
            var view = Unsafe.ReadUnaligned<SpanView>(ref Unsafe.Add(ref receiver, 4));
            int position = Unsafe.ReadUnaligned<int>(ref Unsafe.Add(ref receiver, 12));
            WriteElementAddress(view, position, owner, refs, result, root);
        }
    }
}
#endif
