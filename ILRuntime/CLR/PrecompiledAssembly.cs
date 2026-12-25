using System;
using System.IO;
using System.Text;

using ILRuntime.Hybrid;

namespace ILRuntime
{
    // Section offsets are relative to the ILRN header, even in an embedded stream.
    public partial class PrecompiledAssembly
    {
        const uint Magic = 0x4e524c49;
        const ushort Version = 1;
#if ENABLE_NEO_MODE
        public byte Mode { get; private set; } = 2;
#else
        public byte Mode { get; internal set; }
#endif
        enum Section : byte { Identity, Types, Methods, Fields, Strings, Branches, Definitions, Instructions, Patch }
        const int HeaderSize = 16, EntrySize = 20;
        internal PrecompiledAssembly() { }

        public PrecompiledAssembly(string name, TypePatchInfo[] types, TypeReferencePatchInfo[] typeReferences,
            MethodReferencePatchInfo[] methodReferences, FieldReferencePatchInfo[] fieldReferences,
            string[] strings, int[][] jumpTables)
        {
            Name = name;
            Types = types;
            TypeReferences = typeReferences;
            MethodReferences = methodReferences;
            FieldReferences = fieldReferences;
            StringReferences = strings;
            JumpTables = jumpTables;
        }

        public string Name { get; internal set; }
        public TypePatchInfo[] Types { get; internal set; }
        public TypeReferencePatchInfo[] TypeReferences { get; internal set; }
        public MethodReferencePatchInfo[] MethodReferences { get; internal set; }
        public FieldReferencePatchInfo[] FieldReferences { get; internal set; }
        public string[] StringReferences { get; internal set; }
        public int[][] JumpTables { get; internal set; }
        internal bool HasDefinitionMetadata { get; set; }
        internal bool UsesMetadataPools { get; set; }
        enum FileKind : byte { Assembly, Patch, PooledAssembly }

        static void WriteTable<T>(BinaryWriter writer, T[] items, Action<T> write)
        {
            writer.Write(items.Length);
            foreach (var item in items) write(item);
        }

        internal static int Count(BinaryReader reader)
        {
            int n = reader.ReadInt32();
            if (n < 0 || n > reader.BaseStream.Length - reader.BaseStream.Position)
                throw new InvalidDataException("Invalid ILRN count");
            return n;
        }

        static T[] ReadTable<T>(BinaryReader reader, Func<BinaryReader,T> read)
        {
            var items = new T[Count(reader)];
            for (int i = 0; i < items.Length; i++) items[i] = read(reader);
            return items;
        }

        public void WriteToStream(BinaryWriter output)
        {
            Validate();
            var patch = this as AssemblyPatchInfo;
            int count = (int)Section.Patch + (patch == null ? 0 : 1);
            using var data = new MemoryStream();
            using BinaryWriter w = UsesMetadataPools ? new PooledMetadataWriter(data) : new BinaryWriter(data, Encoding.UTF8, true);
            w.Write(Magic);
            w.Write(Version);
            w.Write(Mode);
            w.Write((byte)(patch != null ? FileKind.Patch : UsesMetadataPools ? FileKind.PooledAssembly : FileKind.Assembly));
            w.Write(Mode == 1 ? 1u : 0u); // old Neo used (1, 0)
            w.Write(count);
            data.Position = HeaderSize + count * EntrySize;
            void Emit(Section kind, Action write)
            {
                int offset = checked((int)data.Position);
                write();
                int end = checked((int)data.Position);
                data.Position = HeaderSize + (int)kind * EntrySize;
                w.Write((int)kind);
                w.Write(offset);
                w.Write(end - offset);
                w.Write(end - offset); // decoded length
                w.Write(0u); // protection descriptor ID
                data.Position = end;
            }
            Emit(Section.Identity, () => w.Write(Name));
            Emit(Section.Types, () => WriteTable(w, TypeReferences, x => x.WriteToStream(w)));
            Emit(Section.Methods, () => WriteTable(w, MethodReferences, x => x.WriteToStream(w)));
            Emit(Section.Fields, () => WriteTable(w, FieldReferences, x => x.WriteToStream(w)));
            Emit(Section.Strings, () => WriteTable(w, StringReferences, w.Write));
            Emit(Section.Branches, () => WriteTable(w, JumpTables, x => WriteTable(w, x, w.Write)));
            using var code = new MemoryStream();
            using var bodies = new BinaryWriter(code);
            Emit(Section.Definitions, () =>
            {
                WriteTable(w, Types, x => x.WriteToStream(w, bodies));
                if (HasDefinitionMetadata)
                    foreach (var type in Types) type.WriteMetadata(w);
            });
            Emit(Section.Instructions, () => code.WriteTo(data));
            if (patch != null)
                Emit(Section.Patch, () =>
                {
                    var hash = Convert.FromBase64String(patch.BaseHash);
                    if (hash.Length != 16) throw new InvalidDataException("Invalid base hash");
                    w.Write(hash);
                    foreach (var type in Types)
                    {
                        w.Write(type.Index);
                        w.Write(type.IsNew);
                        foreach (var method in type.Methods)
                        {
                            w.Write(method.Index);
                            w.Write(method.IsNew);
                        }
                    }
                });
            output.Write(data.GetBuffer(), 0, checked((int)data.Length));
        }

        public static PrecompiledAssembly FromStream(BinaryReader input)
        {
            if (input.ReadUInt32() != Magic || input.ReadUInt16() != Version)
                throw new NotSupportedException("Expected ILRN v1");
            byte mode = input.ReadByte();
#if ENABLE_NEO_MODE
            if (mode != 2) throw new NotSupportedException("Expected Neo ILRN");
#else
            if (mode > 1) throw new NotSupportedException("Expected Legacy ILRN");
#endif
            var kind = (FileKind)input.ReadByte();
            if (kind > FileKind.PooledAssembly) throw new InvalidDataException("Invalid ILRN file kind");
            bool patch = kind == FileKind.Patch;
            var pools = kind == FileKind.PooledAssembly ? new MetadataPools() : null;
            if (input.ReadUInt32() != (mode == 1 ? 1u : 0u)) throw new NotSupportedException("Unknown instruction set");
            if (patch && mode == 1) throw new NotSupportedException("Legacy RegisterVM patches are not supported");
            int count = input.ReadInt32();
            if (count != (int)Section.Patch + (patch ? 1 : 0))
                throw new InvalidDataException("Invalid ILRN directory");
            int offset = HeaderSize + count * EntrySize;
            var lengths = new int[count];
            for (int i = 0; i < count; i++)
            {
                if (input.ReadInt32() != i || input.ReadInt32() != offset)
                    throw new InvalidDataException("Invalid ILRN section offset");
                int length = input.ReadInt32();
                int decoded = input.ReadInt32();
                if (input.ReadUInt32() != 0) throw new NotSupportedException("Unknown section protection");
                if (length < 0 || decoded != length) throw new InvalidDataException("Invalid ILRN length");
                lengths[i] = length;
                offset = checked(offset + length);
            }
            BinaryReader Open(Section kind)
            {
                int length = lengths[(int)kind];
                if (input.BaseStream.CanSeek && length > input.BaseStream.Length - input.BaseStream.Position)
                    throw new EndOfStreamException();
                var bytes = input.ReadBytes(length);
                if (bytes.Length != length) throw new EndOfStreamException();
                var section = new MemoryStream(bytes, false);
                return pools != null && kind != Section.Instructions
                    ? new PooledMetadataReader(section, pools) : new BinaryReader(section);
            }
            void Finish(BinaryReader reader)
            {
                if (reader.BaseStream.Position != reader.BaseStream.Length)
                    throw new InvalidDataException("Unexpected ILRN section data");
            }
            T Read<T>(Section kind, Func<BinaryReader,T> read)
            {
                using var reader = Open(kind);
                T value = read(reader);
                Finish(reader);
                return value;
            }
            PrecompiledAssembly result = patch ? new AssemblyPatchInfo() : new PrecompiledAssembly();
            result.UsesMetadataPools = pools != null;
            result.Mode = mode;
            result.Name = Read(Section.Identity, r => r.ReadString());
            result.TypeReferences = Read(Section.Types, r => ReadTable(r, TypeReferencePatchInfo.FromStream));
            result.MethodReferences = Read(Section.Methods, r => ReadTable(r, MethodReferencePatchInfo.FromStream));
            result.FieldReferences = Read(Section.Fields, r => ReadTable(r, FieldReferencePatchInfo.FromStream));
            result.StringReferences = Read(Section.Strings, r => ReadTable(r, x => x.ReadString()));
            result.JumpTables = Read(Section.Branches, r => ReadTable(r, x => ReadTable(x, y => y.ReadInt32())));
            using var defs = Open(Section.Definitions);
            using var code = Open(Section.Instructions);
            result.Types = ReadTable(defs, r => TypePatchInfo.FromStream(r, code));
            if (pools != null || (!patch && defs.BaseStream.Position != defs.BaseStream.Length))
            {
                result.HasDefinitionMetadata = true;
                foreach (var type in result.Types) type.ReadMetadata(defs);
            }
            Finish(defs);
            Finish(code);
            if (result is AssemblyPatchInfo info)
            {
                using var extension = Open(Section.Patch);
                var hash = extension.ReadBytes(16);
                if (hash.Length != 16) throw new InvalidDataException("Invalid base hash");
                info.BaseHash = Convert.ToBase64String(hash);
                foreach (var type in result.Types)
                {
                    type.Index = extension.ReadInt32();
                    type.IsNew = extension.ReadBoolean();
                    for (int i = 0; i < type.Methods.Length; i++)
                    {
                        type.Methods[i].Index = extension.ReadInt32();
                        type.Methods[i].IsNew = extension.ReadBoolean();
                    }
                }
                Finish(extension);
            }
            result.Validate();
            return result;
        }
    }
}
