using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ILRuntime.CLR.Method;
using ILRuntime.CLR.TypeSystem;
using ILRuntime.Mono.Cecil.Cil;
using ILRuntime.Runtime.Intepreter.RegisterVM;
using ILRuntime.Runtime.Intepreter.OpCodes;

namespace ILRuntime.Runtime.Debugger
{
    sealed partial class DebuggerEvaluation
    {
        static string Canonical(string name) => Regex.Replace(name.Replace("/", ".").Replace(" ", ""), @"\x60\d+(?=<)", "");

        static string MethodName(ILMethod m) => m.Name + (m.IsGenericInstance
            ? "<" + string.Join(",", m.GenericArugmentsArray.Select(t => t.FullName)) + ">" : "");

        static string Signature(ILMethod m) => Canonical(m.DeclearingType.FullName + "." + MethodName(m) +
            "(" + string.Join(",", m.Parameters.Select(t => t.FullName)) + ")");

        ILMethod ResolveMethod(string input, bool compile)
        {
            var name = Canonical(input);
            var path = name.Split('(')[0];
            var types = service.AppDomain.LoadedTypes.Values.OfType<ILType>()
                .Where(t => path.StartsWith(Canonical(t.FullName) + ".", StringComparison.Ordinal))
                .Distinct().ToArray();
            if (types.Length == 0) throw new TypeLoadException("No loaded hotfix type for " + input);
            var type = types.GroupBy(t => Canonical(t.FullName).Length).OrderByDescending(g => g.Key).First().Single();
            if (type.HasGenericParameter && !type.IsGenericInstance)
                throw new ArgumentException("Specify a closed generic type.");
            var member = path.Substring(Canonical(type.FullName).Length + 1);
            var methods = type.InspectionMethods(compile).Distinct().ToArray();
            // Legacy InitializeMethods can run a static constructor. For a cold type
            // inspect detached Cecil descriptors without populating the runtime cache.
            if (!compile && methods.Length == 0)
                methods = type.TypeDefinition.Methods.Where(d => d.Name == member)
                    .Select(d => new ILMethod(d, d, type, service.AppDomain, 0)).ToArray();
            var candidates = methods.Where(m => Canonical(MethodName(m)) == member &&
                (!m.Definition.HasGenericParameters || m.IsGenericInstance)).ToArray();
            var matches = candidates.Where(m => path == name || Signature(m) == name).ToArray();
            if (matches.Length != 1)
                throw new ArgumentException("Expected one closed method for " + name + ". Candidates: " +
                    string.Join(", ", candidates.Select(Signature)));
            return matches[0];
        }

        object Inspect(BinaryReader r)
        {
            var command = r.ReadString();
            var input = r.ReadString();
            bool cil = r.ReadBoolean(), compile = r.ReadBoolean();
            int offset = r.ReadInt32(), limit = r.ReadInt32(), index = r.ReadInt32();
            if (offset < 0 || limit <= 0) throw new ArgumentOutOfRangeException();
#if !ENABLE_NEO_MODE
            if (command != "disasm") throw new NotSupportedException(command + " requires NEO.");
#endif
            var m = ResolveMethod(input, compile);
            if (m.Compiling) throw new InvalidOperationException("Compilation in progress.");
            if (!m.Definition.HasBody) throw new InvalidOperationException("No method body for " + input);
            bool Ready() => m.IsRegisterBodyReady || m.HasBody;
            if (!cil && !Ready() && compile) m.CompileForInspection();
            if (!cil && !Ready()) throw new InvalidOperationException("No executable body. Use --compile to compile the method.");
            var method = Signature(m);
            var f = m.DiagnosticFrame;
#if ENABLE_NEO_MODE
            var code = f.NeoExecuteBody;
            const bool neo = true;
            if (command == "frame-layout") return Layout(m, f);
            if (command == "call-map") return CallMap(m, f, index);
#else
            var code = f.CodeBody;
            const bool neo = false;
#endif
            if (command != "disasm") throw new InvalidDataException(command);
            var il = m.Definition.Body?.Instructions;
            if (cil && (il == null || il.Count == 0)) throw new InvalidOperationException("CIL unavailable.");
            string mode = cil ? "CIL" : neo ? "NEO" : code != null ? "RegisterVM" : "StackVM";
            int total = cil ? il.Count : code != null ? code.Length : m.DiagnosticStackBody.Length;
            if (offset > total) throw new ArgumentOutOfRangeException(nameof(offset));
            var points = new Dictionary<ILMethod, IDictionary<Instruction, SequencePoint>>();
            object Row(int i)
            {
                var owner = m;
                Instruction ins = null;
                if (!cil && code != null)
                {
                    if (m.RegisterVMSymbols != null && m.RegisterVMSymbols.TryGetValue(i, out var symbol))
                    {
                        owner = symbol.Method;
                        ins = symbol.Instruction;
                    }
                }
                else if (il != null && i < il.Count) ins = il[i];
                if (ins != null && !points.ContainsKey(owner))
                    points.Add(owner, owner.Definition.DebugInformation.GetSequencePointMapping());
                var point = ins == null ? null : DebugService.FindSequencePoint(ins, points[owner]);
                var source = point == null || point.IsHidden ? null : new { file = point.Document.Url, line = point.StartLine, column = point.StartColumn };
                if (cil) return new { index = i, offset = ins.Offset, opcode = ins.OpCode.Name, text = ins.ToString(), source };
                if (code == null)
                {
                    var op = m.DiagnosticStackBody[i];
                    return new { index = i, opcode = op.Code.ToString(), op.TokenInteger, op.TokenLong, cil = ins?.ToString(), source };
                }
                var reg = code[i];
                return new { index = i, opcode = reg.Code.ToString(), text = Describe(m, reg), reg.Register1,
                    reg.Register2, reg.Register3, reg.Register4, reg.Operand, reg.Operand2, reg.Operand3, reg.Operand4, source };
            }
            return new { method, mode, compiled = Ready(), total, offset,
                instructions = Enumerable.Range(offset, Math.Min(limit, total - offset)).Select(Row).ToArray() };
        }

        string Describe(ILMethod method, OpCodeR op)
        {
#if ENABLE_NEO_MODE
            // Executable opcodes use dense method indices after lowering. The JIT
            // formatter runs earlier and expects tokens instead.
            switch (op.Code)
            {
                case OpCodeREnum.Call: case OpCodeREnum.Newobj: case OpCodeREnum.Callvirt:
                case OpCodeREnum.Callvirt_IL: case OpCodeREnum.Callvirt_CLR:
                case OpCodeREnum.Call_CLR_Bound: case OpCodeREnum.Callvirt_CLR_Bound:
                case OpCodeREnum.EventAdd: case OpCodeREnum.EventRemove:
                case OpCodeREnum.Ldftn: case OpCodeREnum.Ldvirtftn:
                case OpCodeREnum.Ldtoken when op.Operand == 2:
                    var target = service.AppDomain.NeoMethods[op.Operand2];
                    return op.Code + " " + (op.Operand2 == 0 ? "<ignored>" : target is ILMethod il
                        ? Signature(il) : target.DeclearingType.FullName + "::" + target);
            }
            return op.ToString(method, true);
#else
            return op.ToString(method);
#endif
        }

#if ENABLE_NEO_MODE
        static object Slot(StackSlotInfo s) => new { offset = s.Offset, size = s.Size, refOffset = s.RefOffset,
            refCount = s.RefCount, isRef = s.IsRef };

        static object ValueLayout(NeoValueLayout v) => v == null ? null : new { type = v.Type.FullName, v.Size,
            v.Alignment, v.ReferenceCount, references = v.References?.Select(x => new { x.Slot, x.Offset, x.CopyBox }).ToArray() };

        static string Formal(IMethod m, int p) => p == 0 && m.HasThis ? m.DeclearingType.FullName :
            m.Parameters[p - (m.HasThis ? 1 : 0)].FullName;

        static object Layout(ILMethod m, CompiledFrame f)
        {
            int n = f.ParamInfos.Length;
            return new { method = Signature(m), mode = "NEO", f.TotalStructSize, f.TotalRefSize, f.ParamPrimitiveSize,
                f.ParamReferenceCount, f.LocalsPrimitiveSize, f.LocalsReferenceCount,
                result = new { type = m.ReturnType.FullName, f.ReturnPrimitiveSize, f.ReturnRefCount, f.ReturnsByRef, layout = ValueLayout(f.NeoReturnLayout) },
                slots = f.LocalInfos.Select((s,i) => new { register = i, kind = i == 0 && m.HasThis ? "this" :
                    i < n ? "parameter" : i < n + m.LocalVariableCount ? "local" : "temporary",
                    type = i < n ? Formal(m, i) : f.LocalTypes[i]?.FullName, storage = Slot(s) }).ToArray(),
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
                moves = f.DebugLocalMoves?.Select(x => new { x.Instruction, x.Local, x.Register }).ToArray(),
#endif
            };
        }

        object CallMap(ILMethod m, CompiledFrame f, int index)
        {
            if ((uint)index >= f.NeoExecuteBody.Length) throw new ArgumentOutOfRangeException(nameof(index));
            var op = f.NeoExecuteBody[index];
            switch (op.Code)
            {
                case OpCodeREnum.Call: case OpCodeREnum.Newobj: case OpCodeREnum.Callvirt:
                case OpCodeREnum.Callvirt_IL: case OpCodeREnum.Callvirt_CLR:
                case OpCodeREnum.Call_CLR_Bound: case OpCodeREnum.Callvirt_CLR_Bound: break;
                default: throw new ArgumentException("Not a mapped call instruction: " + op.Code);
            }
            if (f.NeoCallParams == null || (uint)op.Operand >= f.NeoCallParams.Length)
                throw new InvalidOperationException("Missing NEO call map.");
            var map = f.NeoCallParams[op.Operand];
            var target = service.AppDomain.NeoMethods[op.Operand2] ?? throw new MissingMethodException();
            var dl = map.DelegateLayout;
            return new { method = Signature(m), index, opcode = op.Code.ToString(), text = Describe(m, op),
                target = target.ToString(), mapIndex = op.Operand,
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
                arguments = map.SourceRegisters.Select((reg,i) =>
                {
                    int p = op.Code == OpCodeREnum.Newobj ? i + 1 : i;
                    var dst = map.Destinations[p];
                    return new { parameter = p, type = Formal(target,p), register = reg, source = Slot(f.LocalInfos[reg]),
                        destination = Slot(dst), copiedBytes = map.PrimitiveDst == null ? 0 :
                            map.PrimitiveDst.Select((d,k) => d == dst.Offset ? (int)map.PrimitiveSize[k] : 0).Sum() };
                }).ToArray(),
#endif
                primitive = map.PrimitiveSrc?.Select((src,i) => new { src, dst = map.PrimitiveDst[i], size = map.PrimitiveSize[i] }).ToArray(),
                references = map.RefSrc?.Select((src,i) => new { src, dst = map.RefDst[i], count = 1 }).ToArray(),
                values = map.ValueArguments?.Select(x => new { layout = ValueLayout(x.Layout), slot = Slot(x.Slot), x.SourceRefOffset }).ToArray(),
                interfaceSources = map.InterfaceSources?.Select(Slot).ToArray(),
                delegateLayout = dl == null ? null : new { slots = dl.Slots.Select(Slot).ToArray(), dl.References, dl.ArgumentBytes, dl.PackedBytes, dl.RequiresMarshalling },
                newobj = new { scratch = Slot(map.NewobjScratch), layout = ValueLayout(map.NewobjLayout), map.NewobjArgumentRefCount },
                redirectReceiver = Slot(map.RedirectReceiverScratch), map.RedirectReceiverOffset, map.ManagedArgumentCount,
                result = new { offset = op.Register1 < 0 ? -1 : (int)op.DstOffset, refOffset = op.Operand3, map.TemporaryResult, map.ForwardResult } };
        }
#endif
    }
}
