#if ENABLE_NEO_MODE
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text;

using ILRuntime.CLR.TypeSystem;
using ILRuntime.CLR.Method;
using ILRuntime.Other;
using ILRuntime.Runtime.Stack;
using ILRuntime.Runtime.Intepreter.OpCodes;
using ILRuntime.Runtime.Enviorment;
using ILRuntime.CLR.Utils;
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
        IType GetClrArrayElementType(Array array) => AppDomain.GetType(array.GetType().GetElementType());

        static Array GetNeoArray(AutoList mStack, int index)
        {
            if (index < 0 || index >= mStack.Count || mStack[index] == null)
                throw new NullReferenceException();
            if (!(mStack[index] is Array array) || array.Rank != 1)
                throw new InvalidProgramException("Neo array opcode requires a single-dimensional array.");
            return array;
        }

        static void CheckNeoArrayIndex(Array array, int index)
        {
            if ((uint)index >= (uint)array.Length)
                throw new IndexOutOfRangeException();
        }

        void CommitFieldReceiver(AutoList mStack, int objectIndex, int offset, object value)
        {
            object owner = mStack[objectIndex];
            if (owner is Array array)
            {
                CheckNeoArrayIndex(array, offset);
                array.SetValue(value, offset);
                return;
            }
            if (!(owner is CLRFieldAddressFallback address))
            {
                if (offset != 0)
                {
                    ResolveClrOwnerType(owner).SetFieldValue(offset, ref owner, value);
                    mStack[objectIndex] = owner;
                }
                else
                    mStack[objectIndex] = value;
                return;
            }
            CommitCLRFieldAddressFallback(address, offset, value, mStack);
        }

        // Typed ldelem reaches this only when the array's CLR storage is not the
        // ordinary primitive array for its opcode (for example, an enum array).
        void LoadNeoTypedArraySlow(AutoList mStack, int objectIndex, int index,
            OpCodeREnum code, byte* dst)
        {
            Array array = GetNeoArray(mStack, objectIndex);
            CheckNeoArrayIndex(array, index);
            object value = array.GetValue(index);
            if (value is ILTypeInstance enumValue && enumValue.Type.IsEnum)
            {
                var enumType = enumValue.Type;
                int enumSize = AppDomain.GetPrimitiveSize(enumType.FieldTypes[0]);
                *(int*)dst = 0;
                ref byte enumBytes = ref MemoryMarshal.GetReference(enumValue.Primitives.AsSpan());
                Unsafe.CopyBlockUnaligned(ref *dst, ref enumBytes, (uint)enumSize);
                if (code == OpCodeREnum.Ldelem_I1)
                    *(int*)dst = *(sbyte*)dst;
                else if (code == OpCodeREnum.Ldelem_I2)
                    *(int*)dst = *(short*)dst;
            }
            else
            {
                switch (code)
                {
                    case OpCodeREnum.Ldelem_I1: *(int*)dst = unchecked((sbyte)Convert.ToInt32(value)); break;
                    case OpCodeREnum.Ldelem_U1: *(int*)dst = unchecked((byte)Convert.ToInt32(value)); break;
                    case OpCodeREnum.Ldelem_I2: *(int*)dst = unchecked((short)Convert.ToInt32(value)); break;
                    case OpCodeREnum.Ldelem_U2: *(int*)dst = unchecked((ushort)Convert.ToInt32(value)); break;
                    default: WriteNeoPrimitive(dst, GetClrArrayElementType(array), value); break;
                }
            }
        }

        void StoreNeoTypedArraySlow(AutoList mStack, int objectIndex, int index,
            byte* frameBase, OpCodeR* ip, int frameRefBase)
        {
            Array array = GetNeoArray(mStack, objectIndex);
            CheckNeoArrayIndex(array, index);
            if (array is ILTypeInstance[] elements)
            {
                var element = elements[index];
                var ilType = element.Type;
                CopyFrameToIL(frameBase, ip->OperandOffset, ip->Operand3,
                    ilType.TotalPrimitiveSize, ilType.TotalReferenceCount,
                    mStack, frameRefBase, element);
            }
            else
                array.SetValue(ReadNeoPrimitive(frameBase + ip->OperandOffset, GetClrArrayElementType(array)), index);
        }

        void LoadNeoArrayIndirect(Array array, int index, OpCodeREnum code,
            byte* dst, AutoList mStack, int refIndex)
        {
            object value = array.GetValue(index);
            switch (code)
            {
                case OpCodeREnum.Ldind_I1: *(int*)dst = unchecked((sbyte)Convert.ToInt32(value)); return;
                case OpCodeREnum.Ldind_U1: *(int*)dst = unchecked((byte)Convert.ToInt32(value)); return;
                case OpCodeREnum.Ldind_I2: *(int*)dst = unchecked((short)Convert.ToInt32(value)); return;
                case OpCodeREnum.Ldind_U2: *(int*)dst = unchecked((ushort)Convert.ToInt32(value)); return;
                case OpCodeREnum.Ldind_I:
                    WriteNeoPrimitive(dst, GetClrArrayElementType(array), value);
                    return;
                case OpCodeREnum.Ldind_I4: *(int*)dst = Convert.ToInt32(value); return;
                case OpCodeREnum.Ldind_U4: *(uint*)dst = Convert.ToUInt32(value); return;
                case OpCodeREnum.Ldind_I8: *(long*)dst = Convert.ToInt64(value); return;
                case OpCodeREnum.Ldind_R4: *(float*)dst = Convert.ToSingle(value); return;
                case OpCodeREnum.Ldind_R8: *(double*)dst = Convert.ToDouble(value); return;
                case OpCodeREnum.Ldind_Ref:
                    mStack[refIndex] = value;
                    *(int*)dst = value == null ? -1 : refIndex;
                    return;
            }
            throw new InvalidProgramException("Unsupported Neo array indirect load.");
        }

        void StoreNeoArrayIndirect(Array array, int index, OpCodeREnum code,
            byte* src, AutoList mStack)
        {
            object value;
            if (code == OpCodeREnum.Stind_Ref)
            {
                int sourceIndex = *(int*)src;
                value = sourceIndex < 0 ? null : mStack[sourceIndex];
            }
            else
                value = ReadNeoPrimitive(src, GetClrArrayElementType(array));
            try { array.SetValue(value, index); }
            catch (InvalidCastException) { throw new ArrayTypeMismatchException(); }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int ReadNeoInt32(byte* frameBase, ref int curPrim)
        {
            curPrim = (curPrim + 3) & ~3;
            int res = *(int*)(frameBase + curPrim);
            curPrim += 4;
            return res;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint ReadNeoUInt32(byte* frameBase, ref int curPrim)
        {
            curPrim = (curPrim + 3) & ~3;
            uint res = *(uint*)(frameBase + curPrim);
            curPrim += 4;
            return res;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static short ReadNeoInt16(byte* frameBase, ref int curPrim)
        {
            curPrim = (curPrim + 1) & ~1;
            short res = *(short*)(frameBase + curPrim);
            curPrim += 2;
            return res;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ushort ReadNeoUInt16(byte* frameBase, ref int curPrim)
        {
            curPrim = (curPrim + 1) & ~1;
            ushort res = *(ushort*)(frameBase + curPrim);
            curPrim += 2;
            return res;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte ReadNeoUInt8(byte* frameBase, ref int curPrim)
        {
            byte res = *(byte*)(frameBase + curPrim);
            curPrim += 1;
            return res;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static sbyte ReadNeoInt8(byte* frameBase, ref int curPrim)
        {
            sbyte res = *(sbyte*)(frameBase + curPrim);
            curPrim += 1;
            return res;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool ReadNeoBoolean(byte* frameBase, ref int curPrim)
        {
            bool res = *(byte*)(frameBase + curPrim) != 0;
            curPrim += 1;
            return res;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static long ReadNeoInt64(byte* frameBase, ref int curPrim)
        {
            curPrim = (curPrim + 7) & ~7;
            long res = *(long*)(frameBase + curPrim);
            curPrim += 8;
            return res;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong ReadNeoUInt64(byte* frameBase, ref int curPrim)
        {
            curPrim = (curPrim + 7) & ~7;
            ulong res = *(ulong*)(frameBase + curPrim);
            curPrim += 8;
            return res;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float ReadNeoFloat(byte* frameBase, ref int curPrim)
        {
            curPrim = (curPrim + 3) & ~3;
            float res = *(float*)(frameBase + curPrim);
            curPrim += 4;
            return res;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static double ReadNeoDouble(byte* frameBase, ref int curPrim)
        {
            curPrim = (curPrim + 7) & ~7;
            double res = *(double*)(frameBase + curPrim);
            curPrim += 8;
            return res;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static char ReadNeoChar(byte* frameBase, ref int curPrim)
        {
            curPrim = (curPrim + 3) & ~3;
            char res = (char)*(int*)(frameBase + curPrim);
            curPrim += 4;
            return res;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static object ReadNeoReference(byte* frameBase, ref int curPrim, AutoList mStack)
        {
            curPrim = (curPrim + 3) & ~3;
            int idx = *(int*)(frameBase + curPrim);
            curPrim += 4;
            return idx < 0 ? null : mStack[idx];
        }

        public void WriteNeoResult(IType type, byte* destination, AutoList refs, int referenceBase, object value)
        {
            if (destination != null)
                WriteValue(destination, type, value, refs, referenceBase);
        }

        public static void WriteNeoCLRReference(byte* destination, AutoList refs, int referenceBase, object value)
        {
            var adaptor = value as CrossBindingAdaptorType;
            CommitNeoReferenceResult(destination, refs, referenceBase, adaptor == null ? value : adaptor.ILInstance);
        }

        public static T ReadNeoCLRReference<T>(byte* frameBase, ref int curPrim, AutoList mStack) where T : class
        {
            object value = ReadNeoReference(frameBase, ref curPrim, mStack);
            if (typeof(T) == typeof(Type) && value is ILRuntime.Reflection.ILRuntimeWrapperType)
                value = ((ILRuntime.Reflection.ILRuntimeWrapperType)value).RealType;
            // Like legacy bindings, expose the CLR adaptor even when the formal
            // type already accepts the IL wrapper (e.g. System.Object).
            if (value is ILTypeInstance && typeof(T) != typeof(ILTypeInstance))
                value = typeof(T).CheckCLRTypes(value);
            return (T)value;
        }

        static bool ReadNeoBranchCondition(byte* source, int size)
        {
            if (size == -1)
                return *(int*)source >= 0;
            return size == 8 ? *(long*)source != 0 : *(int*)source != 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void CopyNeoCallArguments(ref NeoCallParamMap map, byte* frameBase, byte* targetBase)
        {
            if (map.PrimitiveSize != null)
            {
                for (int i = 0; i < map.PrimitiveSize.Length; i++)
                {
                    Unsafe.CopyBlock(targetBase + map.PrimitiveDst[i], frameBase + map.PrimitiveSrc[i], map.PrimitiveSize[i]);
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void CopyNeoCallRefs(ref NeoCallParamMap map, AutoList mStack, int callerRefBase, int calleeRefBase)
        {
            if (map.RefSrc != null)
            {
                for (int i = 0; i < map.RefSrc.Length; i++)
                {
                    mStack[calleeRefBase + map.RefDst[i]] = mStack[callerRefBase + map.RefSrc[i]];
                }
            }
        }

        // Prepares a Neo call frame in one shot:
        //   1. copies primitive argument bytes from caller frame to callee frame,
        //   2. for IL targets, reserves the callee's full ref-slot region in mStack
        //      via a single O(1) ExpandBySize (no per-slot Add(null) loop), and
        //      copies argument refs from caller into their callee positions.
        // Returns calleeRefBase for IL targets, -1 for CLR targets (they don't own
        // a Neo ref region).
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static int PrepareNeoCallFrame(
            ref NeoCallParamMap map, AutoList mStack,
            byte* frameBase, byte* targetBase,
            int callerRefBase, IMethod targetMethod)
        {
            CopyNeoCallArguments(ref map, frameBase, targetBase);
            if (targetMethod is ILMethod ilm && !ilm.IsDelegateInvoke)
            {
                int calleeRefBase = mStack.Count;
                mStack.ExpandBySize(ilm.CompiledFrame.TotalRefSize);
                CopyNeoCallRefs(ref map, mStack, callerRefBase, calleeRefBase);
                CopyNeoCallValues(ref map, targetBase, mStack, callerRefBase, calleeRefBase);
                return calleeRefBase;
            }
            return -1;
        }

        bool InvokeNeoPreparedCall(IMethod method, ref NeoCallParamMap map, byte* targetBase, AutoList refs,
            int callerRefBase, byte* destination, int destinationRefBase, out bool unhandledException, int calleeRefBase,
            int temporaryReturn = -1)
        {
            if (map.TemporaryResult || map.ForwardResult && temporaryReturn >= 0)
            {
                // A forwarded result belongs to the caller's slot, not the retiring callee's slot.
                var previous = stack.TemporaryResult;
                stack.TemporaryResult = (destinationRefBase, map.ForwardResult ? temporaryReturn : destinationRefBase);
                try
                {
                    return InvokeNeoCallTarget(method, false, targetBase, refs, destination, destinationRefBase,
                        out unhandledException, calleeRefBase);
                }
                finally { stack.TemporaryResult = previous; }
            }
            if (method.IsDelegateInvoke)
            {
                int receiverIndex = *(int*)targetBase;
                object target = receiverIndex < 0 ? null : refs[receiverIndex];
                if (target == null)
                    throw new NullReferenceException();
                if (target is DelegateAdapter adapter && !(method is CLRMethod { IsDelegateDynamicInvoke: true }))
                    return InvokeNeoDelegate(adapter, ref map, targetBase, refs, callerRefBase,
                        destination, destinationRefBase, out unhandledException);
                var native = map.DelegateLayout?.Native;
                if (native != null && target is Delegate callback && ((CLRMethod)method).RedirectionNeo == null)
                {
                    native.Invoke(callback, new NeoNativeCall(map.DelegateLayout.Slots, targetBase, refs,
                        destination, destinationRefBase));
                    unhandledException = false;
                    return true;
                }
                // When the receiver is the only managed slot, the caller already
                // holds the complete reference region needed by the CLR call.
                if (map.ManagedArgumentCount == 1 && map.DelegateLayout?.Slots[0].RefCount == 1 &&
                    map.RedirectReceiverScratch.Size == 0 && method is CLRMethod callbackMethod)
                {
                    InvokeNeoClrMethod(callbackMethod, false, targetBase, refs, destination, destinationRefBase, receiverIndex);
                    unhandledException = false;
                    return true;
                }
            }
            var receiver = map.RedirectReceiverScratch;
            if (!(method is CLRMethod clr) || map.ManagedArgumentCount == 0 && receiver.Size == 0)
                return InvokeNeoCallTarget(method, false, targetBase, refs, destination, destinationRefBase,
                    out unhandledException, calleeRefBase);
            int receiverRefBase = callerRefBase + receiver.RefOffset;
            if (receiver.Size != 0)
            {
                byte* slot = targetBase + map.RedirectReceiverOffset;
                byte* caller = (byte*)stack.Frames.Peek().BasePointer;
                *(int*)slot = (int)(caller - (byte*)stack.StackBase) + receiver.Offset;
                *(int*)(slot + 4) = receiverRefBase;
            }
            int argumentRefBase = refs.Count;
            refs.ExpandBySize(map.ManagedArgumentCount);
            try
            {
                CopyNeoCallRefs(ref map, refs, callerRefBase, argumentRefBase);
                if (map.ValueArguments != null)
                    CopyNeoCallValues(ref map, targetBase, refs, callerRefBase, argumentRefBase, copyBoxes: false);
                InvokeNeoClrMethod(clr, false, targetBase, refs, destination, destinationRefBase, argumentRefBase);
                unhandledException = false;
                return true;
            }
            finally
            {
                refs.RemoveRange(argumentRefBase, refs.Count - argumentRefBase);
                for (int i = 0; i < receiver.RefCount; i++)
                    refs[receiverRefBase + i] = null;
            }
        }

        bool InvokeNeoCallTarget(IMethod targetMethod, bool isNewobj, byte* targetBase, AutoList mStack, byte* retDstPtr, int targetRetRefBase, out bool unhandledException, int calleeRefBase = -1)
        {
            unhandledException = false;
            if (targetMethod is ILMethod ilm)
            {
                ExecuteNeo(ilm, targetBase, retDstPtr, targetRetRefBase, out unhandledException, calleeRefBase);
                return !unhandledException;
            }
            else if (targetMethod is CLRMethod clrMethod)
            {
                InvokeNeoClrMethod(clrMethod, isNewobj, targetBase, mStack, retDstPtr, targetRetRefBase);
                return true;
            }

            throw new NotImplementedException("Unknown method type in Neo mode.");
        }

        internal static void CommitNeoReferenceResult(byte* destination, AutoList stack, int referenceIndex, object value)
        {
            stack[referenceIndex] = value;
            *(int*)destination = value == null ? -1 : referenceIndex;
        }

        bool InvokeNeoDelegate(DelegateAdapter adapter, ref NeoCallParamMap map,
            byte* arguments, AutoList refs, int callerRefBase, byte* destination, int destinationRefBase,
            out bool unhandledException)
        {
            var layout = map.DelegateLayout;
            if (!layout.RequiresMarshalling)
            {
                // Keep the original argument area intact across starg and nested calls.
                // ExecuteNeo releases each callee's refs on both ret and unwind.
                byte* calleeBase = (byte*)stack.StackBase + MemoryLayoutHelpers.AlignUp(
                    (int)(arguments - (byte*)stack.StackBase) + layout.ArgumentBytes, 8);
                int refBase = refs.Count;
                while (true)
                {
                    var target = adapter.Method;
                    ref readonly var callee = ref target.CompiledFrame;
                    bool bound = target.HasThis || adapter.Instance != null && target.IsExtend;
                    // Binding enforces invariant value parameters. Equal packed size
                    // proves that the static target has no alignment holes either.
                    bool packed = !bound && layout.PackedBytes == callee.ParamPrimitiveSize &&
                        callee.ParamReferenceCount == 0 && callee.ParamInfos.Length == layout.Slots.Length - 1;
                    if (!packed && !CanCopyDelegateArguments(layout, callee.ParamInfos, bound))
                        break; // Marshal only the unexecuted suffix.
                    var next = (DelegateAdapter)adapter.Next;
                    if (callee.TotalRefSize != 0)
                        refs.ExpandBySize(callee.TotalRefSize);
                    if (!packed)
                        CopyDelegateArguments(layout, arguments, adapter, bound, callee.ParamInfos, calleeBase, refs, refBase);
                    else if (layout.PackedBytes > 0)
                        Unsafe.CopyBlockUnaligned(calleeBase, arguments + layout.Slots[1].Offset, (uint)layout.PackedBytes);
                    ExecuteNeo(target, calleeBase, next == null ? destination : null,
                        destinationRefBase, out unhandledException, refBase);
                    if (unhandledException) return false;
                    if (next == null) return true;
                    adapter = next;
                }
            }
            return InvokeMarshalledDelegate(adapter, ref map, arguments, refs, callerRefBase,
                destination, destinationRefBase, out unhandledException);
        }

        bool InvokeMarshalledDelegate(DelegateAdapter adapter, ref NeoCallParamMap map, byte* arguments,
            AutoList refs, int callerRefBase, byte* destination, int destinationRefBase, out bool unhandledException)
        {
            var layout = map.DelegateLayout;
            int argumentBytes = layout.ArgumentBytes, argumentRefs = map.ManagedArgumentCount;

            int argumentRefBase = refs.Count;
            refs.ExpandBySize(argumentRefs);
            try
            {
                CopyNeoCallRefs(ref map, refs, callerRefBase, argumentRefBase);
                if (map.ValueArguments != null)
                    CopyNeoCallValues(ref map, arguments, refs, callerRefBase, argumentRefBase, copyBoxes: false);

                int frameStart = (int)(arguments - (byte*)stack.StackBase) + argumentBytes;
                for (DelegateAdapter entry = adapter; entry != null; entry = (DelegateAdapter)entry.Next)
                {
                    var target = entry.Method;
                    using (var invocation = InvocationFrame.Begin(this, target, frameStart))
                    {
                        int index = 0;
                        if (target.HasThis || target.IsExtend && entry.Instance != null)
                            invocation.WriteObject(index++, entry.Instance);

                        for (int i = 1; i < layout.Slots.Length; i++)
                        {
                            ref readonly var slot = ref layout.Slots[i];
                            if (layout.References[i])
                            {
                                int refIndex = *(int*)(arguments + slot.Offset);
                                invocation.WriteObject(index++, refIndex < 0 ? null : refs[refIndex]);
                            }
                            else
                                invocation.WriteValue(index++, arguments + slot.Offset, refs, argumentRefBase + slot.RefOffset);
                        }

                        bool last = entry.Next == null;
                        if (!invocation.ExecuteTo(last ? destination : null, destinationRefBase, out unhandledException))
                            return false;
                    }
                }

                unhandledException = false;
                return true;
            }
            finally
            {
                refs.RemoveRange(argumentRefBase, refs.Count - argumentRefBase);
            }
        }

        static bool CanCopyDelegateArguments(NeoDelegateLayout layout, StackSlotInfo[] parameters, bool bound)
        {
            int first = bound ? 1 : 0;
            if (parameters == null || parameters.Length != layout.Slots.Length - 1 + first)
                return false;
            if (bound && (parameters[0].Size != sizeof(int) || parameters[0].RefCount != 1))
                return false;
            for (int i = 1; i < layout.Slots.Length; i++)
            {
                ref readonly var src = ref layout.Slots[i];
                ref readonly var dst = ref parameters[i - 1 + first];
                if (src.Size != dst.Size || src.IsRef != dst.IsRef || src.RefCount != dst.RefCount)
                    return false;
            }
            return true;
        }

        static void CopyDelegateArguments(NeoDelegateLayout layout, byte* arguments, DelegateAdapter entry,
            bool bound, StackSlotInfo[] parameters, byte* target, AutoList refs, int refBase)
        {
            int first = bound ? 1 : 0;
            if (bound)
                CommitNeoReferenceResult(target, refs, refBase, entry.Instance);
            for (int i = 1; i < layout.Slots.Length; i++)
            {
                ref readonly var source = ref layout.Slots[i];
                ref readonly var slot = ref parameters[i - 1 + first];
                byte* src = arguments + source.Offset;
                byte* dst = target + slot.Offset;
                if (layout.References[i])
                {
                    int index = *(int*)src;
                    CommitNeoReferenceResult(dst, refs, refBase + slot.RefOffset, index < 0 ? null : refs[index]);
                }
                else
                {
                    int size = slot.Size;
                    while (i + 1 < layout.Slots.Length && !layout.References[i + 1] &&
                        layout.Slots[i + 1].Offset == source.Offset + size &&
                        parameters[i + first].Offset == slot.Offset + size)
                        size += layout.Slots[++i].Size;
                    Unsafe.CopyBlockUnaligned(dst, src, (uint)size);
                }
            }
        }

        void InvokeNeoClrConstructor(CLRMethod constructor, ref NeoCallParamMap map,
            byte* frameBase, byte* targetBase, AutoList stack, int frameRefBase, byte* destination, int referenceIndex)
        {
            object previousReference = stack[referenceIndex];
            int previousIndex = *(int*)destination;
            bool committed = false;
            try
            {
                *(int*)targetBase = referenceIndex;
                CopyNeoCallArguments(ref map, frameBase, targetBase);
                if (map.ManagedArgumentCount == 0)
                    InvokeNeoClrMethod(constructor, true, targetBase, stack, destination, referenceIndex);
                else
                {
                    int argumentRefBase = stack.Count;
                    stack.ExpandBySize(map.ManagedArgumentCount);
                    try
                    {
                        CopyNeoCallRefs(ref map, stack, frameRefBase, argumentRefBase);
                        InvokeNeoClrMethod(constructor, true, targetBase, stack, destination, referenceIndex, argumentRefBase);
                    }
                    finally
                    {
                        stack.RemoveRange(argumentRefBase, stack.Count - argumentRefBase);
                    }
                }
                committed = true;
            }
            finally
            {
                if (!committed)
                {
                    stack[referenceIndex] = previousReference;
                    *(int*)destination = previousIndex;
                }
            }
        }

        bool InvokeNeoValueConstructor(IMethod constructor, ref NeoCallParamMap map,
            byte* frameBase, byte* targetBase, int frameRefBase, byte* destination, int destinationRefBase,
            AutoList refs, out bool unhandledException)
        {
            unhandledException = false;
            var slot = map.NewobjScratch;
            byte* value = frameBase + slot.Offset;
            int valueRefBase = frameRefBase + slot.RefOffset;
            int argumentRefBase = valueRefBase + slot.RefCount;
            ClearNeoValue(value, slot.Size, refs, valueRefBase, slot.RefCount);
            try
            {
                CopyNeoCallArguments(ref map, frameBase, targetBase);
                if (constructor is ILMethod il)
                {
                    *(int*)targetBase = -1;
                    *(int*)(targetBase + 4) = (int)(value - (byte*)stack.StackBase);
                    int calleeRefBase = refs.Count;
                    refs.ExpandBySize(il.CompiledFrame.TotalRefSize);
                    CopyNeoCallRefs(ref map, refs, frameRefBase, calleeRefBase);
                    CopyNeoCallValues(ref map, targetBase, refs, frameRefBase, calleeRefBase);
                    ExecuteNeo(il, targetBase, null, -1, out unhandledException, calleeRefBase);
                    if (unhandledException)
                        return false;
                }
                else if (constructor is CLRMethod clr)
                {
                    CopyNeoCallRefs(ref map, refs, frameRefBase, argumentRefBase);
                    if (clr.NullableBinding != null)
                        InvokeNeoClrMethod(clr, true, targetBase, refs, value, valueRefBase, argumentRefBase);
                    else
                    {
                        *(int*)targetBase = valueRefBase;
                        var redirect = clr.RedirectionNeo;
                        if (redirect != null)
                            InvokeNeoRedirection(redirect, clr, true, targetBase, refs, value, valueRefBase, argumentRefBase);
                        else
                            WriteNeoConstructorResult(clr, value, refs, valueRefBase,
                                clr.Invoke(this, targetBase, refs, true, argumentRefBase));
                    }
                }
                else
                    throw new NotSupportedException("Neo Newobj has an unsupported value-type constructor.");

                CopyNeoValue(map.NewobjLayout, value, refs, valueRefBase,
                    destination, refs, destinationRefBase, copyBoxes: false);
                return true;
            }
            finally
            {
                int refEnd = argumentRefBase + map.NewobjArgumentRefCount;
                for (int i = valueRefBase; i < refEnd; i++)
                    refs[i] = null;
            }
        }

        static int NeoConstructorRefCount(CLRType type)
        {
            if (type.IsPrimitive || type.IsEnum)
                return 0;
            return type.StructStorage == StructStorage.Inline ? type.TotalReferenceCount : 1;
        }

        public T ReadNeoConstructorArgument<T>(CLRMethod constructor, int parameterIndex, byte* frameBase,
            AutoList refs, int resultRefBase, ref int primitiveOffset, ref int referenceOffset)
        {
            var type = constructor.Parameters[parameterIndex];
            var slot = Optimizer.AllocateNeoCallParamSlot(type, ref primitiveOffset, ref referenceOffset, AppDomain);
            byte* source = frameBase + slot.Offset;
            if (type.IsPrimitive || type.IsEnum)
                return Unsafe.ReadUnaligned<T>(source);
            int argumentRefBase = resultRefBase + NeoConstructorRefCount((CLRType)constructor.DeclearingType);
            return ReadValue<T>(source, type, refs, argumentRefBase + slot.RefOffset);
        }

        void WriteNeoConstructorResult(CLRMethod constructor, byte* destination, AutoList refs, int refBase, object value)
        {
            var type = (CLRType)constructor.DeclearingType;
            if (type.IsPrimitive || type.IsEnum || type.StructStorage == StructStorage.Inline)
                WriteValue(destination, type, value, refs, refBase);
            else
                CommitNeoReferenceResult(destination, refs, refBase, value);
        }

        public void WriteNeoConstructorResult<T>(CLRMethod constructor, byte* destination, AutoList refs, int refBase, T value)
        {
            var type = (CLRType)constructor.DeclearingType;
            if (NeoValueLayout.IsInlineValue(type) && !type.IsNeoNullable)
            {
                WriteValue(destination, type, ref value, refs, refBase);
                return;
            }
            WriteNeoConstructorResult(constructor, destination, refs, refBase, (object)value);
        }

        void InvokeNeoRedirection(Enviorment.CLRRedirectionDelegateNeo redirect, CLRMethod method, bool isNewobj,
            byte* arguments, AutoList refs, byte* destination, int destinationRefBase, int argumentRefBase)
        {
            int previous = neoRedirectArgumentRefBase;
            if (previous == argumentRefBase)
            {
                redirect(this, arguments, refs, method, isNewobj, destination, destinationRefBase);
                return;
            }
            neoRedirectArgumentRefBase = argumentRefBase;
            try
            {
                redirect(this, arguments, refs, method, isNewobj, destination, destinationRefBase);
            }
            finally
            {
                neoRedirectArgumentRefBase = previous;
            }
        }

        void InvokeNeoClrMethod(CLRMethod clrMethod, bool isNewobj, byte* targetBase, AutoList mStack, byte* retDstPtr,
            int targetRetRefBase, int argumentRefBase = -1)
        {
            var redirectNeo = clrMethod.RedirectionNeo;
            if (redirectNeo != null)
            {
                InvokeNeoRedirection(redirectNeo, clrMethod, isNewobj, targetBase, mStack, retDstPtr, targetRetRefBase, argumentRefBase);
                return;
            }

            object res = clrMethod.Invoke(this, targetBase, mStack, isNewobj, argumentRefBase);

            if (isNewobj)
            {
                CommitNeoReferenceResult(retDstPtr, mStack, targetRetRefBase, res);
                return;
            }
            if (retDstPtr == null)
                return;

            IType retType = clrMethod.ReturnType;
            if (retType == null || retType == AppDomain.VoidType)
                return;

            if (retType is CLRType { IsNeoNullable: true } nullable)
            {
                WriteNullable(retDstPtr, nullable, res, mStack, targetRetRefBase);
            }
            else if (retType.TypeForCLR.IsPrimitive || retType.TypeForCLR.IsEnum)
            {
                WriteNeoPrimitive(retDstPtr, retType, res);
            }
            else if (retType.IsValueType)
            {
                // CLR value type return. Dispatch by StructStorage.
                var retClrType = retType as ILRuntime.CLR.TypeSystem.CLRType;
                if (retClrType == null)
                    throw new NotSupportedException($"Neo CLR value-type return: unresolved '{retType.FullName}'.");
                if (retClrType.StructStorage == ILRuntime.CLR.TypeSystem.StructStorage.Inline)
                {
                    CopyBoxedClrObjectToFrameStatic(res, retClrType, retDstPtr, mStack, targetRetRefBase);
                }
                else
                {
                    if (targetRetRefBase >= mStack.Count)
                        mStack.Add(res);
                    else
                        mStack[targetRetRefBase] = res;
                    *(int*)retDstPtr = res != null ? targetRetRefBase : -1;
                }
            }
            else
            {
                WriteNeoCLRReference(retDstPtr, mStack, targetRetRefBase, res);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static object ReadNeoCallThis(OpCodeR* ip, byte* targetBase, AutoList mStack)
        {
            int thisArgOffset = (int)((uint)ip->Operand4 >> 16);
            int thisIdx = *(int*)(targetBase + thisArgOffset);
            if (thisIdx < 0 || thisIdx >= mStack.Count)
                throw new NullReferenceException("Neo callvirt this is null.");

            object thisObj = mStack[thisIdx];
            if (thisObj == null)
                throw new NullReferenceException("Neo callvirt this is null.");

            return thisObj;
        }

        static IMethod ResolveNeoCallvirtILTarget(OpCodeR* ip, IMethod declaredMethod, byte* targetBase, AutoList mStack)
        {
            object thisObj = ReadNeoCallThis(ip, targetBase, mStack);
            if (thisObj is ILTypeInstance instance)
            {
                int slot = ip->Operand4 & 0xffff;
                if (slot == 0xffff)
                {
                    if (!instance.Type.TryGetNeoVTableSlot(declaredMethod, out slot))
                        throw new MissingMethodException(string.Format("Neo callvirt cannot resolve VTable slot for {0} on {1}.", declaredMethod, instance.Type.FullName));
                }

                var vtable = instance.Type.NeoVTable;
                if (slot < 0 || slot >= vtable.Length)
                    throw new MissingMethodException(string.Format("Neo callvirt VTable slot {0} is missing on {1}.", slot, instance.Type.FullName));

                IMethod actual = vtable[slot];
                if (actual == null)
                    throw new MissingMethodException(string.Format("Neo callvirt VTable slot {0} is null on {1}.", slot, instance.Type.FullName));

                return actual;
            }

            throw new InvalidOperationException(string.Format("Neo Callvirt_IL requires ILTypeInstance this, got {0}.", thisObj.GetType().FullName));
        }

        static CLRMethod ResolveNeoCallvirtCLRTarget(OpCodeR* ip, IMethod declaredMethod, byte* targetBase, AutoList mStack)
        {
            ReadNeoCallThis(ip, targetBase, mStack);
            if (declaredMethod is CLRMethod clrMethod)
                return clrMethod;

            throw new InvalidOperationException(string.Format("Neo Callvirt_CLR requires CLRMethod, got {0}.", declaredMethod));
        }

        static IMethod ResolveNeoGenericCallvirtTarget(OpCodeR* ip, IMethod declaredMethod, byte* targetBase, AutoList mStack)
        {
            object thisObj = ReadNeoCallThis(ip, targetBase, mStack);
            if (thisObj is ILTypeInstance instance)
            {
                // Delegate adapters carry a CLR-facing target and have no IL vtable.
                var clr = declaredMethod as CLRMethod;
                if (clr != null && (instance.Type == null || !clr.MethodInfo.IsVirtual ||
                    (instance.Boxed || instance.CLRInstance is CrossBindingAdaptorType) &&
                    clr.MethodInfo.DeclaringType == typeof(object) ||
                    clr.DeclearingType.IsInterface && instance.CLRInstance is CrossBindingAdaptorType &&
                    clr.DeclearingType.TypeForCLR.IsInstanceOfType(instance.CLRInstance)))
                    return declaredMethod;
                // 接口方法快路径：Operand4 低 16 = 接口内 slot；DeclearingType 提供接口 identity
                if (declaredMethod.DeclearingType is ILType declaringIL && declaringIL.IsInterface)
                {
                    if (!instance.Type.TryGetNeoInterfaceOffset(declaringIL, out int baseSlot))
                        throw new MissingMethodException(string.Format(
                            "Neo callvirt: type {0} does not implement interface {1}.",
                            instance.Type.FullName, declaringIL.FullName));

                    int methodSlot = ip->Operand4 & 0xffff;
                    if (methodSlot == 0xffff)
                    {
                        // 兜底：lowering 期没查到 slot（不应发生），运行时补查
                        if (!declaringIL.TryGetInterfaceMethodSlot(declaredMethod, out methodSlot))
                            throw new MissingMethodException(string.Format(
                                "Neo callvirt: interface {0} does not contain method {1}.",
                                declaringIL.FullName, declaredMethod));
                    }

                    int actualSlot = baseSlot + methodSlot;
                    var vtable = instance.Type.NeoVTable;
                    if (actualSlot < 0 || actualSlot >= vtable.Length)
                        throw new MissingMethodException(string.Format(
                            "Neo callvirt: interface slot {0} out of range on {1}.",
                            actualSlot, instance.Type.FullName));
                    IMethod actual = vtable[actualSlot];
                    if (actual == null)
                        throw new MissingMethodException(string.Format(
                            "Neo callvirt: interface slot {0} is null on {1}.",
                            actualSlot, instance.Type.FullName));
                    return actual;
                }

                return ResolveNeoCallvirtILTarget(ip, declaredMethod, targetBase, mStack);
            }
            if (declaredMethod is CLRMethod)
                return declaredMethod;

            throw new InvalidOperationException(string.Format("Neo generic callvirt cannot dispatch non-IL object {0} to {1}.", thisObj.GetType().FullName, declaredMethod));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte ResolveNeoFrameTarget(byte* stackBase, int offset)
        {
            // FRAME_REF: 帧内非托管内存，直接指针读写。
            return ref *(byte*)(stackBase + offset);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte ResolveNeoILTarget(ILTypeInstance instance, int offset)
        {
            // IL 堆对象：每次重取 Primitives managed ref（GC-safe）。
            return ref instance.Primitives[offset];
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte ResolveNeoOwnedTarget(ILTypeInstance instance, object owner, int offset)
        {
            if (instance != null)
                return ref ResolveNeoILTarget(instance, offset);
            return ref ((NeoValueOwner)owner).Bytes[offset];
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        CLRType ResolveClrOwnerType(object owner)
        {
            var t = AppDomain.GetType(owner.GetType()) as CLRType;
#if DEBUG
            if (t == null)
                throw new TypeLoadException("Neo indirect CLR owner type could not be resolved.");
#endif
            return t;
        }

        // Ldfld/Stfld receiver 三态解析（design §2.5 / §15，Step 12b）。
        //   receiverKind >  0  → same-frame inline direct，值 = struct.RefOffset + 1
        //                        primitive 目标 = frame slot(SrcOffset/DstOffset) + fieldPrimitiveOffset
        //                        ref 目标 = mStack[frameRefBase + (receiverKind-1) + field.ReferenceOffset]
        //                        （caller 直接用 receiverKind - 1 作为 structRefOffset）
        //   receiverKind == 0  → heap mStack index，receiverSlot 存 index；receiver 可能是
        //                        ILTypeInstance 或 CLR 对象；无 struct.RefOffset 概念。
        //   receiverKind <  0  → Ref-Slot receiver（8-byte Ref Slot），值 = -1 - structRefOffset
        //                        receiverSlot 存 (objectIndex, byteOffset)：
        //                          objectIndex == -1 → FRAME_REF，primitive 目标 = stackBase+offset+fieldPrimOff
        //                                              ref 目标 = mStack[frameRefBase + structRefOffset
        //                                                                 + field.ReferenceOffset]
        //                          objectIndex >=  0 → 与 heap 相同（IL / CLR 两分派）
        // NOTE: 该方法只做 receiver 识别；primitive/ref field 目标构造由 caller 在 case 内完成。
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        void ResolveFieldReceiver(
            byte* receiverSlot, int receiverKind, AutoList mStack,
            out int objectIndex, out int baseOffset,
            out object owner, out ILTypeInstance ilOwner, out CLRType ownerType)
        {
            objectIndex = 0;
            baseOffset = 0;
            owner = null;
            ilOwner = null;
            ownerType = null;
            if (receiverKind > 0)
            {
                // inline direct：caller 通过 receiverKind-1 拿到 struct.RefOffset，
                // primitive 直接用 SrcOffset/DstOffset；此方法不需要额外工作。
                return;
            }
            if (receiverKind < 0)
            {
                objectIndex = *(int*)receiverSlot;
                baseOffset = *(int*)(receiverSlot + 4);
                if (objectIndex == -1)
                    return;
            }
            else
            {
                objectIndex = *(int*)receiverSlot;
            }
            if (objectIndex < 0 || objectIndex >= mStack.Count)
                throw new NullReferenceException(
                    string.Format("Neo field receiver mStack index {0} is out of range [0,{1}).",
                        objectIndex, mStack.Count));
            owner = mStack[objectIndex];
            if (owner == null)
                throw new NullReferenceException(
                    string.Format("Neo field receiver mStack index {0} contains null.", objectIndex));
            ilOwner = owner as ILTypeInstance;
            if (ilOwner != null || owner is NeoValueOwner)
                return;
            if (receiverKind < 0 && owner is ILTypeInstance[] ilArray)
            {
                CheckNeoArrayIndex(ilArray, baseOffset);
                ilOwner = ilArray[baseOffset];
                baseOffset = 0;
                return;
            }
            if (receiverKind < 0 && owner is Array array)
            {
                CheckNeoArrayIndex(array, baseOffset);
                owner = array.GetValue(baseOffset);
                if (owner == null)
                    throw new NullReferenceException();
            }
            else if (owner is CLRFieldAddressFallback address)
            {
                owner = ReadCLRFieldAddressFallback(address, baseOffset, mStack);
                ilOwner = owner as ILTypeInstance;
                if (ilOwner != null)
                    return;
            }
            else if (receiverKind < 0 && baseOffset != 0)
            {
                owner = ResolveClrOwnerType(owner).GetFieldValue(baseOffset, owner);
                // A CLR field can itself contain an interpreted instance.
                ilOwner = owner as ILTypeInstance;
                if (ilOwner != null)
                    return;
            }
            ownerType = ResolveClrOwnerType(owner);
        }

        // Ldind/Stind receiver 分派状态：
        //   objectIndex == -1 && ilOwner == null    → FRAME_REF, target 通过 stackBase+offset 直接构造
        //   objectIndex >=  0 && ilOwner != null    → IL 堆对象, target 通过 ilOwner.Primitives+offset 构造
        //   objectIndex >=  0 && ownerType != null  → CLR 对象, 走 GetFieldValue / SetFieldValue(offset)
        //   otherwise (Array)                       → Step 16
        // NOTE: 该方法只解析 receiver，不返回 primitive target；caller 拿到 objectIndex/ilOwner/ownerType 后
        //       在 case 内根据具体类型再构造 ref byte，避免跨方法边界携带 ref。
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        void ResolveIndirectReceiver(
            byte* refSlot, AutoList mStack,
            out int objectIndex, out int offset,
            out object owner, out ILTypeInstance ilOwner, out CLRType ownerType)
        {
            objectIndex = *(int*)refSlot;
            offset = *(int*)(refSlot + 4);
            owner = null;
            ilOwner = null;
            ownerType = null;
            if (objectIndex == -1)
                return;
#if DEBUG
            if (objectIndex < 0 || objectIndex >= mStack.Count)
                throw new NullReferenceException("Neo indirect reference is null.");
#endif
            owner = mStack[objectIndex];
#if DEBUG
            if (owner == null)
                throw new NullReferenceException("Neo indirect reference is null.");
#endif
            ilOwner = owner as ILTypeInstance;
            if (ilOwner != null || owner is NeoValueOwner)
                return;
            if (owner is Array array)
            {
                CheckNeoArrayIndex(array, offset);
                return;
            }
            if (owner is CLRFieldAddressFallback address)
            {
                ownerType = address.StaticType ?? (CLRType)address.ParentType;
                owner = address.StaticType == null
                    ? ReadFieldParent(address, mStack) : null;
                if (address.StaticType == null) offset = FieldHash(ownerType, offset);
                return;
            }
            ownerType = ResolveClrOwnerType(owner);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void LoadNeoStaticPrimitive(ref byte dst, ref byte src, NeoStaticFieldKind kind)
        {
            switch (kind)
            {
                case NeoStaticFieldKind.I1: Unsafe.WriteUnaligned(ref dst, (int)Unsafe.ReadUnaligned<sbyte>(ref src)); break;
                case NeoStaticFieldKind.U1:
                case NeoStaticFieldKind.Boolean: Unsafe.WriteUnaligned(ref dst, (int)Unsafe.ReadUnaligned<byte>(ref src)); break;
                case NeoStaticFieldKind.I2: Unsafe.WriteUnaligned(ref dst, (int)Unsafe.ReadUnaligned<short>(ref src)); break;
                case NeoStaticFieldKind.U2: Unsafe.WriteUnaligned(ref dst, (int)Unsafe.ReadUnaligned<ushort>(ref src)); break;
                case NeoStaticFieldKind.I4: Unsafe.WriteUnaligned(ref dst, Unsafe.ReadUnaligned<int>(ref src)); break;
                case NeoStaticFieldKind.U4: Unsafe.WriteUnaligned(ref dst, Unsafe.ReadUnaligned<uint>(ref src)); break;
                case NeoStaticFieldKind.I8: Unsafe.WriteUnaligned(ref dst, Unsafe.ReadUnaligned<long>(ref src)); break;
                case NeoStaticFieldKind.U8: Unsafe.WriteUnaligned(ref dst, Unsafe.ReadUnaligned<ulong>(ref src)); break;
                case NeoStaticFieldKind.R4: Unsafe.WriteUnaligned(ref dst, Unsafe.ReadUnaligned<float>(ref src)); break;
                case NeoStaticFieldKind.R8: Unsafe.WriteUnaligned(ref dst, Unsafe.ReadUnaligned<double>(ref src)); break;
                default: throw new InvalidOperationException("Neo static field is not primitive.");
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void StoreNeoStaticPrimitive(ref byte dst, ref byte src, NeoStaticFieldKind kind)
        {
            switch (kind)
            {
                case NeoStaticFieldKind.I1:
                case NeoStaticFieldKind.U1:
                case NeoStaticFieldKind.Boolean: Unsafe.WriteUnaligned(ref dst, Unsafe.ReadUnaligned<byte>(ref src)); break;
                case NeoStaticFieldKind.I2:
                case NeoStaticFieldKind.U2: Unsafe.WriteUnaligned(ref dst, Unsafe.ReadUnaligned<ushort>(ref src)); break;
                case NeoStaticFieldKind.I4:
                case NeoStaticFieldKind.U4: Unsafe.WriteUnaligned(ref dst, Unsafe.ReadUnaligned<uint>(ref src)); break;
                case NeoStaticFieldKind.I8:
                case NeoStaticFieldKind.U8: Unsafe.WriteUnaligned(ref dst, Unsafe.ReadUnaligned<ulong>(ref src)); break;
                case NeoStaticFieldKind.R4: Unsafe.WriteUnaligned(ref dst, Unsafe.ReadUnaligned<float>(ref src)); break;
                case NeoStaticFieldKind.R8: Unsafe.WriteUnaligned(ref dst, Unsafe.ReadUnaligned<double>(ref src)); break;
                default: throw new InvalidOperationException("Neo static field is not primitive.");
            }
        }

        internal unsafe byte* ExecuteNeo(ILMethod method, byte* esp, byte* retDst, int retRefBase, out bool unhandledException, int preAllocatedRefBase = -1)
        {
#if DEBUG
            if (method == null)
                throw new NullReferenceException();
#endif
#if DEBUG && !NO_PROFILER
            bool profiling = System.Threading.Thread.CurrentThread.ManagedThreadId == AppDomain.UnityMainThreadID;
            if (profiling)
            {
#if UNITY_5_5_OR_NEWER
                UnityEngine.Profiling.Profiler.BeginSample(method.ToString());
#else
                UnityEngine.Profiler.BeginSample(method.ToString());
#endif
            }
            try
            {
#endif
            unhandledException = false;

            ref readonly var nf = ref method.CompiledFrame;
            OpCodeR[] body = nf.NeoExecuteBody;
            // All slots used by this body already exist and are never reused.
            var methods = AppDomain.NeoMethods;
            CLRFieldAddressFallback lastBoxedField = null;
            AutoList mStack = stack.ManagedStack;
            int frameSize = nf.TotalStructSize;
            int temporaryReturn = stack.TemporaryResult.Destination == retRefBase ? stack.TemporaryResult.Owner : -1;
            int totalRefSize = nf.TotalRefSize;
            int returnPrimitiveSize = nf.ReturnPrimitiveSize;
            int returnRefCount = nf.ReturnRefCount;
            var localInfos = nf.LocalInfos;
            var localIsRef = nf.LocalIsReference;

            byte* frameBase = esp;
            byte* newEsp = esp + frameSize;
            // Absolute base of the runtime stack's unmanaged memory. Ref Slots with
            // objectIndex == -1 (FRAME_REF) store an absolute byte offset relative to
            // this base, so cross-frame managed pointers resolve as stackBase + offset
            // regardless of the callee frameBase (design §2.5 / §15.2).
            byte* stackBase = (byte*)stack.StackBase;
            // TODO: stack overflow check vs stack.StackBase upper bound; will be added in Step 14 / 26

            // Zero locals primitive region
            if (nf.LocalsPrimitiveSize > 0)
                Unsafe.InitBlock(frameBase + nf.ParamPrimitiveSize, 0, (uint)nf.LocalsPrimitiveSize);
            if (nf.LocalsReferenceCount > 0 && localInfos != null && localIsRef != null)
            {
                for (int i = 0; i < localInfos.Length; i++)
                {
                    if (localIsRef[i] && localInfos[i].Offset >= nf.ParamPrimitiveSize)
                    {
                        *(int*)(frameBase + localInfos[i].Offset) = -1;
                    }
                }
            }

#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
            // (0, 0) is a valid address into the first object. Distinguish an
            // unassigned managed pointer before the first stloc at a breakpoint.
            for (int i = nf.ParamInfos.Length; i < nf.ParamInfos.Length + method.LocalVariableCount; i++)
            {
                if (localInfos[i].IsRef)
                    *(int*)(frameBase + localInfos[i].Offset) = int.MinValue;
                else if (nf.LocalTypes[i] is CLRType { IsValueType: true, IsPrimitive: false, IsEnum: false,
                             IsNeoNullable: false, StructStorage: StructStorage.Boxed })
                    *(int*)(frameBase + localInfos[i].Offset) = -1;
            }
#endif
            // Managed stack reservation for this frame's reference slots
            int frameRefBase;
            if (preAllocatedRefBase >= 0)
            {
                frameRefBase = preAllocatedRefBase;
            }
            else
            {
                frameRefBase = mStack.Count;
                mStack.ExpandBySize(totalRefSize);
            }

            // Both pointers identify byte zero of the Neo frame, including parameters.
            ref StackFrame frame = ref stack.Frames.PushSlot();
            frame.LocalVarPointer = (StackObject*)frameBase;
            frame.BasePointer = (StackObject*)frameBase;
            frame.Method = method;
            frame.IsRegister = true;
            frame.ManagedStackBase = frameRefBase;
            frame.ValueTypeBasePointer = stack.ValueTypeStackPointer;
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
            var debugAddress = new IntegerReference();
            frame.Address = debugAddress;
#endif
            // Nested pushes can resize Frames. Do not access frame after this point.

            int frameDepth = stack.Frames.Count;
            NeoExceptionState exceptionState = null;
            bool propagatingException = false;
            var ehs = method.ExceptionHandlerRegister;

            fixed (OpCodeR* ptr = body)
            {
                OpCodeR* ip = ptr;
                // Shared locals across case blocks. Declared at method scope so
                // IL2CPP / non-O3 builds reuse the same stack slot for every case.
                IType t;
                ILType ilType;
                ILTypeInstance ins;
                ILTypeInstance fieldIns;
                CLRType clrType;
                object obj = null;
                object otherObject = null;
                Array array;
                int sz, refCnt, srcIdx, dstIdx, srcRefOffset, dstRefOffset;
                int targetRef, hash;
                NeoValueOwner owner;
                IMethod targetMethod, actualMethod;
                ILMethod implementation;
                int calleeRefBase, targetRetRefBase;
                byte* retDstPtr;
                // Ref Slot (managed pointer) working locals, shared across all
                // ldloca/ldarga/ldflda/ldsflda/ldind/stind and Ref-Slot-receiver
                // ldfld/stfld cases. Declared here (not per-case) for iOS/non-O3
                // stack safety (spec core principle 1).
                int objIndex = -1;
                // Keep the dispatch back edge inside one protected region. Only a
                // handled exception resumes at a new instruction from outside it.
            Resume:
                try
                {
                    while (true)
                    {
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
                        if (ShouldBreak)
                            Break();
                        var insOffset = (int)(ip - ptr);
                        debugAddress.Value = insOffset;
                        AppDomain.DebugService.CheckShouldBreak(method, this, insOffset);
#endif
                        OpCodeREnum code = ip->Code;
                        switch (code)
                        {
                            case OpCodeREnum.EnterCatch:
                                // The dispatcher has already supplied the implicit catch input.
                                break;
                            case OpCodeREnum.CheckCallReceiver:
                                srcIdx = *(int*)(frameBase + ip->DstOffset);
                                if ((uint)srcIdx >= (uint)mStack.Count || mStack[srcIdx] == null)
                                    throw new NullReferenceException("Neo callvirt this is null.");
                                break;
                            case OpCodeREnum.Throw:
                                srcIdx = *(int*)(frameBase + ip->DstOffset);
                                throw srcIdx < 0 || mStack[srcIdx] == null
                                    ? new NullReferenceException() : (Exception)mStack[srcIdx];
                            case OpCodeREnum.Rethrow:
                                if (exceptionState == null)
                                    throw new InvalidProgramException("Neo rethrow outside catch.");
                                exceptionState.Rethrow((int)(ip - ptr)).Throw();
                                break;
                            case OpCodeREnum.Leave:
                            case OpCodeREnum.Leave_S:
                                if (exceptionState == null)
                                {
                                    if (!NeoExceptionState.CrossesFinally(ehs, (int)(ip - ptr), ip->Operand))
                                    {
                                        ip = ptr + ip->Operand;
                                        continue;
                                    }
                                    exceptionState = new NeoExceptionState(this, ehs);
                                }
                                ip = ptr + exceptionState.Leave((int)(ip - ptr), ip->Operand);
                                EnterNeoExceptionTarget(exceptionState, frameDepth, frameBase, frameRefBase, totalRefSize, mStack);
                                continue;
                            case OpCodeREnum.Endfinally:
                                if (exceptionState == null)
                                    throw new InvalidProgramException("Neo endfinally outside finally.");
                                int resume = exceptionState.EndFinally((int)(ip - ptr));
                                if (resume < 0)
                                {
                                    propagatingException = true;
                                    unhandledException = true;
                                    exceptionState.Exception.Throw();
                                }
                                EnterNeoExceptionTarget(exceptionState, frameDepth, frameBase, frameRefBase, totalRefSize, mStack);
                                ip = ptr + resume;
                                continue;
                            case OpCodeREnum.Ldobj:
                            case OpCodeREnum.Stobj:
                            case OpCodeREnum.Cpobj:
                                if (ip->Operand2 >= 0 && TryCopyNeoValueAtAddresses(code, ip,
                                    nf.NeoValueLayouts[ip->Operand2], frameBase, frameRefBase, mStack))
                                    break;
                                t = AppDomain.GetType(ip->Operand);
                                if (code == OpCodeREnum.Ldobj || code == OpCodeREnum.Cpobj)
                                    obj = ReadAddress(*(int*)(frameBase + ip->SrcOffset),
                                        *(int*)(frameBase + ip->SrcOffset + 4), t, mStack);
                                else
                                    obj = ReadValue(frameBase + ip->SrcOffset, t, mStack, frameRefBase + ip->Operand3);
                                if (code == OpCodeREnum.Ldobj)
                                    WriteValue(frameBase + ip->DstOffset, t, obj, mStack, frameRefBase + ip->Operand3);
                                else
                                    WriteAddress(*(int*)(frameBase + ip->DstOffset),
                                        *(int*)(frameBase + ip->DstOffset + 4), t, obj, mStack);
                                break;
                            case OpCodeREnum.Ldloca:
                            case OpCodeREnum.Ldloca_S:
                            case OpCodeREnum.Ldarga:
                            case OpCodeREnum.Ldarga_S:
                                // Operand4 tag from lowering:
                                //   0 → flat-bytes local (primitive / IL value type / CLR Inline
                                //       value type / plain reference-type slot): the byref points
                                //       into the frame itself. Emit FRAME_REF (objIndex = -1,
                                //       offset = absolute byte offset in the whole stack).
                                //   1 → Boxed IL / CLR value-type local (or reference-type local
                                //       used as receiver): the local's primitive slot already
                                //       stores an mStack index. Emit a heap-style Ref Slot
                                //       (objIndex = stored index, offset = 0) so Ldfld/Stfld with
                                //       Operand4 < 0 dispatch through the fieldIns / clrType path.
                                if (ip->Operand4 == 1)
                                {
                                    *(int*)(frameBase + ip->DstOffset) =
                                        *(int*)(frameBase + ip->SrcOffset);
                                    *(int*)(frameBase + ip->DstOffset + 4) = 0;
                                }
                                else
                                {
                                    *(int*)(frameBase + ip->DstOffset) = -1;
                                    *(int*)(frameBase + ip->DstOffset + 4) =
                                        (int)(frameBase - stackBase) + ip->SrcOffset;
                                }
                                break;
                            case OpCodeREnum.Ldflda:
                                CreateFieldAddress(frameBase + ip->DstOffset, frameBase + ip->SrcOffset,
                                    ip->Operand4, ip->Operand2, frameRefBase + ip->Operand3,
                                    AppDomain.GetType(ip->Operand), mStack, ref lastBoxedField);
                                break;
                            case OpCodeREnum.Ldsfld:
                                t = AppDomain.GetType(ip->Operand2);
                                ilType = t as ILType;
                                if (ilType == null)
                                {
                                    clrType = t as CLRType;
                                    if (clrType == null)
                                        throw new TypeLoadException("Neo Ldsfld static declaring type could not be resolved.");
                                    dstIdx = frameRefBase + (ushort)ip->Register2;
                                    clrType.CopyStaticFieldToNeoFrame(
                                        ip->Operand3, this, frameBase + ip->DstOffset, dstIdx, mStack);
                                    break;
                                }
                                ins = ilType.StaticInstance;
#if DEBUG
                                if (ins == null)
                                    throw new MissingFieldException(ilType.FullName, "static field");
#endif
                                sz = ip->Operand4 & 0xFF;
                                srcRefOffset = (ip->Operand3 >> 16) & 0xFFFF;
                                srcIdx = ip->Operand3 & 0xFFFF;
                                if (sz == (int)NeoStaticFieldKind.Reference)
                                {
                                    obj = ins.ManagedObjects[srcRefOffset];
                                    dstIdx = frameRefBase + (ushort)ip->Register2;
                                    mStack[dstIdx] = obj;
                                    *(int*)(frameBase + ip->DstOffset) = obj != null ? dstIdx : -1;
                                }
                                else if (sz == (int)NeoStaticFieldKind.Value)
                                {
                                    refCnt = (ip->Operand4 >> 8) & 0xFF;
                                    sz = (int)((uint)ip->Operand4 >> 16);
                                    if (sz > 0)
                                    {
                                        Unsafe.CopyBlockUnaligned(
                                            ref *(byte*)(frameBase + ip->DstOffset),
                                            ref ResolveNeoILTarget(ins, srcIdx),
                                            (uint)sz);
                                    }
                                    dstIdx = frameRefBase + (ushort)ip->Register2;
                                    for (srcIdx = 0; srcIdx < refCnt; srcIdx++)
                                        mStack[dstIdx + srcIdx] = ins.ManagedObjects[srcRefOffset + srcIdx];
                                }
                                else
                                {
                                    LoadNeoStaticPrimitive(
                                        ref *(byte*)(frameBase + ip->DstOffset),
                                        ref ResolveNeoILTarget(ins, srcIdx),
                                        (NeoStaticFieldKind)sz);
                                }
                                break;
                            case OpCodeREnum.Stsfld:
                                t = AppDomain.GetType(ip->Operand2);
                                ilType = t as ILType;
                                if (ilType == null)
                                {
                                    clrType = t as CLRType;
                                    if (clrType == null)
                                        throw new TypeLoadException("Neo Stsfld static declaring type could not be resolved.");
                                    clrType.AssignStaticFieldFromNeoFrame(
                                        ip->Operand3, this, frameBase + ip->SrcOffset, mStack);
                                    break;
                                }
                                ins = ilType.StaticInstance;
#if DEBUG
                                if (ins == null)
                                    throw new MissingFieldException(ilType.FullName, "static field");
#endif
                                sz = ip->Operand4 & 0xFF;
                                dstRefOffset = (ip->Operand3 >> 16) & 0xFFFF;
                                dstIdx = ip->Operand3 & 0xFFFF;
                                if (sz == (int)NeoStaticFieldKind.Reference)
                                {
                                    srcIdx = *(int*)(frameBase + ip->SrcOffset);
                                    ins.ManagedObjects[dstRefOffset] = srcIdx >= 0 ? mStack[srcIdx] : null;
                                }
                                else if (sz == (int)NeoStaticFieldKind.Value)
                                {
                                    refCnt = (ip->Operand4 >> 8) & 0xFF;
                                    sz = (int)((uint)ip->Operand4 >> 16);
                                    if (sz > 0)
                                    {
                                        Unsafe.CopyBlockUnaligned(
                                            ref ResolveNeoILTarget(ins, dstIdx),
                                            ref *(byte*)(frameBase + ip->SrcOffset),
                                            (uint)sz);
                                    }
                                    srcIdx = frameRefBase + (ushort)ip->Operand;
                                    for (dstIdx = 0; dstIdx < refCnt; dstIdx++)
                                        ins.ManagedObjects[dstRefOffset + dstIdx] = mStack[srcIdx + dstIdx];
                                }
                                else
                                {
                                    StoreNeoStaticPrimitive(
                                        ref ResolveNeoILTarget(ins, dstIdx),
                                        ref *(byte*)(frameBase + ip->SrcOffset),
                                        (NeoStaticFieldKind)sz);
                                }
                                break;
                            case OpCodeREnum.Ldsflda:
                                t = AppDomain.GetType(ip->Operand);
#if DEBUG
                                if (t == null)
                                    throw new TypeLoadException("Neo Ldsflda field type could not be resolved.");
#endif

                                ilType = AppDomain.GetType(ip->Operand3) as ILType;
                                if (ilType == null)
                                {
                                    dstIdx = frameRefBase + ip->Operand4;
                                    mStack[dstIdx] = CreateCLRStaticFieldAddressFallback((CLRType)AppDomain.GetType(ip->Operand3));
                                    *(int*)(frameBase + ip->DstOffset) = dstIdx;
                                    *(int*)(frameBase + ip->DstOffset + 4) = ip->Operand2;
                                    break;
                                }
                                ins = ilType.StaticInstance;
#if DEBUG
                                if (ins == null)
                                    throw new MissingFieldException(ilType.FullName, "static field");
#endif
                                dstIdx = frameRefBase + ip->Operand4;
                                mStack[dstIdx] = ins;
                                *(int*)(frameBase + ip->DstOffset) = dstIdx;
                                *(int*)(frameBase + ip->DstOffset + 4) = ip->Operand2;
                                break;
                            case OpCodeREnum.Ldind_I1:
                                ResolveIndirectReceiver(
                                    frameBase + ip->SrcOffset, mStack,
                                    out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                if (objIndex == -1)
                                    *(int*)(frameBase + ip->DstOffset) =
                                        Unsafe.ReadUnaligned<sbyte>(ref ResolveNeoFrameTarget(stackBase, dstIdx));
                                else if (fieldIns != null || obj is NeoValueOwner)
                                    *(int*)(frameBase + ip->DstOffset) =
                                        Unsafe.ReadUnaligned<sbyte>(ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx));
                                else if ((array = obj as Array) != null)
                                {
                                    if (ip->Operand4 == (int)TypeCode.SByte) *(int*)(frameBase + ip->DstOffset) = ((sbyte[])array)[dstIdx];
                                    else if (ip->Operand4 == (int)TypeCode.Byte) *(int*)(frameBase + ip->DstOffset) = (sbyte)((byte[])array)[dstIdx];
                                    else LoadNeoArrayIndirect(array, dstIdx, code, frameBase + ip->DstOffset,
                                            mStack, frameRefBase + ip->Operand);
                                }
                                else
                                    clrType.CopyFieldToNeoFrame(dstIdx, obj, this, frameBase + ip->DstOffset, 0, mStack);
                                break;
                            case OpCodeREnum.Ldind_U1:
                                ResolveIndirectReceiver(
                                    frameBase + ip->SrcOffset, mStack,
                                    out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                if (objIndex == -1)
                                    *(int*)(frameBase + ip->DstOffset) =
                                        Unsafe.ReadUnaligned<byte>(ref ResolveNeoFrameTarget(stackBase, dstIdx));
                                else if (fieldIns != null || obj is NeoValueOwner)
                                    *(int*)(frameBase + ip->DstOffset) =
                                        Unsafe.ReadUnaligned<byte>(ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx));
                                else if ((array = obj as Array) != null)
                                {
                                    if (ip->Operand4 == (int)TypeCode.Byte) *(int*)(frameBase + ip->DstOffset) = ((byte[])array)[dstIdx];
                                    else if (ip->Operand4 == (int)TypeCode.SByte) *(int*)(frameBase + ip->DstOffset) = (byte)((sbyte[])array)[dstIdx];
                                    else if (ip->Operand4 == (int)TypeCode.Boolean) *(int*)(frameBase + ip->DstOffset) = ((bool[])array)[dstIdx] ? 1 : 0;
                                    else LoadNeoArrayIndirect(array, dstIdx, code, frameBase + ip->DstOffset,
                                            mStack, frameRefBase + ip->Operand);
                                }
                                else
                                    clrType.CopyFieldToNeoFrame(dstIdx, obj, this, frameBase + ip->DstOffset, 0, mStack);
                                break;
                            case OpCodeREnum.Ldind_I2:
                                ResolveIndirectReceiver(
                                    frameBase + ip->SrcOffset, mStack,
                                    out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                if (objIndex == -1)
                                    *(int*)(frameBase + ip->DstOffset) =
                                        Unsafe.ReadUnaligned<short>(ref ResolveNeoFrameTarget(stackBase, dstIdx));
                                else if (fieldIns != null || obj is NeoValueOwner)
                                    *(int*)(frameBase + ip->DstOffset) =
                                        Unsafe.ReadUnaligned<short>(ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx));
                                else if ((array = obj as Array) != null)
                                {
                                    if (ip->Operand4 == (int)TypeCode.Int16) *(int*)(frameBase + ip->DstOffset) = ((short[])array)[dstIdx];
                                    else if (ip->Operand4 == (int)TypeCode.UInt16) *(int*)(frameBase + ip->DstOffset) = (short)((ushort[])array)[dstIdx];
                                    else if (ip->Operand4 == (int)TypeCode.Char) *(int*)(frameBase + ip->DstOffset) = (short)((char[])array)[dstIdx];
                                    else LoadNeoArrayIndirect(array, dstIdx, code, frameBase + ip->DstOffset,
                                            mStack, frameRefBase + ip->Operand);
                                }
                                else
                                    clrType.CopyFieldToNeoFrame(dstIdx, obj, this, frameBase + ip->DstOffset, 0, mStack);
                                break;
                            case OpCodeREnum.Ldind_U2:
                                ResolveIndirectReceiver(
                                    frameBase + ip->SrcOffset, mStack,
                                    out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                if (objIndex == -1)
                                    *(int*)(frameBase + ip->DstOffset) =
                                        Unsafe.ReadUnaligned<ushort>(ref ResolveNeoFrameTarget(stackBase, dstIdx));
                                else if (fieldIns != null || obj is NeoValueOwner)
                                    *(int*)(frameBase + ip->DstOffset) =
                                        Unsafe.ReadUnaligned<ushort>(ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx));
                                else if ((array = obj as Array) != null)
                                {
                                    if (ip->Operand4 == (int)TypeCode.UInt16) *(int*)(frameBase + ip->DstOffset) = ((ushort[])array)[dstIdx];
                                    else if (ip->Operand4 == (int)TypeCode.Int16) *(int*)(frameBase + ip->DstOffset) = (ushort)((short[])array)[dstIdx];
                                    else if (ip->Operand4 == (int)TypeCode.Char) *(int*)(frameBase + ip->DstOffset) = ((char[])array)[dstIdx];
                                    else LoadNeoArrayIndirect(array, dstIdx, code, frameBase + ip->DstOffset,
                                            mStack, frameRefBase + ip->Operand);
                                }
                                else
                                    clrType.CopyFieldToNeoFrame(dstIdx, obj, this, frameBase + ip->DstOffset, 0, mStack);
                                break;
                            case OpCodeREnum.Ldind_I:
                            case OpCodeREnum.Ldind_I4:
                                ResolveIndirectReceiver(
                                    frameBase + ip->SrcOffset, mStack,
                                    out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                if (objIndex == -1)
                                    *(int*)(frameBase + ip->DstOffset) =
                                        Unsafe.ReadUnaligned<int>(ref ResolveNeoFrameTarget(stackBase, dstIdx));
                                else if (fieldIns != null || obj is NeoValueOwner)
                                    *(int*)(frameBase + ip->DstOffset) =
                                        Unsafe.ReadUnaligned<int>(ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx));
                                else if ((array = obj as Array) != null)
                                {
                                    if (ip->Operand4 == (int)TypeCode.Int32) *(int*)(frameBase + ip->DstOffset) = ((int[])array)[dstIdx];
                                    else if (ip->Operand4 == (int)TypeCode.UInt32) *(uint*)(frameBase + ip->DstOffset) = ((uint[])array)[dstIdx];
                                    else if (ip->Operand4 == NeoArrayKind.IntPtr) { if (IntPtr.Size == 8) *(long*)(frameBase + ip->DstOffset) = ((IntPtr[])array)[dstIdx].ToInt64(); else *(int*)(frameBase + ip->DstOffset) = ((IntPtr[])array)[dstIdx].ToInt32(); }
                                    else if (ip->Operand4 == NeoArrayKind.UIntPtr) { if (IntPtr.Size == 8) *(ulong*)(frameBase + ip->DstOffset) = ((UIntPtr[])array)[dstIdx].ToUInt64(); else *(uint*)(frameBase + ip->DstOffset) = ((UIntPtr[])array)[dstIdx].ToUInt32(); }
                                    else LoadNeoArrayIndirect(array, dstIdx, code, frameBase + ip->DstOffset,
                                            mStack, frameRefBase + ip->Operand);
                                }
                                else
                                    clrType.CopyFieldToNeoFrame(dstIdx, obj, this, frameBase + ip->DstOffset, 0, mStack);
                                break;
                            case OpCodeREnum.Ldind_U4:
                                ResolveIndirectReceiver(
                                    frameBase + ip->SrcOffset, mStack,
                                    out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                if (objIndex == -1)
                                    *(uint*)(frameBase + ip->DstOffset) =
                                        Unsafe.ReadUnaligned<uint>(ref ResolveNeoFrameTarget(stackBase, dstIdx));
                                else if (fieldIns != null || obj is NeoValueOwner)
                                    *(uint*)(frameBase + ip->DstOffset) =
                                        Unsafe.ReadUnaligned<uint>(ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx));
                                else if ((array = obj as Array) != null)
                                {
                                    if (ip->Operand4 == (int)TypeCode.UInt32) *(uint*)(frameBase + ip->DstOffset) = ((uint[])array)[dstIdx];
                                    else if (ip->Operand4 == (int)TypeCode.Int32) *(int*)(frameBase + ip->DstOffset) = ((int[])array)[dstIdx];
                                    else LoadNeoArrayIndirect(array, dstIdx, code, frameBase + ip->DstOffset,
                                            mStack, frameRefBase + ip->Operand);
                                }
                                else
                                    clrType.CopyFieldToNeoFrame(dstIdx, obj, this, frameBase + ip->DstOffset, 0, mStack);
                                break;
                            case OpCodeREnum.Ldind_I8:
                                ResolveIndirectReceiver(
                                    frameBase + ip->SrcOffset, mStack,
                                    out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                if (objIndex == -1)
                                    *(long*)(frameBase + ip->DstOffset) =
                                        Unsafe.ReadUnaligned<long>(ref ResolveNeoFrameTarget(stackBase, dstIdx));
                                else if (fieldIns != null || obj is NeoValueOwner)
                                    *(long*)(frameBase + ip->DstOffset) =
                                        Unsafe.ReadUnaligned<long>(ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx));
                                else if ((array = obj as Array) != null)
                                {
                                    if (ip->Operand4 == (int)TypeCode.Int64) *(long*)(frameBase + ip->DstOffset) = ((long[])array)[dstIdx];
                                    else if (ip->Operand4 == (int)TypeCode.UInt64) *(ulong*)(frameBase + ip->DstOffset) = ((ulong[])array)[dstIdx];
                                    else LoadNeoArrayIndirect(array, dstIdx, code, frameBase + ip->DstOffset,
                                            mStack, frameRefBase + ip->Operand);
                                }
                                else
                                    clrType.CopyFieldToNeoFrame(dstIdx, obj, this, frameBase + ip->DstOffset, 0, mStack);
                                break;
                            case OpCodeREnum.Ldind_R4:
                                ResolveIndirectReceiver(
                                    frameBase + ip->SrcOffset, mStack,
                                    out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                if (objIndex == -1)
                                    *(float*)(frameBase + ip->DstOffset) =
                                        Unsafe.ReadUnaligned<float>(ref ResolveNeoFrameTarget(stackBase, dstIdx));
                                else if (fieldIns != null || obj is NeoValueOwner)
                                    *(float*)(frameBase + ip->DstOffset) =
                                        Unsafe.ReadUnaligned<float>(ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx));
                                else if ((array = obj as Array) != null)
                                {
                                    if (ip->Operand4 == (int)TypeCode.Single) *(float*)(frameBase + ip->DstOffset) = ((float[])array)[dstIdx];
                                    else LoadNeoArrayIndirect(array, dstIdx, code, frameBase + ip->DstOffset,
                                            mStack, frameRefBase + ip->Operand);
                                }
                                else
                                    clrType.CopyFieldToNeoFrame(dstIdx, obj, this, frameBase + ip->DstOffset, 0, mStack);
                                break;
                            case OpCodeREnum.Ldind_R8:
                                ResolveIndirectReceiver(
                                    frameBase + ip->SrcOffset, mStack,
                                    out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                if (objIndex == -1)
                                    *(double*)(frameBase + ip->DstOffset) =
                                        Unsafe.ReadUnaligned<double>(ref ResolveNeoFrameTarget(stackBase, dstIdx));
                                else if (fieldIns != null || obj is NeoValueOwner)
                                    *(double*)(frameBase + ip->DstOffset) =
                                        Unsafe.ReadUnaligned<double>(ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx));
                                else if ((array = obj as Array) != null)
                                {
                                    if (ip->Operand4 == (int)TypeCode.Double) *(double*)(frameBase + ip->DstOffset) = ((double[])array)[dstIdx];
                                    else LoadNeoArrayIndirect(array, dstIdx, code, frameBase + ip->DstOffset,
                                            mStack, frameRefBase + ip->Operand);
                                }
                                else
                                    clrType.CopyFieldToNeoFrame(dstIdx, obj, this, frameBase + ip->DstOffset, 0, mStack);
                                break;
                            case OpCodeREnum.Ldind_Ref:
                                ResolveIndirectReceiver(
                                    frameBase + ip->SrcOffset, mStack,
                                    out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                if (objIndex == -1)
                                {
                                    // FRAME_REF 目标是 primitive slot（一个 mStack index），不携带 IL ref
                                    // 语义。ldind_ref 在此路径下读到的是被解引用变量当前持有的 index，
                                    // 直接搬到消费者 ref-region 即可。
                                    srcIdx = Unsafe.ReadUnaligned<int>(ref ResolveNeoFrameTarget(stackBase, dstIdx));
#if DEBUG
                                    if (srcIdx < -1 || srcIdx >= mStack.Count)
                                        throw new NullReferenceException("Neo indirect reference target is invalid.");
#endif
                                    obj = srcIdx >= 0 ? mStack[srcIdx] : null;
                                }
                                else if (fieldIns != null)
                                {
                                    obj = fieldIns.ManagedObjects[ReferenceOffset(fieldIns.Type, dstIdx, fieldIns is ILTypeStaticInstance)];
                                }
                                else if ((owner = obj as NeoValueOwner) != null)
                                    obj = owner.References[ReferenceOffset(owner.Type, dstIdx)];
                                else if ((array = obj as Array) != null)
                                {
                                    obj = array.GetValue(dstIdx);
                                }
                                else
                                {
                                    obj = clrType.GetFieldValue(dstIdx, obj);
                                }
                                dstIdx = frameRefBase + ip->Operand;
                                mStack[dstIdx] = obj;
                                *(int*)(frameBase + ip->DstOffset) = obj != null ? dstIdx : -1;
                                break;
                            case OpCodeREnum.Stind_I1:
                                ResolveIndirectReceiver(
                                    frameBase + ip->DstOffset, mStack,
                                    out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                if (objIndex == -1)
                                    Unsafe.WriteUnaligned(
                                        ref ResolveNeoFrameTarget(stackBase, dstIdx),
                                        *(sbyte*)(frameBase + ip->SrcOffset));
                                else if (fieldIns != null || obj is NeoValueOwner)
                                    Unsafe.WriteUnaligned(
                                        ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx),
                                        *(sbyte*)(frameBase + ip->SrcOffset));
                                else if ((array = obj as Array) != null)
                                {
                                    if (ip->Operand4 == (int)TypeCode.SByte) ((sbyte[])array)[dstIdx] = *(sbyte*)(frameBase + ip->SrcOffset);
                                    else if (ip->Operand4 == (int)TypeCode.Byte) ((byte[])array)[dstIdx] = *(byte*)(frameBase + ip->SrcOffset);
                                    else if (ip->Operand4 == (int)TypeCode.Boolean) ((bool[])array)[dstIdx] = *(byte*)(frameBase + ip->SrcOffset) != 0;
                                    else StoreNeoArrayIndirect(array, dstIdx, code, frameBase + ip->SrcOffset, mStack);
                                }
                                else
                                {
                                    clrType.AssignFieldFromNeoFrame(dstIdx, ref obj, this, frameBase + ip->SrcOffset, mStack);
                                    CommitIndirectOwner(mStack, objIndex, obj);
                                }
                                break;
                            case OpCodeREnum.Stind_I2:
                                ResolveIndirectReceiver(
                                    frameBase + ip->DstOffset, mStack,
                                    out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                if (objIndex == -1)
                                    Unsafe.WriteUnaligned(
                                        ref ResolveNeoFrameTarget(stackBase, dstIdx),
                                        *(short*)(frameBase + ip->SrcOffset));
                                else if (fieldIns != null || obj is NeoValueOwner)
                                    Unsafe.WriteUnaligned(
                                        ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx),
                                        *(short*)(frameBase + ip->SrcOffset));
                                else if ((array = obj as Array) != null)
                                {
                                    if (ip->Operand4 == (int)TypeCode.Int16) ((short[])array)[dstIdx] = *(short*)(frameBase + ip->SrcOffset);
                                    else if (ip->Operand4 == (int)TypeCode.UInt16) ((ushort[])array)[dstIdx] = *(ushort*)(frameBase + ip->SrcOffset);
                                    else if (ip->Operand4 == (int)TypeCode.Char) ((char[])array)[dstIdx] = *(char*)(frameBase + ip->SrcOffset);
                                    else StoreNeoArrayIndirect(array, dstIdx, code, frameBase + ip->SrcOffset, mStack);
                                }
                                else
                                {
                                    clrType.AssignFieldFromNeoFrame(dstIdx, ref obj, this, frameBase + ip->SrcOffset, mStack);
                                    CommitIndirectOwner(mStack, objIndex, obj);
                                }
                                break;
                            case OpCodeREnum.Stind_I:
                            case OpCodeREnum.Stind_I4:
                                ResolveIndirectReceiver(
                                    frameBase + ip->DstOffset, mStack,
                                    out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                if (objIndex == -1)
                                    Unsafe.WriteUnaligned(
                                        ref ResolveNeoFrameTarget(stackBase, dstIdx),
                                        *(int*)(frameBase + ip->SrcOffset));
                                else if (fieldIns != null || obj is NeoValueOwner)
                                    Unsafe.WriteUnaligned(
                                        ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx),
                                        *(int*)(frameBase + ip->SrcOffset));
                                else if ((array = obj as Array) != null)
                                {
                                    if (ip->Operand4 == (int)TypeCode.Int32) ((int[])array)[dstIdx] = *(int*)(frameBase + ip->SrcOffset);
                                    else if (ip->Operand4 == (int)TypeCode.UInt32) ((uint[])array)[dstIdx] = *(uint*)(frameBase + ip->SrcOffset);
                                    else if (ip->Operand4 == NeoArrayKind.IntPtr) ((IntPtr[])array)[dstIdx] = IntPtr.Size == 8 ? new IntPtr(*(long*)(frameBase + ip->SrcOffset)) : new IntPtr(*(int*)(frameBase + ip->SrcOffset));
                                    else if (ip->Operand4 == NeoArrayKind.UIntPtr) ((UIntPtr[])array)[dstIdx] = IntPtr.Size == 8 ? new UIntPtr(*(ulong*)(frameBase + ip->SrcOffset)) : new UIntPtr(*(uint*)(frameBase + ip->SrcOffset));
                                    else StoreNeoArrayIndirect(array, dstIdx, code, frameBase + ip->SrcOffset, mStack);
                                }
                                else
                                {
                                    clrType.AssignFieldFromNeoFrame(dstIdx, ref obj, this, frameBase + ip->SrcOffset, mStack);
                                    CommitIndirectOwner(mStack, objIndex, obj);
                                }
                                break;
                            case OpCodeREnum.Stind_I8:
                                ResolveIndirectReceiver(
                                    frameBase + ip->DstOffset, mStack,
                                    out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                if (objIndex == -1)
                                    Unsafe.WriteUnaligned(
                                        ref ResolveNeoFrameTarget(stackBase, dstIdx),
                                        *(long*)(frameBase + ip->SrcOffset));
                                else if (fieldIns != null || obj is NeoValueOwner)
                                    Unsafe.WriteUnaligned(
                                        ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx),
                                        *(long*)(frameBase + ip->SrcOffset));
                                else if ((array = obj as Array) != null)
                                {
                                    if (ip->Operand4 == (int)TypeCode.Int64) ((long[])array)[dstIdx] = *(long*)(frameBase + ip->SrcOffset);
                                    else if (ip->Operand4 == (int)TypeCode.UInt64) ((ulong[])array)[dstIdx] = *(ulong*)(frameBase + ip->SrcOffset);
                                    else StoreNeoArrayIndirect(array, dstIdx, code, frameBase + ip->SrcOffset, mStack);
                                }
                                else
                                {
                                    clrType.AssignFieldFromNeoFrame(dstIdx, ref obj, this, frameBase + ip->SrcOffset, mStack);
                                    CommitIndirectOwner(mStack, objIndex, obj);
                                }
                                break;
                            case OpCodeREnum.Stind_R4:
                                ResolveIndirectReceiver(
                                    frameBase + ip->DstOffset, mStack,
                                    out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                if (objIndex == -1)
                                    Unsafe.WriteUnaligned(
                                        ref ResolveNeoFrameTarget(stackBase, dstIdx),
                                        *(float*)(frameBase + ip->SrcOffset));
                                else if (fieldIns != null || obj is NeoValueOwner)
                                    Unsafe.WriteUnaligned(
                                        ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx),
                                        *(float*)(frameBase + ip->SrcOffset));
                                else if ((array = obj as Array) != null)
                                {
                                    if (ip->Operand4 == (int)TypeCode.Single) ((float[])array)[dstIdx] = *(float*)(frameBase + ip->SrcOffset);
                                    else StoreNeoArrayIndirect(array, dstIdx, code, frameBase + ip->SrcOffset, mStack);
                                }
                                else
                                {
                                    clrType.AssignFieldFromNeoFrame(dstIdx, ref obj, this, frameBase + ip->SrcOffset, mStack);
                                    CommitIndirectOwner(mStack, objIndex, obj);
                                }
                                break;
                            case OpCodeREnum.Stind_R8:
                                ResolveIndirectReceiver(
                                    frameBase + ip->DstOffset, mStack,
                                    out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                if (objIndex == -1)
                                    Unsafe.WriteUnaligned(
                                        ref ResolveNeoFrameTarget(stackBase, dstIdx),
                                        *(double*)(frameBase + ip->SrcOffset));
                                else if (fieldIns != null || obj is NeoValueOwner)
                                    Unsafe.WriteUnaligned(
                                        ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx),
                                        *(double*)(frameBase + ip->SrcOffset));
                                else if ((array = obj as Array) != null)
                                {
                                    if (ip->Operand4 == (int)TypeCode.Double) ((double[])array)[dstIdx] = *(double*)(frameBase + ip->SrcOffset);
                                    else StoreNeoArrayIndirect(array, dstIdx, code, frameBase + ip->SrcOffset, mStack);
                                }
                                else
                                {
                                    clrType.AssignFieldFromNeoFrame(dstIdx, ref obj, this, frameBase + ip->SrcOffset, mStack);
                                    CommitIndirectOwner(mStack, objIndex, obj);
                                }
                                break;
                            case OpCodeREnum.Stind_Ref:
                                ResolveIndirectReceiver(
                                    frameBase + ip->DstOffset, mStack,
                                    out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                srcIdx = *(int*)(frameBase + ip->SrcOffset);
#if DEBUG
                                if (srcIdx < -1 || srcIdx >= mStack.Count)
                                    throw new NullReferenceException("Neo indirect reference value is invalid.");
#endif
                                if (objIndex == -1)
                                {
                                    targetRef = FrameReferenceIndex(dstIdx);
                                    mStack[targetRef] = srcIdx < 0 ? null : mStack[srcIdx];
                                    Unsafe.WriteUnaligned(ref ResolveNeoFrameTarget(stackBase, dstIdx), srcIdx < 0 ? -1 : targetRef);
                                }
                                else if (fieldIns != null)
                                {
                                    fieldIns.ManagedObjects[ReferenceOffset(fieldIns.Type, dstIdx, fieldIns is ILTypeStaticInstance)] = srcIdx < 0 ? null : mStack[srcIdx];
                                }
                                else if ((owner = obj as NeoValueOwner) != null)
                                {
                                    int root = ReferenceOffset(owner.Type, dstIdx);
                                    owner.References[root] = srcIdx < 0 ? null : mStack[srcIdx];
                                    Unsafe.WriteUnaligned(ref owner.Bytes[dstIdx], srcIdx < 0 ? -1 : root);
                                }
                                else if ((array = obj as Array) != null)
                                    StoreNeoArrayIndirect(array, dstIdx, code, frameBase + ip->SrcOffset, mStack);
                                else
                                {
                                    clrType.AssignFieldFromNeoFrame(dstIdx, ref obj, this, frameBase + ip->SrcOffset, mStack);
                                    CommitIndirectOwner(mStack, objIndex, obj);
                                }
                                break;
                            case OpCodeREnum.Newarr:
                                t = AppDomain.GetType(ip->Operand);
                                if (t == null)
                                    throw new TypeLoadException("Neo newarr element type could not be resolved.");
                                sz = *(int*)(frameBase + ip->SrcOffset);
                                if (sz < 0)
                                    throw new OverflowException();
                                ilType = t as ILType;
                                if (ilType != null && !ilType.IsArray)
                                {
                                    var elements = new ILTypeInstance[sz];
                                    if (ilType.IsValueType)
                                        for (int i = 0; i < sz; i++)
                                            elements[i] = ilType.Instantiate(true);
                                    array = elements;
                                }
                                else
                                    array = Array.CreateInstance(t.TypeForCLR, sz);
                                dstIdx = frameRefBase + ip->Operand3;
                                mStack[dstIdx] = array;
                                *(int*)(frameBase + ip->DstOffset) = dstIdx;
                                break;
                            case OpCodeREnum.Ldlen:
                                array = GetNeoArray(mStack, *(int*)(frameBase + ip->SrcOffset));
                                *(int*)(frameBase + ip->DstOffset) = array.Length;
                                break;
                            case OpCodeREnum.Ldelem_I1:
                                objIndex = *(int*)(frameBase + ip->SrcOffset);
                                if (objIndex < 0) throw new NullReferenceException();
                                sz = *(int*)(frameBase + ip->OperandOffset);
                                if (ip->Operand4 == (int)TypeCode.SByte)
                                    *(int*)(frameBase + ip->DstOffset) = ((sbyte[])mStack[objIndex])[sz];
                                else LoadNeoTypedArraySlow(mStack, objIndex, sz, code, frameBase + ip->DstOffset);
                                break;
                            case OpCodeREnum.Ldelem_U1:
                                objIndex = *(int*)(frameBase + ip->SrcOffset);
                                if (objIndex < 0) throw new NullReferenceException();
                                sz = *(int*)(frameBase + ip->OperandOffset);
                                if (ip->Operand4 == (int)TypeCode.Byte)
                                    *(int*)(frameBase + ip->DstOffset) = ((byte[])mStack[objIndex])[sz];
                                else if (ip->Operand4 == (int)TypeCode.Boolean)
                                    *(int*)(frameBase + ip->DstOffset) = ((bool[])mStack[objIndex])[sz] ? 1 : 0;
                                else LoadNeoTypedArraySlow(mStack, objIndex, sz, code, frameBase + ip->DstOffset);
                                break;
                            case OpCodeREnum.Ldelem_I2:
                                objIndex = *(int*)(frameBase + ip->SrcOffset);
                                if (objIndex < 0) throw new NullReferenceException();
                                sz = *(int*)(frameBase + ip->OperandOffset);
                                if (ip->Operand4 == (int)TypeCode.Int16)
                                    *(int*)(frameBase + ip->DstOffset) = ((short[])mStack[objIndex])[sz];
                                else LoadNeoTypedArraySlow(mStack, objIndex, sz, code, frameBase + ip->DstOffset);
                                break;
                            case OpCodeREnum.Ldelem_U2:
                                objIndex = *(int*)(frameBase + ip->SrcOffset);
                                if (objIndex < 0) throw new NullReferenceException();
                                sz = *(int*)(frameBase + ip->OperandOffset);
                                if (ip->Operand4 == (int)TypeCode.UInt16)
                                    *(int*)(frameBase + ip->DstOffset) = ((ushort[])mStack[objIndex])[sz];
                                else if (ip->Operand4 == (int)TypeCode.Char)
                                    *(int*)(frameBase + ip->DstOffset) = ((char[])mStack[objIndex])[sz];
                                else LoadNeoTypedArraySlow(mStack, objIndex, sz, code, frameBase + ip->DstOffset);
                                break;
                            case OpCodeREnum.Ldelem_I4:
                                objIndex = *(int*)(frameBase + ip->SrcOffset);
                                if (objIndex < 0) throw new NullReferenceException();
                                sz = *(int*)(frameBase + ip->OperandOffset);
                                if (ip->Operand4 == (int)TypeCode.Int32)
                                    *(int*)(frameBase + ip->DstOffset) = ((int[])mStack[objIndex])[sz];
                                else LoadNeoTypedArraySlow(mStack, objIndex, sz, code, frameBase + ip->DstOffset);
                                break;
                            case OpCodeREnum.Ldelem_U4:
                                objIndex = *(int*)(frameBase + ip->SrcOffset);
                                if (objIndex < 0) throw new NullReferenceException();
                                sz = *(int*)(frameBase + ip->OperandOffset);
                                if (ip->Operand4 == (int)TypeCode.UInt32)
                                    *(uint*)(frameBase + ip->DstOffset) = ((uint[])mStack[objIndex])[sz];
                                else LoadNeoTypedArraySlow(mStack, objIndex, sz, code, frameBase + ip->DstOffset);
                                break;
                            case OpCodeREnum.Ldelem_I8:
                                objIndex = *(int*)(frameBase + ip->SrcOffset);
                                if (objIndex < 0) throw new NullReferenceException();
                                sz = *(int*)(frameBase + ip->OperandOffset);
                                if (ip->Operand4 == (int)TypeCode.Int64)
                                    *(long*)(frameBase + ip->DstOffset) = ((long[])mStack[objIndex])[sz];
                                else if (ip->Operand4 == (int)TypeCode.UInt64)
                                    *(ulong*)(frameBase + ip->DstOffset) = ((ulong[])mStack[objIndex])[sz];
                                else LoadNeoTypedArraySlow(mStack, objIndex, sz, code, frameBase + ip->DstOffset);
                                break;
                            case OpCodeREnum.Ldelem_I:
                                objIndex = *(int*)(frameBase + ip->SrcOffset);
                                if (objIndex < 0) throw new NullReferenceException();
                                sz = *(int*)(frameBase + ip->OperandOffset);
                                if (ip->Operand4 == NeoArrayKind.IntPtr)
                                {
                                    if (IntPtr.Size == 8)
                                        *(long*)(frameBase + ip->DstOffset) = ((IntPtr[])mStack[objIndex])[sz].ToInt64();
                                    else
                                        *(int*)(frameBase + ip->DstOffset) = ((IntPtr[])mStack[objIndex])[sz].ToInt32();
                                }
                                else if (ip->Operand4 == NeoArrayKind.UIntPtr)
                                {
                                    if (IntPtr.Size == 8)
                                        *(ulong*)(frameBase + ip->DstOffset) = ((UIntPtr[])mStack[objIndex])[sz].ToUInt64();
                                    else
                                        *(uint*)(frameBase + ip->DstOffset) = ((UIntPtr[])mStack[objIndex])[sz].ToUInt32();
                                }
                                else LoadNeoTypedArraySlow(mStack, objIndex, sz, code, frameBase + ip->DstOffset);
                                break;
                            case OpCodeREnum.Ldelem_R4:
                                objIndex = *(int*)(frameBase + ip->SrcOffset);
                                if (objIndex < 0) throw new NullReferenceException();
                                sz = *(int*)(frameBase + ip->OperandOffset);
                                if (ip->Operand4 == (int)TypeCode.Single)
                                    *(float*)(frameBase + ip->DstOffset) = ((float[])mStack[objIndex])[sz];
                                else LoadNeoTypedArraySlow(mStack, objIndex, sz, code, frameBase + ip->DstOffset);
                                break;
                            case OpCodeREnum.Ldelem_R8:
                                objIndex = *(int*)(frameBase + ip->SrcOffset);
                                if (objIndex < 0) throw new NullReferenceException();
                                sz = *(int*)(frameBase + ip->OperandOffset);
                                if (ip->Operand4 == (int)TypeCode.Double)
                                    *(double*)(frameBase + ip->DstOffset) = ((double[])mStack[objIndex])[sz];
                                else LoadNeoTypedArraySlow(mStack, objIndex, sz, code, frameBase + ip->DstOffset);
                                break;
                            case OpCodeREnum.Ldelema:
                                objIndex = *(int*)(frameBase + ip->SrcOffset);
                                array = GetNeoArray(mStack, objIndex);
                                sz = *(int*)(frameBase + ip->OperandOffset);
                                CheckNeoArrayIndex(array, sz);
                                t = nf.NeoValueLayouts[ip->Operand2].Type;
                                dstIdx = frameRefBase + ip->Operand3;
                                if (t is ILType { IsValueType: true })
                                {
                                    // A struct element owns stable storage even across whole-element assignments.
                                    mStack[dstIdx] = ((ILTypeInstance[])array)[sz];
                                    sz = 0;
                                }
                                else
                                {
                                    if (!(array is ILTypeInstance[]) && array.GetType().GetElementType() != t.TypeForCLR)
                                        throw new ArrayTypeMismatchException();
                                    mStack[dstIdx] = array;
                                }
                                *(int*)(frameBase + ip->DstOffset) = dstIdx;
                                *(int*)(frameBase + ip->DstOffset + 4) = sz;
                                break;
                            case OpCodeREnum.Ldelem_Ref:
                                objIndex = *(int*)(frameBase + ip->SrcOffset);
                                if (objIndex < 0) throw new NullReferenceException();
                                sz = *(int*)(frameBase + ip->OperandOffset);
                                otherObject = ((object[])mStack[objIndex])[sz];
                                dstIdx = frameRefBase + ip->Operand3;
                                WriteNeoCLRReference(frameBase + ip->DstOffset, mStack, dstIdx, otherObject);
                                break;
                            case OpCodeREnum.Ldelem_Any:
                                objIndex = *(int*)(frameBase + ip->SrcOffset);
                                array = GetNeoArray(mStack, objIndex);
                                sz = *(int*)(frameBase + ip->OperandOffset);
                                CheckNeoArrayIndex(array, sz);
                                otherObject = array.GetValue(sz);
                                var loadLayout = nf.NeoValueLayouts[ip->Operand2];
                                t = loadLayout.Type;
                                if (t is ILType { IsValueType: true })
                                {
                                    ins = (ILTypeInstance)otherObject;
                                    fixed (byte* bytes = ins.Primitives)
                                        CopyNeoValue(loadLayout, bytes, ins.ManagedObjects, 0,
                                            frameBase + ip->DstOffset, mStack, frameRefBase + ip->Operand3);
                                }
                                else if (!t.IsValueType)
                                {
                                    dstIdx = frameRefBase + ip->Operand3;
                                    mStack[dstIdx] = otherObject;
                                    *(int*)(frameBase + ip->DstOffset) = otherObject == null ? -1 : dstIdx;
                                }
                                else if (t.IsEnum)
                                    WriteNeoPrimitive(frameBase + ip->DstOffset, t, otherObject);
                                else if (t is CLRType inlineType && inlineType.IsValueType && !inlineType.IsPrimitive &&
                                         inlineType.StructStorage == StructStorage.Inline)
                                    CopyBoxedClrObjectToFrame(otherObject, inlineType,
                                        frameBase + ip->DstOffset, mStack, frameRefBase + ip->Operand3);
                                else if (t is CLRType boxedType && boxedType.IsValueType && !boxedType.IsPrimitive)
                                {
                                    dstIdx = frameRefBase + ip->Operand3;
                                    mStack[dstIdx] = otherObject;
                                    *(int*)(frameBase + ip->DstOffset) = dstIdx;
                                }
                                else
                                    WriteNeoPrimitive(frameBase + ip->DstOffset, t, otherObject);
                                break;
                            case OpCodeREnum.Stelem_I1:
                                objIndex = *(int*)(frameBase + ip->DstOffset);
                                if (objIndex < 0) throw new NullReferenceException();
                                sz = *(int*)(frameBase + ip->SrcOffset);
                                if (ip->Operand4 == (int)TypeCode.SByte)
                                    ((sbyte[])mStack[objIndex])[sz] = (sbyte)*(int*)(frameBase + ip->OperandOffset);
                                else if (ip->Operand4 == (int)TypeCode.Byte)
                                    ((byte[])mStack[objIndex])[sz] = (byte)*(int*)(frameBase + ip->OperandOffset);
                                else if (ip->Operand4 == (int)TypeCode.Boolean)
                                    ((bool[])mStack[objIndex])[sz] = *(int*)(frameBase + ip->OperandOffset) != 0;
                                else StoreNeoTypedArraySlow(mStack, objIndex, sz, frameBase, ip, frameRefBase);
                                break;
                            case OpCodeREnum.Stelem_I2:
                                objIndex = *(int*)(frameBase + ip->DstOffset);
                                if (objIndex < 0) throw new NullReferenceException();
                                sz = *(int*)(frameBase + ip->SrcOffset);
                                if (ip->Operand4 == (int)TypeCode.Int16)
                                    ((short[])mStack[objIndex])[sz] = (short)*(int*)(frameBase + ip->OperandOffset);
                                else if (ip->Operand4 == (int)TypeCode.UInt16)
                                    ((ushort[])mStack[objIndex])[sz] = (ushort)*(int*)(frameBase + ip->OperandOffset);
                                else if (ip->Operand4 == (int)TypeCode.Char)
                                    ((char[])mStack[objIndex])[sz] = (char)*(int*)(frameBase + ip->OperandOffset);
                                else StoreNeoTypedArraySlow(mStack, objIndex, sz, frameBase, ip, frameRefBase);
                                break;
                            case OpCodeREnum.Stelem_I4:
                                objIndex = *(int*)(frameBase + ip->DstOffset);
                                if (objIndex < 0) throw new NullReferenceException();
                                sz = *(int*)(frameBase + ip->SrcOffset);
                                if (ip->Operand4 == (int)TypeCode.Int32)
                                    ((int[])mStack[objIndex])[sz] = *(int*)(frameBase + ip->OperandOffset);
                                else if (ip->Operand4 == (int)TypeCode.UInt32)
                                    ((uint[])mStack[objIndex])[sz] = *(uint*)(frameBase + ip->OperandOffset);
                                else StoreNeoTypedArraySlow(mStack, objIndex, sz, frameBase, ip, frameRefBase);
                                break;
                            case OpCodeREnum.Stelem_I8:
                                objIndex = *(int*)(frameBase + ip->DstOffset);
                                if (objIndex < 0) throw new NullReferenceException();
                                sz = *(int*)(frameBase + ip->SrcOffset);
                                if (ip->Operand4 == (int)TypeCode.Int64)
                                    ((long[])mStack[objIndex])[sz] = *(long*)(frameBase + ip->OperandOffset);
                                else if (ip->Operand4 == (int)TypeCode.UInt64)
                                    ((ulong[])mStack[objIndex])[sz] = *(ulong*)(frameBase + ip->OperandOffset);
                                else StoreNeoTypedArraySlow(mStack, objIndex, sz, frameBase, ip, frameRefBase);
                                break;
                            case OpCodeREnum.Stelem_I:
                                objIndex = *(int*)(frameBase + ip->DstOffset);
                                if (objIndex < 0) throw new NullReferenceException();
                                sz = *(int*)(frameBase + ip->SrcOffset);
                                if (ip->Operand4 == NeoArrayKind.IntPtr)
                                    ((IntPtr[])mStack[objIndex])[sz] = IntPtr.Size == 8 ? new IntPtr(*(long*)(frameBase + ip->OperandOffset)) : new IntPtr(*(int*)(frameBase + ip->OperandOffset));
                                else if (ip->Operand4 == NeoArrayKind.UIntPtr)
                                    ((UIntPtr[])mStack[objIndex])[sz] = IntPtr.Size == 8 ? new UIntPtr(*(ulong*)(frameBase + ip->OperandOffset)) : new UIntPtr(*(uint*)(frameBase + ip->OperandOffset));
                                else StoreNeoTypedArraySlow(mStack, objIndex, sz, frameBase, ip, frameRefBase);
                                break;
                            case OpCodeREnum.Stelem_R4:
                                objIndex = *(int*)(frameBase + ip->DstOffset);
                                if (objIndex < 0) throw new NullReferenceException();
                                sz = *(int*)(frameBase + ip->SrcOffset);
                                if (ip->Operand4 == (int)TypeCode.Single)
                                    ((float[])mStack[objIndex])[sz] = *(float*)(frameBase + ip->OperandOffset);
                                else StoreNeoTypedArraySlow(mStack, objIndex, sz, frameBase, ip, frameRefBase);
                                break;
                            case OpCodeREnum.Stelem_R8:
                                objIndex = *(int*)(frameBase + ip->DstOffset);
                                if (objIndex < 0) throw new NullReferenceException();
                                sz = *(int*)(frameBase + ip->SrcOffset);
                                if (ip->Operand4 == (int)TypeCode.Double)
                                    ((double[])mStack[objIndex])[sz] = *(double*)(frameBase + ip->OperandOffset);
                                else StoreNeoTypedArraySlow(mStack, objIndex, sz, frameBase, ip, frameRefBase);
                                break;
                            case OpCodeREnum.Stelem_Ref:
                                objIndex = *(int*)(frameBase + ip->DstOffset);
                                if (objIndex < 0) throw new NullReferenceException();
                                sz = *(int*)(frameBase + ip->SrcOffset);
                                srcIdx = *(int*)(frameBase + ip->OperandOffset);
                                if (srcIdx >= mStack.Count)
                                    throw new InvalidProgramException(string.Format(
                                        "Neo stelem.ref source index {0} exceeds mStack count {1}.",
                                        srcIdx, mStack.Count));
                                otherObject = srcIdx < 0 ? null : mStack[srcIdx];
                                ((object[])mStack[objIndex])[sz] = otherObject;
                                break;
                            case OpCodeREnum.Stelem_Any:
                                array = GetNeoArray(mStack, *(int*)(frameBase + ip->DstOffset));
                                sz = *(int*)(frameBase + ip->SrcOffset);
                                CheckNeoArrayIndex(array, sz);
                                var storeLayout = nf.NeoValueLayouts[ip->Operand2];
                                t = storeLayout.Type;
                                if (t is ILType { IsValueType: true })
                                {
                                    ins = ((ILTypeInstance[])array)[sz];
                                    fixed (byte* bytes = ins.Primitives)
                                        CopyNeoValue(storeLayout, frameBase + ip->OperandOffset, mStack,
                                            frameRefBase + ip->Operand3, bytes, ins.ManagedObjects, 0);
                                }
                                else if (!t.IsValueType)
                                {
                                    srcIdx = *(int*)(frameBase + ip->OperandOffset);
                                    if (srcIdx >= mStack.Count)
                                        throw new InvalidProgramException(string.Format(
                                            "Neo stelem.ref source index {0} exceeds mStack count {1}.", srcIdx, mStack.Count));
                                    otherObject = srcIdx < 0 ? null : mStack[srcIdx];
                                    ((object[])array)[sz] = otherObject;
                                }
                                else if (t.IsEnum)
                                    array.SetValue(ReadNeoPrimitive(frameBase + ip->OperandOffset, t), sz);
                                else if (t is CLRType clrElement && clrElement.IsValueType &&
                                         !clrElement.IsPrimitive && clrElement.StructStorage == StructStorage.Inline)
                                {
                                    otherObject = Activator.CreateInstance(t.TypeForCLR);
                                    CopyFrameToBoxedClrObject(otherObject, clrElement,
                                        frameBase + ip->OperandOffset, mStack, frameRefBase + ip->Operand3);
                                    array.SetValue(otherObject, sz);
                                }
                                else if (t is CLRType boxedElement && boxedElement.IsValueType && !boxedElement.IsPrimitive)
                                {
                                    srcIdx = *(int*)(frameBase + ip->OperandOffset);
                                    array.SetValue(srcIdx < 0 ? null : mStack[srcIdx], sz);
                                }
                                else
                                    array.SetValue(ReadNeoPrimitive(frameBase + ip->OperandOffset, t), sz);
                                break;
                            case OpCodeREnum.Ldc_I4_M1:
                                *(int*)(frameBase + ip->DstOffset) = -1;
                                break;
                            case OpCodeREnum.Ldc_I4_0:
                                *(int*)(frameBase + ip->DstOffset) = 0;
                                break;
                            case OpCodeREnum.Ldc_I4_1:
                                *(int*)(frameBase + ip->DstOffset) = 1;
                                break;
                            case OpCodeREnum.Ldc_I4_2:
                                *(int*)(frameBase + ip->DstOffset) = 2;
                                break;
                            case OpCodeREnum.Ldc_I4_3:
                                *(int*)(frameBase + ip->DstOffset) = 3;
                                break;
                            case OpCodeREnum.Ldc_I4_4:
                                *(int*)(frameBase + ip->DstOffset) = 4;
                                break;
                            case OpCodeREnum.Ldc_I4_5:
                                *(int*)(frameBase + ip->DstOffset) = 5;
                                break;
                            case OpCodeREnum.Ldc_I4_6:
                                *(int*)(frameBase + ip->DstOffset) = 6;
                                break;
                            case OpCodeREnum.Ldc_I4_7:
                                *(int*)(frameBase + ip->DstOffset) = 7;
                                break;
                            case OpCodeREnum.Ldc_I4_8:
                                *(int*)(frameBase + ip->DstOffset) = 8;
                                break;
                            case OpCodeREnum.Ldc_I4:
                            case OpCodeREnum.Ldc_I4_S:
                                *(int*)(frameBase + ip->DstOffset) = ip->Operand;
                                break;
                            case OpCodeREnum.Ldc_I8:
                                *(long*)(frameBase + ip->DstOffset) = ip->OperandLong;
                                break;
                            case OpCodeREnum.Ldc_R4:
                                *(float*)(frameBase + ip->DstOffset) = ip->OperandFloat;
                                break;
                            case OpCodeREnum.Ldc_R8:
                                *(double*)(frameBase + ip->DstOffset) = ip->OperandDouble;
                                break;
                            case OpCodeREnum.Ldnull:
                                *(int*)(frameBase + ip->DstOffset) = -1;
                                break;
                            case OpCodeREnum.Ldstr:
                                dstIdx = frameRefBase + ip->Operand;
                                mStack[dstIdx] = AppDomain.GetString(ip->OperandLong);
                                *(int*)(frameBase + ip->DstOffset) = dstIdx;
                                break;
                            case OpCodeREnum.Ldtoken:
                                object token;
                                var fieldType = ip->Operand == 0 ? AppDomain.GetType(ip->Operand4) as ILType : null;
                                if (fieldType != null &&
                                    fieldType.StaticFieldDefinitions[ip->Operand2].InitialValue.Length != 0)
                                    token = fieldType.StaticFieldDefinitions[ip->Operand2];
                                else if (ip->Operand == 1)
                                    token = AppDomain.GetType(ip->Operand2).ReflectionType;
                                else if (ip->Operand == 2)
                                    token = methods[ip->Operand2] switch
                                    {
                                        ILMethod il => il.IsConstructor ? (System.Reflection.MethodBase)il.ReflectionConstructorInfo : il.ReflectionMethodInfo,
                                        CLRMethod clr => clr.IsConstructor ? (System.Reflection.MethodBase)clr.ConstructorInfo : clr.MethodInfo,
                                        _ => throw new MissingMethodException()
                                    };
                                else
                                    throw new NotSupportedException($"Unsupported Neo ldtoken kind {ip->Operand} for token {ip->Operand2}.");
                                CommitNeoReferenceResult(frameBase + ip->DstOffset, mStack, frameRefBase + ip->Operand3,
                                    token);
                                break;
                            case OpCodeREnum.Ldftn:
                            case OpCodeREnum.Ldvirtftn:
                                var function = methods[ip->Operand2] ?? throw new MissingMethodException();
                                if (code == OpCodeREnum.Ldvirtftn)
                                {
                                    int receiver = *(int*)(frameBase + ip->SrcOffset);
                                    object instance = receiver < 0 ? null : mStack[receiver];
                                    if (instance == null)
                                        throw new NullReferenceException();
                                    if (instance is CrossBindingAdaptorType crossBinding)
                                        instance = crossBinding.ILInstance;
                                    if (instance is ILTypeInstance ilInstance)
                                        function = ilInstance.Type.GetDelegateVirtualMethod(function) ?? throw new MissingMethodException();
                                }
                                CommitNeoReferenceResult(frameBase + ip->DstOffset, mStack, frameRefBase + ip->Operand3, function);
                                break;
                            case OpCodeREnum.Move_Value:
                                CopyNeoValue(nf.NeoValueLayouts[ip->Operand2], frameBase + ip->SrcOffset,
                                    mStack, frameRefBase + ip->Operand4, frameBase + ip->DstOffset,
                                    mStack, frameRefBase + ip->Operand3);
                                break;
                            case OpCodeREnum.Move:
                            {
                                // Constant-width copies become a load/store even on runtimes
                                // that lower variable-sized cpblk to a helper call.
                                byte* to = frameBase + ip->DstOffset;
                                byte* from = frameBase + ip->SrcOffset;
                                int width = ip->Operand2;
                                if (width == 4) Unsafe.CopyBlockUnaligned(to, from, 4);
                                else if (width == 8) Unsafe.CopyBlockUnaligned(to, from, 8);
                                else if (width == 2) Unsafe.CopyBlockUnaligned(to, from, 2);
                                else if (width == 1) *to = *from;
                                else Unsafe.CopyBlockUnaligned(to, from, (uint)width);
                                refCnt = ip->Operand;
                                if (refCnt > 0)
                                {
                                    dstRefOffset = ip->Operand3;
                                    dstIdx = frameRefBase + dstRefOffset;
                                    if (ip->Operand4 < 0)
                                    {
                                        srcIdx = *(int*)(frameBase + ip->SrcOffset);
                                        if (srcIdx >= 0)
                                        {
                                            mStack[dstIdx] = mStack[srcIdx];
                                            *(int*)(frameBase + ip->DstOffset) = dstIdx;
                                        }
                                        else
                                        {
                                            mStack[dstIdx] = null;
                                            *(int*)(frameBase + ip->DstOffset) = -1;
                                        }
                                    }
                                    else
                                    {
                                        srcRefOffset = ip->Operand4;
                                        srcIdx = frameRefBase + srcRefOffset;
                                        for (dstRefOffset = 0; dstRefOffset < refCnt; dstRefOffset++)
                                            mStack[dstIdx + dstRefOffset] = mStack[srcIdx + dstRefOffset];
                                    }
                                }
                                break;
                            }
                            case OpCodeREnum.Add:
                                *(int*)(frameBase + ip->DstOffset) = *(int*)(frameBase + ip->SrcOffset) + *(int*)(frameBase + ip->OperandOffset);
                                break;
                            case OpCodeREnum.Sub:
                                *(int*)(frameBase + ip->DstOffset) = *(int*)(frameBase + ip->SrcOffset) - *(int*)(frameBase + ip->OperandOffset);
                                break;
                            case OpCodeREnum.Mul:
                                *(int*)(frameBase + ip->DstOffset) = *(int*)(frameBase + ip->SrcOffset) * *(int*)(frameBase + ip->OperandOffset);
                                break;
                            case OpCodeREnum.Div:
                                *(int*)(frameBase + ip->DstOffset) = *(int*)(frameBase + ip->SrcOffset) / *(int*)(frameBase + ip->OperandOffset);
                                break;
                            case OpCodeREnum.Div_Un:
                                *(int*)(frameBase + ip->DstOffset) = (int)(*(uint*)(frameBase + ip->SrcOffset) / *(uint*)(frameBase + ip->OperandOffset));
                                break;
                            case OpCodeREnum.Rem:
                                *(int*)(frameBase + ip->DstOffset) = *(int*)(frameBase + ip->SrcOffset) % *(int*)(frameBase + ip->OperandOffset);
                                break;
                            case OpCodeREnum.Rem_Un:
                                *(int*)(frameBase + ip->DstOffset) = (int)(*(uint*)(frameBase + ip->SrcOffset) % *(uint*)(frameBase + ip->OperandOffset));
                                break;
                            case OpCodeREnum.And:
                                *(int*)(frameBase + ip->DstOffset) = *(int*)(frameBase + ip->SrcOffset) & *(int*)(frameBase + ip->OperandOffset);
                                break;
                            case OpCodeREnum.Or:
                                *(int*)(frameBase + ip->DstOffset) = *(int*)(frameBase + ip->SrcOffset) | *(int*)(frameBase + ip->OperandOffset);
                                break;
                            case OpCodeREnum.Xor:
                                *(int*)(frameBase + ip->DstOffset) = *(int*)(frameBase + ip->SrcOffset) ^ *(int*)(frameBase + ip->OperandOffset);
                                break;
                            case OpCodeREnum.Shl:
                                *(int*)(frameBase + ip->DstOffset) = *(int*)(frameBase + ip->SrcOffset) << *(int*)(frameBase + ip->OperandOffset);
                                break;
                            case OpCodeREnum.Shr:
                                *(int*)(frameBase + ip->DstOffset) = *(int*)(frameBase + ip->SrcOffset) >> *(int*)(frameBase + ip->OperandOffset);
                                break;
                            case OpCodeREnum.Shr_Un:
                                *(int*)(frameBase + ip->DstOffset) = (int)(*(uint*)(frameBase + ip->SrcOffset) >> *(int*)(frameBase + ip->OperandOffset));
                                break;
                            case OpCodeREnum.Neg:
                                *(int*)(frameBase + ip->DstOffset) = -*(int*)(frameBase + ip->SrcOffset);
                                break;
                            case OpCodeREnum.Not:
                                *(int*)(frameBase + ip->DstOffset) = ~*(int*)(frameBase + ip->SrcOffset);
                                break;
                            case OpCodeREnum.Add_I8:
                                *(long*)(frameBase + ip->DstOffset) = *(long*)(frameBase + ip->SrcOffset) + *(long*)(frameBase + ip->OperandOffset);
                                break;
                            case OpCodeREnum.Sub_I8:
                                *(long*)(frameBase + ip->DstOffset) = *(long*)(frameBase + ip->SrcOffset) - *(long*)(frameBase + ip->OperandOffset);
                                break;
                            case OpCodeREnum.Mul_I8:
                                *(long*)(frameBase + ip->DstOffset) = *(long*)(frameBase + ip->SrcOffset) * *(long*)(frameBase + ip->OperandOffset);
                                break;
                            case OpCodeREnum.Div_I8:
                                *(long*)(frameBase + ip->DstOffset) = *(long*)(frameBase + ip->SrcOffset) / *(long*)(frameBase + ip->OperandOffset);
                                break;
                            case OpCodeREnum.Div_Un_I8:
                                *(long*)(frameBase + ip->DstOffset) = (long)(*(ulong*)(frameBase + ip->SrcOffset) / *(ulong*)(frameBase + ip->OperandOffset));
                                break;
                            case OpCodeREnum.Rem_I8:
                                *(long*)(frameBase + ip->DstOffset) = *(long*)(frameBase + ip->SrcOffset) % *(long*)(frameBase + ip->OperandOffset);
                                break;
                            case OpCodeREnum.Rem_Un_I8:
                                *(long*)(frameBase + ip->DstOffset) = (long)(*(ulong*)(frameBase + ip->SrcOffset) % *(ulong*)(frameBase + ip->OperandOffset));
                                break;
                            case OpCodeREnum.And_I8:
                                *(long*)(frameBase + ip->DstOffset) = *(long*)(frameBase + ip->SrcOffset) & *(long*)(frameBase + ip->OperandOffset);
                                break;
                            case OpCodeREnum.Or_I8:
                                *(long*)(frameBase + ip->DstOffset) = *(long*)(frameBase + ip->SrcOffset) | *(long*)(frameBase + ip->OperandOffset);
                                break;
                            case OpCodeREnum.Xor_I8:
                                *(long*)(frameBase + ip->DstOffset) = *(long*)(frameBase + ip->SrcOffset) ^ *(long*)(frameBase + ip->OperandOffset);
                                break;
                            case OpCodeREnum.Shl_I8:
                                *(long*)(frameBase + ip->DstOffset) = *(long*)(frameBase + ip->SrcOffset) << *(int*)(frameBase + ip->OperandOffset);
                                break;
                            case OpCodeREnum.Shr_I8:
                                *(long*)(frameBase + ip->DstOffset) = *(long*)(frameBase + ip->SrcOffset) >> *(int*)(frameBase + ip->OperandOffset);
                                break;
                            case OpCodeREnum.Shr_Un_I8:
                                *(long*)(frameBase + ip->DstOffset) = (long)(*(ulong*)(frameBase + ip->SrcOffset) >> *(int*)(frameBase + ip->OperandOffset));
                                break;
                            case OpCodeREnum.Neg_I8:
                                *(long*)(frameBase + ip->DstOffset) = -*(long*)(frameBase + ip->SrcOffset);
                                break;
                            case OpCodeREnum.Not_I8:
                                *(long*)(frameBase + ip->DstOffset) = ~*(long*)(frameBase + ip->SrcOffset);
                                break;
                            case OpCodeREnum.Add_R4:
                                *(float*)(frameBase + ip->DstOffset) = *(float*)(frameBase + ip->SrcOffset) + *(float*)(frameBase + ip->OperandOffset);
                                break;
                            case OpCodeREnum.Sub_R4:
                                *(float*)(frameBase + ip->DstOffset) = *(float*)(frameBase + ip->SrcOffset) - *(float*)(frameBase + ip->OperandOffset);
                                break;
                            case OpCodeREnum.Mul_R4:
                                *(float*)(frameBase + ip->DstOffset) = *(float*)(frameBase + ip->SrcOffset) * *(float*)(frameBase + ip->OperandOffset);
                                break;
                            case OpCodeREnum.Div_R4:
                                *(float*)(frameBase + ip->DstOffset) = *(float*)(frameBase + ip->SrcOffset) / *(float*)(frameBase + ip->OperandOffset);
                                break;
                            case OpCodeREnum.Rem_R4:
                                *(float*)(frameBase + ip->DstOffset) = *(float*)(frameBase + ip->SrcOffset) % *(float*)(frameBase + ip->OperandOffset);
                                break;
                            case OpCodeREnum.Neg_R4:
                                *(float*)(frameBase + ip->DstOffset) = -*(float*)(frameBase + ip->SrcOffset);
                                break;
                            case OpCodeREnum.Add_R8:
                                *(double*)(frameBase + ip->DstOffset) = *(double*)(frameBase + ip->SrcOffset) + *(double*)(frameBase + ip->OperandOffset);
                                break;
                            case OpCodeREnum.Sub_R8:
                                *(double*)(frameBase + ip->DstOffset) = *(double*)(frameBase + ip->SrcOffset) - *(double*)(frameBase + ip->OperandOffset);
                                break;
                            case OpCodeREnum.Mul_R8:
                                *(double*)(frameBase + ip->DstOffset) = *(double*)(frameBase + ip->SrcOffset) * *(double*)(frameBase + ip->OperandOffset);
                                break;
                            case OpCodeREnum.Div_R8:
                                *(double*)(frameBase + ip->DstOffset) = *(double*)(frameBase + ip->SrcOffset) / *(double*)(frameBase + ip->OperandOffset);
                                break;
                            case OpCodeREnum.Rem_R8:
                                *(double*)(frameBase + ip->DstOffset) = *(double*)(frameBase + ip->SrcOffset) % *(double*)(frameBase + ip->OperandOffset);
                                break;
                            case OpCodeREnum.Neg_R8:
                                *(double*)(frameBase + ip->DstOffset) = -*(double*)(frameBase + ip->SrcOffset);
                                break;
                            case OpCodeREnum.Ceq:
                                *(int*)(frameBase + ip->DstOffset) = *(int*)(frameBase + ip->SrcOffset) == *(int*)(frameBase + ip->OperandOffset) ? 1 : 0;
                                break;
                            case OpCodeREnum.Cgt:
                                *(int*)(frameBase + ip->DstOffset) = *(int*)(frameBase + ip->SrcOffset) > *(int*)(frameBase + ip->OperandOffset) ? 1 : 0;
                                break;
                            case OpCodeREnum.Cgt_Un:
                                *(int*)(frameBase + ip->DstOffset) = *(uint*)(frameBase + ip->SrcOffset) > *(uint*)(frameBase + ip->OperandOffset) ? 1 : 0;
                                break;
                            case OpCodeREnum.Ceq_Ref:
                                srcIdx = *(int*)(frameBase + ip->SrcOffset);
                                dstIdx = *(int*)(frameBase + ip->OperandOffset);
                                obj = srcIdx >= 0 ? mStack[srcIdx] : null;
                                otherObject = dstIdx >= 0 ? mStack[dstIdx] : null;
                                *(int*)(frameBase + ip->DstOffset) = ReferenceEquals(obj, otherObject) ? 1 : 0;
                                break;
                            case OpCodeREnum.Cgt_Un_Ref:
                                srcIdx = *(int*)(frameBase + ip->SrcOffset);
                                dstIdx = *(int*)(frameBase + ip->OperandOffset);
                                obj = srcIdx >= 0 ? mStack[srcIdx] : null;
                                otherObject = dstIdx >= 0 ? mStack[dstIdx] : null;
                                *(int*)(frameBase + ip->DstOffset) = !ReferenceEquals(obj, otherObject) ? 1 : 0;
                                break;
                            case OpCodeREnum.Clt:
                                *(int*)(frameBase + ip->DstOffset) = *(int*)(frameBase + ip->SrcOffset) < *(int*)(frameBase + ip->OperandOffset) ? 1 : 0;
                                break;
                            case OpCodeREnum.Clt_Un:
                                *(int*)(frameBase + ip->DstOffset) = *(uint*)(frameBase + ip->SrcOffset) < *(uint*)(frameBase + ip->OperandOffset) ? 1 : 0;
                                break;
                            case OpCodeREnum.Ceq_I8:
                                *(int*)(frameBase + ip->DstOffset) = *(long*)(frameBase + ip->SrcOffset) == *(long*)(frameBase + ip->OperandOffset) ? 1 : 0;
                                break;
                            case OpCodeREnum.Cgt_I8:
                                *(int*)(frameBase + ip->DstOffset) = *(long*)(frameBase + ip->SrcOffset) > *(long*)(frameBase + ip->OperandOffset) ? 1 : 0;
                                break;
                            case OpCodeREnum.Cgt_Un_I8:
                                *(int*)(frameBase + ip->DstOffset) = *(ulong*)(frameBase + ip->SrcOffset) > *(ulong*)(frameBase + ip->OperandOffset) ? 1 : 0;
                                break;
                            case OpCodeREnum.Clt_I8:
                                *(int*)(frameBase + ip->DstOffset) = *(long*)(frameBase + ip->SrcOffset) < *(long*)(frameBase + ip->OperandOffset) ? 1 : 0;
                                break;
                            case OpCodeREnum.Clt_Un_I8:
                                *(int*)(frameBase + ip->DstOffset) = *(ulong*)(frameBase + ip->SrcOffset) < *(ulong*)(frameBase + ip->OperandOffset) ? 1 : 0;
                                break;
                            case OpCodeREnum.Ceq_R4:
                                *(int*)(frameBase + ip->DstOffset) = *(float*)(frameBase + ip->SrcOffset) == *(float*)(frameBase + ip->OperandOffset) ? 1 : 0;
                                break;
                            case OpCodeREnum.Ceq_R8:
                                *(int*)(frameBase + ip->DstOffset) = *(double*)(frameBase + ip->SrcOffset) == *(double*)(frameBase + ip->OperandOffset) ? 1 : 0;
                                break;
                            case OpCodeREnum.Cgt_R4:
                            case OpCodeREnum.Cgt_Un_R4:
                                *(int*)(frameBase + ip->DstOffset) = *(float*)(frameBase + ip->SrcOffset) > *(float*)(frameBase + ip->OperandOffset) ? 1 : 0;
                                break;
                            case OpCodeREnum.Cgt_R8:
                            case OpCodeREnum.Cgt_Un_R8:
                                *(int*)(frameBase + ip->DstOffset) = *(double*)(frameBase + ip->SrcOffset) > *(double*)(frameBase + ip->OperandOffset) ? 1 : 0;
                                break;
                            case OpCodeREnum.Clt_R4:
                            case OpCodeREnum.Clt_Un_R4:
                                *(int*)(frameBase + ip->DstOffset) = *(float*)(frameBase + ip->SrcOffset) < *(float*)(frameBase + ip->OperandOffset) ? 1 : 0;
                                break;
                            case OpCodeREnum.Clt_R8:
                            case OpCodeREnum.Clt_Un_R8:
                                *(int*)(frameBase + ip->DstOffset) = *(double*)(frameBase + ip->SrcOffset) < *(double*)(frameBase + ip->OperandOffset) ? 1 : 0;
                                break;
                            case OpCodeREnum.Switch:
                                {
                                    int index = *(int*)(frameBase + ip->DstOffset);
                                    var targets = nf.SwitchTargets[ip->Operand];
                                    if ((uint)index < (uint)targets.Length)
                                    {
                                        ip = ptr + targets[index];
                                        continue;
                                    }
                                    break;
                                }
                            case OpCodeREnum.Br:
                            case OpCodeREnum.Br_S:
                                ip = ptr + ip->Operand;
                                continue;
                            case OpCodeREnum.Brtrue:
                            case OpCodeREnum.Brtrue_S:
                                if (ReadNeoBranchCondition(frameBase + ip->DstOffset, ip->Operand2))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Brfalse:
                            case OpCodeREnum.Brfalse_S:
                                if (!ReadNeoBranchCondition(frameBase + ip->DstOffset, ip->Operand2))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Beq_Ref:
                            case OpCodeREnum.Bne_Un_Ref:
                                dstIdx = *(int*)(frameBase + ip->DstOffset);
                                srcIdx = *(int*)(frameBase + ip->SrcOffset);
                                obj = dstIdx >= 0 ? mStack[dstIdx] : null;
                                otherObject = srcIdx >= 0 ? mStack[srcIdx] : null;
                                if (ReferenceEquals(obj, otherObject) == (code == OpCodeREnum.Beq_Ref))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Beq:
                                if (*(int*)(frameBase + ip->DstOffset) == *(int*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bne_Un:
                                if (*(int*)(frameBase + ip->DstOffset) != *(int*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Blt:
                                if (*(int*)(frameBase + ip->DstOffset) < *(int*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bgt:
                                if (*(int*)(frameBase + ip->DstOffset) > *(int*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Ble:
                                if (*(int*)(frameBase + ip->DstOffset) <= *(int*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bge:
                                if (*(int*)(frameBase + ip->DstOffset) >= *(int*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Blt_Un:
                                if (*(uint*)(frameBase + ip->DstOffset) < *(uint*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bgt_Un:
                                if (*(uint*)(frameBase + ip->DstOffset) > *(uint*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Ble_Un:
                                if (*(uint*)(frameBase + ip->DstOffset) <= *(uint*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bge_Un:
                                if (*(uint*)(frameBase + ip->DstOffset) >= *(uint*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Beq_I8:
                                if (*(long*)(frameBase + ip->DstOffset) == *(long*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bne_Un_I8:
                                if (*(long*)(frameBase + ip->DstOffset) != *(long*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Blt_I8:
                                if (*(long*)(frameBase + ip->DstOffset) < *(long*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bgt_I8:
                                if (*(long*)(frameBase + ip->DstOffset) > *(long*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Ble_I8:
                                if (*(long*)(frameBase + ip->DstOffset) <= *(long*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bge_I8:
                                if (*(long*)(frameBase + ip->DstOffset) >= *(long*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Blt_Un_I8:
                                if (*(ulong*)(frameBase + ip->DstOffset) < *(ulong*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bgt_Un_I8:
                                if (*(ulong*)(frameBase + ip->DstOffset) > *(ulong*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Ble_Un_I8:
                                if (*(ulong*)(frameBase + ip->DstOffset) <= *(ulong*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bge_Un_I8:
                                if (*(ulong*)(frameBase + ip->DstOffset) >= *(ulong*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Beq_R4:
                                if (*(float*)(frameBase + ip->DstOffset) == *(float*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bne_Un_R4:
                                if (*(float*)(frameBase + ip->DstOffset) != *(float*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Blt_R4:
                            case OpCodeREnum.Blt_Un_R4:
                                if (*(float*)(frameBase + ip->DstOffset) < *(float*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bgt_R4:
                            case OpCodeREnum.Bgt_Un_R4:
                                if (*(float*)(frameBase + ip->DstOffset) > *(float*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Ble_R4:
                            case OpCodeREnum.Ble_Un_R4:
                                if (*(float*)(frameBase + ip->DstOffset) <= *(float*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bge_R4:
                            case OpCodeREnum.Bge_Un_R4:
                                if (*(float*)(frameBase + ip->DstOffset) >= *(float*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Beq_R8:
                                if (*(double*)(frameBase + ip->DstOffset) == *(double*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bne_Un_R8:
                                if (*(double*)(frameBase + ip->DstOffset) != *(double*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Blt_R8:
                            case OpCodeREnum.Blt_Un_R8:
                                if (*(double*)(frameBase + ip->DstOffset) < *(double*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bgt_R8:
                            case OpCodeREnum.Bgt_Un_R8:
                                if (*(double*)(frameBase + ip->DstOffset) > *(double*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Ble_R8:
                            case OpCodeREnum.Ble_Un_R8:
                                if (*(double*)(frameBase + ip->DstOffset) <= *(double*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bge_R8:
                            case OpCodeREnum.Bge_Un_R8:
                                if (*(double*)(frameBase + ip->DstOffset) >= *(double*)(frameBase + ip->SrcOffset))
                                {
                                    ip = ptr + ip->Operand;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Addi:
                                *(int*)(frameBase + ip->DstOffset) = *(int*)(frameBase + ip->SrcOffset) + ip->Operand;
                                break;
                            case OpCodeREnum.Subi:
                                *(int*)(frameBase + ip->DstOffset) = *(int*)(frameBase + ip->SrcOffset) - ip->Operand;
                                break;
                            case OpCodeREnum.Muli:
                                *(int*)(frameBase + ip->DstOffset) = *(int*)(frameBase + ip->SrcOffset) * ip->Operand;
                                break;
                            case OpCodeREnum.Divi:
                                *(int*)(frameBase + ip->DstOffset) = *(int*)(frameBase + ip->SrcOffset) / ip->Operand;
                                break;
                            case OpCodeREnum.Divi_Un:
                                *(int*)(frameBase + ip->DstOffset) = (int)(*(uint*)(frameBase + ip->SrcOffset) / (uint)ip->Operand);
                                break;
                            case OpCodeREnum.Remi:
                                *(int*)(frameBase + ip->DstOffset) = *(int*)(frameBase + ip->SrcOffset) % ip->Operand;
                                break;
                            case OpCodeREnum.Remi_Un:
                                *(int*)(frameBase + ip->DstOffset) = (int)(*(uint*)(frameBase + ip->SrcOffset) % (uint)ip->Operand);
                                break;
                            case OpCodeREnum.Andi:
                                *(int*)(frameBase + ip->DstOffset) = *(int*)(frameBase + ip->SrcOffset) & ip->Operand;
                                break;
                            case OpCodeREnum.Ori:
                                *(int*)(frameBase + ip->DstOffset) = *(int*)(frameBase + ip->SrcOffset) | ip->Operand;
                                break;
                            case OpCodeREnum.Xori:
                                *(int*)(frameBase + ip->DstOffset) = *(int*)(frameBase + ip->SrcOffset) ^ ip->Operand;
                                break;
                            case OpCodeREnum.Shli:
                                *(int*)(frameBase + ip->DstOffset) = *(int*)(frameBase + ip->SrcOffset) << ip->Operand;
                                break;
                            case OpCodeREnum.Shri:
                                *(int*)(frameBase + ip->DstOffset) = *(int*)(frameBase + ip->SrcOffset) >> ip->Operand;
                                break;
                            case OpCodeREnum.Shri_Un:
                                *(int*)(frameBase + ip->DstOffset) = (int)(*(uint*)(frameBase + ip->SrcOffset) >> ip->Operand);
                                break;
                            case OpCodeREnum.Addi_I8:
                                *(long*)(frameBase + ip->DstOffset) = *(long*)(frameBase + ip->SrcOffset) + ip->OperandLong;
                                break;
                            case OpCodeREnum.Subi_I8:
                                *(long*)(frameBase + ip->DstOffset) = *(long*)(frameBase + ip->SrcOffset) - ip->OperandLong;
                                break;
                            case OpCodeREnum.Muli_I8:
                                *(long*)(frameBase + ip->DstOffset) = *(long*)(frameBase + ip->SrcOffset) * ip->OperandLong;
                                break;
                            case OpCodeREnum.Divi_I8:
                                *(long*)(frameBase + ip->DstOffset) = *(long*)(frameBase + ip->SrcOffset) / ip->OperandLong;
                                break;
                            case OpCodeREnum.Divi_Un_I8:
                                *(long*)(frameBase + ip->DstOffset) = (long)(*(ulong*)(frameBase + ip->SrcOffset) / (ulong)ip->OperandLong);
                                break;
                            case OpCodeREnum.Remi_I8:
                                *(long*)(frameBase + ip->DstOffset) = *(long*)(frameBase + ip->SrcOffset) % ip->OperandLong;
                                break;
                            case OpCodeREnum.Remi_Un_I8:
                                *(long*)(frameBase + ip->DstOffset) = (long)(*(ulong*)(frameBase + ip->SrcOffset) % (ulong)ip->OperandLong);
                                break;
                            case OpCodeREnum.Andi_I8:
                                *(long*)(frameBase + ip->DstOffset) = *(long*)(frameBase + ip->SrcOffset) & ip->OperandLong;
                                break;
                            case OpCodeREnum.Ori_I8:
                                *(long*)(frameBase + ip->DstOffset) = *(long*)(frameBase + ip->SrcOffset) | ip->OperandLong;
                                break;
                            case OpCodeREnum.Xori_I8:
                                *(long*)(frameBase + ip->DstOffset) = *(long*)(frameBase + ip->SrcOffset) ^ ip->OperandLong;
                                break;
                            case OpCodeREnum.Shli_I8:
                                // Only the shifted value is I8. Constant folding stores the I4 count in Operand.
                                *(long*)(frameBase + ip->DstOffset) = *(long*)(frameBase + ip->SrcOffset) << ip->Operand;
                                break;
                            case OpCodeREnum.Shri_I8:
                                *(long*)(frameBase + ip->DstOffset) = *(long*)(frameBase + ip->SrcOffset) >> ip->Operand;
                                break;
                            case OpCodeREnum.Shri_Un_I8:
                                *(long*)(frameBase + ip->DstOffset) = (long)(*(ulong*)(frameBase + ip->SrcOffset) >> ip->Operand);
                                break;
                            case OpCodeREnum.Addi_R4:
                                *(float*)(frameBase + ip->DstOffset) = *(float*)(frameBase + ip->SrcOffset) + ip->OperandFloat;
                                break;
                            case OpCodeREnum.Subi_R4:
                                *(float*)(frameBase + ip->DstOffset) = *(float*)(frameBase + ip->SrcOffset) - ip->OperandFloat;
                                break;
                            case OpCodeREnum.Muli_R4:
                                *(float*)(frameBase + ip->DstOffset) = *(float*)(frameBase + ip->SrcOffset) * ip->OperandFloat;
                                break;
                            case OpCodeREnum.Divi_R4:
                                *(float*)(frameBase + ip->DstOffset) = *(float*)(frameBase + ip->SrcOffset) / ip->OperandFloat;
                                break;
                            case OpCodeREnum.Remi_R4:
                                *(float*)(frameBase + ip->DstOffset) = *(float*)(frameBase + ip->SrcOffset) % ip->OperandFloat;
                                break;
                            case OpCodeREnum.Addi_R8:
                                *(double*)(frameBase + ip->DstOffset) = *(double*)(frameBase + ip->SrcOffset) + ip->OperandDouble;
                                break;
                            case OpCodeREnum.Subi_R8:
                                *(double*)(frameBase + ip->DstOffset) = *(double*)(frameBase + ip->SrcOffset) - ip->OperandDouble;
                                break;
                            case OpCodeREnum.Muli_R8:
                                *(double*)(frameBase + ip->DstOffset) = *(double*)(frameBase + ip->SrcOffset) * ip->OperandDouble;
                                break;
                            case OpCodeREnum.Divi_R8:
                                *(double*)(frameBase + ip->DstOffset) = *(double*)(frameBase + ip->SrcOffset) / ip->OperandDouble;
                                break;
                            case OpCodeREnum.Remi_R8:
                                *(double*)(frameBase + ip->DstOffset) = *(double*)(frameBase + ip->SrcOffset) % ip->OperandDouble;
                                break;
                            case OpCodeREnum.Ceqi:
                                *(int*)(frameBase + ip->DstOffset) = *(int*)(frameBase + ip->SrcOffset) == ip->Operand ? 1 : 0;
                                break;
                            case OpCodeREnum.Cgti:
                                *(int*)(frameBase + ip->DstOffset) = *(int*)(frameBase + ip->SrcOffset) > ip->Operand ? 1 : 0;
                                break;
                            case OpCodeREnum.Cgti_Un:
                                *(int*)(frameBase + ip->DstOffset) = *(uint*)(frameBase + ip->SrcOffset) > (uint)ip->Operand ? 1 : 0;
                                break;
                            case OpCodeREnum.Clti:
                                *(int*)(frameBase + ip->DstOffset) = *(int*)(frameBase + ip->SrcOffset) < ip->Operand ? 1 : 0;
                                break;
                            case OpCodeREnum.Clti_Un:
                                *(int*)(frameBase + ip->DstOffset) = *(uint*)(frameBase + ip->SrcOffset) < (uint)ip->Operand ? 1 : 0;
                                break;
                            case OpCodeREnum.Ceqi_I8:
                                *(int*)(frameBase + ip->DstOffset) = *(long*)(frameBase + ip->SrcOffset) == ip->OperandLong ? 1 : 0;
                                break;
                            case OpCodeREnum.Cgti_I8:
                                *(int*)(frameBase + ip->DstOffset) = *(long*)(frameBase + ip->SrcOffset) > ip->OperandLong ? 1 : 0;
                                break;
                            case OpCodeREnum.Cgti_Un_I8:
                                *(int*)(frameBase + ip->DstOffset) = *(ulong*)(frameBase + ip->SrcOffset) > (ulong)ip->OperandLong ? 1 : 0;
                                break;
                            case OpCodeREnum.Clti_I8:
                                *(int*)(frameBase + ip->DstOffset) = *(long*)(frameBase + ip->SrcOffset) < ip->OperandLong ? 1 : 0;
                                break;
                            case OpCodeREnum.Clti_Un_I8:
                                *(int*)(frameBase + ip->DstOffset) = *(ulong*)(frameBase + ip->SrcOffset) < (ulong)ip->OperandLong ? 1 : 0;
                                break;
                            case OpCodeREnum.Ceqi_R4:
                                *(int*)(frameBase + ip->DstOffset) = *(float*)(frameBase + ip->SrcOffset) == ip->OperandFloat ? 1 : 0;
                                break;
                            case OpCodeREnum.Cgti_R4:
                            case OpCodeREnum.Cgti_Un_R4:
                                *(int*)(frameBase + ip->DstOffset) = *(float*)(frameBase + ip->SrcOffset) > ip->OperandFloat ? 1 : 0;
                                break;
                            case OpCodeREnum.Clti_R4:
                            case OpCodeREnum.Clti_Un_R4:
                                *(int*)(frameBase + ip->DstOffset) = *(float*)(frameBase + ip->SrcOffset) < ip->OperandFloat ? 1 : 0;
                                break;
                            case OpCodeREnum.Ceqi_R8:
                                *(int*)(frameBase + ip->DstOffset) = *(double*)(frameBase + ip->SrcOffset) == ip->OperandDouble ? 1 : 0;
                                break;
                            case OpCodeREnum.Cgti_R8:
                            case OpCodeREnum.Cgti_Un_R8:
                                *(int*)(frameBase + ip->DstOffset) = *(double*)(frameBase + ip->SrcOffset) > ip->OperandDouble ? 1 : 0;
                                break;
                            case OpCodeREnum.Clti_R8:
                            case OpCodeREnum.Clti_Un_R8:
                                *(int*)(frameBase + ip->DstOffset) = *(double*)(frameBase + ip->SrcOffset) < ip->OperandDouble ? 1 : 0;
                                break;
                            case OpCodeREnum.Beqi:
                                if (*(int*)(frameBase + ip->DstOffset) == ip->Operand)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bnei_Un:
                                if (*(int*)(frameBase + ip->DstOffset) != ip->Operand)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Blti:
                                if (*(int*)(frameBase + ip->DstOffset) < ip->Operand)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bgti:
                                if (*(int*)(frameBase + ip->DstOffset) > ip->Operand)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Blei:
                                if (*(int*)(frameBase + ip->DstOffset) <= ip->Operand)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bgei:
                                if (*(int*)(frameBase + ip->DstOffset) >= ip->Operand)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Blti_Un:
                                if (*(uint*)(frameBase + ip->DstOffset) < (uint)ip->Operand)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bgti_Un:
                                if (*(uint*)(frameBase + ip->DstOffset) > (uint)ip->Operand)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Blei_Un:
                                if (*(uint*)(frameBase + ip->DstOffset) <= (uint)ip->Operand)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bgei_Un:
                                if (*(uint*)(frameBase + ip->DstOffset) >= (uint)ip->Operand)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Beqi_I8:
                                if (*(long*)(frameBase + ip->DstOffset) == ip->OperandLong)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bnei_Un_I8:
                                if (*(long*)(frameBase + ip->DstOffset) != ip->OperandLong)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Blti_I8:
                                if (*(long*)(frameBase + ip->DstOffset) < ip->OperandLong)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bgti_I8:
                                if (*(long*)(frameBase + ip->DstOffset) > ip->OperandLong)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Blei_I8:
                                if (*(long*)(frameBase + ip->DstOffset) <= ip->OperandLong)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bgei_I8:
                                if (*(long*)(frameBase + ip->DstOffset) >= ip->OperandLong)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Blti_Un_I8:
                                if (*(ulong*)(frameBase + ip->DstOffset) < (ulong)ip->OperandLong)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bgti_Un_I8:
                                if (*(ulong*)(frameBase + ip->DstOffset) > (ulong)ip->OperandLong)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Blei_Un_I8:
                                if (*(ulong*)(frameBase + ip->DstOffset) <= (ulong)ip->OperandLong)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bgei_Un_I8:
                                if (*(ulong*)(frameBase + ip->DstOffset) >= (ulong)ip->OperandLong)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Beqi_R4:
                                if (*(float*)(frameBase + ip->DstOffset) == ip->OperandFloat)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bnei_Un_R4:
                                if (*(float*)(frameBase + ip->DstOffset) != ip->OperandFloat)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Blti_R4:
                            case OpCodeREnum.Blti_Un_R4:
                                if (*(float*)(frameBase + ip->DstOffset) < ip->OperandFloat)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bgti_R4:
                            case OpCodeREnum.Bgti_Un_R4:
                                if (*(float*)(frameBase + ip->DstOffset) > ip->OperandFloat)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Blei_R4:
                            case OpCodeREnum.Blei_Un_R4:
                                if (*(float*)(frameBase + ip->DstOffset) <= ip->OperandFloat)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bgei_R4:
                            case OpCodeREnum.Bgei_Un_R4:
                                if (*(float*)(frameBase + ip->DstOffset) >= ip->OperandFloat)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Beqi_R8:
                                if (*(double*)(frameBase + ip->DstOffset) == ip->OperandDouble)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bnei_Un_R8:
                                if (*(double*)(frameBase + ip->DstOffset) != ip->OperandDouble)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Blti_R8:
                            case OpCodeREnum.Blti_Un_R8:
                                if (*(double*)(frameBase + ip->DstOffset) < ip->OperandDouble)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bgti_R8:
                            case OpCodeREnum.Bgti_Un_R8:
                                if (*(double*)(frameBase + ip->DstOffset) > ip->OperandDouble)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Blei_R8:
                            case OpCodeREnum.Blei_Un_R8:
                                if (*(double*)(frameBase + ip->DstOffset) <= ip->OperandDouble)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Bgei_R8:
                            case OpCodeREnum.Bgei_Un_R8:
                                if (*(double*)(frameBase + ip->DstOffset) >= ip->OperandDouble)
                                {
                                    ip = ptr + ip->Operand4;
                                    continue;
                                }
                                break;
                            case OpCodeREnum.Conv_I1:
                                *(int*)(frameBase + ip->DstOffset) = (sbyte)ReadConvI8(frameBase, ip->SrcOffset, (NeoPrimitiveTypeTag)ip->Operand2);
                                break;
                            case OpCodeREnum.Conv_U1:
                                *(int*)(frameBase + ip->DstOffset) = (byte)ReadConvI8(frameBase, ip->SrcOffset, (NeoPrimitiveTypeTag)ip->Operand2);
                                break;
                            case OpCodeREnum.Conv_I2:
                                *(int*)(frameBase + ip->DstOffset) = (short)ReadConvI8(frameBase, ip->SrcOffset, (NeoPrimitiveTypeTag)ip->Operand2);
                                break;
                            case OpCodeREnum.Conv_U2:
                                *(int*)(frameBase + ip->DstOffset) = (ushort)ReadConvI8(frameBase, ip->SrcOffset, (NeoPrimitiveTypeTag)ip->Operand2);
                                break;
                            case OpCodeREnum.Conv_I4:
                                *(int*)(frameBase + ip->DstOffset) = ReadConvI4(frameBase, ip->SrcOffset, (NeoPrimitiveTypeTag)ip->Operand2);
                                break;
                            case OpCodeREnum.Conv_U4:
                                *(uint*)(frameBase + ip->DstOffset) = ReadConvU4(frameBase, ip->SrcOffset, (NeoPrimitiveTypeTag)ip->Operand2);
                                break;
                            case OpCodeREnum.Conv_I8:
                                *(long*)(frameBase + ip->DstOffset) = ReadConvI8(frameBase, ip->SrcOffset, (NeoPrimitiveTypeTag)ip->Operand2);
                                break;
                            case OpCodeREnum.Conv_U8:
                                *(ulong*)(frameBase + ip->DstOffset) = ReadConvU8(frameBase, ip->SrcOffset, (NeoPrimitiveTypeTag)ip->Operand2);
                                break;
                            case OpCodeREnum.Conv_R4:
                                *(float*)(frameBase + ip->DstOffset) = ReadConvR4(frameBase, ip->SrcOffset, (NeoPrimitiveTypeTag)ip->Operand2);
                                break;
                            case OpCodeREnum.Conv_R_Un:
                                switch ((NeoPrimitiveTypeTag)ip->Operand2)
                                {
                                    case NeoPrimitiveTypeTag.I4:
                                    case NeoPrimitiveTypeTag.U4:
                                        *(double*)(frameBase + ip->DstOffset) = *(uint*)(frameBase + ip->SrcOffset);
                                        break;
                                    case NeoPrimitiveTypeTag.I8:
                                    case NeoPrimitiveTypeTag.U8:
                                        *(double*)(frameBase + ip->DstOffset) = *(ulong*)(frameBase + ip->SrcOffset);
                                        break;
                                    default:
                                        throw new InvalidProgramException("conv.r.un requires an integer.");
                                }
                                break;
                            case OpCodeREnum.Conv_R8:
                                *(double*)(frameBase + ip->DstOffset) = ReadConvR8(frameBase, ip->SrcOffset, (NeoPrimitiveTypeTag)ip->Operand2);
                                break;
                            case OpCodeREnum.EventAdd:
                            case OpCodeREnum.EventRemove:
                                {
                                    var accessor = (ILMethod)methods[ip->Operand2];
                                    int handlerOffset = ip->SrcOffset;
                                    var handler = ReadNeoReference(frameBase, ref handlerOffset, mStack);
                                    ILTypeInstance target;
                                    if (accessor.HasThis)
                                    {
                                        int receiverOffset = ip->DstOffset;
                                        target = (ILTypeInstance)ReadNeoReference(frameBase, ref receiverOffset, mStack)
                                            ?? throw new NullReferenceException();
                                    }
                                    else
                                        target = ((ILType)accessor.DeclearingType).StaticInstance;

                                    int field = ip->Operand3;
                                    var current = target.ManagedObjects[field];
                                    target.ManagedObjects[field] = code == OpCodeREnum.EventAdd
                                        ? DelegateAdapter.CombineDelegates(current, handler)
                                        : DelegateAdapter.RemoveDelegates(current, handler);
                                }
                                break;
                            case OpCodeREnum.Call_CLR_Bound:
                            case OpCodeREnum.Callvirt_CLR_Bound:
                                {
                                    var clr = (CLRMethod)methods[ip->Operand2];
                                    CopyNeoCallArguments(ref nf.NeoCallParams[ip->Operand], frameBase, newEsp);
                                    if (code == OpCodeREnum.Callvirt_CLR_Bound)
                                        ReadNeoCallThis(ip, newEsp, mStack);

                                    InvokeNeoRedirection(clr.RedirectionNeo, clr, false, newEsp, mStack,
                                        ip->Register1 >= 0 ? frameBase + ip->DstOffset : null,
                                        ip->Register1 >= 0 ? frameRefBase + ip->Operand3 : -1, -1);
                                    ip++;
                                    continue;
                                }
                            case OpCodeREnum.Call:
                                {
                                    targetMethod = methods[ip->Operand2];
                                    if (targetMethod == null)
                                    {
                                        ip++;
                                        continue;
                                    }

                                    ref var map = ref nf.NeoCallParams[ip->Operand];
                                    calleeRefBase = PrepareNeoCallFrame(ref map, mStack, frameBase, newEsp, frameRefBase, targetMethod);

                                    retDstPtr = null;
                                    targetRetRefBase = -1;

                                    if (ip->Register1 >= 0)
                                    {
                                        retDstPtr = frameBase + ip->DstOffset;
                                        targetRetRefBase = frameRefBase + ip->Operand3;
                                    }

                                    // PrepareNeoCallFrame reserves refs only for non-delegate IL methods.
                                    if (calleeRefBase >= 0 && !map.TemporaryResult && !map.ForwardResult)
                                    {
                                        ExecuteNeo((ILMethod)targetMethod, newEsp, retDstPtr, targetRetRefBase,
                                            out unhandledException, calleeRefBase);
                                        if (unhandledException)
                                            return null;
                                    }
                                    else if (!InvokeNeoPreparedCall(targetMethod, ref map, newEsp, mStack, frameRefBase,
                                        retDstPtr, targetRetRefBase, out unhandledException, calleeRefBase, temporaryReturn))
                                        return null;

                                    ip++;
                                    continue;
                                }
                            case OpCodeREnum.Newobj:
                                {
                                    targetMethod = methods[ip->Operand2];
                                    if (targetMethod == null)
                                    {
                                        ip++;
                                        continue;
                                    }

                                    ref var map = ref nf.NeoCallParams[ip->Operand];
                                    if (targetMethod.DeclearingType.IsDelegate)
                                    {
                                        CopyNeoCallArguments(ref map, frameBase, newEsp);
                                        int offset = sizeof(int);
                                        var instance = ReadNeoReference(newEsp, ref offset, mStack);
                                        var target = (IMethod)ReadNeoReference(newEsp, ref offset, mStack);
                                        var result = AppDomain.DelegateManager.BindDelegate(targetMethod.DeclearingType, instance, target);
                                        CommitNeoReferenceResult(frameBase + ip->DstOffset, mStack, frameRefBase + ip->Operand3, result);
                                        ip++;
                                        continue;
                                    }
                                    if (targetMethod.DeclearingType.IsValueType)
                                    {
                                        if (!InvokeNeoValueConstructor(targetMethod, ref map, frameBase, newEsp, frameRefBase,
                                            frameBase + ip->DstOffset, frameRefBase + ip->Operand3, mStack, out unhandledException))
                                            return null;
                                        ip++;
                                        continue;
                                    }
                                    if (targetMethod is CLRMethod clrConstructor)
                                    {
                                        InvokeNeoClrConstructor(clrConstructor, ref map, frameBase, newEsp,
                                            mStack, frameRefBase, frameBase + ip->DstOffset, frameRefBase + ip->Operand3);
                                        ip++;
                                        continue;
                                    }

                                    ilType = targetMethod.DeclearingType as ILType;
                                    if (ilType == null)
                                        throw new NotSupportedException("Neo Newobj has an unsupported declaring type.");
                                    dstRefOffset = ip->Operand3;
                                    int newobjDstIdx = frameRefBase + dstRefOffset;


                                    // The result register can alias a constructor argument.
                                    // Root this in the callee until construction succeeds.
                                    ins = ilType.Instantiate(false);
                                    calleeRefBase = mStack.Count;
                                    mStack.ExpandBySize(((ILMethod)targetMethod).CompiledFrame.TotalRefSize);
                                    mStack[calleeRefBase] = ins;
                                    *(int*)newEsp = calleeRefBase;
                                    CopyNeoCallArguments(ref map, frameBase, newEsp);
                                    CopyNeoCallRefs(ref map, mStack, frameRefBase, calleeRefBase);
                                    CopyNeoCallValues(ref map, newEsp, mStack, frameRefBase, calleeRefBase);
                                    if (!InvokeNeoCallTarget(targetMethod, true, newEsp, mStack, null, -1, out unhandledException, calleeRefBase))
                                        return null;
                                    CommitNeoReferenceResult(frameBase + ip->DstOffset, mStack, newobjDstIdx, ins);

                                    ip++;
                                    continue;
                                }
                            case OpCodeREnum.Callvirt_IL:
                                {
                                    targetMethod = methods[ip->Operand2];
                                    if (targetMethod == null)
                                    {
                                        ip++;
                                        continue;
                                    }

                                    ref var map = ref nf.NeoCallParams[ip->Operand];
                                    CopyNeoCallArguments(ref map, frameBase, newEsp);

                                    retDstPtr = ip->Register1 >= 0 ? frameBase + ip->DstOffset : null;
                                    targetRetRefBase = ip->Register1 >= 0 ? frameRefBase + ip->Operand3 : -1;
                                    actualMethod = targetMethod.IsDelegateInvoke ? targetMethod :
                                        ResolveNeoCallvirtILTarget(ip, targetMethod, newEsp, mStack);

                                    // Ref allocation is deferred until after virtual dispatch since
                                    // the actual callee's TotalRefSize can differ from targetMethod's.
                                    calleeRefBase = -1;
                                    implementation = actualMethod as ILMethod;
                                    if (implementation != null && !implementation.IsDelegateInvoke)
                                    {
                                        calleeRefBase = mStack.Count;
                                        mStack.ExpandBySize(implementation.CompiledFrame.TotalRefSize);
                                        CopyNeoCallRefs(ref map, mStack, frameRefBase, calleeRefBase);
                                        CopyNeoCallValues(ref map, newEsp, mStack, frameRefBase, calleeRefBase);
                                    }

                                    if (!InvokeNeoPreparedCall(actualMethod, ref map, newEsp, mStack, frameRefBase,
                                        retDstPtr, targetRetRefBase, out unhandledException, calleeRefBase))
                                        return null;

                                    ip++;
                                    continue;
                                }
                            case OpCodeREnum.Callvirt_CLR:
                                {
                                    targetMethod = methods[ip->Operand2];
                                    if (targetMethod == null)
                                    {
                                        ip++;
                                        continue;
                                    }

                                    ref var map = ref nf.NeoCallParams[ip->Operand];
                                    CopyNeoCallArguments(ref map, frameBase, newEsp);

                                    retDstPtr = ip->Register1 >= 0 ? frameBase + ip->DstOffset : null;
                                    targetRetRefBase = ip->Register1 >= 0 ? frameRefBase + ip->Operand3 : -1;
                                    CLRMethod clrMethod = ResolveNeoCallvirtCLRTarget(ip, targetMethod, newEsp, mStack);
                                    InvokeNeoPreparedCall(clrMethod, ref map, newEsp, mStack, frameRefBase,
                                        retDstPtr, targetRetRefBase, out unhandledException, -1);

                                    ip++;
                                    continue;
                                }
                            case OpCodeREnum.Callvirt:
                                {
                                    targetMethod = methods[ip->Operand2];
                                    if (targetMethod == null)
                                    {
                                        ip++;
                                        continue;
                                    }

                                    ref var map = ref nf.NeoCallParams[ip->Operand];
                                    CopyNeoCallArguments(ref map, frameBase, newEsp);

                                    retDstPtr = ip->Register1 >= 0 ? frameBase + ip->DstOffset : null;
                                    targetRetRefBase = ip->Register1 >= 0 ? frameRefBase + ip->Operand3 : -1;
                                    actualMethod = targetMethod.IsDelegateInvoke ? targetMethod :
                                        ResolveNeoGenericCallvirtTarget(ip, targetMethod, newEsp, mStack);

                                    implementation = actualMethod as ILMethod;
                                    if (map.InterfaceSources != null && implementation != null &&
                                        (implementation.DeclearingType.IsValueType || targetMethod is CLRMethod))
                                    {
                                        // A boxed struct needs an 8-byte ref this, unlike the interface's object slot.
                                        int receiver = *(int*)newEsp;
                                        int start = (int)(newEsp - stackBase);
                                        using (var call = InvocationFrame.Begin(this, implementation, start))
                                        {
                                            if (implementation.DeclearingType.IsValueType) call.PushByRefSlot(receiver, 0);
                                            else call.PushObject(mStack[receiver]);
                                            for (int p = 1; p < map.InterfaceSources.Length; p++)
                                            {
                                                ref readonly var source = ref map.InterfaceSources[p];
                                                call.WriteValue(p, frameBase + source.Offset, mStack, frameRefBase + source.RefOffset);
                                            }
                                            if (!call.ExecuteTo(retDstPtr, targetRetRefBase, out unhandledException)) return null;
                                        }
                                        ip++;
                                        continue;
                                    }

                                    // Ref allocation is deferred until after virtual dispatch since
                                    // the actual callee's TotalRefSize can differ from targetMethod's.
                                    calleeRefBase = -1;
                                    if (implementation != null && !implementation.IsDelegateInvoke)
                                    {
                                        calleeRefBase = mStack.Count;
                                        mStack.ExpandBySize(implementation.CompiledFrame.TotalRefSize);
                                        CopyNeoCallRefs(ref map, mStack, frameRefBase, calleeRefBase);
                                        CopyNeoCallValues(ref map, newEsp, mStack, frameRefBase, calleeRefBase);
                                    }

                                    if (!InvokeNeoPreparedCall(actualMethod, ref map, newEsp, mStack, frameRefBase,
                                        retDstPtr, targetRetRefBase, out unhandledException, calleeRefBase))
                                        return null;

                                    ip++;
                                    continue;
                                }
                            case OpCodeREnum.Ret:
                                if (nf.ReturnsByRef)
                                {
                                    int refIndex = *(int*)(frameBase + ip->DstOffset);
                                    int refOffset = *(int*)(frameBase + ip->DstOffset + 4);
                                    int frameOffset = (int)(frameBase - stackBase);
                                    if (refIndex == -1 && refOffset >= frameOffset)
                                        throw new InvalidProgramException("Neo cannot return a managed pointer to the retiring frame.");
                                    else if (retDst != null && refIndex >= frameRefBase)
                                    {
                                        mStack[retRefBase] = mStack[refIndex];
                                        *(int*)(frameBase + ip->DstOffset) = retRefBase;
                                    }
                                }
                                if (retDst != null && nf.NeoReturnLayout != null)
                                {
                                    CopyNeoValue(nf.NeoReturnLayout, frameBase + ip->DstOffset, mStack,
                                        frameRefBase + ip->Operand3, retDst, mStack, retRefBase);
                                }
                                else if (retDst != null && (returnPrimitiveSize > 0 || returnRefCount > 0))
                                {
                                    if (returnPrimitiveSize > 0)
                                        Unsafe.CopyBlock(retDst, frameBase + ip->DstOffset, (uint)returnPrimitiveSize);
                                    if (returnRefCount > 0)
                                    {
                                        IType returnType = method.ReturnType;
                                        bool isSingleReferenceReturn = returnType != null && returnPrimitiveSize == 4 && returnRefCount == 1 &&
                                            (!returnType.IsValueType ||
                                             returnType is CLRType clrReturn && clrReturn.StructStorage == StructStorage.Boxed);
                                        if (isSingleReferenceReturn)
                                        {
                                            int retSrcIdx = *(int*)(frameBase + ip->DstOffset);
                                            if (retSrcIdx >= 0)
                                            {
                                                mStack[retRefBase] = mStack[retSrcIdx];
                                                *(int*)retDst = retRefBase;
                                            }
                                            else
                                            {
                                                mStack[retRefBase] = null;
                                                *(int*)retDst = -1;
                                            }
                                        }
                                        else
                                        {
                                            srcRefOffset = ip->Operand3;
                                            srcIdx = frameRefBase + srcRefOffset;
                                            for (dstRefOffset = 0; dstRefOffset < returnRefCount; dstRefOffset++)
                                                mStack[retRefBase + dstRefOffset] = mStack[srcIdx + dstRefOffset];
                                        }
                                    }
                                }
                                goto Return;
                            case OpCodeREnum.Initobj:
                                if (ip->Operand2 >= 0)
                                {
                                    var layout = nf.NeoValueLayouts[ip->Operand2];
                                    if (ip->Operand4 >= 0)
                                    {
                                        ClearNeoValue(frameBase + ip->DstOffset, layout.Size, mStack,
                                            frameRefBase + ip->Operand3, layout.ReferenceCount);
                                        break;
                                    }
                                    byte* address = frameBase + ip->DstOffset;
                                    ref byte value = ref ResolveNeoValueAddress(*(int*)address, *(int*)(address + 4),
                                        layout.Size, layout.ReferenceCount, mStack, out var ownerRefs, out int refBase);
                                    if (!Unsafe.IsNullRef(ref value))
                                    {
                                        fixed (byte* destination = &value)
                                            ClearNeoValue(destination, layout.Size, ownerRefs, refBase, layout.ReferenceCount);
                                        break;
                                    }
                                }
                                t = AppDomain.GetType(ip->Operand);
                                if (ip->Operand4 < 0)
                                {
                                    obj = t is ILType initIL && initIL.IsValueType
                                        ? initIL.IsEnum ? (object)0 : initIL.Instantiate(true)
                                        : t.IsValueType ? ((CLRType)t).CreateZeroInitializedValue() : null;
                                    WriteAddress(*(int*)(frameBase + ip->DstOffset),
                                        *(int*)(frameBase + ip->DstOffset + 4), t, obj, mStack);
                                }
                                else if (t.IsPrimitive || t.IsEnum)
                                    Unsafe.InitBlockUnaligned(frameBase + ip->DstOffset, 0, (uint)StorageSize(t));
                                else
                                    WriteValue(frameBase + ip->DstOffset, t,
                                        t.IsValueType ? ((CLRType)t).CreateZeroInitializedValue() : null, mStack, frameRefBase + ip->Operand3);
                                break;
                            case OpCodeREnum.Box:
                                dstRefOffset = ip->Operand3;
                                srcRefOffset = (short)ip->Operand4;
                                t = AppDomain.GetType(ip->Operand);
                                if (t is CLRType { IsNeoNullable: true } boxedNullable)
                                {
                                    obj = ReadNullable(frameBase + ip->SrcOffset, boxedNullable, mStack, frameRefBase + srcRefOffset);
                                    CommitNeoReferenceResult(frameBase + ip->DstOffset, mStack, frameRefBase + dstRefOffset, obj);
                                    break;
                                }
                                ilType = t as ILType;
                                if (ilType != null)
                                {
                                    if (ilType.IsEnum)
                                    {
                                        ins = new ILEnumTypeInstance(ilType);
                                        sz = AppDomain.GetPrimitiveSize(ilType.FieldTypes[0]);
                                        if (sz > 0)
                                        {
                                            ref byte dstP = ref MemoryMarshal.GetReference(ins.Primitives.AsSpan());
                                            Unsafe.CopyBlock(ref dstP, ref *(frameBase + ip->SrcOffset), (uint)sz);
                                        }
                                    }
                                    else if (ilType.IsPrimitive)
                                    {
                                        // Boxing a primitive IL type isn't a regular path
                                        // (compiler usually boxes CLR primitives), but handle for completeness.
                                        ins = ilType.Instantiate(false);
                                        sz = AppDomain.GetPrimitiveSize(ilType);
                                        if (sz > 0 && ins.Primitives != null)
                                        {
                                            ref byte dstP = ref MemoryMarshal.GetReference(ins.Primitives.AsSpan());
                                            Unsafe.CopyBlock(ref dstP, ref *(frameBase + ip->SrcOffset), (uint)sz);
                                        }
                                    }
                                    else if (ilType.IsValueType)
                                    {
                                        ins = ilType.Instantiate(false);
                                        CopyFrameToIL(frameBase, ip->SrcOffset, srcRefOffset,
                                                      ilType.TotalPrimitiveSize, ilType.TotalReferenceCount,
                                                      mStack, frameRefBase, ins);
                                    }
                                    else
                                    {
                                        // Boxing a reference type is a no-op: the same instance flows through.
                                        srcIdx = *(int*)(frameBase + ip->SrcOffset);
                                        obj = srcIdx >= 0 ? mStack[srcIdx] : null;
                                        dstIdx = frameRefBase + dstRefOffset;
                                        mStack[dstIdx] = obj;
                                        *(int*)(frameBase + ip->DstOffset) = obj != null ? dstIdx : -1;
                                        break;
                                    }
                                    ins.Boxed = true;
                                    dstIdx = frameRefBase + dstRefOffset;
                                    mStack[dstIdx] = ins;
                                    *(int*)(frameBase + ip->DstOffset) = dstIdx;
                                }
                                else
                                {
                                    // CLR value type Box. Dispatch by StructStorage classification.
                                    clrType = t as CLRType;
                                    if (clrType == null)
                                        throw new NotImplementedException("Neo Box on non-IL, non-CLRType target.");
                                    if (clrType.IsPrimitive)
                                    {
                                        obj = ReadNeoPrimitive(frameBase + ip->SrcOffset, clrType);
                                        dstIdx = frameRefBase + dstRefOffset;
                                        mStack[dstIdx] = obj;
                                        *(int*)(frameBase + ip->DstOffset) = dstIdx;
                                    }
                                    else if (clrType.StructStorage == ILRuntime.CLR.TypeSystem.StructStorage.Inline)
                                    {
                                        // Framework-uniform Inline → boxed: iterate declared fields, read each
                                        // from the frame layout (primitive by offset, reference by mStack index),
                                        // and reflectively set it on a freshly-boxed CLR instance.
                                        obj = clrType.CreateDefaultInstance();
                                        CopyFrameToBoxedClrObject(obj, clrType,
                                                                  frameBase + ip->SrcOffset,
                                                                  mStack, frameRefBase + srcRefOffset);
                                        dstIdx = frameRefBase + dstRefOffset;
                                        mStack[dstIdx] = obj;
                                        *(int*)(frameBase + ip->DstOffset) = dstIdx;
                                    }
                                    else
                                    {
                                        // Boxed storage: box is a no-op, propagate the mStack index.
                                        srcIdx = *(int*)(frameBase + ip->SrcOffset);
                                        obj = srcIdx >= 0 ? mStack[srcIdx] : null;
                                        dstIdx = frameRefBase + dstRefOffset;
                                        mStack[dstIdx] = obj;
                                        *(int*)(frameBase + ip->DstOffset) = obj != null ? dstIdx : -1;
                                    }
                                }
                                break;
                            case OpCodeREnum.Isinst:
                            case OpCodeREnum.Castclass:
                                dstRefOffset = ip->Operand3;
                                t = AppDomain.GetType(ip->Operand);
                                if (t == null)
                                    throw new NullReferenceException();

                                srcIdx = *(int*)(frameBase + ip->SrcOffset);
                                obj = srcIdx >= 0 ? mStack[srcIdx] : null;
                                bool canAssign = obj == null;
                                if (t is CLRType { IsNeoNullable: true } testNullable)
                                    canAssign = obj == null || MatchesNullablePayload(testNullable, obj);
                                else if (obj is ILTypeInstance typeInstance)
                                    canAssign = typeInstance.CanAssignTo(t);
                                else if (obj != null)
                                    canAssign = t.TypeForCLR.IsAssignableFrom(obj.GetType());

                                if (!canAssign)
                                {
                                    if (code == OpCodeREnum.Castclass)
                                        throw new InvalidCastException(string.Format(
                                            "Cannot cast {0} to {1}.", obj.GetType().FullName, t.FullName));

                                    dstIdx = frameRefBase + dstRefOffset;
                                    mStack[dstIdx] = null;
                                    *(int*)(frameBase + ip->DstOffset) = -1;
                                    break;
                                }

                                if (obj == null)
                                {
                                    dstIdx = frameRefBase + dstRefOffset;
                                    mStack[dstIdx] = null;
                                    *(int*)(frameBase + ip->DstOffset) = -1;
                                }
                                else
                                {
                                    dstIdx = frameRefBase + dstRefOffset;
                                    mStack[dstIdx] = obj;
                                    *(int*)(frameBase + ip->DstOffset) = dstIdx;
                                }
                                break;
                            case OpCodeREnum.Ldfld:
                            case OpCodeREnum.Stfld:
                                {
                                    bool load = code == OpCodeREnum.Ldfld;
                                    byte* receiver = frameBase + (load ? ip->SrcOffset : ip->DstOffset);
                                    clrType = (CLRType)AppDomain.GetType(ip->Operand3);
                                    objIndex = *(int*)receiver;
                                    if (ip->Operand4 < 0)
                                        obj = ReadAddress(objIndex, *(int*)(receiver + 4), clrType, mStack);
                                    else
                                    {
                                        if (objIndex < 0 || mStack[objIndex] == null)
                                            throw new NullReferenceException();
                                        obj = mStack[objIndex];
                                        if (obj is ILTypeInstance)
                                            obj = ((ILTypeInstance)obj).CLRInstance;
                                    }
                                    t = AppDomain.GetType(clrType.Fields[ip->Operand2].FieldType);
                                    if (load)
                                    {
                                        object value = clrType.GetFieldValue(ip->Operand2, obj);
                                        if (t.IsValueType)
                                            WriteValue(frameBase + ip->DstOffset, t, value, mStack, frameRefBase + ip->Operand);
                                        else
                                            WriteNeoCLRReference(frameBase + ip->DstOffset, mStack, frameRefBase + ip->Operand, value);
                                    }
                                    else
                                    {
                                        object value = ReadValue(frameBase + ip->SrcOffset, t, mStack, frameRefBase + ip->Operand);
                                        if (value is ILTypeInstance && !t.TypeForCLR.IsInstanceOfType(value))
                                            value = t.TypeForCLR.CheckCLRTypes(value);
                                        clrType.SetFieldValue(ip->Operand2, ref obj, value);
                                        if (ip->Operand4 < 0 && clrType.IsValueType)
                                            WriteAddress(objIndex, *(int*)(receiver + 4), clrType, obj, mStack);
                                    }
                                    break;
                                }
                            case OpCodeREnum.Ldfld_I1:
                                if (ip->Operand4 == OpCodeR.ILHeapReceiver)
                                {
                                    ins = GetNeoILInstance(mStack, *(int*)(frameBase + ip->SrcOffset));
                                    *(int*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<sbyte>(
                                        ref ins.Primitives[ip->Operand2]);
                                }
                                else if (ip->Operand4 > 0)
                                    *(int*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<sbyte>(
                                        ref *(byte*)(frameBase + ip->SrcOffset + ip->Operand2));
                                else
                                {
                                    ResolveFieldReceiver(
                                        frameBase + ip->SrcOffset, ip->Operand4, mStack,
                                        out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                    if (objIndex == -1)
                                        *(int*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<sbyte>(
                                            ref ResolveNeoFrameTarget(stackBase, dstIdx + ip->Operand2));
                                    else if (fieldIns != null || obj is NeoValueOwner)
                                        *(int*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<sbyte>(
                                            ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx + ip->Operand2));
                                    else
                                    {
                                        obj = clrType.GetFieldValue(FieldHash(clrType, ip->Operand2), obj);
                                        *(int*)(frameBase + ip->DstOffset) =
                                            obj is bool ? ((bool)obj ? 1 : 0) : Convert.ToSByte(obj);
                                    }
                                }
                                break;
                            case OpCodeREnum.Ldfld_U1:
                                if (ip->Operand4 == OpCodeR.ILHeapReceiver)
                                {
                                    ins = GetNeoILInstance(mStack, *(int*)(frameBase + ip->SrcOffset));
                                    *(int*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<byte>(
                                        ref ins.Primitives[ip->Operand2]);
                                }
                                else if (ip->Operand4 > 0)
                                    *(int*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<byte>(
                                        ref *(byte*)(frameBase + ip->SrcOffset + ip->Operand2));
                                else
                                {
                                    ResolveFieldReceiver(
                                        frameBase + ip->SrcOffset, ip->Operand4, mStack,
                                        out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                    if (objIndex == -1)
                                        *(int*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<byte>(
                                            ref ResolveNeoFrameTarget(stackBase, dstIdx + ip->Operand2));
                                    else if (fieldIns != null || obj is NeoValueOwner)
                                        *(int*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<byte>(
                                            ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx + ip->Operand2));
                                    else
                                        clrType.CopyFieldToNeoFrame(FieldHash(clrType, ip->Operand2), obj, this, frameBase + ip->DstOffset, 0, mStack);
                                }
                                break;
                            case OpCodeREnum.Ldfld_I2:
                                if (ip->Operand4 == OpCodeR.ILHeapReceiver)
                                {
                                    ins = GetNeoILInstance(mStack, *(int*)(frameBase + ip->SrcOffset));
                                    *(int*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<short>(
                                        ref ins.Primitives[ip->Operand2]);
                                }
                                else if (ip->Operand4 > 0)
                                    *(int*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<short>(
                                        ref *(byte*)(frameBase + ip->SrcOffset + ip->Operand2));
                                else
                                {
                                    ResolveFieldReceiver(
                                        frameBase + ip->SrcOffset, ip->Operand4, mStack,
                                        out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                    if (objIndex == -1)
                                        *(int*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<short>(
                                            ref ResolveNeoFrameTarget(stackBase, dstIdx + ip->Operand2));
                                    else if (fieldIns != null || obj is NeoValueOwner)
                                        *(int*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<short>(
                                            ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx + ip->Operand2));
                                    else
                                        clrType.CopyFieldToNeoFrame(FieldHash(clrType, ip->Operand2), obj, this, frameBase + ip->DstOffset, 0, mStack);
                                }
                                break;
                            case OpCodeREnum.Ldfld_U2:
                                if (ip->Operand4 == OpCodeR.ILHeapReceiver)
                                {
                                    ins = GetNeoILInstance(mStack, *(int*)(frameBase + ip->SrcOffset));
                                    *(int*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<ushort>(
                                        ref ins.Primitives[ip->Operand2]);
                                }
                                else if (ip->Operand4 > 0)
                                    *(int*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<ushort>(
                                        ref *(byte*)(frameBase + ip->SrcOffset + ip->Operand2));
                                else
                                {
                                    ResolveFieldReceiver(
                                        frameBase + ip->SrcOffset, ip->Operand4, mStack,
                                        out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                    if (objIndex == -1)
                                        *(int*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<ushort>(
                                            ref ResolveNeoFrameTarget(stackBase, dstIdx + ip->Operand2));
                                    else if (fieldIns != null || obj is NeoValueOwner)
                                        *(int*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<ushort>(
                                            ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx + ip->Operand2));
                                    else
                                        clrType.CopyFieldToNeoFrame(FieldHash(clrType, ip->Operand2), obj, this, frameBase + ip->DstOffset, 0, mStack);
                                }
                                break;
                            case OpCodeREnum.Ldfld_I4:
                                if (ip->Operand4 == OpCodeR.ILHeapReceiver)
                                {
                                    ins = GetNeoILInstance(mStack, *(int*)(frameBase + ip->SrcOffset));
                                    *(int*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<int>(
                                        ref ins.Primitives[ip->Operand2]);
                                }
                                else if (ip->Operand4 > 0)
                                    *(int*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<int>(
                                        ref *(byte*)(frameBase + ip->SrcOffset + ip->Operand2));
                                else
                                {
                                    ResolveFieldReceiver(
                                        frameBase + ip->SrcOffset, ip->Operand4, mStack,
                                        out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                    if (objIndex == -1)
                                        *(int*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<int>(
                                            ref ResolveNeoFrameTarget(stackBase, dstIdx + ip->Operand2));
                                    else if (fieldIns != null || obj is NeoValueOwner)
                                        *(int*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<int>(
                                            ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx + ip->Operand2));
                                    else
                                        clrType.CopyFieldToNeoFrame(FieldHash(clrType, ip->Operand2), obj, this, frameBase + ip->DstOffset, 0, mStack);
                                }
                                break;
                            case OpCodeREnum.Ldfld_U4:
                                if (ip->Operand4 == OpCodeR.ILHeapReceiver)
                                {
                                    ins = GetNeoILInstance(mStack, *(int*)(frameBase + ip->SrcOffset));
                                    *(uint*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<uint>(
                                        ref ins.Primitives[ip->Operand2]);
                                }
                                else if (ip->Operand4 > 0)
                                    *(uint*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<uint>(
                                        ref *(byte*)(frameBase + ip->SrcOffset + ip->Operand2));
                                else
                                {
                                    ResolveFieldReceiver(
                                        frameBase + ip->SrcOffset, ip->Operand4, mStack,
                                        out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                    if (objIndex == -1)
                                        *(uint*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<uint>(
                                            ref ResolveNeoFrameTarget(stackBase, dstIdx + ip->Operand2));
                                    else if (fieldIns != null || obj is NeoValueOwner)
                                        *(uint*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<uint>(
                                            ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx + ip->Operand2));
                                    else
                                        clrType.CopyFieldToNeoFrame(FieldHash(clrType, ip->Operand2), obj, this, frameBase + ip->DstOffset, 0, mStack);
                                }
                                break;
                            case OpCodeREnum.Ldfld_I8:
                                if (ip->Operand4 == OpCodeR.ILHeapReceiver)
                                {
                                    ins = GetNeoILInstance(mStack, *(int*)(frameBase + ip->SrcOffset));
                                    *(long*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<long>(
                                        ref ins.Primitives[ip->Operand2]);
                                }
                                else if (ip->Operand4 > 0)
                                    *(long*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<long>(
                                        ref *(byte*)(frameBase + ip->SrcOffset + ip->Operand2));
                                else
                                {
                                    ResolveFieldReceiver(
                                        frameBase + ip->SrcOffset, ip->Operand4, mStack,
                                        out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                    if (objIndex == -1)
                                        *(long*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<long>(
                                            ref ResolveNeoFrameTarget(stackBase, dstIdx + ip->Operand2));
                                    else if (fieldIns != null || obj is NeoValueOwner)
                                        *(long*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<long>(
                                            ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx + ip->Operand2));
                                    else
                                        clrType.CopyFieldToNeoFrame(FieldHash(clrType, ip->Operand2), obj, this, frameBase + ip->DstOffset, 0, mStack);
                                }
                                break;
                            case OpCodeREnum.Ldfld_U8:
                                if (ip->Operand4 == OpCodeR.ILHeapReceiver)
                                {
                                    ins = GetNeoILInstance(mStack, *(int*)(frameBase + ip->SrcOffset));
                                    *(ulong*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<ulong>(
                                        ref ins.Primitives[ip->Operand2]);
                                }
                                else if (ip->Operand4 > 0)
                                    *(ulong*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<ulong>(
                                        ref *(byte*)(frameBase + ip->SrcOffset + ip->Operand2));
                                else
                                {
                                    ResolveFieldReceiver(
                                        frameBase + ip->SrcOffset, ip->Operand4, mStack,
                                        out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                    if (objIndex == -1)
                                        *(ulong*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<ulong>(
                                            ref ResolveNeoFrameTarget(stackBase, dstIdx + ip->Operand2));
                                    else if (fieldIns != null || obj is NeoValueOwner)
                                        *(ulong*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<ulong>(
                                            ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx + ip->Operand2));
                                    else
                                        clrType.CopyFieldToNeoFrame(FieldHash(clrType, ip->Operand2), obj, this, frameBase + ip->DstOffset, 0, mStack);
                                }
                                break;
                            case OpCodeREnum.Ldfld_R4:
                                if (ip->Operand4 == OpCodeR.ILHeapReceiver)
                                {
                                    ins = GetNeoILInstance(mStack, *(int*)(frameBase + ip->SrcOffset));
                                    *(float*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<float>(
                                        ref ins.Primitives[ip->Operand2]);
                                }
                                else if (ip->Operand4 > 0)
                                    *(float*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<float>(
                                        ref *(byte*)(frameBase + ip->SrcOffset + ip->Operand2));
                                else
                                {
                                    ResolveFieldReceiver(
                                        frameBase + ip->SrcOffset, ip->Operand4, mStack,
                                        out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                    if (objIndex == -1)
                                        *(float*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<float>(
                                            ref ResolveNeoFrameTarget(stackBase, dstIdx + ip->Operand2));
                                    else if (fieldIns != null || obj is NeoValueOwner)
                                        *(float*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<float>(
                                            ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx + ip->Operand2));
                                    else
                                        clrType.CopyFieldToNeoFrame(FieldHash(clrType, ip->Operand2), obj, this, frameBase + ip->DstOffset, 0, mStack);
                                }
                                break;
                            case OpCodeREnum.Ldfld_R8:
                                if (ip->Operand4 == OpCodeR.ILHeapReceiver)
                                {
                                    ins = GetNeoILInstance(mStack, *(int*)(frameBase + ip->SrcOffset));
                                    *(double*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<double>(
                                        ref ins.Primitives[ip->Operand2]);
                                }
                                else if (ip->Operand4 > 0)
                                    *(double*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<double>(
                                        ref *(byte*)(frameBase + ip->SrcOffset + ip->Operand2));
                                else
                                {
                                    ResolveFieldReceiver(
                                        frameBase + ip->SrcOffset, ip->Operand4, mStack,
                                        out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                    if (objIndex == -1)
                                        *(double*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<double>(
                                            ref ResolveNeoFrameTarget(stackBase, dstIdx + ip->Operand2));
                                    else if (fieldIns != null || obj is NeoValueOwner)
                                        *(double*)(frameBase + ip->DstOffset) = Unsafe.ReadUnaligned<double>(
                                            ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx + ip->Operand2));
                                    else
                                        clrType.CopyFieldToNeoFrame(FieldHash(clrType, ip->Operand2), obj, this, frameBase + ip->DstOffset, 0, mStack);
                                }
                                break;
                            case OpCodeREnum.Ldfld_Ref:
                                if (ip->Operand4 == OpCodeR.ILHeapReceiver)
                                    obj = GetNeoILInstance(mStack, *(int*)(frameBase + ip->SrcOffset)).ManagedObjects[ip->Operand3];
                                else if (ip->Operand4 > 0)
                                {
                                    // inline direct: struct.RefOffset + 1
                                    srcIdx = frameRefBase + (ip->Operand4 - 1) + ip->Operand3;
                                    if (srcIdx < 0 || srcIdx >= mStack.Count)
                                        throw new InvalidProgramException(
                                            string.Format("Neo Ldfld_Ref inline mStack index {0} is out of range [0,{1}).",
                                                srcIdx, mStack.Count));
                                    obj = mStack[srcIdx];
                                }
                                else if (ip->Operand4 < 0)
                                {
                                    // Ref-Slot receiver: -1 - structRefOffset
                                    srcRefOffset = -1 - ip->Operand4;
                                    ResolveFieldReceiver(
                                        frameBase + ip->SrcOffset, ip->Operand4, mStack,
                                        out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                    if (objIndex == -1)
                                    {
                                        // FRAME_REF：帧内 struct 的引用字段位于 mStack 的定位 ref 区。
                                        srcIdx = FrameReferenceIndex(dstIdx) + ip->Operand3;
                                        if (srcIdx < 0 || srcIdx >= mStack.Count)
                                            throw new InvalidProgramException(
                                                string.Format("Neo Ldfld_Ref frame mStack index {0} is out of range [0,{1}).",
                                                    srcIdx, mStack.Count));
                                        obj = mStack[srcIdx];
                                    }
                                    else if (fieldIns != null)
                                    {
                                        obj = fieldIns.ManagedObjects[ReferenceOffset(fieldIns.Type, dstIdx, fieldIns is ILTypeStaticInstance) + ip->Operand3];
                                    }
                                    else if ((owner = obj as NeoValueOwner) != null)
                                        obj = owner.References[ReferenceOffset(owner.Type, dstIdx) + ip->Operand3];
                                    else
                                    {
                                        obj = clrType.GetFieldValue(FieldHash(clrType, ip->Operand2), obj);
                                    }
                                }
                                else
                                {
                                    ResolveFieldReceiver(
                                        frameBase + ip->SrcOffset, 0, mStack,
                                        out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                    if (fieldIns != null)
                                        obj = fieldIns.ManagedObjects[ip->Operand3];
                                    else
                                        obj = clrType.GetFieldValue(FieldHash(clrType, ip->Operand2), obj);
                                }
                                dstIdx = ip->Operand;
                                if (dstIdx < 0)
                                {
                                    dstIdx = ~dstIdx;
                                    obj = RuntimeHelpers.GetObjectValue(obj);
                                }
                                dstIdx += frameRefBase;
                                if (dstIdx < 0 || dstIdx >= mStack.Count)
                                    throw new InvalidProgramException(
                                        string.Format("Neo Ldfld_Ref destination mStack index {0} is out of range [0,{1}).",
                                            dstIdx, mStack.Count));
                                mStack[dstIdx] = obj;
                                *(int*)(frameBase + ip->DstOffset) = obj != null ? dstIdx : -1;
                                break;
                            case OpCodeREnum.Stfld_I1:
                            case OpCodeREnum.Stfld_U1:
                                if (ip->Operand4 == OpCodeR.ILHeapReceiver)
                                {
                                    ins = GetNeoILInstance(mStack, *(int*)(frameBase + ip->DstOffset));
                                    Unsafe.WriteUnaligned(
                                        ref ins.Primitives[ip->Operand2],
                                        *(byte*)(frameBase + ip->SrcOffset));
                                }
                                else if (ip->Operand4 > 0)
                                    Unsafe.WriteUnaligned(
                                        ref *(byte*)(frameBase + ip->DstOffset + ip->Operand2),
                                        *(byte*)(frameBase + ip->SrcOffset));
                                else
                                {
                                    ResolveFieldReceiver(
                                        frameBase + ip->DstOffset, ip->Operand4, mStack,
                                        out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                    if (objIndex == -1)
                                        Unsafe.WriteUnaligned(
                                            ref ResolveNeoFrameTarget(stackBase, dstIdx + ip->Operand2),
                                            *(byte*)(frameBase + ip->SrcOffset));
                                    else if (fieldIns != null || obj is NeoValueOwner)
                                        Unsafe.WriteUnaligned(
                                            ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx + ip->Operand2),
                                            *(byte*)(frameBase + ip->SrcOffset));
                                    else
                                    {
                                        clrType.AssignFieldFromNeoFrame(FieldHash(clrType, ip->Operand2), ref obj, this, frameBase + ip->SrcOffset, mStack);
                                        CommitFieldReceiver(mStack, objIndex, dstIdx, obj);
                                    }
                                }
                                break;
                            case OpCodeREnum.Stfld_I2:
                                if (ip->Operand4 == OpCodeR.ILHeapReceiver)
                                {
                                    ins = GetNeoILInstance(mStack, *(int*)(frameBase + ip->DstOffset));
                                    Unsafe.WriteUnaligned(
                                        ref ins.Primitives[ip->Operand2],
                                        *(short*)(frameBase + ip->SrcOffset));
                                }
                                else if (ip->Operand4 > 0)
                                    Unsafe.WriteUnaligned(
                                        ref *(byte*)(frameBase + ip->DstOffset + ip->Operand2),
                                        *(short*)(frameBase + ip->SrcOffset));
                                else
                                {
                                    ResolveFieldReceiver(
                                        frameBase + ip->DstOffset, ip->Operand4, mStack,
                                        out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                    if (objIndex == -1)
                                        Unsafe.WriteUnaligned(
                                            ref ResolveNeoFrameTarget(stackBase, dstIdx + ip->Operand2),
                                            *(short*)(frameBase + ip->SrcOffset));
                                    else if (fieldIns != null || obj is NeoValueOwner)
                                        Unsafe.WriteUnaligned(
                                            ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx + ip->Operand2),
                                            *(short*)(frameBase + ip->SrcOffset));
                                    else
                                    {
                                        clrType.AssignFieldFromNeoFrame(FieldHash(clrType, ip->Operand2), ref obj, this, frameBase + ip->SrcOffset, mStack);
                                        CommitFieldReceiver(mStack, objIndex, dstIdx, obj);
                                    }
                                }
                                break;
                            case OpCodeREnum.Stfld_U2:
                                if (ip->Operand4 == OpCodeR.ILHeapReceiver)
                                {
                                    ins = GetNeoILInstance(mStack, *(int*)(frameBase + ip->DstOffset));
                                    Unsafe.WriteUnaligned(
                                        ref ins.Primitives[ip->Operand2],
                                        *(ushort*)(frameBase + ip->SrcOffset));
                                }
                                else if (ip->Operand4 > 0)
                                    Unsafe.WriteUnaligned(
                                        ref *(byte*)(frameBase + ip->DstOffset + ip->Operand2),
                                        *(ushort*)(frameBase + ip->SrcOffset));
                                else
                                {
                                    ResolveFieldReceiver(
                                        frameBase + ip->DstOffset, ip->Operand4, mStack,
                                        out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                    if (objIndex == -1)
                                        Unsafe.WriteUnaligned(
                                            ref ResolveNeoFrameTarget(stackBase, dstIdx + ip->Operand2),
                                            *(ushort*)(frameBase + ip->SrcOffset));
                                    else if (fieldIns != null || obj is NeoValueOwner)
                                        Unsafe.WriteUnaligned(
                                            ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx + ip->Operand2),
                                            *(ushort*)(frameBase + ip->SrcOffset));
                                    else
                                    {
                                        clrType.AssignFieldFromNeoFrame(FieldHash(clrType, ip->Operand2), ref obj, this, frameBase + ip->SrcOffset, mStack);
                                        CommitFieldReceiver(mStack, objIndex, dstIdx, obj);
                                    }
                                }
                                break;
                            case OpCodeREnum.Stfld_I4:
                                if (ip->Operand4 == OpCodeR.ILHeapReceiver)
                                {
                                    ins = GetNeoILInstance(mStack, *(int*)(frameBase + ip->DstOffset));
                                    Unsafe.WriteUnaligned(
                                        ref ins.Primitives[ip->Operand2],
                                        *(int*)(frameBase + ip->SrcOffset));
                                }
                                else if (ip->Operand4 > 0)
                                    Unsafe.WriteUnaligned(
                                        ref *(byte*)(frameBase + ip->DstOffset + ip->Operand2),
                                        *(int*)(frameBase + ip->SrcOffset));
                                else
                                {
                                    ResolveFieldReceiver(
                                        frameBase + ip->DstOffset, ip->Operand4, mStack,
                                        out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                    if (objIndex == -1)
                                        Unsafe.WriteUnaligned(
                                            ref ResolveNeoFrameTarget(stackBase, dstIdx + ip->Operand2),
                                            *(int*)(frameBase + ip->SrcOffset));
                                    else if (fieldIns != null || obj is NeoValueOwner)
                                        Unsafe.WriteUnaligned(
                                            ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx + ip->Operand2),
                                            *(int*)(frameBase + ip->SrcOffset));
                                    else
                                    {
                                        clrType.AssignFieldFromNeoFrame(FieldHash(clrType, ip->Operand2), ref obj, this, frameBase + ip->SrcOffset, mStack);
                                        CommitFieldReceiver(mStack, objIndex, dstIdx, obj);
                                    }
                                }
                                break;
                            case OpCodeREnum.Stfld_U4:
                                if (ip->Operand4 == OpCodeR.ILHeapReceiver)
                                {
                                    ins = GetNeoILInstance(mStack, *(int*)(frameBase + ip->DstOffset));
                                    Unsafe.WriteUnaligned(
                                        ref ins.Primitives[ip->Operand2],
                                        *(uint*)(frameBase + ip->SrcOffset));
                                }
                                else if (ip->Operand4 > 0)
                                    Unsafe.WriteUnaligned(
                                        ref *(byte*)(frameBase + ip->DstOffset + ip->Operand2),
                                        *(uint*)(frameBase + ip->SrcOffset));
                                else
                                {
                                    ResolveFieldReceiver(
                                        frameBase + ip->DstOffset, ip->Operand4, mStack,
                                        out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                    if (objIndex == -1)
                                        Unsafe.WriteUnaligned(
                                            ref ResolveNeoFrameTarget(stackBase, dstIdx + ip->Operand2),
                                            *(uint*)(frameBase + ip->SrcOffset));
                                    else if (fieldIns != null || obj is NeoValueOwner)
                                        Unsafe.WriteUnaligned(
                                            ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx + ip->Operand2),
                                            *(uint*)(frameBase + ip->SrcOffset));
                                    else
                                    {
                                        clrType.AssignFieldFromNeoFrame(FieldHash(clrType, ip->Operand2), ref obj, this, frameBase + ip->SrcOffset, mStack);
                                        CommitFieldReceiver(mStack, objIndex, dstIdx, obj);
                                    }
                                }
                                break;
                            case OpCodeREnum.Stfld_I8:
                                if (ip->Operand4 == OpCodeR.ILHeapReceiver)
                                {
                                    ins = GetNeoILInstance(mStack, *(int*)(frameBase + ip->DstOffset));
                                    Unsafe.WriteUnaligned(
                                        ref ins.Primitives[ip->Operand2],
                                        *(long*)(frameBase + ip->SrcOffset));
                                }
                                else if (ip->Operand4 > 0)
                                    Unsafe.WriteUnaligned(
                                        ref *(byte*)(frameBase + ip->DstOffset + ip->Operand2),
                                        *(long*)(frameBase + ip->SrcOffset));
                                else
                                {
                                    ResolveFieldReceiver(
                                        frameBase + ip->DstOffset, ip->Operand4, mStack,
                                        out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                    if (objIndex == -1)
                                        Unsafe.WriteUnaligned(
                                            ref ResolveNeoFrameTarget(stackBase, dstIdx + ip->Operand2),
                                            *(long*)(frameBase + ip->SrcOffset));
                                    else if (fieldIns != null || obj is NeoValueOwner)
                                        Unsafe.WriteUnaligned(
                                            ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx + ip->Operand2),
                                            *(long*)(frameBase + ip->SrcOffset));
                                    else
                                    {
                                        clrType.AssignFieldFromNeoFrame(FieldHash(clrType, ip->Operand2), ref obj, this, frameBase + ip->SrcOffset, mStack);
                                        CommitFieldReceiver(mStack, objIndex, dstIdx, obj);
                                    }
                                }
                                break;
                            case OpCodeREnum.Stfld_U8:
                                if (ip->Operand4 == OpCodeR.ILHeapReceiver)
                                {
                                    ins = GetNeoILInstance(mStack, *(int*)(frameBase + ip->DstOffset));
                                    Unsafe.WriteUnaligned(
                                        ref ins.Primitives[ip->Operand2],
                                        *(ulong*)(frameBase + ip->SrcOffset));
                                }
                                else if (ip->Operand4 > 0)
                                    Unsafe.WriteUnaligned(
                                        ref *(byte*)(frameBase + ip->DstOffset + ip->Operand2),
                                        *(ulong*)(frameBase + ip->SrcOffset));
                                else
                                {
                                    ResolveFieldReceiver(
                                        frameBase + ip->DstOffset, ip->Operand4, mStack,
                                        out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                    if (objIndex == -1)
                                        Unsafe.WriteUnaligned(
                                            ref ResolveNeoFrameTarget(stackBase, dstIdx + ip->Operand2),
                                            *(ulong*)(frameBase + ip->SrcOffset));
                                    else if (fieldIns != null || obj is NeoValueOwner)
                                        Unsafe.WriteUnaligned(
                                            ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx + ip->Operand2),
                                            *(ulong*)(frameBase + ip->SrcOffset));
                                    else
                                    {
                                        clrType.AssignFieldFromNeoFrame(FieldHash(clrType, ip->Operand2), ref obj, this, frameBase + ip->SrcOffset, mStack);
                                        CommitFieldReceiver(mStack, objIndex, dstIdx, obj);
                                    }
                                }
                                break;
                            case OpCodeREnum.Stfld_R4:
                                if (ip->Operand4 == OpCodeR.ILHeapReceiver)
                                {
                                    ins = GetNeoILInstance(mStack, *(int*)(frameBase + ip->DstOffset));
                                    Unsafe.WriteUnaligned(
                                        ref ins.Primitives[ip->Operand2],
                                        *(float*)(frameBase + ip->SrcOffset));
                                }
                                else if (ip->Operand4 > 0)
                                    Unsafe.WriteUnaligned(
                                        ref *(byte*)(frameBase + ip->DstOffset + ip->Operand2),
                                        *(float*)(frameBase + ip->SrcOffset));
                                else
                                {
                                    ResolveFieldReceiver(
                                        frameBase + ip->DstOffset, ip->Operand4, mStack,
                                        out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                    if (objIndex == -1)
                                        Unsafe.WriteUnaligned(
                                            ref ResolveNeoFrameTarget(stackBase, dstIdx + ip->Operand2),
                                            *(float*)(frameBase + ip->SrcOffset));
                                    else if (fieldIns != null || obj is NeoValueOwner)
                                        Unsafe.WriteUnaligned(
                                            ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx + ip->Operand2),
                                            *(float*)(frameBase + ip->SrcOffset));
                                    else
                                    {
                                        clrType.AssignFieldFromNeoFrame(FieldHash(clrType, ip->Operand2), ref obj, this, frameBase + ip->SrcOffset, mStack);
                                        CommitFieldReceiver(mStack, objIndex, dstIdx, obj);
                                    }
                                }
                                break;
                            case OpCodeREnum.Stfld_R8:
                                if (ip->Operand4 == OpCodeR.ILHeapReceiver)
                                {
                                    ins = GetNeoILInstance(mStack, *(int*)(frameBase + ip->DstOffset));
                                    Unsafe.WriteUnaligned(
                                        ref ins.Primitives[ip->Operand2],
                                        *(double*)(frameBase + ip->SrcOffset));
                                }
                                else if (ip->Operand4 > 0)
                                    Unsafe.WriteUnaligned(
                                        ref *(byte*)(frameBase + ip->DstOffset + ip->Operand2),
                                        *(double*)(frameBase + ip->SrcOffset));
                                else
                                {
                                    ResolveFieldReceiver(
                                        frameBase + ip->DstOffset, ip->Operand4, mStack,
                                        out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                    if (objIndex == -1)
                                        Unsafe.WriteUnaligned(
                                            ref ResolveNeoFrameTarget(stackBase, dstIdx + ip->Operand2),
                                            *(double*)(frameBase + ip->SrcOffset));
                                    else if (fieldIns != null || obj is NeoValueOwner)
                                        Unsafe.WriteUnaligned(
                                            ref ResolveNeoOwnedTarget(fieldIns, obj, dstIdx + ip->Operand2),
                                            *(double*)(frameBase + ip->SrcOffset));
                                    else
                                    {
                                        clrType.AssignFieldFromNeoFrame(FieldHash(clrType, ip->Operand2), ref obj, this, frameBase + ip->SrcOffset, mStack);
                                        CommitFieldReceiver(mStack, objIndex, dstIdx, obj);
                                    }
                                }
                                break;
                            case OpCodeREnum.Stfld_Ref:
                                srcIdx = *(int*)(frameBase + ip->SrcOffset);
                                object srcObj;
                                if (srcIdx < 0)
                                    srcObj = null;
                                else
                                {
                                    if (srcIdx >= mStack.Count)
                                        throw new InvalidProgramException(
                                            string.Format("Neo Stfld_Ref source mStack index {0} is out of range [0,{1}).",
                                                srcIdx, mStack.Count));
                                    srcObj = mStack[srcIdx];
                                }
                                if (ip->Operand4 == OpCodeR.ILHeapReceiver)
                                    GetNeoILInstance(mStack, *(int*)(frameBase + ip->DstOffset)).ManagedObjects[ip->Operand3] = srcObj;
                                else if (ip->Operand4 > 0)
                                {
                                    // inline direct: struct.RefOffset + 1
                                    dstIdx = frameRefBase + (ip->Operand4 - 1) + ip->Operand3;
                                    if (dstIdx < 0 || dstIdx >= mStack.Count)
                                        throw new InvalidProgramException(
                                            string.Format("Neo Stfld_Ref inline destination mStack index {0} is out of range [0,{1}).",
                                                dstIdx, mStack.Count));
                                    mStack[dstIdx] = srcObj;
                                    *(int*)(frameBase + ip->DstOffset + ip->Operand2) =
                                        srcObj != null ? dstIdx : -1;
                                }
                                else if (ip->Operand4 < 0)
                                {
                                    // Ref-Slot receiver: -1 - structRefOffset
                                    dstRefOffset = -1 - ip->Operand4;
                                    ResolveFieldReceiver(
                                        frameBase + ip->DstOffset, ip->Operand4, mStack,
                                        out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                    if (objIndex == -1)
                                    {
                                        targetRef = FrameReferenceIndex(dstIdx) + ip->Operand3;
                                        mStack[targetRef] = srcObj;
                                        Unsafe.WriteUnaligned(ref ResolveNeoFrameTarget(stackBase, dstIdx + ip->Operand2), srcObj == null ? -1 : targetRef);
                                    }
                                    else if (fieldIns != null)
                                    {
                                        targetRef = ReferenceOffset(fieldIns.Type, dstIdx, fieldIns is ILTypeStaticInstance) + ip->Operand3;
                                        fieldIns.ManagedObjects[targetRef] = srcObj;
                                        Unsafe.WriteUnaligned(ref ResolveNeoILTarget(fieldIns, dstIdx + ip->Operand2),
                                            srcObj == null ? -1 : targetRef);
                                    }
                                    else if ((owner = obj as NeoValueOwner) != null)
                                    {
                                        targetRef = ReferenceOffset(owner.Type, dstIdx) + ip->Operand3;
                                        owner.References[targetRef] = srcObj;
                                        Unsafe.WriteUnaligned(ref owner.Bytes[dstIdx + ip->Operand2], srcObj == null ? -1 : targetRef);
                                    }
                                    else
                                    {
                                        clrType.AssignFieldFromNeoFrame(FieldHash(clrType, ip->Operand2), ref obj, this, frameBase + ip->SrcOffset, mStack);
                                        CommitFieldReceiver(mStack, objIndex, dstIdx, obj);
                                    }
                                }
                                else
                                {
                                    ResolveFieldReceiver(
                                        frameBase + ip->DstOffset, 0, mStack,
                                        out objIndex, out dstIdx, out obj, out fieldIns, out clrType);
                                    if (fieldIns != null)
                                        fieldIns.ManagedObjects[ip->Operand3] =
                                            srcIdx >= 0 ? mStack[srcIdx] : null;
                                    else
                                    {
                                        clrType.AssignFieldFromNeoFrame(FieldHash(clrType, ip->Operand2), ref obj, this, frameBase + ip->SrcOffset, mStack);
                                        CommitFieldReceiver(mStack, objIndex, dstIdx, obj);
                                    }
                                }
                                break;
                            case OpCodeREnum.Ldfld_Value:
                                sz = ip->Operand;
                                srcRefOffset = ip->Operand2 & 0xFFFF;
                                srcIdx = (ip->Operand2 >> 16) & 0xFFFF;
                                dstRefOffset = ip->Operand3 & 0xFFFF;
                                refCnt = (ip->Operand3 >> 16) & 0xFFFF;
                                if (ip->Operand4 > 0)
                                {
                                    // inline direct: dst struct.RefOffset + 1
                                    dstIdx = ip->Operand4 - 1;
                                    if (sz > 0)
                                        Unsafe.CopyBlockUnaligned(
                                            ref *(byte*)(frameBase + ip->DstOffset),
                                            ref *(byte*)(frameBase + ip->SrcOffset + srcRefOffset),
                                            (uint)sz);
                                    if (refCnt > 0)
                                        mStack.CopyTo(frameRefBase + dstIdx + dstRefOffset, mStack, frameRefBase + srcIdx, refCnt);
                                }
                                else if (ip->Operand4 < 0)
                                {
                                    // Ref-Slot receiver: -1 - structRefOffset
                                    dstIdx = -1 - ip->Operand4;
                                    ResolveFieldReceiver(
                                        frameBase + ip->SrcOffset, ip->Operand4, mStack,
                                        out objIndex, out dstRefOffset, out obj, out fieldIns, out clrType);
                                    if (objIndex == -1)
                                    {
                                        // FRAME_REF: primitive block copy + ref-region 定位
                                        if (sz > 0)
                                            Unsafe.CopyBlockUnaligned(
                                                ref *(byte*)(frameBase + ip->DstOffset),
                                                ref ResolveNeoFrameTarget(stackBase, dstRefOffset + srcRefOffset),
                                                (uint)sz);
                                        if (refCnt > 0)
                                            mStack.CopyTo(FrameReferenceIndex(dstRefOffset) + (ip->Operand3 & 0xFFFF), mStack, frameRefBase + srcIdx, refCnt);
                                    }
                                    else if (fieldIns != null)
                                    {

                                        if (sz > 0)
                                            Unsafe.CopyBlockUnaligned(
                                                ref *(byte*)(frameBase + ip->DstOffset),
                                                ref ResolveNeoILTarget(fieldIns, dstRefOffset + srcRefOffset),
                                                (uint)sz);
                                        if (refCnt > 0)
                                            fieldIns.ManagedObjects.CopyTo(ReferenceOffset(fieldIns.Type, dstRefOffset, fieldIns is ILTypeStaticInstance) + (ip->Operand3 & 0xFFFF), mStack, frameRefBase + srcIdx, refCnt);
                                    }
                                    else if ((owner = obj as NeoValueOwner) != null)
                                    {
                                        if (sz > 0)
                                            Unsafe.CopyBlockUnaligned(ref *(frameBase + ip->DstOffset),
                                                ref owner.Bytes[dstRefOffset + srcRefOffset], (uint)sz);
                                        if (refCnt > 0)
                                            owner.References.CopyTo(ReferenceOffset(owner.Type, dstRefOffset) + (ip->Operand3 & 0xFFFF),
                                                mStack, frameRefBase + srcIdx, refCnt);
                                    }
                                    else
                                    {
                                        hash = FieldHash(clrType, srcRefOffset);
                                        t = AppDomain.GetType(clrType.Fields[hash].FieldType);
                                        WriteValue(frameBase + ip->DstOffset, t, clrType.GetFieldValue(hash, obj), mStack, frameRefBase + srcIdx);
                                    }
                                }
                                else
                                {
                                    ins = GetNeoILInstance(mStack, *(int*)(frameBase + ip->SrcOffset));
                                    if (sz > 0)
                                        Unsafe.CopyBlockUnaligned(
                                            ref *(byte*)(frameBase + ip->DstOffset),
                                            ref ResolveNeoILTarget(ins, srcRefOffset),
                                            (uint)sz);
                                    if (refCnt > 0)
                                        ins.ManagedObjects.CopyTo(dstRefOffset, mStack, frameRefBase + srcIdx, refCnt);
                                }
                                break;
                            case OpCodeREnum.Stfld_Value:
                                sz = ip->Operand;
                                srcRefOffset = ip->Operand2 & 0xFFFF;
                                srcIdx = (ip->Operand2 >> 16) & 0xFFFF;
                                dstRefOffset = ip->Operand3 & 0xFFFF;
                                refCnt = (ip->Operand3 >> 16) & 0xFFFF;
                                if (ip->Operand4 > 0)
                                {
                                    // inline direct: receiver struct.RefOffset + 1
                                    dstIdx = ip->Operand4 - 1;
                                    if (sz > 0)
                                        Unsafe.CopyBlockUnaligned(
                                            ref *(byte*)(frameBase + ip->DstOffset + srcRefOffset),
                                            ref *(byte*)(frameBase + ip->SrcOffset),
                                            (uint)sz);
                                    if (refCnt > 0)
                                        mStack.CopyTo(frameRefBase + srcIdx, mStack, frameRefBase + dstIdx + dstRefOffset, refCnt);
                                }
                                else if (ip->Operand4 < 0)
                                {
                                    // Ref-Slot receiver: -1 - structRefOffset
                                    dstIdx = -1 - ip->Operand4;
                                    ResolveFieldReceiver(
                                        frameBase + ip->DstOffset, ip->Operand4, mStack,
                                        out objIndex, out dstRefOffset, out obj, out fieldIns, out clrType);
                                    if (objIndex == -1)
                                    {
                                        if (sz > 0)
                                            Unsafe.CopyBlockUnaligned(
                                                ref ResolveNeoFrameTarget(stackBase, dstRefOffset + srcRefOffset),
                                                ref *(byte*)(frameBase + ip->SrcOffset),
                                                (uint)sz);
                                        if (refCnt > 0)
                                            mStack.CopyTo(frameRefBase + srcIdx, mStack, FrameReferenceIndex(dstRefOffset) + (ip->Operand3 & 0xFFFF), refCnt);
                                    }
                                    else if (fieldIns != null)
                                    {

                                        if (sz > 0)
                                            Unsafe.CopyBlockUnaligned(
                                                ref ResolveNeoILTarget(fieldIns, dstRefOffset + srcRefOffset),
                                                ref *(byte*)(frameBase + ip->SrcOffset),
                                                (uint)sz);
                                        if (refCnt > 0)
                                            mStack.CopyTo(frameRefBase + srcIdx, fieldIns.ManagedObjects, ReferenceOffset(fieldIns.Type, dstRefOffset, fieldIns is ILTypeStaticInstance) + (ip->Operand3 & 0xFFFF), refCnt);
                                    }
                                    else if ((owner = obj as NeoValueOwner) != null)
                                    {
                                        if (sz > 0)
                                            Unsafe.CopyBlockUnaligned(ref owner.Bytes[dstRefOffset + srcRefOffset],
                                                ref *(frameBase + ip->SrcOffset), (uint)sz);
                                        if (refCnt > 0)
                                            mStack.CopyTo(frameRefBase + srcIdx, owner.References,
                                                ReferenceOffset(owner.Type, dstRefOffset) + (ip->Operand3 & 0xFFFF), refCnt);
                                    }
                                    else
                                    {
                                        hash = FieldHash(clrType, srcRefOffset);
                                        t = AppDomain.GetType(clrType.Fields[hash].FieldType);
                                        clrType.SetFieldValue(hash, ref obj, ReadValue(frameBase + ip->SrcOffset, t, mStack, frameRefBase + srcIdx));
                                        CommitFieldReceiver(mStack, objIndex, dstRefOffset, obj);
                                    }
                                }
                                else
                                {
                                    ins = GetNeoILInstance(mStack, *(int*)(frameBase + ip->DstOffset));
                                    if (sz > 0)
                                        Unsafe.CopyBlockUnaligned(
                                            ref ResolveNeoILTarget(ins, srcRefOffset),
                                            ref *(byte*)(frameBase + ip->SrcOffset),
                                            (uint)sz);
                                    if (refCnt > 0)
                                        mStack.CopyTo(frameRefBase + srcIdx, ins.ManagedObjects, dstRefOffset, refCnt);
                                }
                                break;
                            case OpCodeREnum.Unbox_NullableFrame:
                                {
                                    var nullable = (CLRType)AppDomain.GetType(ip->Operand);
                                    int sourceIndex = *(int*)(frameBase + ip->SrcOffset);
                                    byte* value = frameBase + ip->Operand2;
                                    WriteNullable(value, nullable, sourceIndex >= 0 ? mStack[sourceIndex] : null,
                                        mStack, frameRefBase + ip->Operand3);
                                    *(int*)(frameBase + ip->DstOffset) = -1;
                                    *(int*)(frameBase + ip->DstOffset + 4) = (int)(value - stackBase);
                                }
                                break;
                            case OpCodeREnum.Unbox:
                            case OpCodeREnum.Unbox_Any:
                                dstRefOffset = ip->Operand3;
                                t = AppDomain.GetType(ip->Operand);
                                if (t == null)
                                    throw new NullReferenceException();
                                srcIdx = *(int*)(frameBase + ip->SrcOffset);
                                obj = srcIdx >= 0 ? mStack[srcIdx] : null;
                                if (t is CLRType { IsNeoNullable: true } unboxedNullable)
                                {
                                    if (code == OpCodeREnum.Unbox_Any)
                                        WriteNullable(frameBase + ip->DstOffset, unboxedNullable, obj, mStack, frameRefBase + dstRefOffset);
                                    else
                                    {
                                        owner = new NeoValueOwner(unboxedNullable, unboxedNullable.NeoValueLayout);
                                        fixed (byte* bytes = owner.Bytes)
                                            WriteNullable(bytes, unboxedNullable, obj, owner.References, 0);
                                        int anchor = frameRefBase + dstRefOffset;
                                        mStack[anchor] = owner;
                                        *(int*)(frameBase + ip->DstOffset) = anchor;
                                        *(int*)(frameBase + ip->DstOffset + 4) = 0;
                                    }
                                    break;
                                }
                                if (code == OpCodeREnum.Unbox_Any && !t.IsValueType)
                                {
                                    if (obj == null)
                                    {
                                        dstIdx = frameRefBase + dstRefOffset;
                                        mStack[dstIdx] = null;
                                        *(int*)(frameBase + ip->DstOffset) = -1;
                                        break;
                                    }
                                    bool referenceMatch = obj is ILTypeInstance referenceInstance
                                        ? referenceInstance.CanAssignTo(t)
                                        : t.TypeForCLR.IsAssignableFrom(obj.GetType());
                                    if (!referenceMatch)
                                        throw new InvalidCastException();
                                    dstIdx = frameRefBase + dstRefOffset;
                                    mStack[dstIdx] = obj;
                                    *(int*)(frameBase + ip->DstOffset) = dstIdx;
                                    break;
                                }
                                if (obj == null)
                                    throw new NullReferenceException();
                                ilType = t as ILType;
                                if (ilType != null)
                                {
                                    ins = obj as ILTypeInstance;
                                    if (ins == null)
                                        throw new InvalidCastException();
                                    if (ilType.IsEnum)
                                    {
                                        sz = AppDomain.GetPrimitiveSize(ilType.FieldTypes[0]);
                                        if (sz > 0)
                                        {
                                            ref byte srcP = ref MemoryMarshal.GetReference(ins.Primitives.AsSpan());
                                            Unsafe.CopyBlock(ref *(frameBase + ip->DstOffset), ref srcP, (uint)sz);
                                        }
                                    }
                                    else if (ilType.IsPrimitive)
                                    {
                                        sz = AppDomain.GetPrimitiveSize(ilType);
                                        if (sz > 0 && ins.Primitives != null)
                                        {
                                            ref byte srcP = ref MemoryMarshal.GetReference(ins.Primitives.AsSpan());
                                            Unsafe.CopyBlock(ref *(frameBase + ip->DstOffset), ref srcP, (uint)sz);
                                        }
                                    }
                                    else if (ilType.IsValueType)
                                    {
                                        CopyILToFrame(ins,
                                                      frameBase, ip->DstOffset, dstRefOffset,
                                                      ilType.TotalPrimitiveSize, ilType.TotalReferenceCount,
                                                      mStack, frameRefBase);
                                    }
                                    else
                                    {
                                        throw new InvalidCastException();
                                    }
                                }
                                else
                                {
                                    // CLR value type Unbox / Unbox_Any. Dispatch by StructStorage classification.
                                    clrType = t as CLRType;
                                    if (clrType == null)
                                        throw new NotImplementedException("Neo Unbox on non-IL, non-CLRType target.");
                                    // Type check: the boxed CLR object must be assignable to the requested type.
                                    var enumValue = obj as ILEnumTypeInstance;
                                    if (enumValue != null && enumValue.Type.FieldTypes[0] == clrType)
                                    {
                                        fixed (byte* data = enumValue.Primitives)
                                            Unsafe.CopyBlockUnaligned(frameBase + ip->DstOffset, data, (uint)enumValue.Primitives.Length);
                                        break;
                                    }
                                    if (!clrType.TypeForCLR.IsInstanceOfType(obj))
                                        throw new InvalidCastException();
                                    if (clrType.IsPrimitive)
                                    {
                                        WriteNeoPrimitive(frameBase + ip->DstOffset, clrType, obj);
                                    }
                                    else if (clrType.StructStorage == ILRuntime.CLR.TypeSystem.StructStorage.Inline)
                                    {
                                        // Framework-uniform boxed → Inline: iterate declared fields, read each
                                        // from the boxed CLR object via reflection, write into the frame view.
                                        CopyBoxedClrObjectToFrame(obj, clrType,
                                                                  frameBase + ip->DstOffset,
                                                                  mStack, frameRefBase + dstRefOffset);
                                    }
                                    else
                                    {
                                        // Boxed storage: propagate the mStack index to the destination slot.
                                        // The destination frame slot is (4-byte mStack index, 1 ref slot).
                                        dstIdx = frameRefBase + dstRefOffset;
                                        mStack[dstIdx] = obj;
                                        *(int*)(frameBase + ip->DstOffset) = dstIdx;
                                    }
                                }
                                break;
                            default:
                                throw new NotImplementedException(string.Format("Neo: opcode {0} not yet implemented (Step 6)", code));
                        }
                        ip++;
                    }
                }
                catch (Exception ex)
                {
                    // An Endfinally propagation has already exhausted this method's clauses.
                    if (propagatingException) throw;
                    RecordNeoException(ex, method, (int)(ip - ptr));
                    if (exceptionState == null) exceptionState = new NeoExceptionState(this, ehs);
                    int target = exceptionState.Raise(ExceptionDispatchInfo.Capture(ex), (int)(ip - ptr));
                    if (target < 0)
                    {
                        unhandledException = true;
                        throw;
                    }
                    unhandledException = false;
                    EnterNeoExceptionTarget(exceptionState, frameDepth, frameBase, frameRefBase, totalRefSize, mStack);
                    ip = ptr + target;
                    goto Resume;
                }
            }

        Return:
            // Unwind: pop frame, truncate mStack back to entry baseline.
            if (stack.Frames.Count != frameDepth)
                throw new InvalidOperationException("Neo stack depth changed before return.");
            stack.Frames.DropTop();
            if (mStack.Count > frameRefBase)
            {
                mStack.RemoveRange(frameRefBase, mStack.Count - frameRefBase);
            }

            return frameBase;
#if DEBUG && !NO_PROFILER
            }
            finally
            {
                if (profiling)
                {
#if UNITY_5_5_OR_NEWER
                    UnityEngine.Profiling.Profiler.EndSample();
#else
                    UnityEngine.Profiler.EndSample();
#endif
                }
            }
#endif
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ILTypeInstance GetNeoILInstance(AutoList mStack, int objIndex)
        {
            if ((uint)objIndex >= (uint)mStack.Count)
                throw new NullReferenceException();
            var receiver = mStack[objIndex];
            if (receiver is ILTypeInstance instance) return instance;
            var getter = patchFields.GetValue(receiver.GetType(), BindPatchFields);
            return getter(receiver) ?? throw new InvalidOperationException("Patch fields have not been initialized.");
        }

        static readonly ConditionalWeakTable<Type, Func<object, ILTypeInstance>> patchFields =
            new ConditionalWeakTable<Type, Func<object, ILTypeInstance>>();

        static Func<object, ILTypeInstance> BindPatchFields(Type type)
        {
            var method = type.GetMethod(Hybrid.AssemblyInjector.NeoExtraGetter,
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static |
                System.Reflection.BindingFlags.DeclaredOnly);
            if (method == null) throw new MissingMethodException(type.FullName, Hybrid.AssemblyInjector.NeoExtraGetter);
            return (Func<object, ILTypeInstance>)method.CreateDelegate(typeof(Func<object, ILTypeInstance>));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static unsafe int ReadConvI4(byte* frameBase, ushort offset, NeoPrimitiveTypeTag tag)
        {
            unchecked
            {
                switch (tag)
                {
                    case NeoPrimitiveTypeTag.U4:
                        return (int)*(uint*)(frameBase + offset);
                    case NeoPrimitiveTypeTag.I8:
                        return (int)*(long*)(frameBase + offset);
                    case NeoPrimitiveTypeTag.U8:
                        return (int)*(ulong*)(frameBase + offset);
                    case NeoPrimitiveTypeTag.R4:
                        return (int)*(float*)(frameBase + offset);
                    case NeoPrimitiveTypeTag.R8:
                        return (int)*(double*)(frameBase + offset);
                    case NeoPrimitiveTypeTag.I4:
                    default:
                        return *(int*)(frameBase + offset);
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static unsafe uint ReadConvU4(byte* frameBase, ushort offset, NeoPrimitiveTypeTag tag)
        {
            unchecked
            {
                switch (tag)
                {
                    case NeoPrimitiveTypeTag.U4:
                        return *(uint*)(frameBase + offset);
                    case NeoPrimitiveTypeTag.I8:
                        return (uint)*(long*)(frameBase + offset);
                    case NeoPrimitiveTypeTag.U8:
                        return (uint)*(ulong*)(frameBase + offset);
                    case NeoPrimitiveTypeTag.R4:
                        return (uint)*(float*)(frameBase + offset);
                    case NeoPrimitiveTypeTag.R8:
                        return (uint)*(double*)(frameBase + offset);
                    case NeoPrimitiveTypeTag.I4:
                    default:
                        return (uint)*(int*)(frameBase + offset);
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static unsafe long ReadConvI8(byte* frameBase, ushort offset, NeoPrimitiveTypeTag tag)
        {
            unchecked
            {
                switch (tag)
                {
                    case NeoPrimitiveTypeTag.U4:
                        return *(uint*)(frameBase + offset);
                    case NeoPrimitiveTypeTag.I8:
                        return *(long*)(frameBase + offset);
                    case NeoPrimitiveTypeTag.U8:
                        return (long)*(ulong*)(frameBase + offset);
                    case NeoPrimitiveTypeTag.R4:
                        return (long)*(float*)(frameBase + offset);
                    case NeoPrimitiveTypeTag.R8:
                        return (long)*(double*)(frameBase + offset);
                    case NeoPrimitiveTypeTag.I4:
                    default:
                        return *(int*)(frameBase + offset);
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static unsafe ulong ReadConvU8(byte* frameBase, ushort offset, NeoPrimitiveTypeTag tag)
        {
            unchecked
            {
                switch (tag)
                {
                    case NeoPrimitiveTypeTag.U4:
                        return *(uint*)(frameBase + offset);
                    case NeoPrimitiveTypeTag.I8:
                        return (ulong)*(long*)(frameBase + offset);
                    case NeoPrimitiveTypeTag.U8:
                        return *(ulong*)(frameBase + offset);
                    case NeoPrimitiveTypeTag.R4:
                        return (ulong)*(float*)(frameBase + offset);
                    case NeoPrimitiveTypeTag.R8:
                        return (ulong)*(double*)(frameBase + offset);
                    case NeoPrimitiveTypeTag.I4:
                        return *(uint*)(frameBase + offset);
                    default:
                        throw new InvalidProgramException("Invalid conv.u8 operand.");
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static unsafe float ReadConvR4(byte* frameBase, ushort offset, NeoPrimitiveTypeTag tag)
        {
            switch (tag)
            {
                case NeoPrimitiveTypeTag.U4:
                    return *(uint*)(frameBase + offset);
                case NeoPrimitiveTypeTag.I8:
                    return *(long*)(frameBase + offset);
                case NeoPrimitiveTypeTag.U8:
                    return *(ulong*)(frameBase + offset);
                case NeoPrimitiveTypeTag.R4:
                    return *(float*)(frameBase + offset);
                case NeoPrimitiveTypeTag.R8:
                    return (float)*(double*)(frameBase + offset);
                case NeoPrimitiveTypeTag.I4:
                default:
                    return *(int*)(frameBase + offset);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static unsafe double ReadConvR8(byte* frameBase, ushort offset, NeoPrimitiveTypeTag tag)
        {
            switch (tag)
            {
                case NeoPrimitiveTypeTag.U4:
                    return *(uint*)(frameBase + offset);
                case NeoPrimitiveTypeTag.I8:
                    return *(long*)(frameBase + offset);
                case NeoPrimitiveTypeTag.U8:
                    return *(ulong*)(frameBase + offset);
                case NeoPrimitiveTypeTag.R4:
                    return *(float*)(frameBase + offset);
                case NeoPrimitiveTypeTag.R8:
                    return *(double*)(frameBase + offset);
                case NeoPrimitiveTypeTag.I4:
                default:
                    return *(int*)(frameBase + offset);
            }
        }

        // Copies frame byte region + frame mStack refs into an ILTypeInstance.
        // Used by Box (frame → boxed instance).
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static unsafe void CopyFrameToIL(byte* frameBase, int primOffset, int refOffset,
                                         int primSize, int refCount,
                                         AutoList mStack, int frameRefBase,
                                         ILTypeInstance dst)
        {
            if (primSize > 0 && dst.Primitives != null)
            {
                ref byte dstP = ref MemoryMarshal.GetReference(dst.Primitives.AsSpan());
                Unsafe.CopyBlock(ref dstP, ref *(frameBase + primOffset), (uint)primSize);
            }
            if (refCount > 0)
            {
                var dstRefs = dst.ManagedObjects;
                int srcBase = frameRefBase + refOffset;
                for (int i = 0; i < refCount; i++)
                    dstRefs[i] = mStack[srcBase + i];
            }
        }

        // Copies ILTypeInstance contents back to the frame byte region + frame mStack refs.
        // Used by Unbox / Unbox_Any (boxed instance → frame).
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static unsafe void CopyILToFrame(ILTypeInstance src,
                                         byte* frameBase, int primOffset, int refOffset,
                                         int primSize, int refCount,
                                         AutoList mStack, int frameRefBase)
        {
            if (primSize > 0 && src.Primitives != null)
            {
                ref byte srcP = ref MemoryMarshal.GetReference(src.Primitives.AsSpan());
                Unsafe.CopyBlock(ref *(frameBase + primOffset), ref srcP, (uint)primSize);
            }
            if (refCount > 0)
            {
                var srcRefs = src.ManagedObjects;
                int dstBase = frameRefBase + refOffset;
                for (int i = 0; i < refCount; i++)
                    mStack[dstBase + i] = srcRefs[i];
            }
        }

        static unsafe void CopyFrameToBoxedClrObject(object boxed, ILRuntime.CLR.TypeSystem.CLRType clrType,
                                                     byte* frameBase, AutoList mStack, int refBase)
        {
            CopyFrameToBoxedClrObjectStatic(boxed, clrType, frameBase, mStack, refBase);
        }

        static bool IsReferenceOrBoxedField(Type ft, ILRuntime.Runtime.Enviorment.AppDomain appdomain)
        {
            if (ft.IsPrimitive || ft.IsEnum || ft == typeof(IntPtr) || ft == typeof(UIntPtr)) return false;
            if (!ft.IsValueType) return true; // Reference type
            
            var nestedType = appdomain.GetType(ft);
            if (nestedType is ILType nt && nt.IsValueType) return false; // Nested Inline
            if (nestedType is CLRType ct && ct.IsValueType && ct.StructStorage == ILRuntime.CLR.TypeSystem.StructStorage.Inline) return false; // Nested Inline
            
            return true; // Boxed struct
        }

        internal static unsafe void CopyFrameToBoxedClrObjectStatic(object boxed, ILRuntime.CLR.TypeSystem.CLRType clrType,
                                                                    byte* frameBase, AutoList mStack, int refBase)
        {
            if (clrType.TotalReferenceCount > 0) { CopyClrFields(boxed, clrType, frameBase, mStack, refBase, false); return; }
            ref byte payload = ref Unsafe.As<ILRuntime.CLR.TypeSystem.RawObjectPayload>(boxed).Data;
            CopyFrameToClrObjectPayload(ref payload, clrType, frameBase, mStack, refBase);
        }

        internal static unsafe void CopyFrameToClrObjectStatic<T>(ref T value, ILRuntime.CLR.TypeSystem.CLRType clrType,
                                                                  byte* frameBase, AutoList mStack, int refBase)
            where T : struct
        {
            ref byte payload = ref Unsafe.As<T, byte>(ref value);
            CopyFrameToClrObjectPayload(ref payload, clrType, frameBase, mStack, refBase);
        }

        static unsafe void CopyFrameToClrObjectPayload(ref byte payload, ILRuntime.CLR.TypeSystem.CLRType clrType,
                                                       byte* frameBase, AutoList mStack, int refBase)
        {
            uint size = (uint)clrType.TotalPrimitiveSize;
            if (size == 0)
                return;

            // Inline reference fields use the ref region as the source of truth.
            // The frame entry path zeroes the locals primitive region, and field
            // stores update only the ref region, so these placeholders remain zero.
            Unsafe.CopyBlock(ref payload, ref *frameBase, size);
            if (clrType.TotalReferenceCount != 0)
                WriteInlineReferencesToClrPayload(clrType, ref payload, mStack, refBase);
        }

        // Copies CLR object payload into the Neo frame. Reference fields are never
        // copied as raw CLR pointers; they are rooted in mStack and represented by
        // zero-valued primitive placeholders in the frame.
        static unsafe void CopyClrObjectPayloadToFrame(ref byte payload, object boxed,
                                                       ILRuntime.CLR.TypeSystem.CLRType clrType,
                                                       byte* frameBase, AutoList mStack, int refBase)
        {
            uint size = (uint)clrType.TotalPrimitiveSize;
            if (size == 0)
                return;

            Unsafe.CopyBlock(ref *frameBase, ref payload, size);
            if (clrType.TotalReferenceCount != 0)
                CopyClrReferencesToFrame(clrType, ref payload, frameBase, mStack, refBase);
        }

        static unsafe void WriteInlineReferencesToClrPayload(ILRuntime.CLR.TypeSystem.CLRType clrType,
                                                              ref byte payload, AutoList mStack, int refBase)
        {
            foreach (var kvp in clrType.Fields)
            {
                int primOff = clrType.GetFieldPrimitiveOffset(kvp.Key);
                int refOff = clrType.GetFieldReferenceOffset(kvp.Key);
                if (primOff < 0)
                    continue;

                var ft = kvp.Value.FieldType;
                var nested = clrType.AppDomain.GetType(ft);
                if (nested is ILRuntime.CLR.TypeSystem.CLRType nestedClr &&
                    nestedClr.StructStorage == ILRuntime.CLR.TypeSystem.StructStorage.Inline)
                {
                    WriteInlineReferencesToClrPayload(
                        nestedClr, ref Unsafe.Add(ref payload, primOff), mStack,
                        refBase + Math.Max(refOff, 0));
                }
                else if (IsReferenceOrBoxedField(ft, clrType.AppDomain) && refOff >= 0)
                {
                    Unsafe.As<byte, object>(ref Unsafe.Add(ref payload, primOff)) =
                        mStack[refBase + refOff];
                }
            }
        }

        static unsafe void CopyClrReferencesToFrame(ILRuntime.CLR.TypeSystem.CLRType clrType,
                                                    ref byte payload, byte* frameBase,
                                                    AutoList mStack, int refBase)
        {
            foreach (var kvp in clrType.Fields)
            {
                int primOff = clrType.GetFieldPrimitiveOffset(kvp.Key);
                int refOff = clrType.GetFieldReferenceOffset(kvp.Key);
                if (primOff < 0)
                    continue;

                var ft = kvp.Value.FieldType;
                var nested = clrType.AppDomain.GetType(ft);
                if (nested is ILRuntime.CLR.TypeSystem.CLRType nestedClr &&
                    nestedClr.StructStorage == ILRuntime.CLR.TypeSystem.StructStorage.Inline)
                {
                    CopyClrReferencesToFrame(
                        nestedClr, ref Unsafe.Add(ref payload, primOff),
                        frameBase + primOff, mStack, refBase + Math.Max(refOff, 0));
                }
                else if (IsReferenceOrBoxedField(ft, clrType.AppDomain) && refOff >= 0)
                {
                    mStack[refBase + refOff] =
                        Unsafe.As<byte, object>(ref Unsafe.Add(ref payload, primOff));
                    Unsafe.InitBlock(ref *(frameBase + primOff), 0, (uint)IntPtr.Size);
                }
            }
        }

        // Reverse of CopyFrameToBoxedClrObject: reads a boxed CLR value type via reflection and writes
        // its fields into a Neo Inline-layout frame view. Used by CLR Unbox / Unbox_Any (Inline).
        static unsafe void CopyBoxedClrObjectToFrame(object boxed, ILRuntime.CLR.TypeSystem.CLRType clrType,
                                                     byte* frameBase, AutoList mStack, int refBase)
        {
            CopyBoxedClrObjectToFrameStatic(boxed, clrType, frameBase, mStack, refBase);
        }

        internal static unsafe void CopyBoxedClrObjectToFrameStatic(object boxed, ILRuntime.CLR.TypeSystem.CLRType clrType,
                                                                    byte* frameBase, AutoList mStack, int refBase)
        {
            if (clrType.TotalReferenceCount > 0) { CopyClrFields(boxed, clrType, frameBase, mStack, refBase, true); return; }
            ref byte payload = ref Unsafe.As<ILRuntime.CLR.TypeSystem.RawObjectPayload>(boxed).Data;
            uint size = (uint)clrType.TotalPrimitiveSize;
            if (size == 0)
                return;

            Unsafe.CopyBlock(ref *frameBase, ref payload, size);
        }

        internal static unsafe void CopyClrObjectToFrameStatic<T>(ref T value, ILRuntime.CLR.TypeSystem.CLRType clrType,
                                                                  byte* frameBase, AutoList mStack, int refBase)
            where T : struct
        {
            ref byte payload = ref Unsafe.As<T, byte>(ref value);
            uint size = (uint)clrType.TotalPrimitiveSize;
            if (size == 0)
                return;

            Unsafe.CopyBlock(ref *frameBase, ref payload, size);
            if (clrType.TotalReferenceCount != 0)
                CopyClrReferencesToFrame(clrType, ref payload, frameBase, mStack, refBase);
        }
    }
}
#endif
