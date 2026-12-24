#if ENABLE_NEO_MODE
using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using ILRuntime.CLR.Method;
using ILRuntime.CLR.TypeSystem;
using ILRuntime.Runtime.Intepreter.RegisterVM;
using ILRuntime.Runtime.Enviorment;
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
using AutoList = System.Collections.Generic.List<object>;
#else
using AutoList = ILRuntime.Other.UncheckedList<object>;
#endif

namespace ILRuntime.Runtime.Intepreter
{
    public unsafe partial class ILIntepreter
    {
        // ValueTuple has auto layout. Copy the arguments to their logical field slots,
        // never reinterpret its CLR bytes as an interpreter frame.
        internal static CLRRedirectionDelegateNeo BindTupleConstructor(CLRMethod constructor)
        {
            var tuple = (CLRType)constructor.DeclearingType;
            var fields = new (int NewOffset, int CallOffset, int Offset, int Root, NeoValueLayout Layout)[constructor.ParameterCount];
            int newOffset = 4, callOffset = 8, newRefs = 0, callRefs = 0;
            for (int i = 0; i < fields.Length; i++)
            {
                var item = constructor.Parameters[i];
                int hash = tuple.TypeForCLR.GetField("Item" + (i + 1)).GetHashCode();
                var create = Optimizer.AllocateNeoCallParamSlot(item, ref newOffset, ref newRefs, tuple.AppDomain);
                var call = Optimizer.AllocateNeoCallParamSlot(item, ref callOffset, ref callRefs, tuple.AppDomain);
                fields[i] = (create.Offset, call.Offset, tuple.GetFieldPrimitiveOffset(hash),
                    tuple.GetFieldReferenceOffset(hash), item.IsValueType ? item.NeoValueLayout : null);
            }
            return (vm, frame, refs, method, newObject, result, root) =>
            {
                if (newObject && result == null) return;
                AutoList roots = refs;
                ref byte destination = ref (newObject ? ref *result :
                    ref vm.ResolveNeoValueAddress(*(int*)frame, *(int*)(frame + 4), tuple.TotalPrimitiveSize,
                        tuple.TotalReferenceCount, refs, out roots, out root));
                if (Unsafe.IsNullRef(ref destination))
                {
                    // A CLR array or reflected field owns the receiver and requires host writeback.
                    method.Invoke(vm, frame, refs, false, vm.NeoRedirectArgumentRefBase);
                    return;
                }
                fixed (byte* target = &destination)
                    foreach (var field in fields)
                    {
                        byte* source = frame + (newObject ? field.NewOffset : field.CallOffset);
                        if (field.Layout == null)
                        {
                            int index = *(int*)source;
                            roots[root + field.Root] = index < 0 ? null : refs[index];
                        }
                        else
                            CopyNeoValue(field.Layout, source, refs, vm.NeoRedirectArgumentRefBase + field.Root,
                                target + field.Offset, roots, root + field.Root);
                    }
            };
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref T IndexingReceiver<T>(ILIntepreter vm, byte* frame, AutoList refs) where T : struct
        {
            // Index and Range have fixed, reference-free layouts. Locals can skip the CLR type lookup.
            if (*(int*)frame == -1)
                return ref Unsafe.As<byte, T>(ref vm.ResolveNeoFrameBytes(*(int*)(frame + 4), Unsafe.SizeOf<T>()));
            return ref vm.NeoReceiver<T>(frame, refs);
        }

        internal static void ConstructIndex(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            byte* args = frame + (newObject ? 4 : 8);
            var value = new Index(*(int*)args, *(int*)(args + 4) != 0);
            if (!newObject) IndexingReceiver<Index>(vm, frame, refs) = value;
            else if (result != null) Unsafe.WriteUnaligned(result, value);
        }

        internal static void ConstructRange(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            byte* args = frame + (newObject ? 4 : 8);
            var value = new Range(Unsafe.ReadUnaligned<Index>(args), Unsafe.ReadUnaligned<Index>(args + 4));
            if (!newObject) IndexingReceiver<Range>(vm, frame, refs) = value;
            else if (result != null) Unsafe.WriteUnaligned(result, value);
        }

        internal static void IndexStart(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            var value = Index.Start;
            if (result != null) Unsafe.WriteUnaligned(result, value);
        }

        internal static void IndexEnd(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            var value = Index.End;
            if (result != null) Unsafe.WriteUnaligned(result, value);
        }

        internal static void IndexFromStart(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            var value = Index.FromStart(*(int*)frame);
            if (result != null) Unsafe.WriteUnaligned(result, value);
        }

        internal static void IndexFromEnd(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            var value = Index.FromEnd(*(int*)frame);
            if (result != null) Unsafe.WriteUnaligned(result, value);
        }

        internal static void IndexImplicit(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            var value = (Index)(*(int*)frame);
            if (result != null) Unsafe.WriteUnaligned(result, value);
        }

        internal static void RangeAll(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            var value = Range.All;
            if (result != null) Unsafe.WriteUnaligned(result, value);
        }

        internal static void RangeStartAt(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            var value = Range.StartAt(Unsafe.ReadUnaligned<Index>(frame));
            if (result != null) Unsafe.WriteUnaligned(result, value);
        }

        internal static void RangeEndAt(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            var value = Range.EndAt(Unsafe.ReadUnaligned<Index>(frame));
            if (result != null) Unsafe.WriteUnaligned(result, value);
        }

        internal static void RangeStart(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            var value = IndexingReceiver<Range>(vm, frame, refs).Start;
            if (result != null) Unsafe.WriteUnaligned(result, value);
        }

        internal static void RangeEnd(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            var value = IndexingReceiver<Range>(vm, frame, refs).End;
            if (result != null) Unsafe.WriteUnaligned(result, value);
        }

        internal static void IndexValue(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            int value = IndexingReceiver<Index>(vm, frame, refs).Value;
            if (result != null) *(int*)result = value;
        }

        internal static void IndexIsFromEnd(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            int value = IndexingReceiver<Index>(vm, frame, refs).IsFromEnd ? 1 : 0;
            if (result != null) *(int*)result = value;
        }

        internal static void IndexGetOffset(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            int value = IndexingReceiver<Index>(vm, frame, refs).GetOffset(*(int*)(frame + 8));
            if (result != null) *(int*)result = value;
        }

        internal static void RangeGetOffsetAndLength(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            var pair = IndexingReceiver<Range>(vm, frame, refs).GetOffsetAndLength(*(int*)(frame + 8));
            if (result == null) return;
            *(int*)result = pair.Offset;
            *(int*)(result + 4) = pair.Length;
        }
    }
}
#endif
