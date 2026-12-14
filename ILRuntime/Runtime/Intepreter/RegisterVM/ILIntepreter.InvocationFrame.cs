#if ENABLE_NEO_MODE
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using ILRuntime.CLR.Method;
using ILRuntime.CLR.TypeSystem;
using ILRuntime.CLR.Utils;
using ILRuntime.Other;
using ILRuntime.Runtime.Enviorment;
using ILRuntime.Runtime.Stack;

#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
using AutoList = System.Collections.Generic.List<object>;
#else
using AutoList = ILRuntime.Other.UncheckedList<object>;
#endif

namespace ILRuntime.Runtime.Intepreter
{
    partial class ILIntepreter
    {
        // Marshals a managed CLR call into a Neo interpreter frame:
        //   * lays out the frame's primitive region + return slot on stack.StackBase
        //   * pre-allocates return refs (visible to caller after Ret) then callee refs
        //   * accepts arguments either by explicit index or by push cursor
        //   * runs ExecuteNeo
        //   * unmarshals the return value back into a CLR object / primitive
        //
        // Lifetime is scoped by `using`: Dispose trims mStack back to the pre-invocation
        // count so both return refs and callee refs are released. Attempting to read a
        // return value after Dispose is not supported.
        internal unsafe ref struct InvocationFrame
        {
            ILIntepreter intp;
            ILMethod method;
            AutoList mStack;
            byte* frameBase;
            byte* retDst;
            int retRefBase;
            int calleeRefBase;
            int mStackBase;
            int frameDepth;
            StackObject* savedValueTypePointer;
            int nextParamIdx;
            bool executed;

            internal static InvocationFrame Begin(ILIntepreter intp, ILMethod method, int frameStartOffset = 0, object receiverRoot = null)
            {
                var stack = intp.Stack;
                var mStack = stack.ManagedStack;
                // Compile before changing any runtime state: compilation can fail.
                ref readonly var nf = ref method.CompiledFrame;
                if (nf.NeoExecuteBody == null)
                    throw new NotSupportedException($"Neo requires a compiled frame for {method}. A legacy opcode body cannot be invoked directly.");

                InvocationFrame f;
                f.intp = intp;
                f.method = method;
                f.mStack = mStack;
                f.mStackBase = mStack.Count;
                // An exception handler can trim all roots beyond the callee's reserved slots.
                if (receiverRoot != null) mStack.Add(receiverRoot);
                f.frameDepth = stack.Frames.Count;
                f.savedValueTypePointer = stack.ValueTypeStackPointer;
                stack.ResetValueTypePointer();

                // Neo frame lives on stack.StackBase as a flat byte region. The return
                // primitive slot is placed immediately after the frame, sharing the same
                // block. Align the frame so naturally aligned slot offsets stay aligned.
                //
                // frameStartOffset lets the caller (e.g. InvocationContext) reserve a byte
                // region at the low end of the stack for its own use (ref-argument backing
                // storage) before the callee frame begins. The callee's `frameBase` is
                // shifted forward accordingly so its nested Call opcodes (`newEsp = frameBase
                // + TotalStructSize`) never overwrite the caller's reserved region.
                byte* baseAddr = (byte*)stack.StackBase + MemoryLayoutHelpers.AlignUp(frameStartOffset, 8);
                f.frameBase = baseAddr;
                f.retDst = nf.ReturnPrimitiveSize > 0 || nf.ReturnRefCount > 0
                    ? baseAddr + nf.TotalStructSize
                    : null;

                // Return refs come first so ExecuteNeo's Ret can RemoveRange the callee
                // block without wiping them.
                f.retRefBase = mStack.Count;
                f.calleeRefBase = f.retRefBase + nf.ReturnRefCount;
                mStack.ExpandBySize(nf.ReturnRefCount + nf.TotalRefSize);

                f.nextParamIdx = 0;
                f.executed = false;
                return f;
            }

            // Only for completed by-value callbacks on the same interpreter.
            // The lease, caller boundary and aligned frame base stay unchanged.
            internal void AdvanceDelegate(ILMethod target)
            {
                ref readonly var nf = ref target.CompiledFrame;
                if (!executed || mStack.Count != calleeRefBase || intp.Stack.Frames.Count != frameDepth)
                    throw new InvalidOperationException("Unbalanced callback frame.");
                if (calleeRefBase != mStackBase)
                    mStack.RemoveRange(mStackBase, calleeRefBase - mStackBase);
                method = target;
                retDst = nf.ReturnPrimitiveSize > 0 || nf.ReturnRefCount > 0
                    ? frameBase + nf.TotalStructSize : null;
                calleeRefBase = retRefBase + nf.ReturnRefCount;
                mStack.ExpandBySize(nf.ReturnRefCount + nf.TotalRefSize);
                nextParamIdx = 0;
                executed = false;
            }

            // ---------------------------------------------------------------
            // Index-form writers
            // ---------------------------------------------------------------

            public void WriteObject(int index, object value)
            {
                WriteObjectInternal(index, value);
            }

            internal void WriteValue(int index, byte* source, AutoList sourceRefs, int sourceRefBase)
            {
                var slot = method.CompiledFrame.ParamInfos[index];
                byte* destination = frameBase + slot.Offset;
                var type = GetParamType(index);
                if (NeoValueLayout.IsInlineValue(type))
                {
                    CopyNeoValue(type.NeoValueLayout, source, sourceRefs, sourceRefBase,
                        destination, mStack, calleeRefBase + slot.RefOffset);
                    return;
                }
                Unsafe.CopyBlockUnaligned(destination, source, (uint)slot.Size);
                if (slot.RefCount == 0)
                    return;
                int destinationRefBase = calleeRefBase + slot.RefOffset;
                for (int i = 0; i < slot.RefCount; i++)
                    mStack[destinationRefBase + i] = sourceRefs[sourceRefBase + i];
                RebaseNeoValueReferences(type, destination, mStack, destinationRefBase);
            }

            public void WriteInt32(int index, int value)
            {
                var slot = method.CompiledFrame.ParamInfos[index];
                *(int*)(frameBase + slot.Offset) = value;
            }

            public void WriteInt64(int index, long value)
            {
                var slot = method.CompiledFrame.ParamInfos[index];
                *(long*)(frameBase + slot.Offset) = value;
            }

            public void WriteSingle(int index, float value)
            {
                var slot = method.CompiledFrame.ParamInfos[index];
                *(float*)(frameBase + slot.Offset) = value;
            }

            public void WriteDouble(int index, double value)
            {
                var slot = method.CompiledFrame.ParamInfos[index];
                *(double*)(frameBase + slot.Offset) = value;
            }

            // Generic-form writers. For primitive/enum T, route through PrimitiveConverter<T>
            // so the compile-time-known converter delegate returns a boxed-free primitive value
            // that the non-generic WriteXxx path writes straight into the frame.
            public void WriteInt32<T>(int index, T value)
            {
                WriteInt32(index, ILRuntime.Runtime.Enviorment.PrimitiveConverter<T>.CheckAndInvokeToInteger(value));
            }

            public void WriteInt64<T>(int index, T value)
            {
                WriteInt64(index, ILRuntime.Runtime.Enviorment.PrimitiveConverter<T>.CheckAndInvokeToLong(value));
            }

            public void WriteSingle<T>(int index, T value)
            {
                WriteSingle(index, ILRuntime.Runtime.Enviorment.PrimitiveConverter<T>.CheckAndInvokeToFloat(value));
            }

            public void WriteDouble<T>(int index, T value)
            {
                WriteDouble(index, ILRuntime.Runtime.Enviorment.PrimitiveConverter<T>.CheckAndInvokeToDouble(value));
            }

            // ---------------------------------------------------------------
            // Cursor-form writers
            // ---------------------------------------------------------------

            public void PushObject(object value)
            {
                WriteObjectInternal(nextParamIdx++, value);
            }

            internal void PushValueType<T>(ref T value)
            {
                int index = nextParamIdx;
                var slot = method.CompiledFrame.ParamInfos[index];
                if (GetParamType(index) is CLRType clr && !slot.IsRef && clr.TypeForCLR == typeof(T))
                {
                    byte* dst = frameBase + slot.Offset;
                    if (clr.IsEnum)
                    {
                        // Sub-int enums occupy widened registers, including sign extension.
                        switch (Type.GetTypeCode(typeof(T)))
                        {
                            case TypeCode.SByte: *(int*)dst = Unsafe.As<T, sbyte>(ref value); break;
                            case TypeCode.Byte: *(int*)dst = Unsafe.As<T, byte>(ref value); break;
                            case TypeCode.Int16: *(int*)dst = Unsafe.As<T, short>(ref value); break;
                            case TypeCode.UInt16: *(int*)dst = Unsafe.As<T, ushort>(ref value); break;
                            default: Unsafe.WriteUnaligned(dst, value); break;
                        }
                        nextParamIdx++;
                        return;
                    }
                    if (NeoValueLayout.IsInlineValue(clr) && !clr.IsNeoNullable)
                    {
                        intp.WriteValue(dst, clr, ref value, mStack, calleeRefBase + slot.RefOffset);
                        nextParamIdx++;
                        return;
                    }
                }
                PushObject(value);
            }

            internal T ReadValueType<T>()
            {
                if (!executed) throw new InvalidOperationException("Execute must be called before reading the return value.");
                if (method.ReturnType is CLRType clr && clr.TypeForCLR == typeof(T))
                {
                    if (clr.IsEnum || NeoValueLayout.IsInlineValue(clr) && !clr.IsNeoNullable)
                        return intp.ReadValue<T>(retDst, clr, mStack, retRefBase);
                }
                return (T)ReadObject();
            }

            internal T ReadValueType<T>(int index)
            {
                if (!executed) throw new InvalidOperationException("Execute must be called before reading parameter values.");
                var slot = method.CompiledFrame.ParamInfos[index];
                if (!slot.IsRef && GetParamType(index) is CLRType clr && clr.TypeForCLR == typeof(T))
                {
                    byte* src = frameBase + slot.Offset;
                    if (clr.IsEnum || NeoValueLayout.IsInlineValue(clr) && !clr.IsNeoNullable)
                        return intp.ReadValue<T>(src, clr, mStack, calleeRefBase + slot.RefOffset);
                }
                return (T)ReadArgument(index);
            }

            public void PushInt32(int value)
            {
                WriteInt32(nextParamIdx++, value);
            }

            public void PushInt64(long value)
            {
                WriteInt64(nextParamIdx++, value);
            }

            public void PushSingle(float value)
            {
                WriteSingle(nextParamIdx++, value);
            }

            public void PushDouble(double value)
            {
                WriteDouble(nextParamIdx++, value);
            }

            public void PushInt32<T>(T value) { WriteInt32<T>(nextParamIdx++, value); }
            public void PushInt64<T>(T value) { WriteInt64<T>(nextParamIdx++, value); }
            public void PushSingle<T>(T value) { WriteSingle<T>(nextParamIdx++, value); }
            public void PushDouble<T>(T value) { WriteDouble<T>(nextParamIdx++, value); }

            // Emit an 8-byte Ref Slot `(objectIndex, offset)` into the current parameter slot
            // and advance the parameter cursor. Callers (e.g. InvocationContext) that need to
            // pass a `ref T` / `out T` argument construct the ref-slot encoding themselves:
            // FRAME_REF uses `objectIndex = -1` with `offset` = an absolute byte offset from
            // stack.StackBase; heap refs use `objectIndex = mStackIndex` with a field/element
            // offset. This method is layout-agnostic: it does not know or care where the target
            // memory lives.
            public void PushByRefSlot(int objectIndex, int offset)
            {
                ref readonly var cf = ref method.CompiledFrame;
                if (nextParamIdx >= cf.ParamInfos.Length)
                    throw new InvalidOperationException(
                        "Neo InvocationFrame: PushByRefSlot exceeds the target method's parameter count.");
                var refSlot = cf.ParamInfos[nextParamIdx];
                if (refSlot.Size != 8 || !refSlot.IsRef)
                    throw new InvalidOperationException(
                        "Neo InvocationFrame: parameter at position " + nextParamIdx +
                        " is not a byref slot; verify the target IL method's signature has `ref T` / `out T` there.");
                byte* pDst = frameBase + refSlot.Offset;
                *(int*)pDst = objectIndex;
                *(int*)(pDst + 4) = offset;
                nextParamIdx++;
            }

            // ---------------------------------------------------------------
            // Execute + return-value readers
            // ---------------------------------------------------------------

            public void Execute(out bool unhandledException)
            {
                ExecuteTo(retDst, retRefBase, out unhandledException);
            }

            internal bool ExecuteTo(byte* destination, int destinationRefBase, out bool unhandledException)
            {
                intp.ExecuteNeo(method, frameBase, destination, destinationRefBase, out unhandledException, calleeRefBase);
                executed = true;
                return !unhandledException;
            }

            public object ReadObject()
            {
                if (!executed)
                    throw new InvalidOperationException("Execute must be called before reading the return value.");

                IType retType = method.ReturnType;
                if (retType == null || retType == intp.AppDomain.VoidType)
                    return null;

                if (retType is CLRType { IsNeoNullable: true } nullable)
                {
                    if (nullable.IsByRef || !(nullable.NeoNullableUnderlyingType is CLRType))
                        throw nullable.UnsupportedNeoNullable($"host return from '{method}'");
                    return intp.ReadNullable(retDst, nullable, mStack, retRefBase);
                }

                if (retType.IsPrimitive || retType.IsEnum)
                    return ReadNeoPrimitive(retDst, retType);

                if (retType.IsValueType && retType is ILType)
                    return intp.ReadValue(retDst, retType, mStack, retRefBase);

                if (retType.IsValueType)
                {
                    // Dispatch by StructStorage: Inline reads Inline layout back into a boxed CLR object;
                    // Boxed reads the mStack index and returns the boxed reference directly.
                    var retClrType = retType as ILRuntime.CLR.TypeSystem.CLRType;
                    if (retClrType == null)
                        throw new NotSupportedException($"Neo InvocationFrame: unresolved CLR value type '{retType.FullName}'.");
                    if (retClrType.StructStorage == ILRuntime.CLR.TypeSystem.StructStorage.Inline)
                    {
                        var boxed = retClrType.CreateDefaultInstance();
                        // Return-value ref base: retRefBase points into mStack for the caller-owned ref segment.
                        ILIntepreter.CopyFrameToBoxedClrObjectStatic(boxed, retClrType, retDst, mStack, retRefBase);
                        return boxed;
                    }
                    int boxedIdx = *(int*)retDst;
                    return boxedIdx >= 0 ? mStack[boxedIdx] : null;
                }

                int refIdx = *(int*)retDst;
                object refObj = refIdx >= 0 ? mStack[refIdx] : null;
                return retType.TypeForCLR.CheckCLRTypes(refObj);
            }

            public int ReadInt32()
            {
                if (!executed)
                    throw new InvalidOperationException("Execute must be called before reading the return value.");
                return *(int*)retDst;
            }

            public long ReadInt64()
            {
                if (!executed)
                    throw new InvalidOperationException("Execute must be called before reading the return value.");
                return *(long*)retDst;
            }

            public float ReadSingle()
            {
                if (!executed)
                    throw new InvalidOperationException("Execute must be called before reading the return value.");
                return *(float*)retDst;
            }

            public double ReadDouble()
            {
                if (!executed)
                    throw new InvalidOperationException("Execute must be called before reading the return value.");
                return *(double*)retDst;
            }

            public T ReadInt32<T>() { return ReadGenericPrimitive<T>(retDst); }
            public T ReadInt64<T>() { return ReadGenericPrimitive<T>(retDst); }
            public T ReadSingle<T>() { return ReadGenericPrimitive<T>(retDst); }
            public T ReadDouble<T>() { return ReadGenericPrimitive<T>(retDst); }

            // ---------------------------------------------------------------
            // Parameter-index readers (for observing ref/out writeback)
            // ---------------------------------------------------------------

            public int ReadInt32(int paramIndex)
            {
                if (!executed)
                    throw new InvalidOperationException("Execute must be called before reading parameter values.");
                var slot = method.CompiledFrame.ParamInfos[paramIndex];
                return *(int*)(frameBase + slot.Offset);
            }

            public long ReadInt64(int paramIndex)
            {
                if (!executed)
                    throw new InvalidOperationException("Execute must be called before reading parameter values.");
                var slot = method.CompiledFrame.ParamInfos[paramIndex];
                return *(long*)(frameBase + slot.Offset);
            }

            public float ReadSingle(int paramIndex)
            {
                if (!executed)
                    throw new InvalidOperationException("Execute must be called before reading parameter values.");
                var slot = method.CompiledFrame.ParamInfos[paramIndex];
                return *(float*)(frameBase + slot.Offset);
            }

            public double ReadDouble(int paramIndex)
            {
                if (!executed)
                    throw new InvalidOperationException("Execute must be called before reading parameter values.");
                var slot = method.CompiledFrame.ParamInfos[paramIndex];
                return *(double*)(frameBase + slot.Offset);
            }

            public T ReadInt32<T>(int paramIndex)
            {
                if (!executed)
                    throw new InvalidOperationException("Execute must be called before reading parameter values.");
                var slot = method.CompiledFrame.ParamInfos[paramIndex];
                return ReadGenericPrimitive<T>(frameBase + slot.Offset);
            }
            public T ReadInt64<T>(int paramIndex) { return ReadInt32<T>(paramIndex); }
            public T ReadSingle<T>(int paramIndex) { return ReadInt32<T>(paramIndex); }
            public T ReadDouble<T>(int paramIndex) { return ReadInt32<T>(paramIndex); }

            public object ReadObject(int paramIndex)
            {
                if (!executed)
                    throw new InvalidOperationException("Execute must be called before reading parameter values.");
                return ReadArgument(paramIndex);
            }

            internal object ReadArgument(int paramIndex)
            {
                var slot = method.CompiledFrame.ParamInfos[paramIndex];
                IType paramType = GetParamType(paramIndex);
                byte* pSrc = frameBase + slot.Offset;

                if (paramType is CLRType { IsNeoNullable: true } nullable)
                    return intp.ReadNullable(pSrc, nullable, mStack, calleeRefBase + slot.RefOffset);
                if (paramType.IsPrimitive || paramType.IsEnum)
                    return ReadNeoPrimitive(pSrc, paramType);

                if (paramType.IsValueType)
                {
                    if (paramType is ILType ilVt)
                    {
                        var vt = ilVt.Instantiate(false);
                        if (slot.Size > 0)
                        {
                            fixed (byte* dstP = vt.Primitives)
                                Buffer.MemoryCopy(pSrc, dstP, slot.Size, slot.Size);
                        }
                        int pRefBase = calleeRefBase + slot.RefOffset;
                        for (int r = 0; r < slot.RefCount; r++)
                            vt.ManagedObjects[r] = mStack[pRefBase + r];
                        return vt;
                    }
                    if (paramType is CLRType clrType)
                    {
                        if (clrType.StructStorage == StructStorage.Inline)
                        {
                            var boxed = clrType.CreateDefaultInstance();
                            int pRefBase = calleeRefBase + slot.RefOffset;
                            ILIntepreter.CopyFrameToBoxedClrObjectStatic(boxed, clrType, pSrc, mStack, pRefBase);
                            return boxed;
                        }
                        int boxedIdx = *(int*)pSrc;
                        return boxedIdx >= 0 ? mStack[boxedIdx] : null;
                    }
                    throw new NotSupportedException(
                        "Neo InvocationFrame: unresolved value type '" + paramType.FullName + "'.");
                }

                int refIdx = *(int*)pSrc;
                object refObj = refIdx >= 0 ? mStack[refIdx] : null;
                return paramType.TypeForCLR.CheckCLRTypes(refObj);
            }

            // Zero-boxing generic primitive reader:
            //   * primitive/enum T with a registered PrimitiveConverter<T> → direct delegate invoke
            //   * IntPtr/UIntPtr, or primitive/enum T without a converter (fallback) → box via
            //     ReadNeoPrimitive then cast
            //   * reference-type T → not supported (use ReadObject<T> instead)
            T ReadGenericPrimitive<T>(byte* src)
            {
                if (!executed)
                    throw new InvalidOperationException("Execute must be called before reading the return value.");
                var tt = typeof(T);
                if (tt == typeof(IntPtr) || tt == typeof(UIntPtr))
                    return (T)ILIntepreter.ReadNeoPrimitive(src, intp.AppDomain.GetType(tt));
                if (!(tt.IsPrimitive || tt.IsEnum))
                    throw new NotSupportedException(
                        "Neo InvocationFrame: reference-type T is not supported by ReadGenericPrimitive<T>; use ReadObject<T> instead.");
                // Zero-boxing path: PrimitiveConverter<T> is populated by
                // InvocationContext.InitializeDefaultConverters for all built-in primitives
                // and by user code (or generated bindings) for enum types.
                var invType = ILRuntime.Runtime.Enviorment.InvocationContext.GetInvocationType<T>();
                switch (invType)
                {
                    case ILRuntime.Runtime.Enviorment.InvocationTypes.Integer:
                        return ILRuntime.Runtime.Enviorment.PrimitiveConverter<T>.CheckAndInvokeFromInteger(*(int*)src);
                    case ILRuntime.Runtime.Enviorment.InvocationTypes.Long:
                        return ILRuntime.Runtime.Enviorment.PrimitiveConverter<T>.CheckAndInvokeFromLong(*(long*)src);
                    case ILRuntime.Runtime.Enviorment.InvocationTypes.Float:
                        return ILRuntime.Runtime.Enviorment.PrimitiveConverter<T>.CheckAndInvokeFromFloat(*(float*)src);
                    case ILRuntime.Runtime.Enviorment.InvocationTypes.Double:
                        return ILRuntime.Runtime.Enviorment.PrimitiveConverter<T>.CheckAndInvokeFromDouble(*(double*)src);
                    default:
                        // Enum without registered converter (or any other primitive path): fallback via boxing.
                        var it = intp.AppDomain.GetType(tt);
                        return (T)ILIntepreter.ReadNeoPrimitive(src, it);
                }
            }

            public void Dispose()
            {
                if (mStack != null)
                {
                    while (intp.Stack.Frames.Count > frameDepth) intp.Stack.Frames.Pop();
                    if (mStack.Count > mStackBase)
                        mStack.RemoveRange(mStackBase, mStack.Count - mStackBase);
                    intp.Stack.ValueTypeStackPointer = savedValueTypePointer;
                    mStack = null;
                }
            }

            // ---------------------------------------------------------------
            // Internals
            // ---------------------------------------------------------------

            // Resolves the declared IType for a parameter slot. Slot 0 is `this`
            // (when HasThis) whose declared type is method.DeclearingType; subsequent
            // slots map to method.Parameters with an index shift.
            IType GetParamType(int index)
            {
                if (method.HasThis)
                {
                    if (index == 0)
                        return method.DeclearingType;
                    return method.Parameters[index - 1];
                }
                return method.Parameters[index];
            }

            void WriteObjectInternal(int index, object value)
            {
                // CrossBindingAdaptor unwrapping applies to any managed-side handle,
                // regardless of whether the slot is `this` or a regular argument.
                if (value is CrossBindingAdaptorType cbt)
                    value = cbt.ILInstance;

                var slot = method.CompiledFrame.ParamInfos[index];
                IType paramType = GetParamType(index);
                byte* pDst = frameBase + slot.Offset;
                int pRefBase = calleeRefBase + slot.RefOffset;

                if (slot.IsRef && index == 0 && method.HasThis && paramType.IsValueType && value is ILTypeInstance)
                {
                    int anchor = mStack.Count;
                    mStack.Add(value);
                    *(int*)pDst = anchor;
                    *(int*)(pDst + 4) = 0;
                    return;
                }
                if (paramType is CLRType { IsNeoNullable: true } nullable)
                {
                    if (nullable.IsByRef || !(nullable.NeoNullableUnderlyingType is CLRType))
                        throw nullable.UnsupportedNeoNullable($"host invocation of '{method}'");
                    intp.WriteNullable(pDst, nullable, value, mStack, pRefBase);
                    return;
                }

                if (value == null)
                {
                    for (int b = 0; b < slot.Size; b++)
                        pDst[b] = 0;
                    for (int r = 0; r < slot.RefCount; r++)
                        mStack[pRefBase + r] = null;
                    // Managed-object slot: sentinel -1 marks null, matching what the
                    // interpreter emits for ldnull / uninitialised reference locals.
                    if (slot.Size == 4 && slot.RefCount == 1 && !paramType.IsValueType && !paramType.IsPrimitive)
                        *(int*)pDst = -1;
                    return;
                }

                if (paramType.IsPrimitive || paramType.IsEnum)
                {
                    WriteNeoPrimitive(pDst, paramType, value);
                    return;
                }

                if (paramType.IsValueType)
                {
                    if (value is ILTypeInstance vt)
                    {
                        fixed (byte* src = vt.Primitives)
                            WriteValue(index, src, vt.ManagedObjects, 0);
                        return;
                    }
                    if (paramType is CLRType clrType)
                    {
                        if (clrType.StructStorage == StructStorage.Inline)
                        {
                            ILIntepreter.CopyBoxedClrObjectToFrameStatic(
                                value, clrType, pDst, mStack, pRefBase);
                        }
                        else
                        {
                            mStack[pRefBase] = value;
                            *(int*)pDst = pRefBase;
                        }
                        return;
                    }
                    throw new NotSupportedException("Neo InvocationFrame: value-type argument must be an ILTypeInstance.");
                }

                // Reference-type argument: park the object in the callee ref slot and
                // encode its mStack index in the primitive region so Ldarg/Ldfld can
                // dereference it.
                int argIdx = pRefBase;
                mStack[argIdx] = value;
                *(int*)pDst = argIdx;
            }
        }

        // Unbox a boxed CLR primitive/enum value into a 4/8-byte Neo frame slot.
        // Sub-int primitives (bool/byte/sbyte/short/ushort/char) are widened to 4B
        // to match Neo's register-slot layout (see JITCompiler.AllocateSlotForType).
        // Used by both InvocationFrame argument marshalling and the CLR reflection
        // return path in InvokeNeoClrMethod.
        internal static unsafe void WriteNeoPrimitive(byte* dst, IType type, object value)
        {
            // IL-defined enums box as ILEnumTypeInstance (holds the underlying primitive bytes),
            // not as CLR enum values. Unpack them by copying the underlying primitive bytes
            // straight into the Neo slot (low-order bytes for sub-int widening).
            if (type is ILType ilType && ilType.IsEnum)
            {
                var underlying = ilType.FieldTypes[0];
                int usz = ilType.AppDomain.GetPrimitiveSize(underlying);
                if (usz < 4) *(int*)dst = 0; // zero the 4-byte widened slot before writing sub-int bytes
                if (value is ILEnumTypeInstance ins)
                {
                    ref byte srcP = ref MemoryMarshal.GetReference(ins.Primitives.AsSpan());
                    Unsafe.CopyBlock(ref *dst, ref srcP, (uint)usz);
                }
                else
                {
                    // Caller passed a CLR-boxed primitive matching the underlying type.
                    WriteNeoPrimitive(dst, underlying, value);
                }
                return;
            }

            Type clr = type.TypeForCLR;
            if (type.IsEnum && clr.IsEnum)
                clr = Enum.GetUnderlyingType(clr);

            switch (Type.GetTypeCode(clr))
            {
                case TypeCode.Int32:   *(int*)dst    = Convert.ToInt32(value);   break;
                case TypeCode.UInt32:  *(uint*)dst   = Convert.ToUInt32(value);  break;
                case TypeCode.Int64:   *(long*)dst   = Convert.ToInt64(value);   break;
                case TypeCode.UInt64:  *(ulong*)dst  = Convert.ToUInt64(value);  break;
                case TypeCode.Int16:   *(int*)dst    = Convert.ToInt16(value);   break;
                case TypeCode.UInt16:  *(int*)dst    = Convert.ToUInt16(value);  break;
                case TypeCode.Byte:    *(int*)dst    = Convert.ToByte(value);    break;
                case TypeCode.SByte:   *(int*)dst    = Convert.ToSByte(value);   break;
                case TypeCode.Boolean: *(int*)dst    = Convert.ToBoolean(value) ? 1 : 0; break;
                case TypeCode.Char:    *(int*)dst    = Convert.ToChar(value);    break;
                case TypeCode.Single:  *(float*)dst  = Convert.ToSingle(value);  break;
                case TypeCode.Double:  *(double*)dst = Convert.ToDouble(value);  break;
                default:
                    if (clr == typeof(IntPtr))
                    {
                        if (IntPtr.Size == 8) *(long*)dst = ((IntPtr)value).ToInt64();
                        else *(int*)dst = ((IntPtr)value).ToInt32();
                        break;
                    }
                    if (clr == typeof(UIntPtr))
                    {
                        if (IntPtr.Size == 8) *(ulong*)dst = ((UIntPtr)value).ToUInt64();
                        else *(uint*)dst = ((UIntPtr)value).ToUInt32();
                        break;
                    }
                    throw new NotSupportedException("Neo: unsupported primitive type " + clr.FullName);
            }
        }

        // Read a Neo-widened primitive slot into a boxed CLR value. Mirror of WriteNeoPrimitive:
        // sub-int slots occupy 4 bytes; long/double/IntPtr occupy their native width. CLR enums box
        // back to their declared enum type. IL-defined enums box to their boxed underlying primitive
        // (matching Legacy StackObject.ToObject); ILEnumTypeInstance is only produced by explicit
        // `box` opcodes, not by boundary marshalling.
        internal static unsafe object ReadNeoPrimitive(byte* src, IType type)
        {
            Type declared = type.TypeForCLR;
            Type clr = declared;
            if (type.IsEnum && clr.IsEnum)
                clr = Enum.GetUnderlyingType(clr);

            switch (Type.GetTypeCode(clr))
            {
                case TypeCode.Int32:   return declared.IsEnum ? Enum.ToObject(declared, *(int*)src)    : (object)*(int*)src;
                case TypeCode.UInt32:  return declared.IsEnum ? Enum.ToObject(declared, *(uint*)src)   : (object)*(uint*)src;
                case TypeCode.Int64:   return declared.IsEnum ? Enum.ToObject(declared, *(long*)src)   : (object)*(long*)src;
                case TypeCode.UInt64:  return declared.IsEnum ? Enum.ToObject(declared, *(ulong*)src)  : (object)*(ulong*)src;
                case TypeCode.Int16:   return declared.IsEnum ? Enum.ToObject(declared, (short)*(int*)src)  : (object)(short)*(int*)src;
                case TypeCode.UInt16:  return declared.IsEnum ? Enum.ToObject(declared, (ushort)*(int*)src) : (object)(ushort)*(int*)src;
                case TypeCode.Byte:    return declared.IsEnum ? Enum.ToObject(declared, (byte)*(int*)src)   : (object)(byte)*(int*)src;
                case TypeCode.SByte:   return declared.IsEnum ? Enum.ToObject(declared, (sbyte)*(int*)src)  : (object)(sbyte)*(int*)src;
                case TypeCode.Boolean: return *(int*)src != 0;
                case TypeCode.Char:    return (char)*(int*)src;
                case TypeCode.Single:  return *(float*)src;
                case TypeCode.Double:  return *(double*)src;
                default:
                    if (clr == typeof(IntPtr))
                        return IntPtr.Size == 8 ? new IntPtr(*(long*)src) : new IntPtr(*(int*)src);
                    if (clr == typeof(UIntPtr))
                        return IntPtr.Size == 8 ? new UIntPtr(*(ulong*)src) : new UIntPtr(*(uint*)src);
                    throw new NotSupportedException("Neo: unsupported primitive type " + clr.FullName);
            }
        }
    }
}
#endif
