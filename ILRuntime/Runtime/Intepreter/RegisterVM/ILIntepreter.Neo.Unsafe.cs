#if ENABLE_NEO_MODE
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ILRuntime.Runtime.Intepreter.OpCodes;
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
using AutoList = System.Collections.Generic.List<object>;
#else
using AutoList = ILRuntime.Other.UncheckedList<object>;
#endif

namespace ILRuntime.Runtime.Intepreter
{
    public unsafe partial class ILIntepreter
    {
        sealed class NativeFrame : IDisposable
        {
            readonly List<(int Key, GCHandle Handle, ILRuntimeValueTypeArray Owner)> pins =
                new List<(int, GCHandle, ILRuntimeValueTypeArray)>();
            readonly List<IntPtr> allocations = new List<IntPtr>();
            int scope;

            internal void ChangeScope(int key)
            {
                if (key > 0) scope = key;
                else
                {
                    for (int i = pins.Count - 1; i >= 0; --i)
                        if (pins[i].Key == -key) Release(i);
                    scope = 0;
                }
            }

            void Release(int index)
            {
                var pin = pins[index];
                pins.RemoveAt(index);
                pin.Handle.Free();
                pin.Owner?.EndPin();
            }

            internal IntPtr Pin(object obj, int offset, ILRuntimeValueTypeArray owner = null)
            {
                if (owner != null) obj = owner.BeginPin();
                GCHandle handle = default;
                try
                {
                    handle = GCHandle.Alloc(obj, GCHandleType.Pinned);
                    var result = handle.AddrOfPinnedObject() + offset;
                    pins.Add((scope, handle, owner));
                    return result;
                }
                catch
                {
                    if (handle.IsAllocated) handle.Free();
                    owner?.EndPin();
                    throw;
                }
            }

            internal IntPtr Allocate(int bytes)
            {
                if (bytes == 0) return IntPtr.Zero;
                var address = Marshal.AllocHGlobal(bytes);
                allocations.Add(address);
                Unsafe.InitBlockUnaligned((void*)address, 0, (uint)bytes);
                return address;
            }

            public void Dispose()
            {
                while (pins.Count != 0) Release(pins.Count - 1);
                foreach (var address in allocations) Marshal.FreeHGlobal(address);
            }
        }

        IntPtr NativeAddress(byte* source, AutoList refs, ref NativeFrame native)
        {
            int index = *(int*)source, offset = *(int*)(source + 4);
            if (index == -1) return (IntPtr)((byte*)stack.StackBase + offset);
            object obj = refs[index];
            native ??= new NativeFrame();
            if (obj is ILRuntimeValueTypeArray values)
                return native.Pin(null, offset, values);
            if (obj is ILTypeInstance instance)
                return native.Pin(instance.Primitives, offset);
            if (obj is ILTypeInstance[]) throw new InvalidOperationException("Cannot pin a CLR-layout IL array.");
            if (obj is string text) return native.Pin(text, checked(offset * sizeof(char)));
            if (obj is Array array)
            {
                var element = GetClrArrayElementType(array);
                if (element.NeoValueLayout.ReferenceCount != 0)
                    throw new NotSupportedException("CLR array element has no inline unmanaged layout.");
                return native.Pin(array, checked(offset * element.NeoValueLayout.Size));
            }
            throw new NotSupportedException("No native address for this managed reference.");
        }

        static void ExecuteNativeAccess(OpCodeR* op, byte* frame)
        {
            bool load = op->Code == OpCodeREnum.NativeLoad || op->Code == OpCodeREnum.NativeFieldAddress;
            byte* address = *(byte**)(frame + (load ? op->SrcOffset : op->DstOffset));
            if (address == null) throw new NullReferenceException();
            address += op->Operand2;
            byte* dst = frame + op->DstOffset;
            int size = op->Operand;
            switch (op->Code)
            {
                case OpCodeREnum.NativeFieldAddress: *(long*)dst = ((IntPtr)address).ToInt64(); break;
                case OpCodeREnum.NativeClear: Unsafe.InitBlockUnaligned(address, 0, (uint)size); break;
                case OpCodeREnum.NativeStore: Unsafe.CopyBlockUnaligned(address, frame + op->SrcOffset, (uint)size); break;
                case OpCodeREnum.NativeLoad:
                    if (size == -1) *(int*)dst = *(sbyte*)address;
                    else if (size == -2) *(int*)dst = Unsafe.ReadUnaligned<short>(address);
                    else if (size == -4) *(long*)dst = Unsafe.ReadUnaligned<int>(address);
                    else if (size == 1 && op->Operand3 == 0) *(int*)dst = *address;
                    else if (size == 2 && op->Operand3 == 0) *(int*)dst = Unsafe.ReadUnaligned<ushort>(address);
                    else Unsafe.CopyBlockUnaligned(dst, address, (uint)size);
                    break;
                default: throw new InvalidProgramException();
            }
        }
    }
}
#endif
