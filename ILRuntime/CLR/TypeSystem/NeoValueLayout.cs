#if ENABLE_NEO_MODE
using System;
using System.Collections.Generic;
using ILRuntime.Runtime.Intepreter;

namespace ILRuntime.CLR.TypeSystem
{
    internal sealed class NeoValueLayout
    {
        internal readonly struct Reference
        {
            internal readonly int Offset, Slot;
            internal readonly bool CopyBox;

            internal Reference(int offset, int slot, bool copyBox)
            {
                Offset = offset;
                Slot = slot;
                CopyBox = copyBox;
            }
        }

        internal static NeoValueLayout GetOrCreate(IType type, ref NeoValueLayout storage)
        {
            var cached = System.Threading.Volatile.Read(ref storage);
            if (cached != null) return cached;
            var layout = new NeoValueLayout(type);
            return System.Threading.Interlocked.CompareExchange(ref storage, layout, null) ?? layout;
        }

        internal readonly IType Type;
        internal readonly int Size, Alignment, ReferenceCount;
        internal readonly Reference[] References;
        internal readonly bool IsNullable;

        // BeginInvoke rotates through interpreters. Reuse temporary cells by layout
        // so the next invocation can reuse them even on another interpreter.
        Stack<ILIntepreter.NeoValueOwner> invocationCells;

        internal ILIntepreter.NeoValueOwner RentInvocationCell()
        {
            var pool = System.Threading.LazyInitializer.EnsureInitialized(ref invocationCells);
            lock (pool)
                if (pool.Count != 0) return pool.Pop();
            return new ILIntepreter.NeoValueOwner(Type, this);
        }

        internal void ReturnInvocationCell(ILIntepreter.NeoValueOwner cell)
        {
            for (int i = 0; i < cell.References.Count; i++)
                cell.References[i] = null;
            lock (invocationCells)
                invocationCells.Push(cell);
        }

        internal NeoValueLayout(IType type)
        {
            Type = type;
            if (type.IsPrimitive || type.IsEnum)
            {
                var storage = type is ILType ilEnum && ilEnum.IsEnum ? ilEnum.FieldTypes[0].TypeForCLR : type.TypeForCLR;
                Size = MemoryLayoutHelpers.GetPrimitiveSizeFromClrType(storage);
                Alignment = MemoryLayoutHelpers.GetPrimitiveAlignmentFromClrType(storage);
            }
            else if (type is CLRType { IsNeoNullable: true } nullable)
            {
                var layout = nullable.NeoNullableLayout;
                Size = layout.Size;
                Alignment = layout.Alignment;
                ReferenceCount = layout.ReferenceCount;
                IsNullable = true;
                if (layout.Payload.References.Length != 0)
                {
                    References = new Reference[layout.Payload.References.Length];
                    for (int i = 0; i < References.Length; i++)
                    {
                        var reference = layout.Payload.References[i];
                        References[i] = new Reference(layout.PayloadOffset + reference.Offset, reference.Slot, reference.CopyBox);
                    }
                }
            }
            else if (type is ILType il && il.IsValueType)
            {
                Size = il.TotalPrimitiveSize;
                Alignment = il.NeoPrimitiveAlignment;
                ReferenceCount = il.TotalReferenceCount;
                if (ReferenceCount != 0)
                {
                    var references = new List<Reference>();
                    var fields = il.FieldTypes;
                    for (int i = 0; i < fields.Length; i++)
                    {
                        var field = il.GetFieldOffset(il.FieldStartIndex + i);
                        foreach (var reference in fields[i].NeoValueLayout.References)
                            references.Add(new Reference(field.PrimitiveOffset + reference.Offset,
                                field.ReferenceOffset + reference.Slot, reference.CopyBox));
                    }
                    References = references.ToArray();
                }
            }
            else if (type is CLRType clr && clr.StructStorage == StructStorage.Inline)
            {
                Size = clr.TotalPrimitiveSize;
                Alignment = clr.MaxAlignment;
                ReferenceCount = clr.TotalReferenceCount;
                // Inline CLR fields use their positional reference region.
            }
            else
            {
                Size = Alignment = 4;
                ReferenceCount = 1;
                References = new[] { new Reference(0, 0, type.IsValueType) };
            }
            References ??= Array.Empty<Reference>();
        }

        internal static bool IsInlineValue(IType type) =>
            type != null && type.IsValueType && !type.IsByRef && !type.IsPrimitive && !type.IsEnum &&
            (type is ILType || type is CLRType { StructStorage: StructStorage.Inline });
    }
}
#endif
