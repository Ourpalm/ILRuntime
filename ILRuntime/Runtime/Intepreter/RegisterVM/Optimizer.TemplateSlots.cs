#if ENABLE_NEO_MODE
using System;
using System.Collections.Generic;
using ILRuntime.Runtime.Intepreter.OpCodes;

namespace ILRuntime.Runtime.Intepreter.RegisterVM
{
    partial class Optimizer
    {
        // Each stack write gets a symbolic slot. At a control-flow join all
        // incoming definitions for one live stack position must agree on a slot.
        internal static short AllocateTemplateSlots(List<CodeBasicBlock> blocks,
            Dictionary<CodeBasicBlock, (int Start, int End, short Input)> ranges,
            List<OpCodeR> code, short bottom, short peak, bool hasReturn)
        {
            var parent = new List<short>();
            short NewSlot()
            {
                short id = checked((short)parent.Count);
                parent.Add(id);
                return id;
            }
            short Root(short id)
            {
                while (id != parent[id])
                {
                    parent[id] = parent[parent[id]];
                    id = parent[id];
                }
                return id;
            }
            for (int i = 0; i < bottom; i++) NewSlot();
            var inputs = new Dictionary<CodeBasicBlock, short[]>();
            var outputs = new Dictionary<CodeBasicBlock, short[]>();
            foreach (var block in blocks)
            {
                var range = ranges[block];
                var map = new short[peak];
                for (short i = 0; i < bottom; i++) map[i] = i;
                for (short i = bottom; i < range.Input; i++) map[i] = NewSlot();
                inputs.Add(block, (short[])map.Clone());
                for (int pc = range.Start; pc < range.End; pc++)
                {
                    var op = code[pc];
                    bool size = op.Code == OpCodeREnum.Sizeof;
                    if (size) op.Code = OpCodeREnum.Ldc_I4;
                    bool writes = GetOpcodeDestRegister(ref op, out short dest);
                    RemapTemplateSources(ref op, map, hasReturn);
                    if (writes && dest >= bottom)
                        op.Register1 = map[dest] = NewSlot();
                    if (size) op.Code = OpCodeREnum.Sizeof;
                    code[pc] = op;
                }
                outputs.Add(block, map);
            }
            foreach (var block in blocks)
            foreach (var prev in block.PreviousBlocks)
            {
                if (prev.EndRegister != ranges[block].Input)
                    throw new InvalidProgramException("Inconsistent evaluation stack height");
                for (int i = bottom; i < prev.EndRegister; i++)
                    parent[Root(inputs[block][i])] = Root(outputs[prev][i]);
            }
            var remap = new short[parent.Count];
            short count = 0;
            for (int i = 0; i < parent.Count; i++)
                if (parent[i] == i) remap[i] = checked(count++);
            for (int i = 0; i < parent.Count; i++)
                remap[i] = remap[Root((short)i)];
            if (count == parent.Count) return count;
            for (int pc = 0; pc < code.Count; pc++)
            {
                var op = code[pc];
                if (op.Code == OpCodeREnum.Sizeof) op.Register1 = remap[op.Register1];
                else
                {
                    bool writes = GetOpcodeDestRegister(ref op, out short dest);
                    RemapTemplateSources(ref op, remap, hasReturn);
                    if (writes && dest >= bottom) op.Register1 = remap[dest];
                }
                code[pc] = op;
            }
            return count;
        }

        static void RemapTemplateSources(ref OpCodeR op, short[] map, bool hasReturn)
        {
            if (!GetOpcodeSourceRegister(ref op, hasReturn, out short a, out short b, out short c)) return;
            if (a >= 0 && map[a] != a) ReplaceOpcodeSource(ref op, 0, map[a]);
            if (b >= 0 && map[b] != b) ReplaceOpcodeSource(ref op, 1, map[b]);
            if (c >= 0 && map[c] != c) ReplaceOpcodeSource(ref op, 2, map[c]);
        }
    }
}
#endif
