#if ENABLE_NEO_MODE
using System;
using System.Collections.Generic;
using ILRuntime.CLR.TypeSystem;
using ILRuntime.Metadata;
using ILRuntime.Mono.Cecil;
using ILRuntime.Runtime.Intepreter.OpCodes;
using Domain = ILRuntime.Runtime.Enviorment.AppDomain;

namespace ILRuntime.Runtime.Intepreter.RegisterVM
{
    // An open definition may contain entire stretches of fixed arithmetic.
    // Analyze only immutable inputs and single-writer temporaries. At joins a reused
    // evaluation register can have different incoming types on different edges.
    internal sealed class TemplateRegisters
    {
        internal readonly struct Step
        {
            internal readonly bool Fixed;
            internal readonly RegisterPlan.Slot Result;
            internal Step(IType type)
            {
                Fixed = true;
                Result = new RegisterPlan.Slot(type, default, 0, 0);
            }
        }

        internal readonly OpCodeR[] Code;
        internal readonly Step[] Steps;
        internal readonly int[] Work;
        internal readonly int[] BranchEntries;
        internal readonly bool NeedsRename;
        readonly (int Register, RegisterPlan.Slot Type)[] fixedTypes;
        internal readonly RegisterPlan Layout;

        internal TemplateRegisters(NeoPatchBody template, Domain domain)
        {
            var info = template.Info;
            var def = info.Definition;
            Code = (OpCodeR[])info.CodeBodyRegister.Clone();
            Steps = new Step[Code.Length];
            int parameters = def.Parameters.Count + (def.HasThis ? 1 : 0);
            int bottom = parameters + def.Body.Variables.Count;
            var writes = new int[info.RegisterCount];
            foreach (ref var op in Code.AsSpan())
            {
                if (op.Code == OpCodeREnum.Initobj && op.Operand2 == 1)
                    writes[op.Register1]++;
                else if (Optimizer.GetOpcodeDestRegister(ref op, out short dest) && dest >= 0)
                    writes[dest]++;
            }
            var types = new List<IType>(new IType[info.RegisterCount]);
            void Declare(int slot, TypeReference type)
            {
                if (writes[slot] == 0 && !type.ContainsGenericParameter &&
                    (type.IsPrimitive || type.MetadataType == MetadataType.Object || type.MetadataType == MetadataType.String))
                    types[slot] = domain.GetType(type, null, null);
            }
            for (int i = 0; i < def.Parameters.Count; i++)
                Declare(i + (def.HasThis ? 1 : 0), def.Parameters[i].ParameterType);
            for (int i = 0; i < def.Body.Variables.Count; i++)
                Declare(parameters + i, def.Body.Variables[i].VariableType);
            for (int i = 0; i < writes.Length; i++)
                if (writes[i] > (i < bottom ? 0 : 1)) NeedsRename = true;

            var switches = new Dictionary<int, int[]>();
            foreach (int pc in info.Plan.Bindings)
                if (info.Relocations[pc].Kind == NeoRelocation.Switch)
                    switches.Add(Code[pc].Operand, (int[])template.Bindings[pc]);
            BranchEntries = NeedsRename ? Optimizer.FindNeoBranchEntries(Code, switches) : null;
            var required = new bool[Code.Length];
            var resolved = new List<(int, RegisterPlan.Slot)>();
            bool Known(short r) => r < 0 || types[r] != null;
            bool Renamed(short r) => r >= parameters && writes[r] > (r < bottom ? 0 : 1);
            for (int pc = 0; pc < Code.Length; pc++)
            {
                ref var op = ref Code[pc];
                if (BranchEntries != null && BranchEntries[pc] != 0)
                    required[BranchEntries[pc]] = true;
                if (info.Relocations[pc].Kind != NeoRelocation.Registers)
                {
                    required[pc] = true;
                    continue;
                }
                if (NeedsRename && (Optimizer.IsBranching(op.Code) || Optimizer.IsIntermediateBranching(op.Code)))
                    required[pc] = true;
                bool inputs = Optimizer.GetOpcodeSourceRegister(ref op, def.ReturnType.MetadataType != MetadataType.Void,
                    out short a, out short b, out short c);
                if (inputs && (Renamed(a) || Renamed(b) || Renamed(c))) required[pc] = true;
                if (inputs && (!Known(a) || !Known(b) || !Known(c)))
                {
                    // A return or an unconditional copy to the outgoing argument
                    // stack only needs the source register, never a type decision.
                    if (op.Code != OpCodeREnum.Ret && op.Code != OpCodeREnum.Push &&
                        op.Code != OpCodeREnum.Throw && op.Code != OpCodeREnum.Switch)
                        required[pc] = true;
                    continue;
                }
                bool output = Optimizer.BindSlotType(ref op, types, domain, false, out var result);
                Steps[pc] = new Step(result);
                if (!output || op.Register1 < 0) continue;
                if (op.Register1 >= bottom && writes[op.Register1] == 1 && result != null)
                {
                    types[op.Register1] = result;
                    resolved.Add((op.Register1, Steps[pc].Result));
                }
                else required[pc] = true;
            }
            fixedTypes = resolved.ToArray();
            var work = new List<int>();
            for (int pc = 0; pc < required.Length; pc++)
                if (required[pc]) work.Add(pc);
            Work = work.ToArray();
            Layout = new RegisterPlan(Code, RegisterPlan.Describe(types, domain), Work);
        }

        internal void Initialize(IType[] types, Domain domain)
        {
            foreach (var (register, type) in fixedTypes) types[register] = type.Resolve(domain);
        }

        TemplateRegisters(TemplateRegisters source, OpCodeR[] code, Step[] steps, int[] work,
            int[] entries)
        {
            Code = code;
            Steps = steps;
            Work = work;
            Layout = new RegisterPlan(code, source.Layout.Slots, work);
            fixedTypes = source.fixedTypes;
            NeedsRename = source.NeedsRename;
            BranchEntries = entries;
        }

        // Expansion changes branch predecessors as well as PCs. New conversions
        // need type binding, but previously fixed instructions retain their result.
        internal TemplateRegisters Expand(OpCodeR[] code, int[] boundaries, Dictionary<int, List<OpCodeR>> before,
            HashSet<int> omitted, Dictionary<int, int[]> switches)
        {
            var expanded = new Step[code.Length];
            var work = new SortedSet<int>();
            int next = 0;
            for (int i = 0; i < Steps.Length; i++)
            {
                bool required = next < Work.Length && Work[next] == i;
                if (required) next++;
                if (omitted != null && omitted.Contains(i)) continue;
                int start = boundaries[i];
                if (before != null && before.TryGetValue(i, out var prefix)) start += prefix.Count;
                expanded[start] = Steps[i];
                for (int pc = boundaries[i]; pc < boundaries[i + 1]; pc++)
                    if (required || pc != start) work.Add(pc);
            }
            var entries = NeedsRename ? Optimizer.FindNeoBranchEntries(code, switches) : null;
            if (entries != null)
                foreach (int entry in entries)
                    if (entry != 0) work.Add(entry);
            var pcs = new int[work.Count];
            work.CopyTo(pcs);
            var result = new TemplateRegisters(this, code, expanded, pcs, entries);
            foreach (var pair in Layout.Calls)
            {
                int pc = boundaries[pair.Key];
                if (before != null && before.TryGetValue(pair.Key, out var prefix)) pc += prefix.Count;
                result.Layout.Calls.Add(pc, pair.Value);
            }
            return result;
        }

        internal static bool Bind(ref OpCodeR op, Step step, List<IType> types, Domain domain,
            bool initializesLocal, out IType result)
        {
            if (!step.Fixed) return Optimizer.BindSlotType(ref op, types, domain, initializesLocal, out result);
            result = step.Result.Resolve(domain);
            return result != null;
        }
    }
}
#endif
