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
            RebaseNeoValueReferences(type.NeoNullableUnderlyingType, payload, refs, refBase);
            *destination = 1;
        }

        internal static void ClearNullable(byte* destination, CLRType type, AutoList refs, int refBase)
        {
            var layout = type.NeoNullableLayout;
            ClearNeoValue(destination, layout.Size, refs, refBase, layout.ReferenceCount);
        }

        internal int NeoRedirectArgumentRefBase => neoRedirectArgumentRefBase;
    }
}
#endif
