#if ILRUNTIME_HARDENED
using RegisterCode = System.Int32;
#else
using RegisterCode = ILRuntime.Runtime.Intepreter.OpCodes.OpCodeREnum;
#endif
#if ENABLE_NEO_MODE
using System;
using System.Runtime.CompilerServices;
using ILRuntime.CLR.TypeSystem;
using ILRuntime.Other;
using ILRuntime.Runtime.Enviorment;
using ILRuntime.Runtime.Intepreter.OpCodes;
using ILRuntime.Runtime.Intepreter.RegisterVM;
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
using AutoList = System.Collections.Generic.List<object>;
#else
using AutoList = ILRuntime.Other.UncheckedList<object>;
#endif

namespace ILRuntime.Runtime.Intepreter
{
    public unsafe partial class ILIntepreter
    {
        // The same CLR type may occur in several domains with different binders.
        // Only the CLR layout is intrinsic to T. The Neo layout belongs to clr.
        static bool CanCopyInline(CLRType clr, int size, bool containsReferences) =>
            clr.HasDirectClrLayout && !containsReferences && clr.TotalPrimitiveSize == size;

        internal T ReadValue<T>(byte* source, IType type, AutoList refs, int referenceBase)
        {
            if (type is CLRType clr && clr.TypeForCLR == typeof(T) && clr.IsValueType && !clr.IsNeoNullable)
            {
                if (clr.IsPrimitive || clr.IsEnum ||
                    CanCopyInline(clr, Unsafe.SizeOf<T>(), RuntimeHelpers.IsReferenceOrContainsReferences<T>()))
                    return Unsafe.ReadUnaligned<T>(source);
                if (clr.ValueTypeBinder is INeoValueTypeBinder<T> binder)
                    return binder.ReadValue(source, refs, referenceBase);
            }
            return (T)ReadValue(source, type, refs, referenceBase);
        }

        internal void WriteValue<T>(byte* destination, IType type, ref T value, AutoList refs, int referenceBase)
        {
            if (type is CLRType clr && clr.TypeForCLR == typeof(T) && clr.IsValueType && !clr.IsNeoNullable)
            {
                if (typeof(T) == typeof(IntPtr))
                {
                    Unsafe.WriteUnaligned(destination, Unsafe.As<T, IntPtr>(ref value).ToInt64());
                    return;
                }
                if (typeof(T) == typeof(UIntPtr))
                {
                    Unsafe.WriteUnaligned(destination, Unsafe.As<T, UIntPtr>(ref value).ToUInt64());
                    return;
                }
                if (clr.IsPrimitive || clr.IsEnum ||
                    CanCopyInline(clr, Unsafe.SizeOf<T>(), RuntimeHelpers.IsReferenceOrContainsReferences<T>()))
                {
                    Unsafe.WriteUnaligned(destination, value);
                    return;
                }
                if (clr.ValueTypeBinder is INeoValueTypeBinder<T> binder)
                {
                    Unsafe.InitBlockUnaligned(destination, 0, (uint)clr.TotalPrimitiveSize);
                    binder.WriteValue(ref value, destination, refs, referenceBase);
                    return;
                }
            }
            WriteValue(destination, type, value, refs, referenceBase);
        }

        internal abstract class NeoValueStorage
        {
            static readonly AutoList EmptyReferences = new AutoList(0);

            internal readonly IType Type;
            internal byte[] Bytes { get; private set; }
            internal AutoList References { get; private set; }

            protected NeoValueStorage(IType type, NeoValueLayout layout, int length)
            {
                Type = type;
                Bytes = new byte[checked(length * layout.Size)];
                int count = checked(length * layout.ReferenceCount);
                References = count == 0 ? EmptyReferences : new AutoList(count);
                if (count != 0)
                    References.ExpandBySize(count);
            }

            protected void ReleaseStorage()
            {
                Bytes = null;
                References = null;
            }

            internal int Root(int offset)
            {
                if (this is ILRuntimeValueTypeArray array)
                {
                    int element = Math.DivRem(offset, array.Layout.Size, out int field);
                    return element * array.Layout.ReferenceCount + ReferenceOffset(Type, field);
                }
                return ReferenceOffset(Type, offset);
            }
        }

        internal sealed class NeoValueOwner : NeoValueStorage
        {
            internal NeoValueOwner(IType type, NeoValueLayout layout) : base(type, layout, 1) { }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void ClearNeoValue(byte* destination, int size, AutoList refs, int refBase, int refCount)
        {
            Unsafe.InitBlockUnaligned(destination, 0, (uint)size);
            for (int i = 0; i < refCount; i++)
                refs[refBase + i] = null;
        }

        internal static void RebaseNeoValueReferences(IType type, byte* value, AutoList refs, int refBase)
        {
            if (!type.IsPrimitive && !type.IsEnum)
                RelocateNeoValue(type.NeoValueLayout, value, refs, refBase, false);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void RelocateNeoValue(NeoValueLayout layout, byte* value, AutoList refs, int refBase, bool copyBoxes)
        {
            if (layout.IsNullable && *value == 0)
                return;
            foreach (var reference in layout.References)
            {
                int index = refBase + reference.Slot;
                object root = refs[index];
                if (copyBoxes && reference.CopyBox && root != null)
                    refs[index] = RuntimeHelpers.GetObjectValue(root);
                Unsafe.WriteUnaligned(value + reference.Offset, root == null ? -1 : index);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void CopyNeoValue(NeoValueLayout layout, byte* source, AutoList sourceRefs, int sourceRefBase,
            byte* destination, AutoList destinationRefs, int destinationRefBase, bool copyBoxes = true)
        {
            if (source == destination && sourceRefs == destinationRefs && sourceRefBase == destinationRefBase)
                return;
            Unsafe.CopyBlockUnaligned(destination, source, (uint)layout.Size);
            if (layout.ReferenceCount != 0)
            {
                sourceRefs.CopyTo(sourceRefBase, destinationRefs, destinationRefBase, layout.ReferenceCount);
                RelocateNeoValue(layout, destination, destinationRefs, destinationRefBase, copyBoxes);
            }
        }

        static void CopyNeoCallValues(ref NeoCallParamMap map, byte* target, AutoList refs,
            int sourceRefBase, int destinationRefBase, bool copyBoxes = true)
        {
            if (map.ValueArguments == null)
                return;
            foreach (var argument in map.ValueArguments)
            {
                var slot = argument.Slot;
                int root = destinationRefBase + slot.RefOffset;
                int source = sourceRefBase + argument.SourceRefOffset;
                if (slot.RefCount == 1)
                    refs[root] = refs[source];
                else
                    refs.CopyTo(source, refs, root, slot.RefCount);
                if (copyBoxes)
                    RelocateNeoValue(argument.Layout, target + slot.Offset, refs, root, true);
            }
        }

        bool TryCopyNeoValueAtAddresses(RegisterCode code, OpCodeR* op, NeoValueLayout layout,
            byte* frame, int frameRefBase, AutoList refs)
        {
            byte* sourceSlot = frame + op->SrcOffset;
            byte* destinationSlot = frame + op->DstOffset;
            AutoList sourceRefs = refs, destinationRefs = refs;
            int sourceRefBase = frameRefBase + op->Operand3, destinationRefBase = sourceRefBase;
            if (layout.IsNullable)
            {
                if (code == OpCodeREnum.Ldobj && *(int*)sourceSlot >= 0 && refs[*(int*)sourceSlot] is Array input)
                {
                    ((CLRType)layout.Type).ArrayAccess.Load(this, input, *(int*)(sourceSlot + 4),
                        destinationSlot, refs, destinationRefBase);
                    return true;
                }
                if (code == OpCodeREnum.Stobj && *(int*)destinationSlot >= 0 && refs[*(int*)destinationSlot] is Array output)
                {
                    ((CLRType)layout.Type).ArrayAccess.Store(this, output, *(int*)(destinationSlot + 4),
                        sourceSlot, refs, sourceRefBase);
                    return true;
                }
            }
            ref byte source = ref (code == OpCodeREnum.Stobj
                ? ref *sourceSlot
                : ref ResolveNeoValueAddress(*(int*)sourceSlot, *(int*)(sourceSlot + 4), layout.Size,
                    layout.ReferenceCount, refs, out sourceRefs, out sourceRefBase));
            ref byte destination = ref (code == OpCodeREnum.Ldobj
                ? ref *destinationSlot
                : ref ResolveNeoValueAddress(*(int*)destinationSlot, *(int*)(destinationSlot + 4), layout.Size,
                    layout.ReferenceCount, refs, out destinationRefs, out destinationRefBase));
            if (Unsafe.IsNullRef(ref source) || Unsafe.IsNullRef(ref destination))
                return false;
            fixed (byte* from = &source, to = &destination)
                CopyNeoValue(layout, from, sourceRefs, sourceRefBase, to, destinationRefs, destinationRefBase);
            return true;
        }

        internal int InvokeNeoInt32Instance(ILRuntime.CLR.Method.ILMethod method, int calleeOffset, int receiverOffset,
            byte* argument, AutoList refs, int argumentRefBase, object boxedArgument)
        {
            using (var invocation = InvocationFrame.Begin(this, method, calleeOffset))
            {
                invocation.PushByRefSlot(-1, receiverOffset);
                if (argument != null)
                    invocation.WriteValue(1, argument, refs, argumentRefBase);
                else
                    invocation.WriteObject(1, boxedArgument);
                invocation.Execute(out _);
                return invocation.ReadInt32();
            }
        }
    }
}
#endif
