#if ENABLE_NEO_MODE
using System;
using System.Runtime.CompilerServices;
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
using AutoList = System.Collections.Generic.List<object>;
#else
using AutoList = ILRuntime.Other.UncheckedList<object>;
#endif

namespace ILRuntime.Runtime.Intepreter
{
    internal delegate void NeoNativeInvoker(Delegate target, NeoNativeCall call);

    // The registration's closed generic arguments are the declared CLR signature.
    // No pointers or receiver objects survive this call.
    internal unsafe readonly ref struct NeoNativeCall
    {
        readonly RegisterVM.StackSlotInfo[] slots;
        readonly byte* arguments;
        readonly AutoList refs;
        readonly byte* destination;
        readonly int destinationRef;

        internal NeoNativeCall(RegisterVM.StackSlotInfo[] slots, byte* arguments, AutoList refs,
            byte* destination, int destinationRef)
        {
            this.slots = slots;
            this.arguments = arguments;
            this.refs = refs;
            this.destination = destination;
            this.destinationRef = destinationRef;
        }

        internal T Read<T>(int index)
        {
            byte* src = arguments + slots[index].Offset;
            if (typeof(T).IsValueType)
                return Unsafe.ReadUnaligned<T>(src);
            int reference = *(int*)src;
            return reference < 0 ? default : (T)refs[reference];
        }

        internal void Write<T>(T result)
        {
            if (destination == null) return;
            if (!typeof(T).IsValueType)
                ILIntepreter.CommitNeoReferenceResult(destination, refs, destinationRef, result);
            else if (typeof(T) == typeof(char))
                *(int*)destination = Unsafe.As<T, char>(ref result);
            else
                Unsafe.WriteUnaligned(destination, result);
        }
    }
}
#endif
