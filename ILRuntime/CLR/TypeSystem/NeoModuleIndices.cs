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
        readonly Table<IMethod, IMethod> methods = new Table<IMethod, IMethod>(new ByReferenceKeyComparer<IMethod>(), 1);
        readonly Table<IType, IType> types = new Table<IType, IType>(new ByReferenceKeyComparer<IType>(), 0);
        readonly Table<(CLRType, int), ClrField> fields =
            new Table<(CLRType, int), ClrField>(EqualityComparer<(CLRType, int)>.Default, 0);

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
            TValue[] values = new TValue[8];
            int count;

            internal Table(IEqualityComparer<TKey> comparer, int first)
            {
                indices = new Dictionary<TKey, int>(comparer);
                count = first;
            }

            internal TValue[] Values => Volatile.Read(ref values);

            internal int Add(TKey key, TValue value, object gate)
            {
                lock (gate)
                {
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

        internal NeoModuleIndices() : this(Array.Empty<string>(), null) { }

        internal NeoModuleIndices(string[] literals, IlcProtection pool)
        {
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

        // Slot zero is reserved for ignored constructor calls.
        internal int AddMethod(IMethod method) => method == null ? 0 : methods.Add(method, method, writeLock);
        internal int AddType(IType type) => types.Add(type, type, writeLock);
        internal int AddField(CLRType owner, int id) =>
            fields.Add((owner, id), new ClrField(owner, id), writeLock);
    }
}
#endif
