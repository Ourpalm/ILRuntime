#if ENABLE_NEO_MODE
using System;
using System.Runtime.CompilerServices;
using ILRuntime.CLR.TypeSystem;
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
using AutoList = System.Collections.Generic.List<object>;
#else
using AutoList = ILRuntime.Other.UncheckedList<object>;
#endif

namespace ILRuntime.Runtime.Intepreter
{
    public unsafe partial class ILIntepreter
    {
        // Allocated only for CLR field addresses needing parent-location writeback,
        // and CLR static field addresses. IL addresses use the ordinary Ref Slot.
        // Retaining the parent location rather than a detached box preserves aliases.
        sealed class CLRFieldAddressFallback
        {
            internal int ParentIndex, ParentOffset;
            internal int BoxedRoot = -1;
            internal object ParentOwner;
            internal IType ParentType;
            internal CLRType StaticType;
        }

        static int FieldHash(CLRType type, int offset)
        {
            if (type.StructStorage == StructStorage.Inline)
                foreach (var field in type.Fields)
                    if (type.GetFieldPrimitiveOffset(field.Key) == offset) return field.Key;
            return offset;
        }

        static int StorageSize(IType type)
        {
            if (type is CLRType { IsNeoNullable: true } nullable) return nullable.NeoNullableLayout.Size;
            if (type is ILType ilEnum && ilEnum.IsEnum) return StorageSize(ilEnum.FieldTypes[0]);
            if (type is ILType il && il.IsValueType) return il.TotalPrimitiveSize;
            if (type is CLRType clr && clr.IsValueType && clr.StructStorage == StructStorage.Inline)
                return clr.TotalPrimitiveSize;
            return MemoryLayoutHelpers.GetPrimitiveSizeFromClrType(type.TypeForCLR);
        }

        void CreateFieldAddress(byte* destination, byte* receiver, int kind, int fieldOffset,
            int anchor, IType receiverType, AutoList refs, ref CLRFieldAddressFallback lastBoxedField)
        {
            int index = kind == 3 ? -1 : *(int*)receiver;
            int offset = kind == 3 ? (int)(receiver - (byte*)stack.StackBase) :
                kind == 1 ? *(int*)(receiver + 4) : 0;
            if (kind == 0)
            {
                if (index < 0 || refs[index] == null) throw new NullReferenceException();
                var instance = refs[index] as ILTypeInstance;
                refs[anchor] = receiverType is CLRType && instance != null ? instance.CLRInstance : refs[index];
                index = anchor;
            }
            else if (index >= 0 && refs[index] is ILTypeInstance[] ilArray)
            {
                CheckNeoArrayIndex(ilArray, offset);
                refs[anchor] = ilArray[offset];
                index = anchor;
                offset = 0;
            }
            else if (index >= 0 && refs[index] is ILTypeInstance il &&
                receiverType is CLRType { StructStorage: StructStorage.Boxed })
            {
                // Cache the location within this invocation, never the box. A live ref must
                // follow replacement of the struct, even after another address is taken.
                if (lastBoxedField == null || lastBoxedField.ParentOwner != il ||
                    lastBoxedField.ParentOffset != offset || lastBoxedField.ParentType != receiverType)
                {
                    lastBoxedField = CreateCLRFieldAddressFallback(index, offset, il, receiverType);
                    lastBoxedField.BoxedRoot = ReferenceOffset(il.Type, offset, il is ILTypeStaticInstance);
                }
                refs[anchor] = lastBoxedField;
                offset = 0;
                index = anchor;
            }
            else if (index >= 0 && refs[index] is NeoValueStorage owner)
            {
                if (receiverType is CLRType { StructStorage: StructStorage.Boxed })
                {
                    refs[anchor] = CreateCLRFieldAddressFallback(index, offset, owner, receiverType);
                    offset = 0;
                }
                else
                    refs[anchor] = owner;
                index = anchor;
            }
            else if (index >= 0 && !(refs[index] is ILTypeInstance) &&
                (refs[index] is Array || offset != 0 || refs[index] is CLRFieldAddressFallback))
            {
                refs[anchor] = CreateCLRFieldAddressFallback(index, offset, refs[index], receiverType);
                index = anchor;
                offset = 0;
            }
            *(int*)destination = index;
            *(int*)(destination + 4) = offset + fieldOffset;
        }

        void CommitIndirectOwner(AutoList refs, int index, object owner)
        {
            if (!(refs[index] is CLRFieldAddressFallback address))
            {
                refs[index] = owner;
                return;
            }
            CommitFieldParent(address, owner, refs);
        }

        object ReadFieldParent(CLRFieldAddressFallback address, AutoList refs)
        {
            if (address.BoxedRoot >= 0)
                return ReadBoxedField((ILTypeInstance)address.ParentOwner, address.ParentOffset,
                    address.BoxedRoot, (CLRType)address.ParentType);
            return ReadAddress(address.ParentIndex, address.ParentOffset, address.ParentType, refs, address.ParentOwner);
        }

        void CommitFieldParent(CLRFieldAddressFallback address, object parent, AutoList refs)
        {
            if (address.StaticType != null) return;
            // Reflection mutates the existing box. A binding can instead replace it.
            if (address.BoxedRoot >= 0 &&
                ReferenceEquals(((ILTypeInstance)address.ParentOwner).ManagedObjects[address.BoxedRoot], parent))
                return;
            WriteAddress(address.ParentIndex, address.ParentOffset, address.ParentType, parent, refs, address.ParentOwner);
        }

        static CLRFieldAddressFallback CreateCLRFieldAddressFallback(int index, int offset, object owner, IType type)
        {
            return new CLRFieldAddressFallback { ParentIndex = index, ParentOffset = offset,
                ParentOwner = owner, ParentType = type };
        }

        static CLRFieldAddressFallback CreateCLRStaticFieldAddressFallback(CLRType type)
        {
            return new CLRFieldAddressFallback { StaticType = type };
        }

        object ReadCLRFieldAddressFallback(CLRFieldAddressFallback address, int offset, AutoList refs)
        {
            object parent = address.StaticType == null
                ? ReadFieldParent(address, refs) : null;
            var ownerType = address.StaticType ?? (CLRType)address.ParentType;
            return ownerType.GetFieldValue(address.StaticType != null ? offset : FieldHash(ownerType, offset), parent);
        }

        void CommitCLRFieldAddressFallback(CLRFieldAddressFallback address, int offset, object value, AutoList refs)
        {
            object parent = address.StaticType == null
                ? ReadFieldParent(address, refs) : null;
            var ownerType = address.StaticType ?? (CLRType)address.ParentType;
            ownerType.SetFieldValue(address.StaticType != null ? offset : FieldHash(ownerType, offset), ref parent, value);
            CommitFieldParent(address, parent, refs);
        }

        static int ReferenceOffset(IType type, int offset, bool isStatic = false)
        {
            if (offset == 0 && !isStatic) return 0;
            if (type is CLRType { IsNeoNullable: true } nullable)
                return ReferenceOffset(nullable.NeoNullableUnderlyingType, offset - nullable.NeoNullableLayout.PayloadOffset);
            if (type is ILType il)
            {
                var fields = isStatic ? il.StaticFieldTypes : il.FieldTypes;
                for (int i = fields.Length - 1; i >= 0; i--)
                {
                    var field = isStatic ? il.GetStaticFieldOffset(i) : il.GetFieldOffset(il.FieldStartIndex + i);
                    if (field.PrimitiveOffset <= offset)
                        return field.ReferenceOffset + ReferenceOffset(fields[i], offset - field.PrimitiveOffset);
                }
                if (!isStatic && il.BaseType is ILType)
                    return ReferenceOffset(il.BaseType, offset);
            }
            else if (type is CLRType clr)
            {
                foreach (var field in clr.Fields)
                {
                    int start = clr.GetFieldPrimitiveOffset(field.Key);
                    var ft = clr.GetStorageFieldType(field.Value);
                    if (start >= 0 && start <= offset && offset < start + StorageSize(ft))
                        return clr.GetFieldReferenceOffset(field.Key) + ReferenceOffset(ft, offset - start);
                }
            }
            throw new InvalidProgramException("Managed reference does not identify a field.");
        }

        int FrameReferenceIndex(int offset, int size = 1)
        {
            IType localType;
            return FrameReferenceIndex(offset, size, out localType);
        }

        int FrameReferenceIndex(int offset, int size, out IType localType)
        {
            byte* target = (byte*)stack.StackBase + offset;
            foreach (var frame in stack.Frames)
            {
                byte* start = (byte*)frame.BasePointer;
                ref readonly var layout = ref frame.Method.CompiledFrame;
                if (target < start || target >= start + layout.TotalStructSize) continue;
                for (int i = 0; i < layout.LocalInfos.Length; i++)
                {
                    var slot = layout.LocalInfos[i];
                    int delta = (int)(target - start) - slot.Offset;
                    if (!slot.IsRef && delta >= 0 && delta <= slot.Size - size)
                    {
                        localType = delta == 0 ? layout.LocalTypes[i] : null;
                        return frame.ManagedStackBase + slot.RefOffset +
                            ReferenceOffset(layout.LocalTypes[i], delta);
                    }
                }
            }
            throw new InvalidProgramException("Managed pointer targets an inactive frame.");
        }

        internal ref byte ResolveNeoNullableAddress(int index, int offset, CLRType type, AutoList refs,
            out AutoList ownerRefs, out int referenceBase, bool resolveReferences = true, object anchoredOwner = null)
        {
            var layout = type.NeoNullableLayout;
            ref byte value = ref ResolveNeoValueAddress(index, offset, layout.Size,
                resolveReferences ? layout.ReferenceCount : 0, refs, out ownerRefs, out referenceBase, anchoredOwner);
            if (Unsafe.IsNullRef(ref value))
                throw type.UnsupportedNeoNullable("address outside the managed storage area");
            return ref value;
        }

        internal ref byte ResolveNeoValueAddress(int index, int offset, int size, int refCount, AutoList refs,
            out AutoList ownerRefs, out int referenceBase, object anchoredOwner = null)
        {
            referenceBase = 0;
            ownerRefs = refs;
            if (index == -1)
            {
                if (refCount == 0)
                    return ref ResolveNeoFrameBytes(offset, size);
                referenceBase = FrameReferenceIndex(offset, size);
                return ref *((byte*)stack.StackBase + offset);
            }

            var anchor = ILRuntimeValueTypeArray.ResolveAddress(anchoredOwner ?? refs[index], ref offset);
            if (anchor is NeoValueStorage owner)
            {
                ref byte value = ref ResolveNeoOwnerBytes(owner, offset, size);
                ownerRefs = owner.References;
                if (refCount != 0)
                    referenceBase = owner.Root(offset);
                return ref value;
            }
            if (anchor is ILTypeInstance instance)
            {
                ref byte value = ref ResolveNeoInstanceBytes(instance, offset, size);
                ownerRefs = instance.ManagedObjects;
                if (refCount != 0)
                    referenceBase = ReferenceOffset(instance.Type, offset, instance is ILTypeStaticInstance);
                return ref value;
            }
            return ref Unsafe.NullRef<byte>();
        }

        internal ref byte ResolveNeoFrameBytes(int offset, int size)
        {
            byte* target = (byte*)stack.StackBase + offset;
            foreach (var frame in stack.Frames)
            {
                byte* start = (byte*)frame.BasePointer;
                if (target >= start && target <= start + frame.Method.CompiledFrame.TotalStructSize - size)
                    return ref *target;
            }
            throw new InvalidProgramException("Managed pointer targets an inactive frame.");
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte ResolveNeoOwnerBytes(NeoValueStorage owner, int offset, int size)
        {
            if (offset < 0 || offset > owner.Bytes.Length - size)
                throw new InvalidProgramException("Managed pointer exceeds its value storage.");
            return ref owner.Bytes[offset];
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte ResolveNeoInstanceBytes(ILTypeInstance instance, int offset, int size)
        {
            if (instance.Primitives == null || offset < 0 || offset > instance.Primitives.Length - size)
                throw new InvalidProgramException("Managed pointer exceeds its IL object storage.");
            return ref ResolveNeoILTarget(instance, offset);
        }

        internal object ReadValue(byte* source, IType type, AutoList refs, int referenceBase)
        {
            if (type is CLRType { IsNeoNullable: true } nullable)
                return ReadNullable(source, nullable, refs, referenceBase);
            if (type.IsPrimitive || type.IsEnum)
            {
                long value = 0;
                Unsafe.CopyBlockUnaligned(&value, source, (uint)StorageSize(type));
                return ReadNeoPrimitive((byte*)&value, type is ILType enumType ? enumType.FieldTypes[0] : type);
            }
            if (type is ILType il && il.IsValueType)
            {
                var value = il.Instantiate(false);
                CopyFrameToIL(source, 0, 0, il.TotalPrimitiveSize, il.TotalReferenceCount, refs, referenceBase, value);
                if (il.TotalReferenceCount != 0)
                    fixed (byte* bytes = value.Primitives)
                        RebaseNeoValueReferences(il, bytes, value.ManagedObjects, 0);
                return value;
            }
            if (type is CLRType clr && clr.IsValueType && clr.StructStorage == StructStorage.Inline)
            {
                object boxed = clr.CreateZeroInitializedValue();
                CopyFrameToBoxedClrObjectStatic(boxed, clr, source, refs, referenceBase);
                return boxed;
            }
            int index = *(int*)source;
            return index < 0 ? null : refs[index];
        }

        internal void WriteValue(byte* destination, IType type, object value, AutoList refs, int referenceBase)
        {
            if (type is CLRType { IsNeoNullable: true } nullable)
            {
                WriteNullable(destination, nullable, value, refs, referenceBase);
                return;
            }
            if (type.IsPrimitive || type.IsEnum)
            {
                long bytes = 0;
                WriteNeoPrimitive((byte*)&bytes, type, value);
                Unsafe.CopyBlockUnaligned(destination, &bytes, (uint)StorageSize(type));
                return;
            }
            if (type is ILType il && il.IsValueType)
            {
                CopyILToFrame((ILTypeInstance)value, destination, 0, 0,
                    il.TotalPrimitiveSize, il.TotalReferenceCount, refs, referenceBase);
                RebaseNeoValueReferences(il, destination, refs, referenceBase);
                return;
            }
            if (type is CLRType clr && clr.IsValueType && clr.StructStorage == StructStorage.Inline)
            {
                CopyBoxedClrObjectToFrameStatic(value, clr, destination, refs, referenceBase);
                return;
            }
            if (value is Enviorment.CrossBindingAdaptorType)
                value = ((Enviorment.CrossBindingAdaptorType)value).ILInstance;
            refs[referenceBase] = type.IsValueType ? RuntimeHelpers.GetObjectValue(value) : value;
            *(int*)destination = value == null ? -1 : referenceBase;
        }

        // CLR generic methods see IL structs as ILTypeInstance. The referenced
        // local still owns inline storage, including its independent reference slots.
        static bool IsErasedStruct(IType formal, IType local) =>
            formal.TypeForCLR == typeof(ILTypeInstance) && local is ILType &&
            local.IsValueType && !local.IsEnum && !local.IsByRef;

        internal object ReadBoxedField(ILTypeInstance il, int offset, int root, CLRType boxed)
        {
            // A default struct has zeroed storage until its first address-based access.
            if (il.ManagedObjects[root] == null)
            {
                fixed (byte* bytes = il.Primitives)
                    WriteValue(bytes + offset, boxed, boxed.CreateZeroInitializedValue(), il.ManagedObjects, root);
            }
            return il.ManagedObjects[root];
        }

        internal object ReadAddress(int index, int offset, IType type, AutoList refs, object anchoredOwner = null)
        {
            if (type is CLRType { IsNeoNullable: true } nullableType)
            {
                if (index >= 0 && (anchoredOwner ?? refs[index]) is Array elements) return GetArrayValue(elements, offset);
                ref byte value = ref ResolveNeoNullableAddress(index, offset, nullableType, refs, out var ownerRefs,
                    out int referenceBase, anchoredOwner: anchoredOwner);
                fixed (byte* source = &value)
                    return ReadNullable(source, nullableType, ownerRefs, referenceBase);
            }
            if (index == -1)
            {
                if (!type.IsValueType && !type.IsPrimitive)
                {
                    int root = FrameReferenceIndex(offset, 1, out var local);
                    if (IsErasedStruct(type, local))
                        return ReadValue((byte*)stack.StackBase + offset, local, refs, root);
                    return refs[root];
                }
                return ReadValue((byte*)stack.StackBase + offset, type, refs,
                    type.IsPrimitive || type.IsEnum ? 0 : FrameReferenceIndex(offset));
            }
            object owner = ILRuntimeValueTypeArray.ResolveAddress(anchoredOwner ?? refs[index], ref offset);
            if (owner is NeoValueStorage valueOwner)
            {
                fixed (byte* bytes = valueOwner.Bytes)
                    return ReadValue(bytes + offset, type, valueOwner.References, valueOwner.Root(offset));
            }
            if (owner is ILTypeInstance il)
            {
                if (!type.IsValueType)
                    return il.ManagedObjects[ReferenceOffset(il.Type, offset, il is ILTypeStaticInstance)];
                if (!type.IsPrimitive && !type.IsEnum && type is CLRType { StructStorage: StructStorage.Boxed } boxed)
                {
                    int root = ReferenceOffset(il.Type, offset, il is ILTypeStaticInstance);
                    return ReadBoxedField(il, offset, root, boxed);
                }
                int referenceBase = type is CLRType { TotalReferenceCount: 0 } ? 0 :
                    ReferenceOffset(il.Type, offset, il is ILTypeStaticInstance);
                fixed (byte* bytes = il.Primitives)
                    return ReadValue(bytes + offset, type, il.ManagedObjects, referenceBase);
            }
            if (owner is Array array) { CheckNeoArrayIndex(array, offset); return GetArrayValue(array, offset); }
            if (owner is CLRFieldAddressFallback address)
                return ReadCLRFieldAddressFallback(address, offset, refs);
            if (owner == null) throw new NullReferenceException();
            return offset == 0 && type.IsValueType ? owner : ResolveClrOwnerType(owner).GetFieldValue(offset, owner);
        }

        internal void WriteAddress(int index, int offset, IType type, object value, AutoList refs, object anchoredOwner = null)
        {
            if (type is CLRType { IsNeoNullable: true } nullableType)
            {
                if (index >= 0 && (anchoredOwner ?? refs[index]) is Array target)
                {
                    SetArrayValue(target, offset, value);
                    return;
                }
                ref byte slot = ref ResolveNeoNullableAddress(index, offset, nullableType, refs, out var ownerRefs,
                    out int referenceBase, anchoredOwner: anchoredOwner);
                fixed (byte* destination = &slot)
                    WriteNullable(destination, nullableType, value, ownerRefs, referenceBase);
                return;
            }
            if (index == -1)
            {
                int root = 0;
                if (!type.IsPrimitive && !type.IsEnum)
                {
                    IType localType;
                    root = FrameReferenceIndex(offset, 1, out localType);
                    if (IsErasedStruct(type, localType))
                    {
                        type = localType;
                        // default(T) from e.g. Dictionary.TryGetValue on a miss.
                        if (value == null)
                        {
                            var layout = type.NeoValueLayout;
                            ClearNeoValue((byte*)stack.StackBase + offset, layout.Size, refs, root, layout.ReferenceCount);
                            RebaseNeoValueReferences(type, (byte*)stack.StackBase + offset, refs, root);
                            return;
                        }
                        if (((ILTypeInstance)value).Type != type) throw new InvalidCastException();
                    }
                }
                WriteValue((byte*)stack.StackBase + offset, type, value, refs, root);
                return;
            }
            object owner = ILRuntimeValueTypeArray.ResolveAddress(anchoredOwner ?? refs[index], ref offset);
            if (owner is NeoValueStorage valueOwner)
            {
                fixed (byte* bytes = valueOwner.Bytes)
                    WriteValue(bytes + offset, type, value, valueOwner.References, valueOwner.Root(offset));
            }
            else if (owner is ILTypeInstance il)
            {
                int referenceBase = type is CLRType { TotalReferenceCount: 0 } ? 0 :
                    ReferenceOffset(il.Type, offset, il is ILTypeStaticInstance);
                // A mutating CLR instance method already updated its boxed receiver.
                if (!type.IsPrimitive && !type.IsEnum && type is CLRType { StructStorage: StructStorage.Boxed } && value != null &&
                    ReferenceEquals(il.ManagedObjects[referenceBase], value))
                    return;
                fixed (byte* bytes = il.Primitives)
                    WriteValue(bytes + offset, type, value, il.ManagedObjects, referenceBase);
            }
            else if (owner is Array array)
            {
                CheckNeoArrayIndex(array, offset);
                object stored = type.IsValueType && value is ILTypeInstance ilValue ? ilValue.Clone() :
                    type.IsValueType ? RuntimeHelpers.GetObjectValue(value) : NeoArrayReference(array, value);
                try { SetArrayValue(array, offset, stored); }
                catch (InvalidCastException) { throw new ArrayTypeMismatchException(); }
            }
            else if (owner is CLRFieldAddressFallback address)
            {
                CommitCLRFieldAddressFallback(address, offset, value, refs);
            }
            else if (offset == 0 && type.IsValueType)
            {
                if (anchoredOwner == null) refs[index] = RuntimeHelpers.GetObjectValue(value);
                else
                    foreach (var field in ((CLRType)type).Fields.Values)
                        if (!field.IsStatic) field.SetValue(anchoredOwner, field.GetValue(value));
            }
            else
            {
                if (owner == null) throw new NullReferenceException();
                ResolveClrOwnerType(owner).SetFieldValue(offset, ref owner, value);
                if (anchoredOwner == null) refs[index] = owner;
            }
        }

        public void WriteNeoStructResult<T>(CLR.Method.CLRMethod method, byte* destination, AutoList refs, int root, T value)
            where T : struct
        {
            var type = (CLRType)method.ReturnType;
            if (type.StructStorage == StructStorage.Boxed)
                CommitNeoReferenceResult(destination, refs, root,
                    stack.TemporaryResult.Destination == root ? stack.StoreTemporary(stack.TemporaryResult.Owner, value) : value);
            else
                WriteValue(destination, type, ref value, refs, root);
        }

        // An actual CLR field obtained via reflection is a copy, as is an inline value
        // whose managed references live separately. Only these paths require a commit.
        public ref T NeoBoundReceiver<T>(byte* slot, AutoList refs, ref T copy, out bool commit) where T : struct
        {
            ref T receiver = ref ResolveReceiver<T>(slot, refs);
            commit = Unsafe.IsNullRef(ref receiver);
            if (!commit) return ref receiver;
            copy = ReadRef<T>(slot, refs);
            return ref copy;
        }

        public ref T NeoReceiver<T>(byte* slot, AutoList refs) where T : struct
        {
            ref T receiver = ref ResolveReceiver<T>(slot, refs);
            if (Unsafe.IsNullRef(ref receiver))
                throw new NotSupportedException($"An addressable receiver of type {typeof(T)} is required.");
            return ref receiver;
        }

        ref T ResolveReceiver<T>(byte* slot, AutoList refs) where T : struct
        {
            int index = *(int*)slot, offset = *(int*)(slot + 4);
            object owner = null;
            if (index >= 0)
            {
                owner = ILRuntimeValueTypeArray.ResolveAddress(refs[index], ref offset);
                if (owner is Array array) return ref ArrayItemRef<T>(array, offset);
                if (owner is T && offset == 0) return ref Unsafe.Unbox<T>(owner);
                if (!(owner is ILTypeInstance || owner is NeoValueStorage)) return ref Unsafe.NullRef<T>();
            }
            var type = (CLRType)AppDomain.GetType(typeof(T));
            if (!type.IsPrimitive && !type.IsEnum && type.StructStorage == StructStorage.Boxed)
                return ref Unsafe.Unbox<T>(ReadAddress(index, offset, type, refs, owner));
            if (!typeof(T).IsLayoutSequential || RuntimeHelpers.IsReferenceOrContainsReferences<T>() ||
                type.TotalReferenceCount != 0 || type.TotalPrimitiveSize != Unsafe.SizeOf<T>())
                return ref Unsafe.NullRef<T>();
            // C# 9 ties a returned ref to the lifetime of any out arguments.
            int size = Unsafe.SizeOf<T>();
            if (index == -1)
                return ref Unsafe.As<byte, T>(ref ResolveNeoFrameBytes(offset, size));
            if (owner is NeoValueStorage storage)
                return ref Unsafe.As<byte, T>(ref ResolveNeoOwnerBytes(storage, offset, size));
            if (owner is ILTypeInstance instance)
                return ref Unsafe.As<byte, T>(ref ResolveNeoInstanceBytes(instance, offset, size));
            throw new InvalidProgramException("Invalid receiver index.");
        }

        public T ReadRef<T>(byte* slot, AutoList refs)
        {
            int index = *(int*)slot, offset = *(int*)(slot + 4);
            var type = AppDomain.GetType(typeof(T));
            if (!typeof(T).IsValueType)
                return ConvertNeoCLRReference<T>(ReadAddress(index, offset, type, refs));
            if (type is CLRType clr && NeoValueLayout.IsInlineValue(clr) && !clr.IsNeoNullable)
            {
                ref byte address = ref ResolveNeoValueAddress(index, offset, clr.TotalPrimitiveSize,
                    clr.TotalReferenceCount, refs, out var ownerRefs, out int root);
                if (!Unsafe.IsNullRef(ref address))
                    fixed (byte* source = &address)
                        return ReadValue<T>(source, clr, ownerRefs, root);
            }
            return (T)ReadAddress(index, offset, type, refs);
        }

        public void WriteRef<T>(byte* slot, AutoList refs, T value)
        {
            int index = *(int*)slot, offset = *(int*)(slot + 4);
            var type = AppDomain.GetType(typeof(T));
            if (type is CLRType clr && NeoValueLayout.IsInlineValue(clr) && !clr.IsNeoNullable)
            {
                ref byte address = ref ResolveNeoValueAddress(index, offset, clr.TotalPrimitiveSize,
                    clr.TotalReferenceCount, refs, out var ownerRefs, out int root);
                if (!Unsafe.IsNullRef(ref address))
                {
                    fixed (byte* destination = &address)
                        WriteValue(destination, clr, ref value, ownerRefs, root);
                    return;
                }
            }
            WriteAddress(index, offset, type, value, refs);
        }

        // CLR may reorder managed fields even on sequential structs. Neo offsets
        // describe our frame, and must never be used to overwrite GC pointer bytes.
        static void CopyClrFields(object boxed, CLRType type, byte* bytes, AutoList refs, int refBase, bool toFrame)
        {
            foreach (var entry in type.Fields)
            {
                var field = entry.Value;
                if (field.IsStatic) continue;
                int offset = type.GetFieldPrimitiveOffset(entry.Key);
                int refOffset = Math.Max(0, type.GetFieldReferenceOffset(entry.Key));
                IType ft = type.GetStorageFieldType(field);
                if (ft.IsPrimitive || ft.IsEnum)
                {
                    long temp = 0;
                    int size = StorageSize(ft);
                    if (toFrame)
                    {
                        WriteNeoPrimitive((byte*)&temp, ft, field.GetValue(boxed));
                        Unsafe.CopyBlockUnaligned(bytes + offset, &temp, (uint)size);
                    }
                    else
                    {
                        Unsafe.CopyBlockUnaligned(&temp, bytes + offset, (uint)size);
                        field.SetValue(boxed, ReadNeoPrimitive((byte*)&temp, ft));
                    }
                }
                else if (ft is ILType il && il.IsValueType)
                {
                    var value = toFrame ? (ILTypeInstance)field.GetValue(boxed) : il.Instantiate(true);
                    if (value == null)
                        ClearNeoValue(bytes + offset, il.TotalPrimitiveSize, refs, refBase + refOffset, il.TotalReferenceCount);
                    else
                        fixed (byte* data = value.Primitives)
                        {
                            if (toFrame) CopyNeoValue(il.NeoValueLayout, data, value.ManagedObjects, 0, bytes + offset, refs, refBase + refOffset);
                            else CopyNeoValue(il.NeoValueLayout, bytes + offset, refs, refBase + refOffset, data, value.ManagedObjects, 0);
                        }
                    if (!toFrame) field.SetValue(boxed, value);
                }
                else if (ft is CLRType nested && nested.IsValueType && nested.StructStorage == StructStorage.Inline)
                {
                    object value = toFrame ? field.GetValue(boxed) : nested.CreateZeroInitializedValue();
                    CopyClrFields(value, nested, bytes + offset, refs, refBase + refOffset, toFrame);
                    if (!toFrame) field.SetValue(boxed, value);
                }
                else if (toFrame)
                {
                    object item = field.GetValue(boxed);
                    refs[refBase + refOffset] = item is Enviorment.CrossBindingAdaptorType bridge ? bridge.ILInstance : item;
                    Unsafe.InitBlockUnaligned(bytes + offset, 0, (uint)IntPtr.Size);
                }
                else field.SetValue(boxed, CLR.Utils.Extensions.ToNeoCLRReference(field.FieldType, refs[refBase + refOffset]));
            }
        }
    }
}
#endif
