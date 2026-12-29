using System;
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
        readonly Dictionary<MethodDefinition, int> slots = new Dictionary<MethodDefinition, int>();
        internal int SlotCount(MethodDefinition method) => slots[method];
        internal void ReserveInlineSlots(MethodDefinition caller, MethodDefinition callee, int start) =>
            slots[caller] = Math.Max(slots[caller], checked(start + slots[callee]));
        readonly Dictionary<MethodDefinition, List<RegisterVMSymbol>> sources = new Dictionary<MethodDefinition, List<RegisterVMSymbol>>();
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
            }
            using var stream = new MemoryStream();
            using var header = new BinaryWriter(stream);
            Put(header, names.Count);
            foreach (var pair in names.OrderBy(x => x.Value)) header.Write(pair.Key);
            records.WriteTo(stream);
            Data = stream.ToArray();
            sources.Clear();
            slots.Clear();
        }

        internal sealed class MethodMap
        {
            internal MethodDefinition Definition;
            internal readonly List<SequencePoint> Points = new List<SequencePoint>();
            internal readonly List<(int Start, int End, List<(int Index, string Name)> Variables)> Scopes =
                new List<(int, int, List<(int, string)>)>();
            internal readonly List<(int Parent, int Call, MethodMap Method, int Base)> Contexts =
                new List<(int, int, MethodMap, int)>();
            internal readonly List<(int Pc, int Context, int Point)> Runs = new List<(int, int, int)>();
            internal int Length;
            internal int Anchors;
            internal void Attach(MethodDefinition definition)
            {
                Definition = definition;
                var body = definition.Body;
                var il = body.Instructions;
                for (int i = 0; i < Anchors; i++)
                {
                    var ins = Instruction.Create(OpCodes.Nop);
                    ins.Offset = i;
                    il.Add(ins);
                }
                var debug = definition.DebugInformation;
                foreach (var point in Points) debug.SequencePoints.Add(point);
                if (Scopes.Count == 0) return;
                debug.Scope = new ScopeDebugInformation(il[0], null);
                foreach (var scope in Scopes)
                {
                    var child = new ScopeDebugInformation(il[scope.Start], scope.End < 0 ? null : il[scope.End]);
                    foreach (var v in scope.Variables)
                        child.Variables.Add(new VariableDebugInformation(body.Variables[v.Index], v.Name));
                    debug.Scope.Scopes.Add(child);
                }
            }

            internal Dictionary<int, RegisterVMSymbol> Bind(ILMethod root)
            {
                var symbols = new Dictionary<int, RegisterVMSymbol>();
                var frames = new RegisterVMSymbol[Contexts.Count];
                frames[0].Method = root;
                for (int i = 1; i < frames.Length; i++)
                {
                    var ctx = Contexts[i];
                    var caller = frames[ctx.Parent];
                    caller.Instruction = caller.Method.Definition.Body.Instructions[ctx.Call];
                    frames[i].Method = (ILMethod)root.AppDomain.GetMethod(ctx.Method.Definition, (CLR.TypeSystem.ILType)root.DeclearingType, root, out _);
                    frames[i].ParentSymbol = new RegisterVMSymbolLink { Value = caller, BaseRegisterIndex = ctx.Base };
                }
                for (int i = 0; i < Runs.Count; i++)
                {
                    var run = Runs[i];
                    var symbol = frames[run.Context];
                    int end = i + 1 < Runs.Count ? Runs[i + 1].Pc : Length;
                    for (int pc = run.Pc; pc < end; pc++)
                    {
                        int anchor = pc == run.Pc ? run.Point : run.Point + (run.Point & 1);
                        symbol.Instruction = symbol.Method.Definition.Body.Instructions[anchor];
                        symbols.Add(pc, symbol);
                    }
                }
                return symbols;
            }
        }

        internal MethodMap[] Maps;
        internal void Decode(PrecompiledAssembly assembly)
        {
            using var r = new BinaryReader(new MemoryStream(Data, false));
            int Count()
            {
                int n = Get(r);
                if (n > Data.Length - r.BaseStream.Position) throw new InvalidDataException();
                return n;
            }
            int Index(int length)
            {
                int n = Get(r);
                if (n >= length) throw new InvalidDataException();
                return n;
            }
            var names = new string[Count()];
            for (int i = 0; i < names.Length; i++) names[i] = r.ReadString();
            var documents = new Dictionary<int, Document>();
            var methods = assembly.Types.SelectMany(t => t.Methods).ToArray();
            Maps = new MethodMap[methods.Length];
            for (int id = 0; id < methods.Length; id++)
            {
                var method = methods[id];
                int length = method.IsRegisterVM ? method.CodeBodyRegister.Length : method.CodeBody.Length;
                if (length == 0) continue;
                int count = Count();
                var map = Maps[id] = new MethodMap { Length = length, Anchors = method.IsRegisterVM ? checked(2 * count + 1) : length };
                int index = 0, line = 0, doc = -1;
                for (int i = 0; i < count; i++)
                {
                    int next = method.IsRegisterVM ? i * 2 + 1 : checked(index + Get(r));
                    if (next >= map.Anchors || i > 0 && next <= index) throw new InvalidDataException();
                    index = next;
                    int flags = Get(r);
                    if (flags > 1) doc = (flags >> 1) - 1;
                    if ((uint)doc >= names.Length) throw new InvalidDataException();
                    if (!documents.TryGetValue(doc, out var file)) documents.Add(doc, file = new Document(names[doc]));
                    var anchor = Instruction.Create(OpCodes.Nop);
                    anchor.Offset = index;
                    var point = new SequencePoint(anchor, file);
                    if ((flags & 1) != 0) point.StartLine = point.EndLine = 0xFEEFEE;
                    else
                    {
                        point.StartLine = line = checked(line + Signed(Get(r)));
                        point.StartColumn = Get(r);
                        point.EndLine = checked(line + Get(r));
                        point.EndColumn = checked(point.StartColumn + Signed(Get(r)));
                        if (line < 0 || point.EndColumn < 0) throw new InvalidDataException();
                    }
                    map.Points.Add(point);
                }
                for (int n = Count(); n > 0; n--)
                {
                    int start = Index(map.Anchors), end = Index(map.Anchors + 1) - 1;
                    if (end >= 0 && end < start) throw new InvalidDataException();
                    var locals = new List<(int, string)>();
                    for (int v = Count(); v > 0; v--)
                        locals.Add((Index(method.LocalVariables.Length), names[Index(names.Length)]));
                    map.Scopes.Add((start, end, locals));
                }
            }
            if (assembly.Mode != 0)
            for (int id = 0; id < Maps.Length; id++)
            {
                var map = Maps[id];
                if (map == null) continue;
                map.Contexts.Add((0, 0, map, 0));
                for (int n = Count(); n > 0; n--)
                {
                    int parent = Index(map.Contexts.Count);
                    int call = Index(map.Contexts[parent].Method.Anchors);
                    int target = Index(Maps.Length);
                    var callee = Maps[target] ?? throw new InvalidDataException();
                    var signature = methods[target];
                    int start = Index(methods[id].RegisterCount + 1);
                    int count = signature.Parameters.Length + signature.LocalVariables.Length + (signature.IsStatic ? 0 : 1);
                    if (start + count > methods[id].RegisterCount) throw new InvalidDataException();
                    map.Contexts.Add((parent, call, callee, start));
                }
                int pc = 0, point = 0;
                for (int n = Count(); n > 0; n--)
                {
                    int delta = Get(r);
                    pc = checked(pc + delta);
                    int ctx = map.Contexts.Count == 1 ? 0 : Index(map.Contexts.Count);
                    point = checked(point + Signed(Get(r)));
                    if (pc >= map.Length || delta == 0 && map.Runs.Count != 0 ||
                        (uint)point >= map.Contexts[ctx].Method.Anchors) throw new InvalidDataException();
                    map.Runs.Add((pc, ctx, point));
                }
            }
            if (r.BaseStream.Position != Data.Length) throw new InvalidDataException();
        }
    }
}
