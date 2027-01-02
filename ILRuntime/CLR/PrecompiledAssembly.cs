using System;
using ILRuntime.Metadata;
using System.IO;
using System.Text;
using ILRuntime.Runtime.Intepreter.OpCodes;

using ILRuntime.Hybrid;

namespace ILRuntime
{
    // Section offsets are relative to the ILRN header, even in an embedded stream.
    internal partial class PrecompiledAssembly
    {
        const uint Magic = 0x4e524c49;
        const ushort Version = 2;
        internal EmbeddedSymbols DebugSymbols;
        const uint SymbolFlag = 2;
        const uint CompactMetadataFlag = 4;
#if ENABLE_NEO_MODE
        public byte Mode { get; private set; } = 2;
#else
        public byte Mode { get; internal set; }
#endif
        // Assemblies and patches use the same final slot, distinguished by header flags.
        enum Section : byte { Identity, Types, Methods, Fields, Strings, Branches, Definitions, Instructions, Patch, Symbols = Patch }
        const int EntrySize = 20;
        const uint EncryptedFlag = 0x80000000;
        const uint OpcodeOnlyFlag = 0x40000000;
#if ILRUNTIME_HARDENED
        const int HeaderSize = 32;
#else
        const int HeaderSize = 16;
#endif
        internal PrecompiledAssembly() { }

        public PrecompiledAssembly(string name, TypeMetadata[] types, TypeReferenceMetadata[] typeReferences,
            MethodReferenceMetadata[] methodReferences, FieldReferenceMetadata[] fieldReferences,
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
        public TypeMetadata[] Types { get; internal set; }
        public TypeReferenceMetadata[] TypeReferences { get; internal set; }
        public MethodReferenceMetadata[] MethodReferences { get; internal set; }
        public FieldReferenceMetadata[] FieldReferences { get; internal set; }
        string[] strings;
        IlcProtection literals;
        public string[] StringReferences
        {
            get => literals == null ? strings : Array.ConvertAll(literals.Literals, literals.GetString);
            internal set => strings = value;
        }
        internal int StringCount => literals == null ? strings.Length : literals.Literals.Length;
#if ENABLE_NEO_MODE
        internal CLR.TypeSystem.NeoModuleIndices CreateModuleIndices() =>
            new CLR.TypeSystem.NeoModuleIndices(strings, literals, MethodReferences.Length,
                TypeReferences.Length, FieldReferences.Length);
#endif
        // The instruction already carries the literal index. Bind the shared pool without boxing.
        internal object Literal(int index)
        {
            if (literals == null) return strings[index];
            _ = literals.Literals[index];
            return literals;
        }
        public int[][] JumpTables { get; internal set; }
        internal bool HasDefinitionMetadata { get; set; }
        internal bool UsesMetadataPools { get; set; }
        enum FileKind : byte { Assembly, Patch, PooledAssembly }

#if !ILRUNTIME_HARDENED || !ILRUNTIME_PRECOMPILED_ONLY
        static bool WriteInline(BinaryWriter writer, int definitionId)
        {
            if (!(writer is PooledMetadataWriter)) return true;
            writer.WriteNumber(definitionId);
            return definitionId == 0;
        }

        static void WriteTable<T>(BinaryWriter writer, T[] items, Action<T> write)
        {
            writer.WriteNumber(items.Length);
            foreach (var item in items) write(item);
        }
#endif

        internal static int Count(BinaryReader reader)
        {
            int n = reader.ReadNumber();
            if (n < 0 || n > reader.BaseStream.Length - reader.BaseStream.Position)
#if DEBUG
                throw new InvalidDataException("Invalid ILRN count");
#else
                throw new InvalidDataException();
#endif
            return n;
        }

        static T[] ReadTable<T>(BinaryReader reader, Func<BinaryReader,T> read)
        {
            var items = new T[Count(reader)];
            for (int i = 0; i < items.Length; i++) items[i] = read(reader);
            return items;
        }

#if !ILRUNTIME_HARDENED || !ILRUNTIME_PRECOMPILED_ONLY
        public void WriteToStream(BinaryWriter output) => WriteToStream(output, null);

        public void WriteToStream(BinaryWriter output, byte[] metadataKey)
        {
#if ILRUNTIME_HARDENED
            WriteImage(output, IlcProtection.Create(metadataKey), OpCodeREnum.TableId, null);
#else
            WriteImage(output, IlcProtection.Create(metadataKey), null, null);
#endif
        }

#if !ILRUNTIME_HARDENED
        internal void WriteHardened(BinaryWriter output, byte[] metadataKey, byte[] tableId, int[] opcodeIds)
        {
            if (!UsesMetadataPools || tableId.Length != 16 || opcodeIds == null)
                throw new ArgumentException("Expected a pooled assembly and opcode map");
            WriteImage(output, metadataKey == null ? null : IlcProtection.CreateProtected(metadataKey), tableId, opcodeIds);
        }
#endif

        void WriteImage(BinaryWriter output, IlcProtection protection, byte[] tableId, int[] opcodeIds)
        {
            if (tableId != null && Mode == 0)
#if DEBUG
                throw new NotSupportedException("Protected ILRN requires register VM");
#else
                throw new NotSupportedException();
#endif
            Validate();
            var patch = this as AssemblyPatchInfo;
            if (DebugSymbols != null && (patch != null || tableId != null || !UsesMetadataPools))
                throw new InvalidOperationException("Invalid debug symbol combination");
            int count = (int)Section.Patch + (patch != null || DebugSymbols != null ? 1 : 0);
            using var data = new MemoryStream();
            using BinaryWriter w = UsesMetadataPools ? new PooledMetadataWriter(data, protection, opcodeIds) : new MetadataWriter(data, protection);
#if ENABLE_NEO_MODE
            if (w is PooledMetadataWriter directory) directory.Bodies = Bodies;
#endif
            w.Write(Magic);
            w.Write(Version);
            w.Write(Mode);
            w.Write((byte)(patch != null ? FileKind.Patch : UsesMetadataPools ? FileKind.PooledAssembly : FileKind.Assembly));
            uint flags = protection != null ? EncryptedFlag : tableId != null ? OpcodeOnlyFlag : 0u;
            flags |= CompactMetadataFlag;
            w.Write(flags | (Mode == 1 ? 1u : 0u) | (DebugSymbols != null ? SymbolFlag : 0));
            w.Write(count);
            if (tableId != null) w.Write(tableId);
            long headerSize = data.Position;
            data.Position = headerSize + count * EntrySize;
            void Emit(Section kind, Action write)
            {
                int offset = checked((int)data.Position);
                write();
                int decoded = checked((int)data.Position - offset);
                if (protection != null && kind != Section.Instructions && kind != Section.Strings)
                {
                    var cipher = protection.Encrypt(data.GetBuffer(), offset, decoded);
                    data.Position = offset;
                    w.Write(cipher);
                }
                int end = checked((int)data.Position);
                data.Position = headerSize + (int)kind * EntrySize;
                w.Write((int)kind);
                w.Write(offset);
                w.Write(end - offset);
                w.Write(decoded);
                w.Write(Descriptor(kind, protection != null));
                data.Position = end;
            }
            Emit(Section.Identity, () => w.Write(Name));
            Emit(Section.Types, () => WriteTable(w, TypeReferences, x => {
                if (WriteInline(w, x.Wrapper == 0 ? x.DefinitionId : 0)) x.WriteToStream(w);
            }));
            Emit(Section.Methods, () => WriteTable(w, MethodReferences, x => {
                if (WriteInline(w, x.DefinitionId)) x.WriteToStream(w);
            }));
            Emit(Section.Fields, () => WriteTable(w, FieldReferences, x => {
                if (WriteInline(w, x.DefinitionId)) x.WriteToStream(w);
            }));
            Emit(Section.Strings, () =>
            {
                if (protection == null) WriteTable(w, StringReferences, w.Write);
                else WriteTable(w, StringReferences, value => protection.WriteString(w, value));
            });
            Emit(Section.Branches, () => WriteTable(w, JumpTables, x => WriteTable(w, x, w.WriteNumber)));
            using var code = new MemoryStream();
            using var bodies = new BinaryWriter(code);
            Emit(Section.Definitions, () =>
            {
                WriteTable(w, Types, x => x.WriteToStream(w, bodies));
                if (HasDefinitionMetadata)
                    foreach (var type in Types) type.WriteMetadata(w);
                if (UsesMetadataPools)
                {
                    if (protection != null) protection.WriteRecord(w, Declarations);
                    else { w.WriteNumber(Declarations.Length); w.Write(Declarations); }
                }
            });
            Emit(Section.Instructions, () => code.WriteTo(data));
            if (DebugSymbols != null) Emit(Section.Symbols, () => DebugSymbols.WriteTo(w));
            if (patch != null)
                Emit(Section.Patch, () =>
                {
                    var hash = Convert.FromBase64String(patch.BaseHash);
                    if (hash.Length != 16)
#if DEBUG
                        throw new InvalidDataException("Invalid base hash");
#else
                        throw new InvalidDataException();
#endif
                    w.Write(hash);
                    foreach (var type in Types)
                    {
                        w.WriteOptionalIndex(type.Index);
                        w.Write(type.IsNew);
                        foreach (var method in type.Methods)
                        {
                            w.WriteOptionalIndex(method.Index);
                            w.Write(method.IsNew);
                        }
                    }
                });
            output.Write(data.GetBuffer(), 0, checked((int)data.Length));
            if (protection != null) output.Write(protection.Authenticate(data.GetBuffer(), checked((int)data.Length)));
        }
#endif

        static uint Descriptor(Section kind, bool encrypted) => !encrypted || kind == Section.Instructions ? 0u :
            kind == Section.Strings ? 2u : 1u;

        public static PrecompiledAssembly FromStream(BinaryReader input) => FromStream(input, null);

        public static PrecompiledAssembly FromStream(BinaryReader input, byte[] metadataKey)
        {
            if (metadataKey == null) return Parse(input, null);
            var protection = IlcProtection.Create(metadataKey);
            long end = protection.Verify(input);
            var result = Parse(input, protection);
            if (input.BaseStream.Position != end)
#if DEBUG
                throw new InvalidDataException("Trailing ILRN data");
#else
                throw new InvalidDataException();
#endif
            input.BaseStream.Position = end + IlcProtection.TagSize;
            return result;
        }

        static PrecompiledAssembly Parse(BinaryReader input, IlcProtection protection)
        {
            if (input.ReadUInt32() != Magic || input.ReadUInt16() != Version)
#if DEBUG
                throw new NotSupportedException("Expected ILRN v2");
#else
                throw new NotSupportedException();
#endif
            byte mode = input.ReadByte();
#if ENABLE_NEO_MODE
            if (mode != 2)
#if DEBUG
                throw new NotSupportedException("Expected Neo ILRN");
#else
                throw new NotSupportedException();
#endif
#else
            if (mode > 1)
#if DEBUG
                throw new NotSupportedException("Expected Legacy ILRN");
#else
                throw new NotSupportedException();
#endif
#endif
            var kind = (FileKind)input.ReadByte();
            if (kind > FileKind.PooledAssembly)
#if DEBUG
                throw new InvalidDataException("Invalid ILRN file kind");
#else
                throw new InvalidDataException();
#endif
            bool patch = kind == FileKind.Patch;
            var pools = kind == FileKind.PooledAssembly ? new MetadataPools() : null;
            var flags = input.ReadUInt32();
            bool debug = (flags & SymbolFlag) != 0;
#if ILRUNTIME_HARDENED
            // The domain selects the format. Never retry a failed authentication as opcode-only.
            uint expectedFlags = protection == null ? OpcodeOnlyFlag : EncryptedFlag;
            if (debug || (protection == null && pools == null)) throw new InvalidDataException();
#else
            const uint expectedFlags = 0;
            if (debug && pools == null) throw new InvalidDataException();
#endif
            uint format = CompactMetadataFlag | (mode == 1 ? 1u : 0u);
            if ((flags & ~SymbolFlag) != (expectedFlags | format))
#if DEBUG
                throw new NotSupportedException("Unknown instruction set");
#else
                throw new NotSupportedException();
#endif
            if (patch && mode == 1)
#if DEBUG
                throw new NotSupportedException("Legacy RegisterVM patches are not supported");
#else
                throw new NotSupportedException();
#endif
            int count = input.ReadInt32();
            if (count != (int)Section.Patch + (patch || debug ? 1 : 0))
#if DEBUG
                throw new InvalidDataException("Invalid ILRN directory");
#else
                throw new InvalidDataException();
#endif
#if ILRUNTIME_HARDENED
            if (mode == 0 || !input.ReadBytes(16).AsSpan().SequenceEqual(OpCodeREnum.TableId))
#if DEBUG
                throw new NotSupportedException("ILRN opcode table or target mismatch");
#else
                throw new NotSupportedException();
#endif
#endif
            int offset = HeaderSize + count * EntrySize;
            var decodedLengths = new int[count];
            var lengths = new int[count];
            for (int i = 0; i < count; i++)
            {
                if (input.ReadInt32() != i || input.ReadInt32() != offset)
#if DEBUG
                    throw new InvalidDataException("Invalid ILRN section offset");
#else
                    throw new InvalidDataException();
#endif
                int length = input.ReadInt32();
                int decoded = input.ReadInt32();
                uint descriptor = Descriptor((Section)i, protection != null);
                if (input.ReadUInt32() != descriptor)
#if DEBUG
                    throw new NotSupportedException("Unknown section protection");
#else
                    throw new NotSupportedException();
#endif
                decodedLengths[i] = decoded;
                long expected = descriptor == 1 ? 32L + decoded / 16 * 16 : decoded;
                if (decoded < 0 || length != expected)
#if DEBUG
                    throw new InvalidDataException("Invalid ILRN length");
#else
                    throw new InvalidDataException();
#endif
                lengths[i] = length;
                offset = checked(offset + length);
            }
            BinaryReader Open(Section kind, bool buffer = false)
            {
                int length = lengths[(int)kind];
                if (input.BaseStream.CanSeek && length > input.BaseStream.Length - input.BaseStream.Position)
                    throw new EndOfStreamException();
                var bounded = Descriptor(kind, protection != null) == 1
                    ? protection.DecryptSection(input.BaseStream, length, decodedLengths[(int)kind])
                    : new SectionStream(input.BaseStream, length);
                Stream section = bounded;
                // Legacy reads method headers and instructions in lockstep.
                if (buffer)
                {
                    using (bounded)
                    {
                        var bytes = new byte[decodedLengths[(int)kind]];
                        bounded.Read(bytes, 0, bytes.Length);
                        bounded.Finish();
                        section = new MemoryStream(bytes, false);
                    }
                }
                return pools != null && kind != Section.Instructions
                    ? new PooledMetadataReader(section, pools, protection) : new MetadataReader(section, protection);
            }
            void Finish(BinaryReader reader)
            {
                if (reader.BaseStream is SectionStream section) section.Finish();
                else if (reader.BaseStream.Position != reader.BaseStream.Length)
#if DEBUG
                    throw new InvalidDataException("Unexpected ILRN section data");
#else
                    throw new InvalidDataException();
#endif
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
            int DefinitionId(BinaryReader r) => pools == null ? 0 : r.ReadNumber();
            result.TypeReferences = Read(Section.Types, r => ReadTable(r, input => {
                int id = DefinitionId(input);
                return id == 0 ? TypeReferenceMetadata.FromStream(input) : new TypeReferenceMetadata { DefinitionId = id };
            }));
            result.MethodReferences = Read(Section.Methods, r => ReadTable(r, input => {
                int id = DefinitionId(input);
                return id == 0 ? MethodReferenceMetadata.FromStream(input) : new MethodReferenceMetadata { DefinitionId = id };
            }));
            result.FieldReferences = Read(Section.Fields, r => ReadTable(r, input => {
                int id = DefinitionId(input);
                return id == 0 ? FieldReferenceMetadata.FromStream(input) : new FieldReferenceMetadata { DefinitionId = id };
            }));
            if (protection == null) result.StringReferences = Read(Section.Strings, r => ReadTable(r, x => x.ReadString()));
            else
            {
                protection.Literals = Read(Section.Strings, r => ReadTable(r, protection.ReadRecord));
                result.literals = protection;
            }
            result.JumpTables = Read(Section.Branches, r => ReadTable(r, x => ReadTable(x, y => y.ReadNumber())));
#if ENABLE_NEO_MODE
            bool deferred = pools != null;
#else
            const bool deferred = false;
#endif
            using var defs = Open(Section.Definitions, !deferred);
            using var code = deferred ? null : Open(Section.Instructions);
            result.Types = ReadTable(defs, r => TypeMetadata.FromStream(r, deferred ? defs : code));
            if (pools != null || (!patch && defs.BaseStream.Position != defs.BaseStream.Length))
            {
                result.HasDefinitionMetadata = true;
                foreach (var type in result.Types) type.ReadMetadata(defs);
            }
            if (pools != null)
            {
                DefinitionSet.Link(result);
                if (protection != null)
                {
                    result.declarationPool = protection;
                    result.declarationId = protection.ReadRecord(defs);
                }
                else result.declarations = defs.ReadBytes(Count(defs));
            }
            Finish(defs);
#if ENABLE_NEO_MODE
            if (deferred)
            {
                int next = 0;
                foreach (var type in result.Types)
                foreach (ref var method in type.Methods.AsSpan())
                {
                    if (method.BodyLength == 0) continue;
                    method.BodyOffset = next;
                    next = checked(next + method.BodyLength);
                }
                if (next != lengths[(int)Section.Instructions]) throw new InvalidDataException();
                using var section = Open(Section.Instructions);
                result.Bodies = new byte[next];
                if (section.Read(result.Bodies, 0, next) != next) throw new EndOfStreamException();
                Finish(section);
            }
            else
#endif
                Finish(code);
            if (debug)
            {
                // Symbols are only permitted in plain assemblies.
                int length = lengths[(int)Section.Symbols];
#if ENABLE_NEO_MODE
                result.DebugSymbols = new EmbeddedSymbols(input, length, result);
#else
                result.DebugSymbols = new EmbeddedSymbols(input.ReadBytes(length), result);
#endif
            }
            if (result is AssemblyPatchInfo info)
            {
                using var extension = Open(Section.Patch);
                var hash = extension.ReadBytes(16);
                if (hash.Length != 16)
#if DEBUG
                    throw new InvalidDataException("Invalid base hash");
#else
                    throw new InvalidDataException();
#endif
                info.BaseHash = Convert.ToBase64String(hash);
                foreach (var type in result.Types)
                {
                    type.Index = extension.ReadOptionalIndex();
                    type.IsNew = extension.ReadBoolean();
                    for (int i = 0; i < type.Methods.Length; i++)
                    {
                        type.Methods[i].Index = extension.ReadOptionalIndex();
                        type.Methods[i].IsNew = extension.ReadBoolean();
                    }
                }
                Finish(extension);
            }
#if !ILRUNTIME_HARDENED || !ILRUNTIME_PRECOMPILED_ONLY
            // Validate the directory here and instructions within their bounded records on first use.
            result.Validate();
#else
            if (!patch) result.CheckBindingIndices();
#endif
            return result;
        }
    }
}
