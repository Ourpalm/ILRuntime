using System;
using ILRuntime.Metadata;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ILRuntime.CLR.Method;
using ILRuntime.Hybrid;
using ILRuntime.Mono.Cecil;
using ILRuntime.Mono.Cecil.Cil;
using ILRuntime.Runtime.Intepreter.RegisterVM;

namespace ILRuntime
{
    // Method ids follow the definition table. Each source point is stored once, even
    // when several callers inline it. A register run references a point and a context.
    internal sealed class EmbeddedSymbols
    {
        internal byte[] Data;
        internal IReadOnlyList<MethodDefinition> Definitions;
        readonly Dictionary<MethodDefinition, int> slots;
        readonly Dictionary<MethodDefinition, List<RegisterVMSymbol>> sources;

        internal EmbeddedSymbols()
        {
            slots = new Dictionary<MethodDefinition, int>();
            sources = new Dictionary<MethodDefinition, List<RegisterVMSymbol>>();
        }

#if ENABLE_NEO_MODE
        readonly Stream input;
        readonly long recordStart, sectionStart;
        readonly int sectionLength;
        readonly string[] names;

        internal EmbeddedSymbols(BinaryReader r, int length, PrecompiledAssembly assembly)
        {
            input = r.BaseStream;
            sectionStart = input.Position;
            sectionLength = length;
            long end = checked(input.Position + length);
            if (end > input.Length) throw new EndOfStreamException();
            names = new string[Count(r)];
            for (int i = 0; i < names.Length; i++) names[i] = r.ReadString();
            entries = new Entry[assembly.Types.Sum(t => t.Methods.Length)];
            int id = 0, source = 0, registers = 0;
            foreach (var type in assembly.Types)
            foreach (var method in type.Methods)
            {
                ref var entry = ref entries[id++];
                if (method.BodyLength == 0) continue;
                entry.Source = source;
                entry.SourceSize = Get(r);
                entry.Registers = registers;
                entry.RegisterSize = Get(r);
                if (entry.SourceSize < 2 || entry.RegisterSize < 2) throw new InvalidDataException();
                source = checked(source + entry.SourceSize);
                registers = checked(registers + entry.RegisterSize);
            }
            recordStart = input.Position;
            if (recordStart + source + registers != end) throw new InvalidDataException();
            for (int i = 0; i < entries.Length; i++) entries[i].Registers += source;
            input.Position = end;
        }
#else
        internal EmbeddedSymbols(byte[] data, PrecompiledAssembly assembly)
        {
            Data = data;
            BuildIndex(assembly);
        }

#endif
        internal void WriteTo(BinaryWriter writer)
        {
#if ENABLE_NEO_MODE
            if (input != null)
            {
                lock (input)
                {
                    input.Position = sectionStart;
                    using var section = new SectionStream(input, sectionLength);
                    section.CopyTo(writer.BaseStream);
                }
                return;
            }
#endif
            writer.Write(Data);
        }

        internal int SlotCount(MethodDefinition method) => slots[method];
        internal void ReserveInlineSlots(MethodDefinition caller, MethodDefinition callee, int start) =>
            slots[caller] = Math.Max(slots[caller], checked(start + slots[callee]));
        internal List<RegisterVMSymbol> Begin(MethodDefinition method)
        {
            var list = new List<RegisterVMSymbol>();
            sources.Add(method, list);
            slots.Add(method, method.Parameters.Count + (method.HasThis ? 1 : 0) + method.Body.Variables.Count);
            return list;
        }

        static void Put(BinaryWriter w, int value)
        {
            if (value < 0) throw new InvalidDataException();
            while (value >= 128) { w.Write((byte)((value & 127) | 128)); value >>= 7; }
            w.Write((byte)value);
        }

        static int Get(BinaryReader r)
        {
            int value = 0;
            for (int shift = 0; ; shift += 7)
            {
                int b = r.ReadByte();
                if (shift == 28 && b > 7 || shift > 0 && b == 0) throw new InvalidDataException();
                value |= (b & 127) << shift;
                if (b < 128) return value;
            }
        }

        static int Delta(int n) => (n << 1) ^ (n >> 31);
        static int Signed(int n) => (n >> 1) ^ -(n & 1);

        internal void Encode(PrecompiledAssembly assembly)
        {
            var methods = assembly.Types.SelectMany(t => t.Methods).Select(m => m.Definition).ToArray();
            var names = new Dictionary<string, int>(StringComparer.Ordinal);
            int Name(string s)
            {
                if (!names.TryGetValue(s, out int i)) names.Add(s, i = names.Count);
                return i;
            }
#if ENABLE_NEO_MODE
            var sizes = new Entry[methods.Length];
            int previousEnd = 0;
#endif
            var positions = new Dictionary<Instruction, (int Method, int Point)>();
            using var records = new MemoryStream();
            using var w = new BinaryWriter(records);
            for (int id = 0; id < methods.Length; id++)
            {
                var m = methods[id];
                if (!m.HasBody) continue;
                var debug = m.DebugInformation;
                var points = debug.GetSequencePointMapping();
                Put(w, points.Count);
                int line = 0, doc = -1, previous = 0, ordinal = 0;
                var offsets = new Dictionary<int, int>();
                for (int i = 0; i < m.Body.Instructions.Count; i++)
                {
                    var ins = m.Body.Instructions[i];
                    bool exact = points.TryGetValue(ins, out var p);
                    if (exact)
                    {
                        if (assembly.Mode == 0) { Put(w, i - previous); previous = i; }
                        int file = Name(p.Document.Url);
                        Put(w, (file == doc ? 0 : (file + 1) << 1) | (p.IsHidden ? 1 : 0));
                        doc = file;
                        if (!p.IsHidden)
                        {
                            Put(w, Delta(p.StartLine - line));
                            line = p.StartLine;
                            Put(w, p.StartColumn);
                            Put(w, p.EndLine - line);
                            Put(w, Delta(p.EndColumn - p.StartColumn));
                        }
                        ordinal++;
                    }
                    // Odd anchors are breakable. The next anchor inherits the same
                    // source location for stack traces without a second stop.
                    int anchor = ordinal * 2 - (exact ? 1 : 0);
                    offsets.Add(ins.Offset, assembly.Mode == 0 ? i : anchor);
                    if (assembly.Mode != 0) positions.Add(ins, (id, anchor));
                }
                var scopes = debug.GetScopes().Where(s => s.HasVariables).ToArray();
                Put(w, scopes.Length);
                foreach (var scope in scopes)
                {
                    Put(w, offsets[scope.Start.Offset]);
                    Put(w, scope.End.IsEndOfMethod ? 0 : offsets[scope.End.Offset] + 1);
                    Put(w, scope.Variables.Count);
                    foreach (var v in scope.Variables) { Put(w, v.Index); Put(w, Name(v.Name)); }
                }
#if ENABLE_NEO_MODE
                sizes[id].SourceSize = checked((int)records.Position - previousEnd);
                previousEnd = (int)records.Position;
#endif
            }
            if (assembly.Mode != 0)
            for (int id = 0; id < methods.Length; id++)
            {
                if (!methods[id].HasBody) continue;
                var contexts = new Dictionary<(int Parent, int Call, int Method, int Base), int>();
                int Context(RegisterVMSymbol s)
                {
                    var link = s.ParentSymbol;
                    if (link == null) return 0;
                    var key = (Context(link.Value), positions[link.Value.Instruction].Point,
                        positions[s.Instruction].Method, link.BaseRegisterIndex);
                    if (!contexts.TryGetValue(key, out int n)) contexts.Add(key, n = contexts.Count + 1);
                    return n;
                }
                var runs = new List<(int Pc, int Context, int Point)>();
                var code = sources[methods[id]];
                for (int pc = 0; pc < code.Count; pc++)
                {
                    var s = code[pc];
                    if (s.Instruction == null) continue;
                    int ctx = Context(s), point = positions[s.Instruction].Point;
                    // Optimizers may discard the first IL instruction of a sequence
                    // point. Stop at its first surviving instruction in this context.
                    if (point != 0 && (point & 1) == 0) point--;
                    if (runs.Count != 0 && runs[runs.Count - 1].Context == ctx && runs[runs.Count - 1].Point == point)
                        continue;
                    runs.Add((pc, ctx, point));
                }
                Put(w, contexts.Count);
                foreach (var key in contexts.OrderBy(x => x.Value).Select(x => x.Key))
                {
                    Put(w, key.Parent); Put(w, key.Call); Put(w, key.Method); Put(w, key.Base);
                }
                Put(w, runs.Count);
                int last = 0, lastPoint = 0;
                foreach (var run in runs)
                {
                    Put(w, run.Pc - last);
                    if (contexts.Count != 0) Put(w, run.Context);
                    Put(w, Delta(run.Point - lastPoint));
                    last = run.Pc;
                    lastPoint = run.Point;
                }
#if ENABLE_NEO_MODE
                sizes[id].RegisterSize = checked((int)records.Position - previousEnd);
                previousEnd = (int)records.Position;
#endif
            }
            using var stream = new MemoryStream();
            using var header = new BinaryWriter(stream);
            Put(header, names.Count);
            foreach (var pair in names.OrderBy(x => x.Value)) header.Write(pair.Key);
#if ENABLE_NEO_MODE
            foreach (var size in sizes)
                if (size.SourceSize != 0) { Put(header, size.SourceSize); Put(header, size.RegisterSize); }
#endif
            records.WriteTo(stream);
            Data = stream.ToArray();
            sources.Clear();
            slots.Clear();
        }

        struct Entry
        {
            internal int Source, Registers;
#if ENABLE_NEO_MODE
            internal int SourceSize, RegisterSize;
#endif
        }

        Entry[] entries;
#if !ENABLE_NEO_MODE
        int[] names;
#endif
        Dictionary<int, Document> documents;

        static int Id(MethodDefinition method) => checked((int)method.MetadataToken.RID - 1);

#if ENABLE_NEO_MODE
        sealed class RecordReader : BinaryReader
        {
            readonly byte[] buffer;
            internal RecordReader(byte[] buffer, int length) : base(new MemoryStream(buffer, 0, length, false))
                => this.buffer = buffer;
            protected override void Dispose(bool disposing)
            {
                base.Dispose(disposing);
                if (disposing) System.Buffers.ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        BinaryReader Open(Entry entry, bool source)
        {
            int length = source ? entry.SourceSize : entry.RegisterSize;
            var buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(length);
            try
            {
                lock (input)
                {
                    input.Position = recordStart + (source ? entry.Source : entry.Registers);
                    for (int offset = 0; offset < length;)
                    {
                        int n = input.Read(buffer, offset, length - offset);
                        if (n == 0) throw new EndOfStreamException();
                        offset += n;
                    }
                }
                return new RecordReader(buffer, length);
            }
            catch
            {
                System.Buffers.ArrayPool<byte>.Shared.Return(buffer);
                throw;
            }
        }
#else
        BinaryReader Open(Entry entry, bool source) => Open(source ? entry.Source : entry.Registers);
        BinaryReader Open(int offset)
        {
            var stream = new MemoryStream(Data, false) { Position = offset };
            return new BinaryReader(stream);
        }

#endif
        static int Count(BinaryReader r)
        {
            int n = Get(r);
            if (n > r.BaseStream.Length - r.BaseStream.Position) throw new InvalidDataException();
            return n;
        }

        static int Index(BinaryReader r, int length)
        {
            int n = Get(r);
            if (n >= length) throw new InvalidDataException();
            return n;
        }

#if ENABLE_NEO_MODE
        string ReadName(BinaryReader reader, int id) => names[id];
#else
        string ReadName(BinaryReader reader, int id)
        {
            long position = reader.BaseStream.Position;
            reader.BaseStream.Position = names[id];
            string value = reader.ReadString();
            reader.BaseStream.Position = position;
            return value;
        }

        void BuildIndex(PrecompiledAssembly assembly)
        {
            using var r = Open(0);
            names = new int[Count(r)];
            for (int i = 0; i < names.Length; i++)
            {
                names[i] = (int)r.BaseStream.Position;
                int length = Count(r);
                r.BaseStream.Position += length;
            }
            entries = new Entry[assembly.Types.Sum(t => t.Methods.Length)];
            var bounds = new (int Anchors, int Slots)[entries.Length];
            int id = -1;
            foreach (var type in assembly.Types)
            foreach (var method in type.Methods)
            {
                id++;
                int length = method.IsRegisterVM ? method.CodeBodyRegister.Length : method.CodeBody.Length;
                if (length == 0) continue;
                entries[id].Source = (int)r.BaseStream.Position;
                bounds[id].Anchors = ReadSource(r, method, null);
                bounds[id].Slots = method.Parameters.Length + method.LocalVariables.Length + (method.IsStatic ? 0 : 1);
            }
            if (assembly.Mode != 0)
            {
                var contexts = new List<int>();
                id = -1;
                foreach (var type in assembly.Types)
                foreach (var method in type.Methods)
                {
                    id++;
                    if (entries[id].Source == 0) continue;
                    entries[id].Registers = (int)r.BaseStream.Position;
                    contexts.Clear();
                    contexts.Add(bounds[id].Anchors);
                    for (int n = Count(r); n > 0; n--)
                    {
                        int parent = Index(r, contexts.Count);
                        Index(r, contexts[parent]);
                        var callee = bounds[Index(r, entries.Length)];
                        int start = Index(r, method.RegisterCount + 1);
                        if (callee.Anchors == 0 || start + callee.Slots > method.RegisterCount) throw new InvalidDataException();
                        contexts.Add(callee.Anchors);
                    }
                    int pc = 0, point = 0;
                    int runs = Count(r);
                    for (int i = 0; i < runs; i++)
                    {
                        int delta = Get(r);
                        pc = checked(pc + delta);
                        int ctx = contexts.Count == 1 ? 0 : Index(r, contexts.Count);
                        point = checked(point + Signed(Get(r)));
                        if (pc >= method.CodeBodyRegister.Length || delta == 0 && i != 0 ||
                            (uint)point >= contexts[ctx]) throw new InvalidDataException();
                    }
                }
            }
            if (r.BaseStream.Position != Data.Length) throw new InvalidDataException();
        }

#endif
        int ReadSource(BinaryReader r, MethodMetadata method, MethodDefinition definition)
        {
            int count = Count(r);
            int anchors = method.IsRegisterVM ? checked(2 * count + 1) : method.CodeBody.Length;
            var il = definition?.Body.Instructions;
            var debug = definition?.DebugInformation;
            if (il != null)
            {
                for (int i = 0; i < anchors; i++)
                {
                    var ins = Instruction.Create(OpCodes.Nop);
                    ins.Offset = i;
                    il.Add(ins);
                }
            }
            int index = 0, line = 0, doc = -1;
            for (int i = 0; i < count; i++)
            {
                int next = method.IsRegisterVM ? i * 2 + 1 : checked(index + Get(r));
                if (next >= anchors || i > 0 && next <= index) throw new InvalidDataException();
                index = next;
                int flags = Get(r);
                if (flags > 1) doc = (flags >> 1) - 1;
                if ((uint)doc >= names.Length) throw new InvalidDataException();
                int start = 0xFEEFEE, end = start, column = 0, endColumn = 0;
                if ((flags & 1) == 0)
                {
                    start = line = checked(line + Signed(Get(r)));
                    column = Get(r);
                    end = checked(line + Get(r));
                    endColumn = checked(column + Signed(Get(r)));
                    if (line < 0 || endColumn < 0) throw new InvalidDataException();
                }
                if (debug == null) continue;
                documents ??= new Dictionary<int, Document>();
                if (!documents.TryGetValue(doc, out var file)) documents.Add(doc, file = new Document(ReadName(r, doc)));
                debug.SequencePoints.Add(new SequencePoint(il[index], file) {
                    StartLine = start, EndLine = end, StartColumn = column, EndColumn = endColumn
                });
            }
            for (int n = Count(r); n > 0; n--)
            {
                int start = Index(r, anchors), end = Index(r, anchors + 1) - 1;
                if (end >= 0 && end < start) throw new InvalidDataException();
                ScopeDebugInformation child = null;
                if (debug != null)
                {
                    debug.Scope ??= new ScopeDebugInformation(il[0], null);
                    child = new ScopeDebugInformation(il[start], end < 0 ? null : il[end]);
                    debug.Scope.Scopes.Add(child);
                }
                for (int v = Count(r); v > 0; v--)
                {
                    int slot = Index(r, method.LocalVariables.Length), name = Index(r, names.Length);
                    child?.Variables.Add(new VariableDebugInformation(definition.Body.Variables[slot], ReadName(r, name)));
                }
            }
            return anchors;
        }

        internal void EnsureSource(ILMethod method)
        {
            lock (this)
            {
                var definition = method.Definition;
                if (!definition.HasBody || definition.Body.Instructions.Count != 0) return;
                using var reader = Open(entries[Id(definition)], true);
                ReadSource(reader, method.Template.Info, definition);
#if ENABLE_NEO_MODE
                if (reader.BaseStream.Position != reader.BaseStream.Length) throw new InvalidDataException();
#endif
            }
        }

        internal bool HasInline(MethodDefinition definition)
        {
#if ENABLE_NEO_MODE
            var entry = entries[Id(definition)];
            if (entry.RegisterSize == 0) return false;
            using var reader = Open(entry, false);
            return Get(reader) != 0;
#else
            int offset = entries[Id(definition)].Registers;
            return offset != 0 && Data[offset] != 0;
#endif
        }

        internal Dictionary<int, RegisterVMSymbol> Bind(ILMethod root, int[] address)
        {
            var definition = root.Definition;
            EnsureSource(root);
            using var r = Open(entries[Id(definition)], false);
            var frames = new RegisterVMSymbol[Count(r) + 1];
            frames[0].Method = root;
            for (int i = 1; i < frames.Length; i++)
            {
                var caller = frames[Index(r, i)];
                caller.Instruction = caller.Method.Definition.Body.Instructions[Get(r)];
                var target = Definitions[Index(r, Definitions.Count)];
                frames[i].Method = (ILMethod)root.AppDomain.GetMethod(target, (CLR.TypeSystem.ILType)root.DeclearingType, root, out _);
                frames[i].Method.EnsureSource();
                int start = Get(r);
                if (start + (long)target.Parameters.Count + (target.HasThis ? 1 : 0) + target.Body.Variables.Count >
                    root.Template.Info.RegisterCount) throw new InvalidDataException();
                frames[i].ParentSymbol = new RegisterVMSymbolLink { Value = caller, BaseRegisterIndex = start };
            }
            var symbols = new Dictionary<int, RegisterVMSymbol>();
            int runs = Get(r);
            if (runs == 0) return symbols;
#if ENABLE_NEO_MODE
            int length = root.Template.Info.SymbolLength;
#else
            int length = root.Template.Info.CodeBodyRegister.Length;
#endif
            int pc = Get(r), point = 0;
            for (int i = 0; i < runs; i++)
            {
                var symbol = frames[frames.Length == 1 ? 0 : Get(r)];
                point += Signed(Get(r));
                int end = i + 1 < runs ? pc + Get(r) : length;
                if (pc < 0 || end <= pc || end > length || (uint)point >= symbol.Method.Definition.Body.Instructions.Count)
                    throw new InvalidDataException();
                int first = address == null ? pc : address[pc];
                int last = address == null ? end : address[end];
                for (int j = first; j < last; j++)
                {
                    int anchor = j == first ? point : point + (point & 1);
                    symbol.Instruction = symbol.Method.Definition.Body.Instructions[anchor];
                    symbols.Add(j, symbol);
                }
                pc = end;
            }
#if ENABLE_NEO_MODE
            if (r.BaseStream.Position != r.BaseStream.Length) throw new InvalidDataException();
#endif
            return symbols;
        }
    }
}
