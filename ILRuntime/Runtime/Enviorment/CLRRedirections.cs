using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Reflection;
using System.Runtime.CompilerServices;

using ILRuntime.CLR.TypeSystem;
using ILRuntime.CLR.Method;
using ILRuntime.CLR.Utils;
using ILRuntime.Runtime.Intepreter;
using ILRuntime.Runtime.Stack;
using ILRuntime.Reflection;
using System.Collections;
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
using AutoList = System.Collections.Generic.List<object>;
#else
using AutoList = ILRuntime.Other.UncheckedList<object>;
#endif
namespace ILRuntime.Runtime.Enviorment
{
    unsafe static class CLRRedirections
    {
#if ENABLE_NEO_MODE
        internal static void StringRepeatConstructorNeo(ILIntepreter intp, byte* frameBase, AutoList mStack,
            CLRMethod method, bool isNewObj, byte* retDst, int retRefBase)
        {
            // Offset 0 is the return reference header; char occupies 4 bytes in the Neo ABI.
            string result = new string((char)*(int*)(frameBase + 4), *(int*)(frameBase + 8));
            ILIntepreter.CommitNeoReferenceResult(retDst, mStack, retRefBase, result);
        }

        internal static void StringArrayConstructorNeo(ILIntepreter intp, byte* frameBase, AutoList mStack,
            CLRMethod method, bool isNewObj, byte* retDst, int retRefBase)
        {
            int index = *(int*)(frameBase + 4);
            string result = new string(index < 0 ? null : (char[])mStack[index]);
            ILIntepreter.CommitNeoReferenceResult(retDst, mStack, retRefBase, result);
        }

        internal static void StringArraySliceConstructorNeo(ILIntepreter intp, byte* frameBase, AutoList mStack,
            CLRMethod method, bool isNewObj, byte* retDst, int retRefBase)
        {
            int index = *(int*)(frameBase + 4);
            string result = new string(index < 0 ? null : (char[])mStack[index],
                *(int*)(frameBase + 8), *(int*)(frameBase + 12));
            ILIntepreter.CommitNeoReferenceResult(retDst, mStack, retRefBase, result);
        }

        internal static void UnsupportedStringConstructorNeo(ILIntepreter intp, byte* frameBase, AutoList mStack,
            CLRMethod method, bool isNewObj, byte* retDst, int retRefBase)
        {
            throw new NotSupportedException("Neo string constructor overload is not supported: " + method);
        }

        internal static void NullableConstructorNeo(ILIntepreter intp, byte* frame, AutoList refs,
            CLRMethod method, bool newobj, byte* result, int resultRefs)
        {
            var binding = method.NullableBinding;
            var type = binding.NullableType;
            int argumentRefs = intp.NeoRedirectArgumentRefBase;
            if (newobj)
            {
                ConstructNullable(result, type, refs, resultRefs, frame, refs, argumentRefs);
                return;
            }
            ref byte receiver = ref intp.ResolveNeoNullableAddress(*(int*)frame, *(int*)(frame + 4), type, refs,
                out var ownerRefs, out int referenceBase);
            fixed (byte* destination = &receiver)
                ConstructNullable(destination, type, ownerRefs, referenceBase, frame + binding.FirstArgument.Offset, refs, argumentRefs);
        }

        internal static void NullableHasValueNeo(ILIntepreter intp, byte* frame, AutoList refs,
            CLRMethod method, bool newobj, byte* result, int resultRefs)
        {
            byte hasValue = intp.ResolveNeoNullableAddress(*(int*)frame, *(int*)(frame + 4), method.NullableBinding.NullableType,
                refs, out _, out _, resolveReferences: false);
            if (result != null)
                *(int*)result = hasValue != 0 ? 1 : 0;
        }

        internal static void NullableValueNeo(ILIntepreter intp, byte* frame, AutoList refs,
            CLRMethod method, bool newobj, byte* result, int resultRefs)
        {
            if (!CopyNullableReceiverPayload(intp, frame, method.NullableBinding.NullableType, refs, result, resultRefs))
                throw new InvalidOperationException("Nullable object must have a value.");
        }

        internal static void NullableValueOrDefaultNeo(ILIntepreter intp, byte* frame, AutoList refs,
            CLRMethod method, bool newobj, byte* result, int resultRefs)
        {
            var type = method.NullableBinding.NullableType;
            if (CopyNullableReceiverPayload(intp, frame, type, refs, result, resultRefs) || result == null)
                return;

            var layout = type.NeoNullableLayout;
            Unsafe.InitBlockUnaligned(result, 0, (uint)layout.ResultSize);
            for (int i = 0; i < layout.ReferenceCount; i++)
                refs[resultRefs + i] = null;
            if (layout.BoxedPayload != null)
                ILIntepreter.CommitNeoReferenceResult(result, refs, resultRefs, layout.BoxedPayload.CreateZeroInitializedValue());
            else if (layout.ReferenceCount != 0)
                ILIntepreter.RebaseNeoValueReferences(type.NeoNullableUnderlyingType, result, refs, resultRefs, resultRefs);
        }

        internal static void NullableValueOrFallbackNeo(ILIntepreter intp, byte* frame, AutoList refs,
            CLRMethod method, bool newobj, byte* result, int resultRefs)
        {
            var binding = method.NullableBinding;
            var type = binding.NullableType;
            ref byte receiver = ref intp.ResolveNeoNullableAddress(*(int*)frame, *(int*)(frame + 4), type, refs,
                out var ownerRefs, out int referenceBase, resolveReferences: result != null);
            if (result == null)
                return;
            if (receiver == 0)
                CopyNullablePayloadToResult(frame + binding.FirstArgument.Offset, type,
                    refs, intp.NeoRedirectArgumentRefBase, result, refs, resultRefs);
            else
                fixed (byte* source = &receiver)
                    CopyNullablePayloadToResult(source + type.NeoNullableLayout.PayloadOffset, type,
                        ownerRefs, referenceBase, result, refs, resultRefs);
        }

        internal static void NullableImplicitNeo(ILIntepreter intp, byte* frame, AutoList refs,
            CLRMethod method, bool newobj, byte* result, int resultRefs)
        {
            if (result != null)
                ConstructNullable(result, method.NullableBinding.NullableType, refs, resultRefs,
                    frame, refs, intp.NeoRedirectArgumentRefBase);
        }

        internal static void NullableExplicitNeo(ILIntepreter intp, byte* frame, AutoList refs,
            CLRMethod method, bool newobj, byte* result, int resultRefs)
        {
            if (*frame == 0)
                throw new InvalidOperationException("Nullable object must have a value.");
            if (result != null)
            {
                var type = method.NullableBinding.NullableType;
                CopyNullablePayloadToResult(frame + type.NeoNullableLayout.PayloadOffset, type, refs,
                    intp.NeoRedirectArgumentRefBase, result, refs, resultRefs);
            }
        }

        internal static void NullableObjectEqualsNeo(ILIntepreter intp, byte* frame, AutoList refs,
            CLRMethod method, bool newobj, byte* result, int resultRefs)
        {
            var binding = method.NullableBinding;
            object value = intp.ReadAddress(*(int*)frame, *(int*)(frame + 4), binding.NullableType, refs);
            int index = *(int*)(frame + binding.FirstArgument.Offset);
            bool equals = EqualNullablePayload(intp, binding.NullableType.NeoNullableUnderlyingType, value, index >= 0 ? refs[index] : null);
            if (result != null)
                *(int*)result = equals ? 1 : 0;
        }

        internal static void NullableHashCodeNeo(ILIntepreter intp, byte* frame, AutoList refs,
            CLRMethod method, bool newobj, byte* result, int resultRefs)
        {
            object value = intp.ReadAddress(*(int*)frame, *(int*)(frame + 4), method.NullableBinding.NullableType, refs);
            int hashCode = HashNullablePayload(intp, value);
            if (result != null)
                *(int*)result = hashCode;
        }

        internal static void NullableToStringNeo(ILIntepreter intp, byte* frame, AutoList refs,
            CLRMethod method, bool newobj, byte* result, int resultRefs)
        {
            var value = intp.ReadAddress(*(int*)frame, *(int*)(frame + 4), method.NullableBinding.NullableType, refs);
            string text = value == null ? string.Empty : value.ToString();
            if (result != null)
                ILIntepreter.CommitNeoReferenceResult(result, refs, resultRefs, text);
        }

        internal static void NullableCompareNeo(ILIntepreter intp, byte* frame, AutoList refs,
            CLRMethod method, bool newobj, byte* result, int resultRefs)
        {
            var binding = method.NullableBinding;
            byte* right = frame + binding.SecondArgument.Offset;
            int comparison = *frame == 0 || *right == 0
                ? *frame - *right : InvokeNullableIlComparer(intp, binding, frame, right, refs);
            if (result != null)
                *(int*)result = comparison;
        }

        internal static void NullableEqualsNeo(ILIntepreter intp, byte* frame, AutoList refs,
            CLRMethod method, bool newobj, byte* result, int resultRefs)
        {
            var binding = method.NullableBinding;
            byte* right = frame + binding.SecondArgument.Offset;
            bool equals = *frame == 0 || *right == 0
                ? *frame == *right : InvokeNullableIlComparer(intp, binding, frame, right, refs) != 0;
            if (result != null)
                *(int*)result = equals ? 1 : 0;
        }

        internal static void NullableCompareBoxedNeo(ILIntepreter intp, byte* frame, AutoList refs,
            CLRMethod method, bool newobj, byte* result, int resultRefs)
        {
            var binding = method.NullableBinding;
            var type = binding.NullableType;
            byte* right = frame + binding.SecondArgument.Offset;
            int comparison;
            if (*frame == 0)
                comparison = *right == 0 ? 0 : -1;
            else if (*right == 0)
                comparison = 1;
            else
            {
                if (binding.ClrComparer == null)
                    throw new ArgumentException($"'{type.NeoNullableUnderlyingType.FullName}' must implement IComparable.");
                int argumentRefs = intp.NeoRedirectArgumentRefBase;
                comparison = binding.ClrComparer.Compare(ReadBoxedNullableComparisonValue(intp, frame, type, refs, argumentRefs),
                    ReadBoxedNullableComparisonValue(intp, right, type, refs, argumentRefs + binding.SecondArgument.RefOffset));
            }
            if (result != null)
                *(int*)result = comparison;
        }

        internal static void NullableEqualsBoxedNeo(ILIntepreter intp, byte* frame, AutoList refs,
            CLRMethod method, bool newobj, byte* result, int resultRefs)
        {
            var binding = method.NullableBinding;
            var type = binding.NullableType;
            byte* right = frame + binding.SecondArgument.Offset;
            bool equals;
            if (*frame == 0 || *right == 0)
                equals = *frame == *right;
            else
            {
                int argumentRefs = intp.NeoRedirectArgumentRefBase;
                object left = ReadBoxedNullableComparisonValue(intp, frame, type, refs, argumentRefs);
                object rightValue = ReadBoxedNullableComparisonValue(intp, right, type, refs, argumentRefs + binding.SecondArgument.RefOffset);
                if (binding.ClrEqualityComparer != null)
                    equals = binding.ClrEqualityComparer.Equals(left, rightValue);
                else
                    equals = EqualNullablePayload(intp, type.NeoNullableUnderlyingType, left, rightValue);
            }
            if (result != null)
                *(int*)result = equals ? 1 : 0;
        }

        static object ReadBoxedNullableComparisonValue(ILIntepreter intp, byte* value, CLRType type, AutoList refs, int refBase)
        {
            var boxedType = type.NeoNullableLayout.BoxedPayload;
            // The CLR comparer unboxes its arguments by value, so it can use the existing boxes.
            return boxedType != null ? refs[refBase] ?? boxedType.CreateZeroInitializedValue() : intp.ReadNullable(value, type, refs, refBase);
        }

        static int InvokeNullableIlComparer(ILIntepreter intp, NeoNullableBinding binding, byte* left, byte* right, AutoList refs)
        {
            var method = binding.IlComparer;
            var type = binding.NullableType;
            int payloadOffset = type.NeoNullableLayout.PayloadOffset;
            int argumentRefs = intp.NeoRedirectArgumentRefBase;
            byte* receiver = left + binding.ComparerReceiverOffset;
            int receiverOffset = *(int*)receiver;
            int receiverRefs = *(int*)(receiver + 4);
            byte* stackBase = (byte*)intp.Stack.StackBase;
            CopyNullablePayloadToResult(left + payloadOffset, type, refs, argumentRefs,
                stackBase + receiverOffset, refs, receiverRefs);

            using (var invocation = ILIntepreter.InvocationFrame.Begin(intp, method, (int)(receiver + 8 - stackBase)))
            {
                invocation.PushByRefSlot(-1, receiverOffset);
                int rightRefs = argumentRefs + binding.SecondArgument.RefOffset;
                if (method.Parameters[0].IsValueType)
                    invocation.WriteValue(1, right + payloadOffset, refs, rightRefs);
                else
                    invocation.WriteObject(1, intp.ReadNullable(right, type, refs, rightRefs));
                invocation.Execute(out _);
                return invocation.ReadInt32();
            }
        }

        internal static void NullableCompareClrNeo<T>(ILIntepreter intp, byte* frame, AutoList refs,
            CLRMethod method, bool newobj, byte* result, int resultRefs) where T : struct
        {
            var binding = method.NullableBinding;
            byte* right = frame + binding.SecondArgument.Offset;
            int comparison;
            if (*frame == 0 || *right == 0)
                comparison = *frame - *right;
            else
            {
                var type = binding.NullableType;
                int argumentRefs = intp.NeoRedirectArgumentRefBase;
                comparison = Comparer<T>.Default.Compare(ReadNullableClrComparisonValue<T>(intp, frame, type, refs, argumentRefs),
                    ReadNullableClrComparisonValue<T>(intp, right, type, refs, argumentRefs + binding.SecondArgument.RefOffset));
            }
            if (result != null)
                *(int*)result = comparison;
        }

        internal static void NullableEqualsClrNeo<T>(ILIntepreter intp, byte* frame, AutoList refs,
            CLRMethod method, bool newobj, byte* result, int resultRefs) where T : struct
        {
            var binding = method.NullableBinding;
            byte* right = frame + binding.SecondArgument.Offset;
            bool equals;
            if (*frame == 0 || *right == 0)
                equals = *frame == *right;
            else
            {
                var type = binding.NullableType;
                int argumentRefs = intp.NeoRedirectArgumentRefBase;
                equals = EqualityComparer<T>.Default.Equals(ReadNullableClrComparisonValue<T>(intp, frame, type, refs, argumentRefs),
                    ReadNullableClrComparisonValue<T>(intp, right, type, refs, argumentRefs + binding.SecondArgument.RefOffset));
            }
            if (result != null)
                *(int*)result = equals ? 1 : 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static T ReadNullableClrComparisonValue<T>(ILIntepreter intp, byte* value, CLRType type, AutoList refs, int refBase)
            where T : struct
        {
            var layout = type.NeoNullableLayout;
            if (layout.BoxedPayload != null)
                return refs[refBase] is T payload ? payload : default;
            if (layout.PayloadSize == Unsafe.SizeOf<T>())
                return Unsafe.ReadUnaligned<T>(value + layout.PayloadOffset);
            return (T)intp.ReadNullable(value, type, refs, refBase);
        }

        internal static void NullableComparePrimitiveNeo<T>(ILIntepreter intp, byte* frame, AutoList refs,
            CLRMethod method, bool newobj, byte* result, int resultRefs) where T : struct
        {
            if (result == null)
                return;
            var binding = method.NullableBinding;
            byte* right = frame + binding.SecondArgument.Offset;
            if (*frame == 0 || *right == 0)
                *(int*)result = *frame - *right;
            else
            {
                int offset = binding.NullableType.NeoNullableLayout.PayloadOffset;
                *(int*)result = Comparer<T>.Default.Compare(
                    Unsafe.ReadUnaligned<T>(frame + offset), Unsafe.ReadUnaligned<T>(right + offset));
            }
        }

        internal static void NullableEqualsPrimitiveNeo<T>(ILIntepreter intp, byte* frame, AutoList refs,
            CLRMethod method, bool newobj, byte* result, int resultRefs) where T : struct
        {
            if (result == null)
                return;
            var binding = method.NullableBinding;
            byte* right = frame + binding.SecondArgument.Offset;
            if (*frame == 0 || *right == 0)
                *(int*)result = *frame == *right ? 1 : 0;
            else
            {
                int offset = binding.NullableType.NeoNullableLayout.PayloadOffset;
                *(int*)result = EqualityComparer<T>.Default.Equals(
                    Unsafe.ReadUnaligned<T>(frame + offset), Unsafe.ReadUnaligned<T>(right + offset)) ? 1 : 0;
            }
        }

        internal static void NullableObjectEqualsPrimitiveNeo<T>(ILIntepreter intp, byte* frame, AutoList refs,
            CLRMethod method, bool newobj, byte* result, int resultRefs) where T : struct
        {
            var binding = method.NullableBinding;
            int index = *(int*)(frame + binding.FirstArgument.Offset);
            object other = index < 0 ? null : refs[index];
            bool equals = TryReadNullablePrimitive(intp, frame, binding.NullableType, refs, out T value)
                ? other is T typed && EqualityComparer<T>.Default.Equals(value, typed)
                : other == null;
            if (result != null)
                *(int*)result = equals ? 1 : 0;
        }

        internal static void NullableHashCodePrimitiveNeo<T>(ILIntepreter intp, byte* frame, AutoList refs,
            CLRMethod method, bool newobj, byte* result, int resultRefs) where T : struct
        {
            bool hasValue = TryReadNullablePrimitive(intp, frame, method.NullableBinding.NullableType, refs, out T value);
            if (result != null)
                *(int*)result = hasValue ? value.GetHashCode() : 0;
        }

        internal static void NullableToStringPrimitiveNeo<T>(ILIntepreter intp, byte* frame, AutoList refs,
            CLRMethod method, bool newobj, byte* result, int resultRefs) where T : struct
        {
            bool hasValue = TryReadNullablePrimitive(intp, frame, method.NullableBinding.NullableType, refs, out T value);
            if (result != null)
                ILIntepreter.CommitNeoReferenceResult(result, refs, resultRefs, hasValue ? value.ToString() : string.Empty);
        }

        internal static void NullableUnderlyingTypeNeo(ILIntepreter intp, byte* frame, AutoList refs,
            CLRMethod method, bool newobj, byte* result, int resultRefs)
        {
            int index = *(int*)frame;
            var type = (index < 0 ? null : (Type)refs[index]) ?? throw new ArgumentNullException("nullableType");
            var underlying = type is ILRuntimeWrapperType wrapper && wrapper.CLRType.IsNeoNullable && !wrapper.CLRType.IsByRef
                ? wrapper.CLRType.NeoNullableUnderlyingType.ReflectionType : Nullable.GetUnderlyingType(type);
            if (result != null)
                ILIntepreter.CommitNeoReferenceResult(result, refs, resultRefs, underlying);
        }

        internal static void NullableValueReferenceNeo(ILIntepreter intp, byte* frame, AutoList refs,
            CLRMethod method, bool newobj, byte* result, int resultRefs)
        {
            if (result == null)
                return;

            var type = method.NullableBinding.NullableType;
            var layout = type.NeoNullableLayout;
            int ownerIndex = *(int*)frame;
            int offset = *(int*)(frame + 4);
            ref byte receiver = ref intp.ResolveNeoNullableAddress(ownerIndex, offset, type, refs,
                out var ownerRefs, out int referenceBase, resolveReferences: layout.BoxedPayload != null);
            if (layout.BoxedPayload != null && ownerRefs[referenceBase] == null)
                fixed (byte* source = &receiver)
                    ILIntepreter.CommitNeoReferenceResult(source + layout.PayloadOffset, ownerRefs, referenceBase,
                        layout.BoxedPayload.CreateZeroInitializedValue());
            if (ownerIndex >= 0)
            {
                refs[resultRefs] = refs[ownerIndex];
                ownerIndex = resultRefs;
            }
            *(int*)result = ownerIndex;
            *(int*)(result + 4) = offset + layout.PayloadOffset;
        }

        static bool CopyNullableReceiverPayload(ILIntepreter intp, byte* frame, CLRType type, AutoList refs,
            byte* result, int resultRefs)
        {
            ref byte receiver = ref intp.ResolveNeoNullableAddress(*(int*)frame, *(int*)(frame + 4), type, refs,
                out var ownerRefs, out int referenceBase, resolveReferences: result != null);
            if (receiver == 0)
                return false;
            if (result != null)
                fixed (byte* source = &receiver)
                    CopyNullablePayloadToResult(source + type.NeoNullableLayout.PayloadOffset, type, ownerRefs, referenceBase,
                        result, refs, resultRefs);
            return true;
        }

        static bool TryReadNullablePrimitive<T>(ILIntepreter intp, byte* frame, CLRType type, AutoList refs, out T value)
            where T : struct
        {
            ref byte receiver = ref intp.ResolveNeoNullableAddress(*(int*)frame, *(int*)(frame + 4), type, refs,
                out _, out _, resolveReferences: false);
            bool hasValue = receiver != 0;
            value = hasValue ? Unsafe.ReadUnaligned<T>(ref Unsafe.Add(ref receiver, type.NeoNullableLayout.PayloadOffset)) : default;
            return hasValue;
        }

        static void ConstructNullable(byte* destination, CLRType type, AutoList destinationRefs,
            int destinationRefBase, byte* source, AutoList sourceRefs, int sourceRefBase)
        {
            ILIntepreter.ClearNullable(destination, type, destinationRefs, destinationRefBase);
            byte* payload = destination + type.NeoNullableLayout.PayloadOffset;
            var layout = type.NeoNullableLayout;
            Unsafe.CopyBlockUnaligned(payload, source, (uint)layout.PayloadSize);
            for (int i = 0; i < layout.ReferenceCount; i++)
                destinationRefs[destinationRefBase + i] = sourceRefs[sourceRefBase + i];
            if (layout.BoxedPayload != null)
            {
                int index = *(int*)source;
                object value = index >= 0 ? sourceRefs[index] : null;
                destinationRefs[destinationRefBase] = RuntimeHelpers.GetObjectValue(value);
            }
            if (layout.ReferenceCount != 0)
                ILIntepreter.RebaseNeoValueReferences(type.NeoNullableUnderlyingType, payload, destinationRefs, destinationRefBase, destinationRefBase);
            *destination = 1;
        }

        static void CopyNullablePayloadToResult(byte* source, CLRType type, AutoList sourceRefs, int sourceRefBase,
            byte* destination, AutoList destinationRefs, int destinationRefBase)
        {
            var layout = type.NeoNullableLayout;
            if (layout.PayloadSize != layout.ResultSize)
            {
                *(int*)destination = layout.PayloadSize == 1
                    ? layout.SignExtendPayload ? (int)*(sbyte*)source : *source
                    : layout.SignExtendPayload ? (int)Unsafe.ReadUnaligned<short>(source) : Unsafe.ReadUnaligned<ushort>(source);
                return;
            }

            Unsafe.CopyBlockUnaligned(destination, source, (uint)layout.PayloadSize);
            for (int i = 0; i < layout.ReferenceCount; i++)
                destinationRefs[destinationRefBase + i] = sourceRefs[sourceRefBase + i];
            if (layout.BoxedPayload != null)
            {
                object boxed = sourceRefs[sourceRefBase] ?? layout.BoxedPayload.CreateZeroInitializedValue();
                destinationRefs[destinationRefBase] = RuntimeHelpers.GetObjectValue(boxed);
            }
            if (layout.ReferenceCount != 0)
                ILIntepreter.RebaseNeoValueReferences(type.NeoNullableUnderlyingType, destination, destinationRefs, destinationRefBase, destinationRefBase);
        }

        static bool EqualNullablePayload(ILIntepreter intp, IType type, object left, object right)
        {
            if (left == null || right == null)
                return left == null && right == null;
            if (type is CLRType || !type.IsValueType || type.IsEnum && !(left is ILEnumTypeInstance))
                return left.Equals(right);
            if (!(left is ILTypeInstance lhs) || !(right is ILTypeInstance rhs) || lhs.Type != rhs.Type)
                return false;
            if (lhs is ILEnumTypeInstance enumLhs && rhs is ILEnumTypeInstance enumRhs)
                return ReadNullableEnum(enumLhs).Equals(ReadNullableEnum(enumRhs));

            var method = lhs.Type.EqualsMethod as ILMethod;
            if (method != null)
                return (bool)type.AppDomain.Invoke(method, lhs, rhs);
            var fields = lhs.Type.FieldTypes;
            for (int i = 0; i < fields.Length; i++)
            {
                if (!EqualNullablePayload(intp, fields[i], ReadNullableField(intp, lhs, i), ReadNullableField(intp, rhs, i)))
                    return false;
            }
            return true;
        }

        static int HashNullablePayload(ILIntepreter intp, object value)
        {
            if (value is ILEnumTypeInstance enumValue)
                return ReadNullableEnum(enumValue).GetHashCode();
            if (value is ILTypeInstance il)
            {
                if (il.Type.GetHashCodeMethod is ILMethod method)
                    return (int)il.Type.AppDomain.Invoke(method, il);
                int count = il.Type.FieldTypes.Length;
                for (int i = 0; i < count; i++)
                    if (ReadNullableField(intp, il, i) is object field)
                        return HashNullablePayload(intp, field);
                return il.Type.FullName.GetHashCode();
            }
            return value?.GetHashCode() ?? 0;
        }

        static object ReadNullableField(ILIntepreter intp, ILTypeInstance owner, int index)
        {
            var type = owner.Type;
            IType fieldType = type.FieldTypes[index];
            var offset = type.GetFieldOffset(type.FieldStartIndex + index);
            if (!fieldType.IsValueType || fieldType is CLRType clr && clr.StructStorage == StructStorage.Boxed &&
                !clr.IsPrimitive && !clr.IsEnum)
                return owner.ManagedObjects[offset.ReferenceOffset];
            fixed (byte* bytes = owner.Primitives)
                return intp.ReadValue(bytes + offset.PrimitiveOffset, fieldType, owner.ManagedObjects, offset.ReferenceOffset);
        }

        static object ReadNullableEnum(ILEnumTypeInstance value)
        {
            long bits = 0;
            fixed (byte* bytes = value.Primitives)
                Unsafe.CopyBlockUnaligned(&bits, bytes, (uint)value.Primitives.Length);
            return ILIntepreter.ReadNeoPrimitive((byte*)&bits, value.Type.FieldTypes[0]);
        }

#endif
        public static StackObject* GetCurrentStackTrace(ILIntepreter intp, StackObject* esp, AutoList mStack, CLRMethod method, bool isNewObj)
        {
            StackObject* ret = esp - 2;
            intp.Free(esp - 1);

            return ILIntepreter.PushObject(ret, mStack, intp.AppDomain.DebugService.GetStackTrace(intp));
        }
        public static StackObject* CreateInstance(ILIntepreter intp, StackObject* esp, AutoList mStack, CLRMethod method, bool isNewObj)
        {
            IType[] genericArguments = method.GenericArguments;
            if (genericArguments != null && genericArguments.Length == 1)
            {
                var t = genericArguments[0];
                if (t is ILType)
                {
                    if (t.IsValueType && !t.IsEnum)
                    {
                        intp.AllocValueType(esp++, t);
                        return esp;
                    }
                    else
                        return ILIntepreter.PushObject(esp, mStack, ((ILType)t).Instantiate());
                }
                else
                {
                    if (intp.AppDomain.ValueTypeBinders.ContainsKey(t.TypeForCLR))
                    {
                        intp.AllocValueType(esp++, t);
                        return esp;
                    }
                    else
                        return ILIntepreter.PushObject(esp, mStack, ((CLRType)t).CreateDefaultInstance());
                }
            }
            else
                throw new EntryPointNotFoundException();
        }
        /*public static object CreateInstance(ILContext ctx, object instance, object[] param, IType[] genericArguments)
        {
            if (genericArguments != null && genericArguments.Length == 1)
            {
                var t = genericArguments[0];
                if (t is ILType)
                {
                    return ((ILType)t).Instantiate();
                }
                else
                    return Activator.CreateInstance(t.TypeForCLR);
            }
            else
                throw new EntryPointNotFoundException();
        }*/

        public static StackObject* CreateInstance2(ILIntepreter intp, StackObject* esp, AutoList mStack, CLRMethod method, bool isNewObj)
        {
            var p = esp - 1;
            var t = mStack[p->Value] as Type;
            intp.Free(p);
            if (t != null)
            {
                if (t is ILRuntimeType)
                {
                    return ILIntepreter.PushObject(p, mStack, ((ILRuntimeType)t).ILType.Instantiate());
                }
                else
                    return ILIntepreter.PushObject(p, mStack, Activator.CreateInstance(t));
            }
            else
                return ILIntepreter.PushNull(p);
        }

        /*public static object CreateInstance2(ILContext ctx, object instance, object[] param, IType[] genericArguments)
        {
            var t = param[0] as Type;
            if (t != null)
            {
                if (t is ILRuntimeType)
                {
                    return ((ILRuntimeType)t).ILType.Instantiate();
                }
                else
                    return Activator.CreateInstance(t);
            }
            else
                return null;
        }*/

        public static StackObject* CreateInstance3(ILIntepreter intp, StackObject* esp, AutoList mStack, CLRMethod method, bool isNewObj)
        {
            var p = esp - 2;
            var t = mStack[p->Value] as Type;
            var p2 = esp - 1;
            var t2 = mStack[p2->Value] as Object[];
            intp.Free(p);
            if (t != null)
            {
                for (int i = 0; i < t2.Length; i++)
                {
                    if (t2[i] == null)
                    {
                        throw new ArgumentNullException();
                    }
                }

                if (t is ILRuntimeType)
                {
                    return ILIntepreter.PushObject(p, mStack, ((ILRuntimeType)t).ILType.Instantiate(t2));
                }
                else
                    return ILIntepreter.PushObject(p, mStack, Activator.CreateInstance(t, t2));
            }
            else
                return ILIntepreter.PushNull(p);
        }

        public static StackObject* GetType(ILIntepreter intp, StackObject* esp, AutoList mStack, CLRMethod method, bool isNewObj)
        {
            var p = esp - 1;
            AppDomain dommain = intp.AppDomain;
            string fullname = (string)StackObject.ToObject(p, dommain, mStack); ;
            intp.Free(p);
            var t = intp.AppDomain.GetType(fullname);
            if (t != null)
                return ILIntepreter.PushObject(p, mStack, t.ReflectionType);
            else
                return ILIntepreter.PushNull(p);
        }

        public static StackObject* TypeEquals(ILIntepreter intp, StackObject* esp, AutoList mStack, CLRMethod method, bool isNewObj)
        {
            var ret = ILIntepreter.Minus(esp, 2);
            var p = esp - 1;
            AppDomain dommain = intp.AppDomain;
            var other = StackObject.ToObject(p, dommain, mStack);
            intp.Free(p);
            p = ILIntepreter.Minus(esp, 2);
            var instance = StackObject.ToObject(p, dommain, mStack);
            intp.Free(p);
            if (instance is ILRuntimeType)
            {
                if (other is ILRuntimeType)
                {
                    if (((ILRuntimeType)instance).ILType == ((ILRuntimeType)other).ILType)
                        return ILIntepreter.PushOne(ret);
                    else
                        return ILIntepreter.PushZero(ret);
                }
                else
                    return ILIntepreter.PushZero(ret);
            }
            else
            {
                if (((Type)typeof(Type).CheckCLRTypes(instance)).Equals(((Type)typeof(Type).CheckCLRTypes(other))))
                    return ILIntepreter.PushOne(ret);
                else
                    return ILIntepreter.PushZero(ret);
            }
        }

        /*public static object GetType(ILContext ctx, object instance, object[] param, IType[] genericArguments)
        {
            var t = ctx.AppDomain.GetType((string)param[0]);
            if (t != null)
                return t.ReflectionType;
            else
                return null;
        }*/

        public static StackObject* IsAssignableFrom(ILIntepreter intp, StackObject* esp, AutoList mStack, CLRMethod method, bool isNewObj)
        {
            var ret = ILIntepreter.Minus(esp, 2);
            var p = esp - 1;
            AppDomain dommain = intp.AppDomain;
            var other = StackObject.ToObject(p, dommain, mStack);
            intp.Free(p);
            p = ILIntepreter.Minus(esp, 2);
            var instance = StackObject.ToObject(p, dommain, mStack);
            intp.Free(p);
            if (instance is ILRuntimeType)
            {
                if (other is ILRuntimeType)
                {
                    if (((ILRuntimeType)instance).IsAssignableFrom((ILRuntimeType)other))
                        return ILIntepreter.PushOne(ret);
                    else
                        return ILIntepreter.PushZero(ret);
                }
                else
                    return ILIntepreter.PushZero(ret);
            }
            else
            {
                if (instance is ILRuntimeWrapperType)
                {
                    if (((ILRuntimeWrapperType)instance).IsAssignableFrom((Type)other))
                        return ILIntepreter.PushOne(ret);
                    else
                        return ILIntepreter.PushZero(ret);
                }
                else
                {
                    if (((Type)instance).IsAssignableFrom((Type)other))
                        return ILIntepreter.PushOne(ret);
                    else
                        return ILIntepreter.PushZero(ret);
                }
            }
        }

        public unsafe static StackObject* InitializeArray(ILIntepreter intp, StackObject* esp, AutoList mStack, CLRMethod method, bool isNewObj)
        {
            var ret = esp - 2;
            AppDomain domain = intp.AppDomain;
            var param = esp - 1;
            byte[] data = StackObject.ToObject(param, domain, mStack) as byte[];
            intp.Free(param);
            param = esp - 2;
            object array = StackObject.ToObject(param, domain, mStack);
            intp.Free(param);

            if (data == null)
                return ret;
            fixed (byte* p = data)
            {
                /*Array oArr = (Array)array;
                if (oArr.Rank == 1)
                {
                    if (array is int[])
                    {
                        int[] arr = array as int[];
                        int* ptr = (int*)p;
                        for (int i = 0; i < arr.Length; i++)
                        {
                            arr[i] = ptr[i];
                        }
                    }
                    else if (array is byte[])
                    {
                        byte[] arr = array as byte[];
                        for (int i = 0; i < arr.Length; i++)
                        {
                            arr[i] = p[i];
                        }
                    }
                    else if (array is sbyte[])
                    {
                        sbyte[] arr = array as sbyte[];
                        sbyte* ptr = (sbyte*)p;
                        for (int i = 0; i < arr.Length; i++)
                        {
                            arr[i] = ptr[i];
                        }
                    }
                    else if (array is short[])
                    {
                        short[] arr = array as short[];
                        short* ptr = (short*)p;
                        for (int i = 0; i < arr.Length; i++)
                        {
                            arr[i] = ptr[i];
                        }
                    }
                    else if (array is ushort[])
                    {
                        ushort[] arr = array as ushort[];
                        ushort* ptr = (ushort*)p;
                        for (int i = 0; i < arr.Length; i++)
                        {
                            arr[i] = ptr[i];
                        }
                    }
                    else if (array is char[])
                    {
                        char[] arr = array as char[];
                        char* ptr = (char*)p;
                        for (int i = 0; i < arr.Length; i++)
                        {
                            arr[i] = ptr[i];
                        }
                    }
                    else if (array is uint[])
                    {
                        uint[] arr = array as uint[];
                        uint* ptr = (uint*)p;
                        for (int i = 0; i < arr.Length; i++)
                        {
                            arr[i] = ptr[i];
                        }
                    }
                    else if (array is Int64[])
                    {
                        long[] arr = array as long[];
                        long* ptr = (long*)p;
                        for (int i = 0; i < arr.Length; i++)
                        {
                            arr[i] = ptr[i];
                        }
                    }
                    else if (array is UInt64[])
                    {
                        ulong[] arr = array as ulong[];
                        ulong* ptr = (ulong*)p;
                        for (int i = 0; i < arr.Length; i++)
                        {
                            arr[i] = ptr[i];
                        }
                    }
                    else if (array is float[])
                    {
                        float[] arr = array as float[];
                        float* ptr = (float*)p;
                        for (int i = 0; i < arr.Length; i++)
                        {
                            arr[i] = ptr[i];
                        }
                    }
                    else if (array is double[])
                    {
                        double[] arr = array as double[];
                        double* ptr = (double*)p;
                        for (int i = 0; i < arr.Length; i++)
                        {
                            arr[i] = ptr[i];
                        }
                    }
                    else if (array is bool[])
                    {
                        bool[] arr = array as bool[];
                        bool* ptr = (bool*)p;
                        for (int i = 0; i < arr.Length; i++)
                        {
                            arr[i] = ptr[i];
                        }
                    }
                    else
                    {
                        throw new NotImplementedException("array=" + array.GetType());
                    }
                }
                else
                {
                    int* dst = (int*)System.Runtime.InteropServices.Marshal.UnsafeAddrOfPinnedArrayElement(oArr, 0).ToPointer();

                        int* src = (int*)p;
                        int len = data.Length / sizeof(int);
                        for (int i = 0; i < len; i++)
                            dst[i] = src[i];
                    
                }*/
                Array arr = (Array)array;
                var handle = System.Runtime.InteropServices.GCHandle.Alloc(arr, System.Runtime.InteropServices.GCHandleType.Pinned);
                var dst = System.Runtime.InteropServices.Marshal.UnsafeAddrOfPinnedArrayElement(arr, 0);
                System.Runtime.InteropServices.Marshal.Copy(data, 0, dst, data.Length);
                handle.Free();
            }

            return ret;
        }

        /*public unsafe static object InitializeArray(ILContext ctx, object instance, object[] param, IType[] genericArguments)
        {
            object array = param[0];
            byte[] data = param[1] as byte[];
            if (data == null)
                return null;
            fixed (byte* p = data)
            {
                if (array is int[])
                {
                    int[] arr = array as int[];
                    int* ptr = (int*)p;
                    for (int i = 0; i < arr.Length; i++)
                    {
                        arr[i] = ptr[i];
                    }
                }
                else if (array is byte[])
                {
                    byte[] arr = array as byte[];
                    for (int i = 0; i < arr.Length; i++)
                    {
                        arr[i] = p[i];
                    }
                }
                else if (array is sbyte[])
                {
                    sbyte[] arr = array as sbyte[];
                    sbyte* ptr = (sbyte*)p;
                    for (int i = 0; i < arr.Length; i++)
                    {
                        arr[i] = ptr[i];
                    }
                }
                else if (array is short[])
                {
                    short[] arr = array as short[];
                    short* ptr = (short*)p;
                    for (int i = 0; i < arr.Length; i++)
                    {
                        arr[i] = ptr[i];
                    }
                }
                else if (array is ushort[])
                {
                    ushort[] arr = array as ushort[];
                    ushort* ptr = (ushort*)p;
                    for (int i = 0; i < arr.Length; i++)
                    {
                        arr[i] = ptr[i];
                    }
                }
                else if (array is char[])
                {
                    char[] arr = array as char[];
                    char* ptr = (char*)p;
                    for (int i = 0; i < arr.Length; i++)
                    {
                        arr[i] = ptr[i];
                    }
                }
                else if (array is uint[])
                {
                    uint[] arr = array as uint[];
                    uint* ptr = (uint*)p;
                    for (int i = 0; i < arr.Length; i++)
                    {
                        arr[i] = ptr[i];
                    }
                }
                else if (array is Int64[])
                {
                    long[] arr = array as long[];
                    long* ptr = (long*)p;
                    for (int i = 0; i < arr.Length; i++)
                    {
                        arr[i] = ptr[i];
                    }
                }
                else if (array is UInt64[])
                {
                    ulong[] arr = array as ulong[];
                    ulong* ptr = (ulong*)p;
                    for (int i = 0; i < arr.Length; i++)
                    {
                        arr[i] = ptr[i];
                    }
                }
                else if (array is float[])
                {
                    float[] arr = array as float[];
                    float* ptr = (float*)p;
                    for (int i = 0; i < arr.Length; i++)
                    {
                        arr[i] = ptr[i];
                    }
                }
                else if (array is double[])
                {
                    double[] arr = array as double[];
                    double* ptr = (double*)p;
                    for (int i = 0; i < arr.Length; i++)
                    {
                        arr[i] = ptr[i];
                    }
                }
                else if (array is bool[])
                {
                    bool[] arr = array as bool[];
                    bool* ptr = (bool*)p;
                    for (int i = 0; i < arr.Length; i++)
                    {
                        arr[i] = ptr[i];
                    }
                }
                else
                {
                    throw new NotImplementedException("array=" + array.GetType());
                }
            }

            return null;
        }*/

        public unsafe static StackObject* DelegateCombine(ILIntepreter intp, StackObject* esp, AutoList mStack, CLRMethod method, bool isNewObj)
        {
            //Don't ask me why not esp -2, unity won't return the right result
            var ret = esp - 2;
            AppDomain domain = intp.AppDomain;
            var param = esp - 1;
            object dele2 = StackObject.ToObject(param, domain, mStack);
            intp.Free(param);

            param = esp - 2;
            object dele1 = StackObject.ToObject(param, domain, mStack);
            intp.Free(param);

            if (dele1 != null)
            {
                if (dele2 != null)
                {
                    if (dele1 is IDelegateAdapter)
                    {
                        if (dele2 is IDelegateAdapter)
                        {
                            var dele = ((IDelegateAdapter)dele1);
                            //This means it's the original delegate which should be untouch
                            if (!dele.IsClone)
                            {
                                dele = dele.Clone();
                            }
                            if (!((IDelegateAdapter)dele2).IsClone)
                            {
                                dele2 = ((IDelegateAdapter)dele2).Clone();
                            }
                            dele.Combine((IDelegateAdapter)dele2);
                            return ILIntepreter.PushObject(ret, mStack, dele);
                        }
                        else
                        {
                            if (!((IDelegateAdapter)dele1).IsClone)
                            {
                                dele1 = ((IDelegateAdapter)dele1).Clone();
                            }
                            ((IDelegateAdapter)dele1).Combine((Delegate)dele2);
                            return ILIntepreter.PushObject(ret, mStack, dele1);
                        }
                    }
                    else
                    {
                        if (dele2 is IDelegateAdapter)
                            return ILIntepreter.PushObject(ret, mStack, Delegate.Combine((Delegate)dele1, ((IDelegateAdapter)dele2).GetConvertor(dele1.GetType())));
                        else
                            return ILIntepreter.PushObject(ret, mStack, Delegate.Combine((Delegate)dele1, (Delegate)dele2));
                    }
                }
                else
                    return ILIntepreter.PushObject(ret, mStack, dele1);
            }
            else
                return ILIntepreter.PushObject(ret, mStack, dele2);
        }

        /*public unsafe static object DelegateCombine(ILContext ctx, object instance, object[] param, IType[] genericArguments)
        {
            var esp = ctx.ESP;
            var mStack = ctx.ManagedStack;
            var domain = ctx.AppDomain;

            //Don't ask me why not esp -2, unity won't return the right result
            var dele1 = StackObject.ToObject((esp - 2), domain, mStack);
            var dele2 = StackObject.ToObject((esp - 1), domain, mStack);

            if (dele1 != null)
            {
                if (dele2 != null)
                {
                    if (dele1 is IDelegateAdapter)
                    {
                        if (dele2 is IDelegateAdapter)
                        {
                            var dele = ((IDelegateAdapter)dele1);
                            //This means it's the default delegate which should be singleton to support == operator
                            if (dele.Next == null)
                            {
                                dele = dele.Instantiate(domain, dele.Instance, dele.Method);
                            }
                            dele.Combine((IDelegateAdapter)dele2);
                            return dele;
                        }
                        else
                        {
                            ((IDelegateAdapter)dele1).Combine((Delegate)dele2);
                            return dele1;
                        }
                    }
                    else
                    {
                        if (dele2 is IDelegateAdapter)
                            return Delegate.Combine((Delegate)dele1, ((IDelegateAdapter)dele2).GetConvertor(dele1.GetType()));
                        else
                            return Delegate.Combine((Delegate)dele1, (Delegate)dele2);
                    }
                }
                else
                    return dele1;
            }
            else
                return dele2;
        }*/

        public unsafe static StackObject* DelegateRemove(ILIntepreter intp, StackObject* esp, AutoList mStack, CLRMethod method, bool isNewObj)
        {
            //Don't ask me why not esp -2, unity won't return the right result
            var ret = esp - 2;
            AppDomain domain = intp.AppDomain;
            var param = esp - 1;
            object dele2 = StackObject.ToObject(param, domain, mStack);
            intp.Free(param);

            param = esp - 2;
            object dele1 = StackObject.ToObject(param, domain, mStack);
            intp.Free(param);

            if (dele1 != null)
            {
                if (dele2 != null)
                {
                    if (dele1 is IDelegateAdapter)
                    {
                        if (dele2 is IDelegateAdapter)
                        {
                            if (((IDelegateAdapter)dele1).Equals((IDelegateAdapter)dele2))
                                return ILIntepreter.PushObject(ret, mStack, ((IDelegateAdapter)dele1).Next);
                            else
                                ((IDelegateAdapter)dele1).Remove((IDelegateAdapter)dele2);
                        }
                        else
                            ((IDelegateAdapter)dele1).Remove((Delegate)dele2);
                        return ILIntepreter.PushObject(ret, mStack, dele1);
                    }
                    else
                    {
                        if (dele2 is IDelegateAdapter)
                            return ILIntepreter.PushObject(ret, mStack, Delegate.Remove((Delegate)dele1, ((IDelegateAdapter)dele2).GetConvertor(dele1.GetType())));
                        else
                            return ILIntepreter.PushObject(ret, mStack, Delegate.Remove((Delegate)dele1, (Delegate)dele2));
                    }
                }
                else
                    return ILIntepreter.PushObject(ret, mStack, dele1);
            }
            else
                return ILIntepreter.PushNull(ret);
        }

        /*public unsafe static object DelegateRemove(ILContext ctx, object instance, object[] param, IType[] genericArguments)
        {
            var esp = ctx.ESP;
            var mStack = ctx.ManagedStack;
            var domain = ctx.AppDomain;

            var dele1 = StackObject.ToObject((esp - 2), domain, mStack);
            var dele2 = StackObject.ToObject((esp - 1), domain, mStack);

            if (dele1 != null)
            {
                if (dele2 != null)
                {
                    if (dele1 is IDelegateAdapter)
                    {
                        if (dele2 is IDelegateAdapter)
                        {
                            if (dele1 == dele2)
                                return ((IDelegateAdapter)dele1).Next;
                            else
                                ((IDelegateAdapter)dele1).Remove((IDelegateAdapter)dele2);
                        }
                        else
                            ((IDelegateAdapter)dele1).Remove((Delegate)dele2);
                        return dele1;
                    }
                    else
                    {
                        if (dele2 is IDelegateAdapter)
                            return Delegate.Remove((Delegate)dele1, ((IDelegateAdapter)dele2).GetConvertor(dele1.GetType()));
                        else
                            return Delegate.Remove((Delegate)dele1, (Delegate)dele2);
                    }
                }
                else
                    return dele1;
            }
            else
                return null;
        }*/
        public unsafe static StackObject* DelegateGetTarget(ILIntepreter intp, StackObject* esp, AutoList mStack, CLRMethod method, bool isNewObj)
        {
            var ret = esp - 1;
            AppDomain domain = intp.AppDomain;
            var param = esp - 1;
            object dele = StackObject.ToObject(param, domain, mStack);
            intp.Free(param);
            if (dele != null)
            {
                if (dele is IDelegateAdapter)
                {
                    return ILIntepreter.PushObject(ret, mStack, ((IDelegateAdapter)dele).Instance);
                }
                else
                {
                    return ILIntepreter.PushObject(ret, mStack, ((Delegate)dele).Target);
                }
            }
            else
                throw new NullReferenceException();
        }

        public unsafe static StackObject* DelegateEqulity(ILIntepreter intp, StackObject* esp, AutoList mStack, CLRMethod method, bool isNewObj)
        {
            //Don't ask me why not esp -2, unity won't return the right result
            var ret = esp - 2;
            AppDomain domain = intp.AppDomain;
            var param = esp - 1;
            object dele2 = StackObject.ToObject(param, domain, mStack);
            intp.Free(param);

            param = esp - 2;
            object dele1 = StackObject.ToObject(param, domain, mStack);
            intp.Free(param);

            bool res = false;
            if (dele1 != null)
            {
                if (dele2 != null)
                {
                    if (dele1 is IDelegateAdapter)
                    {
                        if (dele2 is IDelegateAdapter)
                            res = ((IDelegateAdapter)dele1).Equals((IDelegateAdapter)dele2);
                        else
                            res = ((IDelegateAdapter)dele1).Equals((Delegate)dele2);
                    }
                    else
                    {
                        if (dele2 is IDelegateAdapter)
                        {
                            res = (Delegate)dele1 == ((IDelegateAdapter)dele2).GetConvertor(dele1.GetType());
                        }
                        else
                            res = (Delegate)dele1 == (Delegate)dele2;
                    }
                }
                else
                    res = dele1 == null;
            }
            else
                res = dele2 == null;

            if (res)
                return ILIntepreter.PushOne(ret);
            else
                return ILIntepreter.PushZero(ret);
        }

        /*public unsafe static object DelegateEqulity(ILContext ctx, object instance, object[] param, IType[] genericArguments)
        {
            //op_Equality,op_Inequality
            var esp = ctx.ESP;
            var mStack = ctx.ManagedStack;
            var domain = ctx.AppDomain;

            var dele1 = StackObject.ToObject((esp - 2), domain, mStack);
            var dele2 = StackObject.ToObject((esp - 1), domain, mStack);

            if (dele1 != null)
            {
                if (dele2 != null)
                {
                    if (dele1 is IDelegateAdapter)
                    {
                        if (dele2 is IDelegateAdapter)
                            return ((IDelegateAdapter)dele1).Equals((IDelegateAdapter)dele2);
                        else
                            return ((IDelegateAdapter)dele1).Equals((Delegate)dele2);
                    }
                    else
                    {
                        if (dele2 is IDelegateAdapter)
                        {
                            return (Delegate)dele1 == ((IDelegateAdapter)dele2).GetConvertor(dele1.GetType());
                        }
                        else
                            return (Delegate)dele1 == (Delegate)dele2;
                    }
                }
                else
                    return dele1 == null;
            }
            else
                return dele2 == null;
        }*/

        public unsafe static StackObject* DelegateInequlity(ILIntepreter intp, StackObject* esp, AutoList mStack, CLRMethod method, bool isNewObj)
        {
            //Don't ask me why not esp -2, unity won't return the right result
            var ret = esp - 2;
            AppDomain domain = intp.AppDomain;
            var param = esp - 1;
            object dele2 = StackObject.ToObject(param, domain, mStack);
            intp.Free(param);

            param = esp - 2;
            object dele1 = StackObject.ToObject(param, domain, mStack);
            intp.Free(param);

            bool res = false;
            if (dele1 != null)
            {
                if (dele2 != null)
                {
                    if (dele1 is IDelegateAdapter)
                    {
                        if (dele2 is IDelegateAdapter)
                            res = !((IDelegateAdapter)dele1).Equals((IDelegateAdapter)dele2);
                        else
                            res = !((IDelegateAdapter)dele1).Equals((Delegate)dele2);
                    }
                    else
                    {
                        if (dele2 is IDelegateAdapter)
                            res = (Delegate)dele1 != ((IDelegateAdapter)dele2).GetConvertor(dele1.GetType());
                        else
                            res = (Delegate)dele1 != (Delegate)dele2;
                    }
                }
                else
                    res = dele1 != null;
            }
            else
                res = dele2 != null;
            if (res)
                return ILIntepreter.PushOne(ret);
            else
                return ILIntepreter.PushZero(ret);
        }

        /*public unsafe static object DelegateInequlity(ILContext ctx, object instance, object[] param, IType[] genericArguments)
        {
            //op_Equality,op_Inequality
            var esp = ctx.ESP;
            var mStack = ctx.ManagedStack;
            var domain = ctx.AppDomain;

            var dele1 = StackObject.ToObject((esp - 2), domain, mStack);
            var dele2 = StackObject.ToObject((esp - 1), domain, mStack);

            if (dele1 != null)
            {
                if (dele2 != null)
                {
                    if (dele1 is IDelegateAdapter)
                    {
                        if (dele2 is IDelegateAdapter)
                            return !((IDelegateAdapter)dele1).Equals((IDelegateAdapter)dele2);
                        else
                            return !((IDelegateAdapter)dele1).Equals((Delegate)dele2);
                    }
                    else
                    {
                        if (dele2 is IDelegateAdapter)
                            return (Delegate)dele1 != ((IDelegateAdapter)dele2).GetConvertor(dele1.GetType());
                        else
                            return (Delegate)dele1 != (Delegate)dele2;
                    }
                }
                else
                    return dele1 != null;
            }
            else
                return dele2 != null;
        }*/

        public static StackObject* GetTypeFromHandle(ILIntepreter intp, StackObject* esp, AutoList mStack, CLRMethod method, bool isNewObj)
        {
            //Nothing to do
            return esp;
        }

        /*public static object GetTypeFromHandle(ILContext ctx, object instance, object[] param, IType[] genericArguments)
        {
            return param[0];
        }*/

        public unsafe static StackObject* MethodInfoInvoke(ILIntepreter intp, StackObject* esp, AutoList mStack, CLRMethod method, bool isNewObj)
        {
            AppDomain domain = intp.AppDomain;
            //Don't ask me why not esp - 3, unity won't return the right result
            var ret = ILIntepreter.Minus(esp, 3);
            var param = esp - 1;
            var p = StackObject.ToObject(param, domain, mStack);
            intp.Free(param);

            param = esp - 2;
            var obj = StackObject.ToObject(param, domain, mStack);
            intp.Free(param);

            param = ILIntepreter.Minus(esp, 3);
            object instance = CheckCrossBindingAdapter(StackObject.ToObject(param, domain, mStack));
            intp.Free(param);

            if (instance is ILRuntimeMethodInfo)
            {
                var ilmethod = ((ILRuntimeMethodInfo)instance).ILMethod;
#if ENABLE_NEO_MODE
                // Route IL-target reflection through InvocationFrame: push `this` (if
                // any) then each entry of `arr` via the standard PushObject path, and
                // read the boxed return value back through the frame's ReadObject.
                object retObj;
                bool hasRet;
                {
                    var ctx = domain.BeginInvoke(ilmethod);
                    try
                    {
                        if (ilmethod.HasThis)
                            ctx.PushObject(obj);
                        if (p != null)
                        {
                            object[] arr = (object[])p;
                            for (int i = 0; i < ilmethod.ParameterCount; i++)
                                ctx.PushObject(CheckCrossBindingAdapter(arr[i]));
                        }
                        ctx.Invoke();
                        var rt = ilmethod.ReturnType;
                        hasRet = rt != null && rt != domain.VoidType;
                        retObj = hasRet ? ctx.ReadObject(typeof(object)) : null;
                    }
                    finally
                    {
                        ctx.Dispose();
                    }
                }
                if (hasRet)
                    return ILIntepreter.PushObject(ret, mStack, retObj, true);
                return ILIntepreter.PushNull(ret);
#else
                if (obj != null)
                    esp = ILIntepreter.PushObject(ret, mStack, obj);
                else
                    esp = ret;
                bool useRegister = ilmethod.ShouldUseRegisterVM;
                if (p != null)
                {
                    object[] arr = (object[])p;
                    for (int i = 0; i < ilmethod.ParameterCount; i++)
                    {
                        var res = ILIntepreter.PushObject(esp, mStack, CheckCrossBindingAdapter(arr[i]));
                        if (esp->ObjectType < ObjectTypes.Object && useRegister)
                            mStack.Add(null);
                        esp = res;
                    }
                }
                bool unhandled;
                if (useRegister)
                    ret = intp.ExecuteR(ilmethod, esp, out unhandled);
                else
                    ret = intp.Execute(ilmethod, esp, out unhandled);
                ILRuntimeMethodInfo imi = (ILRuntimeMethodInfo)instance;
                var rt2 = imi.ILMethod.ReturnType;
                if (rt2 != domain.VoidType)
                {
                    var res = ret - 1;
                    if (res->ObjectType < ObjectTypes.Object)
                    {
                        return ILIntepreter.PushObject(res, mStack, rt2.TypeForCLR.CheckCLRTypes(StackObject.ToObject(res, domain, mStack)), true);
                    }
                    else
                        return ret;
                }
                else
                    return ILIntepreter.PushNull(ret);
#endif
            }
            else
                return ILIntepreter.PushObject(ret, mStack, ((MethodInfo)instance).Invoke(obj, (object[])p));
        }

        static object CheckCrossBindingAdapter(object obj)
        {
            if (obj is CrossBindingAdaptorType)
            {
                return ((CrossBindingAdaptorType)obj).ILInstance;
            }
            return obj;
        }

        /*public unsafe static object MethodInfoInvoke(ILContext ctx, object instance, object[] param, IType[] genericArguments)
        {
            var esp = ctx.ESP;
            var mStack = ctx.ManagedStack;
            var domain = ctx.AppDomain;
            var intp = ctx.Interpreter;
            //Don't ask me why not esp - 3, unity won't return the right result
            var obj = param[0];
            var p = param[1];

            if (instance is ILRuntimeMethodInfo)
            {
                if (obj != null)
                    esp = ILIntepreter.PushObject(esp, mStack, obj);
                if (p != null)
                {
                    object[] arr = (object[])p;
                    foreach (var i in arr)
                    {
                        esp = ILIntepreter.PushObject(esp, mStack, i);
                    }
                }
                bool unhandled;
                var ilmethod = ((ILRuntimeMethodInfo)instance).ILMethod;
                esp = intp.Execute(ilmethod, esp, out unhandled);
                object res = null;
                if (ilmethod.ReturnType != domain.VoidType)
                {
                    res = StackObject.ToObject((esp - 1),domain, mStack);
                    intp.Free(esp - 1);
                }
                return res;
            }
            else
                return ((MethodInfo)instance).Invoke(obj, (object[])p);
        }*/

        public unsafe static StackObject* ObjectGetType(ILIntepreter intp, StackObject* esp, AutoList mStack, CLRMethod method, bool isNewObj)
        {
            AppDomain domain = intp.AppDomain;
            var ret = esp - 1;
            var param = esp - 1;
            var instance = StackObject.ToObject(param, domain, mStack);
            intp.Free(param);

            var type = instance.GetType();
            if (type == typeof(ILTypeInstance) || type == typeof(ILEnumTypeInstance))
            {
                return ILIntepreter.PushObject(ret, mStack, ((ILTypeInstance)instance).Type.ReflectionType);
            }
            else
                return ILIntepreter.PushObject(ret, mStack, type);
        }

        /*public unsafe static object ObjectGetType(ILContext ctx, object instance, object[] param, IType[] genericArguments)
        {
            var type = instance.GetType();
            if (type == typeof(ILTypeInstance))
            {
                return ((ILTypeInstance)instance).Type.ReflectionType;
            }
            else
                return type;
        }*/
        public static StackObject* EnumParse(ILIntepreter intp, StackObject* esp, AutoList mStack, CLRMethod method, bool isNewObj)
        {
            var ret = esp - 2;
            AppDomain domain = intp.AppDomain;

            var p = esp - 1;
            string name = (string)StackObject.ToObject(p, domain, mStack);
            intp.Free(p);

            p = esp - 2;
            Type t = (Type)StackObject.ToObject(p, domain, mStack);
            intp.Free(p);
            if (t is ILRuntimeType)
            {
                ILType it = ((ILRuntimeType)t).ILType;
                if (it.IsEnum)
                {
                    var fields = it.TypeDefinition.Fields;
                    for (int i = 0; i < fields.Count; i++)
                    {
                        var f = fields[i];
                        if (f.IsStatic)
                        {
                            if (f.Name == name)
                            {
                                ILEnumTypeInstance ins = new ILEnumTypeInstance(it);
                                ins[0] = f.Constant;
                                ins.Boxed = true;

                                return ILIntepreter.PushObject(ret, mStack, ins, true);
                            }
                            else
                            {
                                int val;
                                if (int.TryParse(name, out val))
                                {
                                    if ((int)f.Constant == val)
                                    {
                                        ILEnumTypeInstance ins = new ILEnumTypeInstance(it);
                                        ins[0] = f.Constant;
                                        ins.Boxed = true;

                                        return ILIntepreter.PushObject(ret, mStack, ins, true);
                                    }
                                }
                            }
                        }
                    }
                    return ILIntepreter.PushNull(ret);
                }
                else
                    throw new Exception(string.Format("{0} is not Enum", t.FullName));
            }
            else if (t is ILRuntimeWrapperType)
            {
                return ILIntepreter.PushObject(ret, mStack, Enum.Parse(((ILRuntimeWrapperType)t).RealType, name), true);
            }
            else
                return ILIntepreter.PushObject(ret, mStack, Enum.Parse(t, name), true);
        }

        public static StackObject* EnumGetValues(ILIntepreter intp, StackObject* esp, AutoList mStack, CLRMethod method, bool isNewObj)
        {
            var ret = esp - 1;
            AppDomain domain = intp.AppDomain;

            var p = esp - 1;
            Type t = (Type)StackObject.ToObject(p, domain, mStack);
            intp.Free(p);
            if (t is ILRuntimeType)
            {
                ILType it = ((ILRuntimeType)t).ILType;
                object res;
                //List<ILTypeInstance> res = new List<ILTypeInstance>();
                if (it.IsEnum)
                {
                    IList list = null;
                    bool islong = false;
                    var fields = it.TypeDefinition.Fields;
                    for (int i = 0; i < fields.Count; i++)
                    {
                        var f = fields[i];
                        if (f.IsStatic)
                        {
                            if (list == null)
                            {
                                if (f.Constant is long)
                                {
                                    list = new List<long>();
                                    islong = true;
                                }
                                else
                                    list = new List<int>();
                            }
                            list.Add(f.Constant);
                        }
                    }
                    if (islong)
                        res = ((List<long>)list).ToArray();
                    else
                    {
                        if (list == null)
                            res = new int[0];
                        else
                            res = ((List<int>)list).ToArray();
                    }
                    return ILIntepreter.PushObject(ret, mStack, res, true);
                }
                else
                    throw new Exception(string.Format("{0} is not Enum", t.FullName));
            }
            else if (t is ILRuntimeWrapperType)
            {
                return ILIntepreter.PushObject(ret, mStack, Enum.GetValues(((ILRuntimeWrapperType)t).RealType), true);
            }
            else
                return ILIntepreter.PushObject(ret, mStack, Enum.GetValues(t), true);
        }

        public static StackObject* EnumGetNames(ILIntepreter intp, StackObject* esp, AutoList mStack, CLRMethod method, bool isNewObj)
        {
            var ret = esp - 1;
            AppDomain domain = intp.AppDomain;
            var p = esp - 1;
            Type t = (Type)StackObject.ToObject(p, domain, mStack);
            intp.Free(p);
            if (t is ILRuntimeType)
            {
                ILType it = ((ILRuntimeType)t).ILType;
                List<string> res = new List<string>();
                if (it.IsEnum)
                {
                    var fields = it.TypeDefinition.Fields;
                    for (int i = 0; i < fields.Count; i++)
                    {
                        var f = fields[i];
                        if (f.IsStatic)
                        {
                            res.Add(f.Name);
                        }
                    }
                    return ILIntepreter.PushObject(ret, mStack, res.ToArray(), true);
                }
                else
                    throw new Exception(string.Format("{0} is not Enum", t.FullName));
            }
            else if (t is ILRuntimeWrapperType)
            {
                return ILIntepreter.PushObject(ret, mStack, Enum.GetNames(((ILRuntimeWrapperType)t).RealType), true);
            }
            else
                return ILIntepreter.PushObject(ret, mStack, Enum.GetNames(t), true);
        }

        public static StackObject* EnumGetName(ILIntepreter intp, StackObject* esp, AutoList mStack, CLRMethod method, bool isNewObj)
        {
            var ret = esp - 2;
            AppDomain domain = intp.AppDomain;

            var p = esp - 1;
            object val = StackObject.ToObject(p, domain, mStack);
            intp.Free(p);

            p = esp - 2;
            Type t = (Type)StackObject.ToObject(p, domain, mStack);
            intp.Free(p);

            if (t is ILRuntimeType)
            {
                ILType it = ((ILRuntimeType)t).ILType;

                List<string> res = new List<string>();
                if (it.IsEnum)
                {
                    if (val is ILEnumTypeInstance)
                    {
                        ILEnumTypeInstance ins = (ILEnumTypeInstance)val;
                        return ILIntepreter.PushObject(ret, mStack, ins.ToString(), true);
                    }
                    else if (val.GetType().IsPrimitive)
                    {
                        ILEnumTypeInstance ins = new ILEnumTypeInstance(it);
                        ins[0] = val;
                        return ILIntepreter.PushObject(ret, mStack, ins.ToString(), true);
                    }
                    else
                        throw new NotImplementedException();
                }
                else
                    throw new Exception(string.Format("{0} is not Enum", t.FullName));
            }
            else if (t is ILRuntimeWrapperType)
            {
                return ILIntepreter.PushObject(ret, mStack, Enum.GetName(((ILRuntimeWrapperType)t).RealType, val), true);
            }
            else
                return ILIntepreter.PushObject(ret, mStack, Enum.GetName(t, val), true);
        }

        public static StackObject* EnumToObject(ILIntepreter intp, StackObject* esp, AutoList mStack, CLRMethod method, bool isNewObj)
        {
            var ret = esp - 2;
            AppDomain domain = intp.AppDomain;

            var p = esp - 1;
            int val = p->Value;
            intp.Free(p);

            p = esp - 2;
            Type t = (Type)StackObject.ToObject(p, domain, mStack);
            intp.Free(p);

            if (t is ILRuntimeType)
            {
                ILType it = ((ILRuntimeType)t).ILType;

                List<string> res = new List<string>();
                if (it.IsEnum)
                {
                    ILEnumTypeInstance ins = new ILEnumTypeInstance(it);
                    ins[0] = val;
                    return ILIntepreter.PushObject(ret, mStack, ins, true);
                }
                else
                    throw new Exception(string.Format("{0} is not Enum", t.FullName));
            }
            else if (t is ILRuntimeWrapperType)
            {
                return ILIntepreter.PushObject(ret, mStack, Enum.GetName(((ILRuntimeWrapperType)t).RealType, val), true);
            }
            else
                return ILIntepreter.PushObject(ret, mStack, Enum.GetName(t, val), true);
        }
#if NET_4_6 || NET_STANDARD_2_0
        public static StackObject* EnumHasFlag(ILIntepreter intp, StackObject* esp, AutoList mStack, CLRMethod method, bool isNewObj)
        {
            var ret = esp - 2;
            AppDomain domain = intp.AppDomain;

            var p = esp - 1;
            object val = StackObject.ToObject(p, domain, mStack);
            intp.Free(p);

            p = esp - 2;
            object ins = StackObject.ToObject(p, domain, mStack);
            intp.Free(p);

            bool res = false;
            if (ins is ILEnumTypeInstance)
            {
                ILEnumTypeInstance enumIns = (ILEnumTypeInstance)ins;
                int num = enumIns.Fields[0].Value;
                int valNum = ((ILEnumTypeInstance)val).Fields[0].Value;
                res = (num & valNum) == valNum;
            }
            else
            {
                res = ((Enum)ins).HasFlag((Enum)val);
            }
            if (res)
                return ILIntepreter.PushOne(ret);
            else
                return ILIntepreter.PushZero(ret);
        }

        public static StackObject* EnumCompareTo(ILIntepreter intp, StackObject* esp, AutoList mStack, CLRMethod method, bool isNewObj)
        {
            var ret = esp - 2;
            AppDomain domain = intp.AppDomain;

            var p = esp - 1;
            object val = StackObject.ToObject(p, domain, mStack);
            intp.Free(p);

            p = esp - 2;
            object ins = StackObject.ToObject(p, domain, mStack);
            intp.Free(p);

            int res = 0;
            if (ins is ILEnumTypeInstance)
            {
                ILEnumTypeInstance enumIns = (ILEnumTypeInstance)ins;
                int num = enumIns.Fields[0].Value;
                int valNum = ((ILEnumTypeInstance)val).Fields[0].Value;
                res = (num - valNum);
            }
            else
            {
                res = ((Enum)ins).CompareTo(val);
            }

            ret->ObjectType = ObjectTypes.Integer;
            ret->Value = res;
            return ret + 1;
        }
#endif

        public static StackObject* DelegateCreateDelegate(ILIntepreter intp, StackObject* esp, AutoList mStack, CLRMethod method, bool isNewObj)
        {
            var ret = esp - 2;
            AppDomain domain = intp.AppDomain;

            var p = esp - 1;
            MethodInfo mi = (MethodInfo)StackObject.ToObject(p, domain, mStack);
            intp.Free(p);

            p = esp - 2;
            Type t = (Type)StackObject.ToObject(p, domain, mStack);
            intp.Free(p);

            if (t is ILRuntimeType)
            {
                ILType it = ((ILRuntimeType)t).ILType;
                if (it.IsDelegate)
                {
                    var m = it.GetMethod("Invoke") as ILMethod;
                    object ins = null;
                    if (mi is ILRuntimeMethodInfo)
                    {
                        ILRuntimeMethodInfo imi = (ILRuntimeMethodInfo)mi;
                        var ilMethod = imi.ILMethod;
                        if (ilMethod.DelegateAdapter == null)
                        {
                            ilMethod.DelegateAdapter = domain.DelegateManager.FindDelegateAdapter(null, ilMethod, m);
                        }
                        ins = ilMethod.DelegateAdapter;
                    }
                    else
                    {
                        throw new NotSupportedException();
                    }
                    return ILIntepreter.PushObject(ret, mStack, ins, true);
                }
                else
                    throw new NotSupportedException(string.Format("{0} is not Delegate", t.FullName));
            }
            else if (t is ILRuntimeWrapperType)
            {
                ILRuntimeWrapperType iwt = (ILRuntimeWrapperType)t;
                object ins = null;
                if (mi is ILRuntimeMethodInfo)
                {
                    ILRuntimeMethodInfo imi = (ILRuntimeMethodInfo)mi;

                    ins = domain.DelegateManager.FindDelegateAdapter(iwt.CLRType, null, imi.ILMethod);
                }
                else
                {
                    ins = Delegate.CreateDelegate(iwt.RealType, mi);
                }
                return ILIntepreter.PushObject(ret, mStack, ins, true);
            }
            else
                return ILIntepreter.PushObject(ret, mStack, Delegate.CreateDelegate(t, mi), true);
        }

        public static StackObject* DelegateCreateDelegate2(ILIntepreter intp, StackObject* esp, AutoList mStack, CLRMethod method, bool isNewObj)
        {
            var ret = esp - 3;
            AppDomain domain = intp.AppDomain;

            var p = esp - 1;
            string name = (string)StackObject.ToObject(p, domain, mStack);
            intp.Free(p);

            p = esp - 2;
            object obj = (object)StackObject.ToObject(p, domain, mStack);
            intp.Free(p);

            p = esp - 3;
            Type t = (Type)StackObject.ToObject(p, domain, mStack);
            intp.Free(p);

            if (obj == null)
                throw new ArgumentNullException("Argument target cannot be null");

            if (t is ILRuntimeType)
            {
                ILType it = ((ILRuntimeType)t).ILType;
                if (it.IsDelegate)
                {
                    var m = it.GetMethod("Invoke") as ILMethod;
                    if (obj is ILTypeInstance)
                    {
                        ILTypeInstance ii = (ILTypeInstance)obj;
                        var ilMethod = ii.Type.GetMethod(name) as ILMethod;
                        if (ilMethod == null)
                            throw new ArgumentException(string.Format("Cannot find method \"{0}\" in type {1}", name, it.FullName));
                        if (ilMethod.DelegateAdapter == null)
                        {
                            ilMethod.DelegateAdapter = domain.DelegateManager.FindDelegateAdapter(ii, ilMethod, m);
                        }
                        object ins = ilMethod.DelegateAdapter;
                        return ILIntepreter.PushObject(ret, mStack, ins, true);
                    }
                    else
                        throw new NotSupportedException();

                }
                else
                    throw new NotSupportedException(string.Format("{0} is not Delegate", t.FullName));
            }
            else if (t is ILRuntimeWrapperType)
            {
                ILRuntimeWrapperType iwt = (ILRuntimeWrapperType)t;
                object ins = null;
                if (obj is ILTypeInstance)
                {
                    ILTypeInstance ii = (ILTypeInstance)obj;
                    var ilMethod = ii.Type.GetMethod(name) as ILMethod;
                    if (ilMethod == null)
                        throw new ArgumentException(string.Format("Cannot find method \"{0}\" in type {1}", name, ii.Type.FullName));
                    ins = domain.DelegateManager.FindDelegateAdapter(iwt.CLRType, ii, ilMethod);
                }
                else
                {
                    ins = Delegate.CreateDelegate(iwt.RealType, obj, name);
                }
                return ILIntepreter.PushObject(ret, mStack, ins, true);
            }
            else
                return ILIntepreter.PushObject(ret, mStack, Delegate.CreateDelegate(t, obj, name), true);
        }
        public static StackObject* DelegateCreateDelegate3(ILIntepreter intp, StackObject* esp, AutoList mStack, CLRMethod method, bool isNewObj)
        {
            var ret = esp - 3;
            AppDomain domain = intp.AppDomain;

            var p = esp - 1;
            MethodInfo mi = (MethodInfo)StackObject.ToObject(p, domain, mStack);
            intp.Free(p);

            p = esp - 2;
            object obj = (object)StackObject.ToObject(p, domain, mStack);
            intp.Free(p);

            p = esp - 3;
            Type t = (Type)StackObject.ToObject(p, domain, mStack);
            intp.Free(p);

            if (t is ILRuntimeType)
            {
                ILType it = ((ILRuntimeType)t).ILType;
                if (it.IsDelegate)
                {
                    object ins = null;
                    if (mi is ILRuntimeMethodInfo)
                    {
                        ILRuntimeMethodInfo imi = (ILRuntimeMethodInfo)mi;
                        var ilMethod = imi.ILMethod;
                        if (obj != null)
                        {
                            ins = ((ILTypeInstance)obj).GetDelegateAdapter(ilMethod);
                            if (ins == null)
                            {
                                var invokeMethod = it.GetMethod("Invoke", ilMethod.ParameterCount);
                                if (invokeMethod == null && ilMethod.IsExtend)
                                {
                                    invokeMethod = it.GetMethod("Invoke", ilMethod.ParameterCount - 1);
                                }
                                ins = domain.DelegateManager.FindDelegateAdapter(
                                    (ILTypeInstance)obj, ilMethod, invokeMethod);
                            }
                        }
                        else
                        {
                            if (ilMethod.DelegateAdapter == null)
                            {
                                var m = it.GetMethod("Invoke") as ILMethod;
                                ilMethod.DelegateAdapter = domain.DelegateManager.FindDelegateAdapter(null, ilMethod, m);
                            }
                            ins = ilMethod.DelegateAdapter;
                        }
                    }
                    else
                    {
                        throw new NotSupportedException();
                    }
                    return ILIntepreter.PushObject(ret, mStack, ins, true);
                }
                else
                    throw new NotSupportedException(string.Format("{0} is not Delegate", t.FullName));
            }
            else if (t is ILRuntimeWrapperType)
            {
                ILRuntimeWrapperType iwt = (ILRuntimeWrapperType)t;
                object ins = null;
                if (mi is ILRuntimeMethodInfo)
                {
                    ILRuntimeMethodInfo imi = (ILRuntimeMethodInfo)mi;

                    ins = domain.DelegateManager.FindDelegateAdapter(iwt.CLRType, obj as ILTypeInstance, imi.ILMethod);
                }
                else
                {
                    ins = Delegate.CreateDelegate(iwt.RealType, obj, mi);
                }
                return ILIntepreter.PushObject(ret, mStack, ins, true);
            }
            else
                return ILIntepreter.PushObject(ret, mStack, Delegate.CreateDelegate(t, obj, mi), true);
        }

        public static StackObject* TypeMakeGenericType(ILIntepreter intp, StackObject* esp, AutoList mStack, CLRMethod method, bool isNewObj)
        {
            var ret = esp - 2;
            AppDomain domain = intp.AppDomain;

            var p = esp - 1;
            Type[] param = (Type[])StackObject.ToObject(p, domain, mStack);
            intp.Free(p);

            p = esp - 2;
            Type type = (Type)StackObject.ToObject(p, domain, mStack);
            IType t = ToIType(type, domain);
            intp.Free(p);

            if (!t.HasGenericParameter)
                throw new NotSupportedException(string.Format("{0} is not a generic type", t.FullName));
            ILType iltype = t as ILType;
            if(iltype != null)
            {
                KeyValuePair<string, IType>[] arr = new KeyValuePair<string, IType>[iltype.TypeDefinition.GenericParameters.Count];
                for(int i = 0; i < arr.Length; i++)
                {
                    arr[i] = new KeyValuePair<string, IType>(iltype.TypeDefinition.GenericParameters[i].Name, ToIType(param[i], domain));
                }
                return ILIntepreter.PushObject(ret, mStack, t.MakeGenericInstance(arr).ReflectionType, true);
            }
            CLRType clrType = t as CLRType;
            if(clrType != null)
            {
                KeyValuePair<string, IType>[] arr = new KeyValuePair<string, IType>[param.Length];
                for (int i = 0; i < arr.Length; i++)
                {
                    arr[i] = new KeyValuePair<string, IType>("!", ToIType(param[i], domain));
                }
                return ILIntepreter.PushObject(ret, mStack, t.MakeGenericInstance(arr).ReflectionType, true);
            }
            throw new NotImplementedException();
        }

        static IType ToIType(Type type, AppDomain domain)
        {
            if (type is ILRuntimeType)
            {
                return ((ILRuntimeType)type).ILType;
            }
            else if (type is ILRuntimeWrapperType)
            {
                return ((ILRuntimeWrapperType)type).CLRType;
            }
            else
                return domain.GetType(type);
        }
    }
}
