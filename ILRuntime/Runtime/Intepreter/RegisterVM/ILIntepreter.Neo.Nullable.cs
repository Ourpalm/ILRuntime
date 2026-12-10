#if ENABLE_NEO_MODE
using System;
using System.Runtime.CompilerServices;
using ILRuntime.CLR.Method;
using ILRuntime.CLR.TypeSystem;
using ILRuntime.Other;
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
        sealed class NullableAddressOwner
        {
            static readonly AutoList EmptyReferences = new AutoList(0);

            internal readonly CLRType Type;
            internal readonly byte[] Bytes;
            internal readonly AutoList References;

            internal NullableAddressOwner(CLRType type)
            {
                Type = type;
                Bytes = new byte[type.NeoNullableLayout.Size];
                int count = type.NeoNullableLayout.ReferenceCount;
                References = count == 0 ? EmptyReferences : new AutoList(count);
                if (count != 0)
                    References.ExpandBySize(count);
            }
        }

        int neoRedirectArgumentRefBase = -1;

        public T ReadNeoBoundArgument<T>(CLRMethod method, int index, byte* arguments, AutoList refs,
            ref int primitiveOffset, ref int referenceOffset)
        {
            var type = method.Parameters[index];
            var slot = Optimizer.AllocateNeoCallParamSlot(type, ref primitiveOffset, ref referenceOffset, AppDomain);
            if (!type.IsValueType)
            {
                int indexInStack = *(int*)(arguments + slot.Offset);
                return indexInStack >= 0 ? (T)refs[indexInStack] : default;
            }
            if (type.IsPrimitive || type.IsEnum)
                return Unsafe.ReadUnaligned<T>(arguments + slot.Offset);
            return (T)ReadValue(arguments + slot.Offset, type, refs, neoRedirectArgumentRefBase + slot.RefOffset);
        }

        public T? ReadNeoBoundNullableArgument<T>(CLRMethod method, int index, byte* arguments, AutoList refs,
            ref int primitiveOffset, ref int referenceOffset) where T : struct
        {
            var type = (CLRType)method.Parameters[index];
            var slot = Optimizer.AllocateNeoCallParamSlot(type, ref primitiveOffset, ref referenceOffset, AppDomain);
            byte* source = arguments + slot.Offset;
            if (*source == 0)
                return default;
            byte* payload = source + type.NeoNullableLayout.PayloadOffset;
            if (type.NeoNullableUnderlyingType.IsPrimitive || type.NeoNullableUnderlyingType.IsEnum)
                return new T?(Unsafe.ReadUnaligned<T>(payload));
            return new T?((T)ReadNullablePayload(payload, type, refs, neoRedirectArgumentRefBase + slot.RefOffset));
        }

        public void WriteNeoBoundNullableResult<T>(CLRMethod method, byte* destination, AutoList refs,
            int referenceBase, T? value) where T : struct
        {
            if (destination == null)
                return;
            var type = (CLRType)method.ReturnType;
            if (type.NeoNullableUnderlyingType.IsPrimitive || type.NeoNullableUnderlyingType.IsEnum)
            {
                ClearNullable(destination, type, refs, referenceBase);
                if (value.HasValue)
                {
                    Unsafe.WriteUnaligned(destination + type.NeoNullableLayout.PayloadOffset, value.GetValueOrDefault());
                    *destination = 1;
                }
            }
            else
                WriteNullable(destination, type, value, refs, referenceBase);
        }

        static bool MatchesNullablePayload(CLRType type, object value) =>
            value is ILTypeInstance il ? il.Type == type.NeoNullableUnderlyingType :
            value != null && type.NeoNullableUnderlyingType is CLRType clr && value.GetType() == clr.TypeForCLR;

        object ReadNullablePayload(byte* source, CLRType type, AutoList refs, int refBase)
        {
            IType underlying = type.NeoNullableUnderlyingType;
            if (underlying is CLRType clr && clr.StructStorage == StructStorage.Boxed &&
                !clr.IsPrimitive && !clr.IsEnum)
                return refs[refBase] is object boxed ? RuntimeHelpers.GetObjectValue(boxed) : clr.CreateZeroInitializedValue();
            if (underlying is ILType il)
            {
                if (il.IsEnum)
                {
                    var value = new ILEnumTypeInstance(il) { Boxed = true };
                    fixed (byte* destination = value.Primitives)
                        Unsafe.CopyBlockUnaligned(destination, source, (uint)StorageSize(il.FieldTypes[0]));
                    return value;
                }
                var result = (ILTypeInstance)ReadValue(source, underlying, refs, refBase);
                result.Boxed = true;
                return result;
            }
            return ReadValue(source, underlying, refs, refBase);
        }

        internal object ReadNullable(byte* source, CLRType type, AutoList refs, int refBase) =>
            *source == 0 ? null : ReadNullablePayload(source + type.NeoNullableLayout.PayloadOffset, type, refs, refBase);

        void WriteNullable(byte* destination, CLRType type, object value, AutoList refs, int refBase)
        {
            if (value != null && !MatchesNullablePayload(type, value))
                throw new InvalidCastException($"'{value.GetType()}' is not a boxed '{type.NeoNullableUnderlyingType.FullName}'.");
            ClearNullable(destination, type, refs, refBase);
            if (value == null)
                return;
            byte* payload = destination + type.NeoNullableLayout.PayloadOffset;
            WriteValue(payload, type.NeoNullableUnderlyingType, value, refs, refBase);
            RebaseNeoValueReferences(type.NeoNullableUnderlyingType, payload, refs, refBase, refBase);
            *destination = 1;
        }

        internal static void ClearNullable(byte* destination, CLRType type, AutoList refs, int refBase)
        {
            var layout = type.NeoNullableLayout;
            Unsafe.InitBlockUnaligned(destination, 0, (uint)layout.Size);
            for (int i = 0; i < layout.ReferenceCount; i++)
                refs[refBase + i] = null;
        }

        static void RebaseNullable(CLRType type, byte* value, AutoList refs, int refBase)
        {
            if (*value == 0 || type.NeoNullableLayout.ReferenceCount == 0)
                return;
            if (type.NeoNullableLayout.BoxedPayload != null)
                refs[refBase] = RuntimeHelpers.GetObjectValue(refs[refBase]);
            RebaseNeoValueReferences(type.NeoNullableUnderlyingType, value + type.NeoNullableLayout.PayloadOffset, refs, refBase, refBase);
        }

        static void CopyNullable(CLRType type, byte* source, AutoList sourceRefs, int sourceRefBase,
            byte* destination, AutoList destinationRefs, int destinationRefBase)
        {
            if (source == destination)
                return;
            var layout = type.NeoNullableLayout;
            if (*source == 0)
            {
                ClearNullable(destination, type, destinationRefs, destinationRefBase);
                return;
            }
            Unsafe.CopyBlockUnaligned(destination, source, (uint)layout.Size);
            if (layout.ReferenceCount != 0)
            {
                sourceRefs.CopyTo(sourceRefBase, destinationRefs, destinationRefBase, layout.ReferenceCount);
                RebaseNullable(type, destination, destinationRefs, destinationRefBase);
            }
        }

        static void RebaseNullableCallArguments(ref NeoCallParamMap map, byte* target, AutoList refs, int refBase)
        {
            if (map.NullableArguments == null)
                return;
            foreach (var argument in map.NullableArguments)
                RebaseNullable(argument.Type, target + argument.Slot.Offset, refs, refBase + argument.Slot.RefOffset);
        }

        internal int NeoRedirectArgumentRefBase => neoRedirectArgumentRefBase;

        static bool TryReturnNullableAddress((StackSlotInfo Slot, CLRType Type)[] slots, byte* frame, int frameRefBase,
            int offset, AutoList refs, byte* address, int returnAnchor)
        {
            if (slots == null)
                return false;
            foreach (var entry in slots)
            {
                var slot = entry.Slot;
                int relative = offset - slot.Offset;
                if ((uint)relative >= (uint)slot.Size)
                    continue;
                if (returnAnchor < 0)
                    return true;

                var owner = new NullableAddressOwner(entry.Type);
                refs.CopyTo(frameRefBase + slot.RefOffset, owner.References, 0, slot.RefCount);
                fixed (byte* bytes = owner.Bytes)
                {
                    Unsafe.CopyBlockUnaligned(bytes, frame + slot.Offset, (uint)slot.Size);
                    if (slot.RefCount != 0)
                        RebaseNeoValueReferences(entry.Type.NeoNullableUnderlyingType,
                            bytes + entry.Type.NeoNullableLayout.PayloadOffset, owner.References, 0, 0);
                }
                refs[returnAnchor] = owner;
                *(int*)address = returnAnchor;
                *(int*)(address + 4) = relative;
                return true;
            }
            return false;
        }
    }
}
#endif
