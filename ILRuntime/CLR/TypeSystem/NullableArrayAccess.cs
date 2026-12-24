#if ENABLE_NEO_MODE
using System;
using ILRuntime.Runtime.Intepreter;
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
using AutoList = System.Collections.Generic.List<object>;
#else
using AutoList = ILRuntime.Other.UncheckedList<object>;
#endif

namespace ILRuntime.CLR.TypeSystem
{
    public sealed unsafe partial class CLRType
    {
        NullableArrayAccess arrayAccess;
        internal NullableArrayAccess ArrayAccess => arrayAccess ??= (NullableArrayAccess)
            Activator.CreateInstance(typeof(NullableArrayAccess<>).MakeGenericType(NeoNullableUnderlyingType.TypeForCLR), this);
    }

    // Array elements use the host layout. Only copy the underlying value across that boundary.
    internal abstract unsafe class NullableArrayAccess
    {
        internal abstract void Load(ILIntepreter vm, Array array, int index, byte* destination, AutoList refs, int root);
        internal abstract void Store(ILIntepreter vm, Array array, int index, byte* source, AutoList refs, int root);
        internal abstract bool TryReadPayload(ILIntepreter vm, Array array, int index, byte* result, AutoList refs, int root);
        internal abstract void SetPayload(ILIntepreter vm, Array array, int index, byte* source, AutoList refs, int root);
    }

    internal sealed unsafe class NullableArrayAccess<T> : NullableArrayAccess where T : struct
    {
        readonly CLRType nullable;
        readonly IType underlying;
        readonly int offset;

        public NullableArrayAccess(CLRType type)
        {
            nullable = type;
            underlying = type.NeoNullableUnderlyingType;
            offset = type.NeoNullableLayout.PayloadOffset;
        }

        internal override bool TryReadPayload(ILIntepreter vm, Array array, int index, byte* result, AutoList refs, int root)
        {
            T? item = ILIntepreter.GetArrayItem<T?>(array, index);
            if (!item.HasValue) return false;
            if (result != null)
            {
                T payload = item.GetValueOrDefault();
                var layout = nullable.NeoNullableLayout;
                if (layout.PayloadSize == layout.ResultSize)
                    vm.WriteValue(result, underlying, ref payload, refs, root);
                else
                {
                    long bytes = 0;
                    vm.WriteValue((byte*)&bytes, underlying, ref payload, refs, root);
                    Runtime.Enviorment.CLRRedirections.CopyNullablePayloadToResult(
                        (byte*)&bytes, nullable, refs, root, result, refs, root);
                }
            }
            return true;
        }

        internal override void SetPayload(ILIntepreter vm, Array array, int index, byte* source, AutoList refs, int root) =>
            ILIntepreter.SetArrayItem<T?>(array, index, vm.ReadValue<T>(source, underlying, refs, root));

        internal override void Load(ILIntepreter vm, Array array, int index, byte* destination, AutoList refs, int root)
        {
            ILIntepreter.ClearNullable(destination, nullable, refs, root);
            T? item = ILIntepreter.GetArrayItem<T?>(array, index);
            if (!item.HasValue) return;
            T payload = item.GetValueOrDefault();
            vm.WriteValue(destination + offset, underlying, ref payload, refs, root);
            *destination = 1;
        }

        internal override void Store(ILIntepreter vm, Array array, int index, byte* source, AutoList refs, int root)
        {
            if (*source == 0) ILIntepreter.SetArrayItem<T?>(array, index, null);
            else SetPayload(vm, array, index, source + offset, refs, root);
        }
    }
}
#endif
