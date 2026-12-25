using System.Collections.Generic;
using System.IO;
using System.Text;
using ILRuntime.Hybrid;

namespace ILRuntime
{
    // Pool entries are defined at first use. Zero introduces a record, positive
    // IDs are one-based back references. A type reserves its ID before its children.
    internal sealed class PooledMetadataWriter : BinaryWriter
    {
        readonly Dictionary<string, int> strings = new Dictionary<string, int>(System.StringComparer.Ordinal);
        readonly ReferenceTable<TypeReferencePatchInfo> signatures =
            new ReferenceTable<TypeReferencePatchInfo>(true, (w, type) => type.WriteToStream(w));

        internal PooledMetadataWriter(Stream stream) : base(stream, Encoding.UTF8, true) { }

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

        internal bool BeginSignature(TypeReferencePatchInfo signature)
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
        internal readonly List<string> Strings = new List<string>();
        internal readonly List<TypeReferencePatchInfo> Signatures = new List<TypeReferencePatchInfo>();
    }

    internal sealed class PooledMetadataReader : BinaryReader
    {
        readonly MetadataPools pools;
        internal PooledMetadataReader(Stream stream, MetadataPools pools) : base(stream) => this.pools = pools;

        public override string ReadString()
        {
            int id = Read7BitEncodedInt();
            if (id < 0 || id > pools.Strings.Count) throw new InvalidDataException("Invalid ILRN string ID");
            if (id != 0) return pools.Strings[id - 1];
            var value = base.ReadString();
            pools.Strings.Add(value);
            return value;
        }

        internal TypeReferencePatchInfo ReadSignature()
        {
            int id = Read7BitEncodedInt();
            var types = pools.Signatures;
            if (id < 0 || id > types.Count) throw new InvalidDataException("Invalid ILRN signature ID");
            if (id != 0) return types[id - 1] ?? throw new InvalidDataException("Cyclic ILRN signature");
            int index = types.Count;
            types.Add(null);
            var signature = TypeReferencePatchInfo.ReadRecord(this);
            types[index] = signature;
            return signature;
        }
    }
}
