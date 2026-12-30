using System;
using System.Collections.Generic;
using System.IO;

namespace ILRuntime
{
    // Generic slot names are declaration data, not part of a use-site signature.
    internal sealed class ReferenceKeyWriter : BinaryWriter
    {
        internal ReferenceKeyWriter(Stream stream) : base(stream) { }
    }

    // Use the unpooled wire representation as the key. This includes generic
    // arguments, indirection, internal flags and field IDs, not just names.
    internal sealed class ReferenceTable<T> : IDisposable
    {
        sealed class RecordComparer : IEqualityComparer<ReadOnlyMemory<byte>>
        {
            public bool Equals(ReadOnlyMemory<byte> x, ReadOnlyMemory<byte> y) => x.Span.SequenceEqual(y.Span);

            public int GetHashCode(ReadOnlyMemory<byte> key)
            {
                int hash = 17;
                foreach (byte b in key.Span) hash = unchecked(hash * 31 + b);
                return hash;
            }
        }

        readonly List<T> items = new List<T>();
        readonly Dictionary<ReadOnlyMemory<byte>, int> indices = new Dictionary<ReadOnlyMemory<byte>, int>(new RecordComparer());
        readonly MemoryStream buffer = new MemoryStream();
        readonly BinaryWriter writer;
        readonly Action<BinaryWriter, T> encode;
        readonly bool deduplicate;

        internal ReferenceTable(bool deduplicate, Action<BinaryWriter, T> encode)
        {
            this.deduplicate = deduplicate;
            this.encode = encode;
            writer = new ReferenceKeyWriter(buffer);
        }

        internal int Count => items.Count;

        internal int Add(T value)
        {
            if (deduplicate)
            {
                buffer.SetLength(0);
                encode(writer, value);
                var key = new ReadOnlyMemory<byte>(buffer.GetBuffer(), 0, checked((int)buffer.Length));
                if (indices.TryGetValue(key, out int existing)) return existing;
                indices.Add(key.ToArray(), items.Count);
            }
            items.Add(value);
            return items.Count - 1;
        }

        internal T[] ToArray() => items.ToArray();
        public void Dispose() => writer.Dispose();
    }
}
