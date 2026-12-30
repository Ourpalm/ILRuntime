using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ILRuntime.Mono.Cecil;

namespace ILRuntime
{
    public partial class PrecompiledAssembly
    {
        // Cecil can share suffixes in #Strings. Keep byte offsets, including for UTF-8 names.
        sealed class ExternalHeaps
        {
            readonly List<int> offsets = new List<int>();
            readonly List<int> names = new List<int>();
            readonly Dictionary<uint, int> blobs = new Dictionary<uint, int>();
            readonly IlcProtection pool;
            ExternalHeaps(IlcProtection pool) => this.pool = pool;
            static readonly Encoding Utf8 = new UTF8Encoding(false, true);

            internal string Name(uint offset)
            {
                int index = offsets.BinarySearch(checked((int)offset));
                if (index < 0) index = ~index - 1;
                if (index < 0)
#if DEBUG
                    throw new InvalidDataException("Missing metadata name");
#else
                    throw new InvalidDataException();
#endif
                int start = checked((int)offset - offsets[index]);
                if (start == 0) return pool.GetString(names[index]);
                var bytes = pool.GetBlob(names[index]);
                return Utf8.GetString(bytes, start, bytes.Length - start);
            }

            internal byte[] Blob(uint offset) => pool.GetBlob(blobs[offset]);

            internal static ExternalHeaps Read(BinaryReader reader, IlcProtection protection)
            {
                var result = new ExternalHeaps(protection);
                int count = Count(reader);
                for (int i = 0; i < count; i++)
                {
                    int offset = reader.ReadInt32();
                    if (offset <= (i == 0 ? 0 : result.offsets[i - 1]))
#if DEBUG
                        throw new InvalidDataException("Invalid metadata name offset");
#else
                        throw new InvalidDataException();
#endif
                    result.offsets.Add(offset);
                    result.names.Add(protection.ReadRecord(reader));
                }
                count = Count(reader);
                for (int i = 0; i < count; i++)
                    result.blobs.Add(reader.ReadUInt32(), protection.ReadRecord(reader));
                return result;
            }

#if !ILRUNTIME_HARDENED || !ILRUNTIME_PRECOMPILED_ONLY
            List<byte[]> extracted;
            byte[] Bytes(int index) => pool == null ? extracted[index] : pool.GetBlob(index);

            internal void Write(BinaryWriter writer, IlcProtection protection)
            {
                writer.Write(names.Count);
                for (int i = 0; i < names.Count; i++)
                {
                    writer.Write(offsets[i]);
                    protection.WriteRecord(writer, Bytes(names[i]));
                }
                writer.Write(blobs.Count);
                foreach (var entry in blobs)
                {
                    writer.Write(entry.Key);
                    protection.WriteRecord(writer, Bytes(entry.Value));
                }
            }

            static int BlobSize(byte[] data, ref int position)
            {
                byte prefix = data[position++];
                if (prefix < 128) return prefix;
                if (prefix < 192) return ((prefix & 63) << 8) | data[position++];
                if (prefix >= 224)
#if DEBUG
                    throw new InvalidDataException("Invalid ECMA-335 blob length");
#else
                    throw new InvalidDataException();
#endif
                return ((prefix & 31) << 24) | (data[position++] << 16) | (data[position++] << 8) | data[position++];
            }

            internal static ExternalHeaps Extract(byte[] image)
            {
                var result = new ExternalHeaps(null) { extracted = new List<byte[]>() };
                using var stream = new MemoryStream(image, false);
                ModuleDefinition.VisitMetadataHeaps(stream, (heap, start, data) =>
                {
                    int position = 1;
                    while (position < data.Length)
                    {
                        int offset = position;
                        bool name = heap == "#Strings";
                        int length = name ? Array.IndexOf(data, (byte)0, position) - position : BlobSize(data, ref position);
                        if (length < 0 || length > data.Length - position)
#if DEBUG
                            throw new InvalidDataException(heap);
#else
                            throw new InvalidDataException();
#endif
                        var bytes = data.AsSpan(position, length).ToArray();
                        int record = result.extracted.Count;
                        result.extracted.Add(bytes);
                        if (name)
                        {
                            result.offsets.Add(offset);
                            result.names.Add(record);
                        }
                        else result.blobs.Add((uint)offset, record);
                        position += length + (name ? 1 : 0);
                    }
                    Array.Clear(image, start, data.Length);
                });
                return result;
            }
#endif
        }

        ExternalHeaps heaps;

#if !ILRUNTIME_HARDENED || !ILRUNTIME_PRECOMPILED_ONLY
        void WriteMetadataImage(BinaryWriter writer, IlcProtection protection)
        {
            var image = Metadata;
            if (protection != null)
            {
                var records = heaps;
                if (records == null)
                {
                    image = (byte[])Metadata.Clone();
                    records = ExternalHeaps.Extract(image);
                }
                records.Write(writer, protection);
            }
            writer.Write(image.Length);
            writer.Write(image);
        }
#endif
    }
}
