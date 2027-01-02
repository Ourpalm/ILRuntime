using System.Collections.Generic;
using ILRuntime.Metadata;
using System.IO;
using System.Text;
using ILRuntime.Hybrid;

namespace ILRuntime
{
    internal class MetadataWriter : BinaryWriter
    {
        readonly IlcProtection protection;
        internal MetadataWriter(Stream stream, IlcProtection protection) : base(stream, Encoding.UTF8, true)
            => this.protection = protection;
        public override void Write(string value)
        {
            if (protection == null) base.Write(value);
            else protection.WriteString(this, value);
        }
    }

    internal readonly struct MetadataName
    {
        readonly object source;
        readonly int index;
        internal MetadataName(string value) { source = value; index = 0; }
        internal MetadataName(IlcProtection pool, int record) { source = pool; index = record; }
        internal string Value => source is IlcProtection pool ? pool.GetString(index) : (string)source;
        internal static MetadataName Read(BinaryReader reader) => reader is MetadataReader metadata
            ? metadata.ReadName() : new MetadataName(reader.ReadString());
    }

    internal class MetadataReader : BinaryReader
    {
        readonly IlcProtection protection;
        internal MetadataReader(Stream stream, IlcProtection protection) : base(stream)
            => this.protection = protection;
        internal virtual MetadataName ReadName() => protection == null
            ? new MetadataName(base.ReadString()) : new MetadataName(protection, protection.ReadRecord(this));
        public override string ReadString() => ReadName().Value;
    }

    // Pool entries are defined at first use. Zero introduces a record, positive
    // IDs are one-based back references. A type reserves its ID before its children.
    internal sealed class PooledMetadataWriter : MetadataWriter
    {
        readonly Dictionary<string, int> strings = new Dictionary<string, int>(System.StringComparer.Ordinal);
        readonly ReferenceTable<TypeReferenceMetadata> signatures =
            new ReferenceTable<TypeReferenceMetadata>(true, (w, type) => type.WriteToStream(w));

#if ENABLE_NEO_MODE
        internal byte[] Bodies;
#endif
        internal readonly int[] OpcodeIds;
        internal PooledMetadataWriter(Stream stream, IlcProtection protection, int[] opcodeIds = null) : base(stream, protection)
            => OpcodeIds = opcodeIds;

        public override void Write(string value)
        {
            if (strings.TryGetValue(value, out int id))
            {
                Write7BitEncodedInt(id);
                return;
            }
            strings.Add(value, strings.Count + 1);
            Write7BitEncodedInt(0);
            base.Write(value);
        }

        internal bool BeginSignature(TypeReferenceMetadata signature)
        {
            int next = signatures.Count;
            int index = signatures.Add(signature);
            Write7BitEncodedInt(index == next ? 0 : index + 1);
            return index == next;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) signatures.Dispose();
            base.Dispose(disposing);
        }
    }

    internal sealed class MetadataPools
    {
        internal readonly List<MetadataName> Strings = new List<MetadataName>();
        internal readonly List<TypeReferenceMetadata> Signatures = new List<TypeReferenceMetadata>();
    }

    internal sealed class PooledMetadataReader : MetadataReader
    {
        readonly MetadataPools pools;
        internal PooledMetadataReader(Stream stream, MetadataPools pools, IlcProtection protection) : base(stream, protection) => this.pools = pools;

        internal override MetadataName ReadName()
        {
            int id = Read7BitEncodedInt();
            if (id < 0 || id > pools.Strings.Count)
#if DEBUG
                throw new InvalidDataException("Invalid ILRN string ID");
#else
                throw new InvalidDataException();
#endif
            if (id != 0) return pools.Strings[id - 1];
            var value = base.ReadName();
            pools.Strings.Add(value);
            return value;
        }

        internal TypeReferenceMetadata ReadSignature()
        {
            int id = Read7BitEncodedInt();
            var types = pools.Signatures;
            if (id < 0 || id > types.Count)
#if DEBUG
                throw new InvalidDataException("Invalid ILRN signature ID");
#else
                throw new InvalidDataException();
#endif
            if (id != 0) return types[id - 1] ??
#if DEBUG
                throw new InvalidDataException("Cyclic ILRN signature");
#else
                throw new InvalidDataException();
#endif
            int index = types.Count;
            types.Add(null);
            var signature = TypeReferenceMetadata.ReadRecord(this);
            types[index] = signature;
            return signature;
        }
    }
}
