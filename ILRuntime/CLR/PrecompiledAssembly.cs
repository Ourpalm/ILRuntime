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
        const byte Mode = 1;
#else
        const byte Mode = 0;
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
            using var w = new BinaryWriter(data, Encoding.UTF8, true);
            w.Write(Magic);
            w.Write(Version);
            w.Write(Mode);
            w.Write(patch != null);
            w.Write(0u); // instruction set ID, including opcode permutation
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
            Emit(Section.Definitions, () => WriteTable(w, Types, x => x.WriteToStream(w, bodies)));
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
            if (input.ReadByte() != Mode) throw new NotSupportedException("Wrong ILRN VM");
            byte patch = input.ReadByte();
            if (input.ReadUInt32() != 0) throw new NotSupportedException("Unknown instruction set");
            int count = input.ReadInt32();
            if (patch > 1 || count != (int)Section.Patch + patch)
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
                return new BinaryReader(new MemoryStream(bytes, false));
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
            PrecompiledAssembly result = patch == 1 ? new AssemblyPatchInfo() : new PrecompiledAssembly();
            result.Name = Read(Section.Identity, r => r.ReadString());
            result.TypeReferences = Read(Section.Types, r => ReadTable(r, TypeReferencePatchInfo.FromStream));
            result.MethodReferences = Read(Section.Methods, r => ReadTable(r, MethodReferencePatchInfo.FromStream));
            result.FieldReferences = Read(Section.Fields, r => ReadTable(r, FieldReferencePatchInfo.FromStream));
            result.StringReferences = Read(Section.Strings, r => ReadTable(r, x => x.ReadString()));
            result.JumpTables = Read(Section.Branches, r => ReadTable(r, x => ReadTable(x, y => y.ReadInt32())));
            using var defs = Open(Section.Definitions);
            using var code = Open(Section.Instructions);
            result.Types = ReadTable(defs, r => TypePatchInfo.FromStream(r, code));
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
