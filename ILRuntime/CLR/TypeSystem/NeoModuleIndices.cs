#if ENABLE_NEO_MODE
using System;
using System.Collections.Generic;
using System.Threading;
using ILRuntime.CLR.Method;
using ILRuntime.Other;

namespace ILRuntime.CLR.TypeSystem
{
    // Executable operands belong to the caller's module. An executing frame can
    // keep its snapshot when another method grows the table during a nested call.
    internal sealed class NeoModuleIndices
    {
        readonly object writeLock = new object();
        readonly Table<IMethod, IMethod> methods;
        readonly Table<IType, IType> types;
        readonly Table<(CLRType, int), ClrField> fields;
        internal readonly int IgnoredCall;

        internal readonly struct ClrField
        {
            internal readonly CLRType Owner;
            internal readonly int Id;
            internal readonly IType ValueType;

            internal ClrField(CLRType owner, int id)
            {
                Owner = owner;
                Id = id;
                var field = owner.GetField(id) ?? throw new MissingFieldException(owner.FullName, id.ToString());
                ValueType = owner.AppDomain.GetType(field.FieldType);
            }
        }

        sealed class Table<TKey, TValue>
        {
            readonly Dictionary<TKey, int> indices;
            TValue[] values;
            readonly int fixedCount;
            int count;

            internal Table(IEqualityComparer<TKey> comparer, int fixedCount, int reserved = 0)
            {
                indices = new Dictionary<TKey, int>(comparer);
                this.fixedCount = fixedCount;
                count = checked(fixedCount + reserved);
                values = new TValue[Math.Max(count, 8)];
            }

            internal TValue[] Values => Volatile.Read(ref values);

            internal int Add(TKey key, TValue value, object gate, int? fileIndex)
            {
                lock (gate)
                {
                    if (fileIndex is int slot)
                    {
                        if ((uint)slot >= fixedCount) throw new IndexOutOfRangeException();
                        var existing = values[slot];
                        if (!EqualityComparer<TValue>.Default.Equals(existing, default))
                        {
                            if (!EqualityComparer<TValue>.Default.Equals(existing, value))
                                throw new InvalidOperationException($"Conflicting module reference at index {slot}");
                            return slot;
                        }
                        // Several file references may resolve to one runtime object.
                        // Preserve each file slot and keep the first index for dynamic uses.
                        if (!indices.ContainsKey(key)) indices.Add(key, slot);
                        values[slot] = value;
                        Volatile.Write(ref values, values);
                        return slot;
                    }
                    if (indices.TryGetValue(key, out int index)) return index;
                    index = count;
                    var next = values;
                    if (index == next.Length) Array.Resize(ref next, checked(index * 2));
                    indices.Add(key, index);
                    next[index] = value;
                    count++;
                    Volatile.Write(ref values, next);
                    return index;
                }
            }
        }

        readonly IlcProtection literalPool;
        readonly int protectedCount;
        string[] strings;
        int stringCount;
        Dictionary<string, int> stringIndices;

        internal NeoModuleIndices() : this(Array.Empty<string>(), null, 0, 0, 0) { }

        internal NeoModuleIndices(string[] literals, IlcProtection pool, int methodCount, int typeCount, int fieldCount)
        {
            // File indices start at zero. Keep the ignored-call sentinel outside that range.
            IgnoredCall = methodCount;
            methods = new Table<IMethod, IMethod>(new ByReferenceKeyComparer<IMethod>(), methodCount, 1);
            types = new Table<IType, IType>(new ByReferenceKeyComparer<IType>(), typeCount);
            fields = new Table<(CLRType, int), ClrField>(EqualityComparer<(CLRType, int)>.Default, fieldCount);
            literalPool = pool;
            protectedCount = pool == null ? 0 : pool.Literals.Length;
            strings = pool == null ? literals : Array.Empty<string>();
            stringCount = strings.Length;
        }

        // Protected indices address records in the original file. Resolving one
        // literal must never decode the rest of the module's string table.
        internal string GetString(int index)
        {
            if (index < protectedCount)
                return literalPool.GetString(literalPool.Literals[index]);
            return Volatile.Read(ref strings)[index - protectedCount];
        }

        internal int AddString(string value)
        {
            lock (writeLock)
            {
                if (stringIndices == null)
                {
                    stringIndices = new Dictionary<string, int>(StringComparer.Ordinal);
                    for (int i = 0; i < stringCount; i++)
                        stringIndices.Add(strings[i], i);
                }
                if (stringIndices.TryGetValue(value, out int index)) return index;
                var next = strings;
                if (stringCount == next.Length)
                    Array.Resize(ref next, next.Length == 0 ? 8 : checked(next.Length * 2));
                index = checked(protectedCount + stringCount);
                stringIndices.Add(value, index);
                next[stringCount++] = value;
                Volatile.Write(ref strings, next);
                return index;
            }
        }

        internal IMethod[] Methods => methods.Values;
        internal IType[] Types => types.Values;
        internal ClrField[] Fields => fields.Values;

        internal int AddMethod(IMethod method, int? fileIndex) => methods.Add(method, method, writeLock, fileIndex);
        internal int AddType(IType type, int? fileIndex = null) => types.Add(type, type, writeLock, fileIndex);
        internal int AddField(CLRType owner, int id, int? fileIndex) =>
            fields.Add((owner, id), new ClrField(owner, id), writeLock, fileIndex);
    }
}
#endif
