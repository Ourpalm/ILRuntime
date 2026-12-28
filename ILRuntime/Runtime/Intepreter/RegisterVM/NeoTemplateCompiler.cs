using System;
using System.Collections.Generic;
using ILRuntime.Hybrid;
using ILRuntime.Mono.Cecil;
using ILRuntime.Mono.Cecil.Cil;
using ILRuntime.Runtime.Intepreter.OpCodes;

namespace ILRuntime.Runtime.Intepreter.RegisterVM
{
    partial struct JITCompiler
    {
        // Only the producer walks CIL. All targets below are instruction indices,
        // including the exclusive ends of protected regions.
        internal static void CompileTemplate(ref MethodPatchInfo info, List<int[]> switches)
        {
            var definition = info.Definition;
            var compiler = new JITCompiler { def = definition,
                hasReturn = definition.ReturnType.MetadataType != MetadataType.Void };
            var body = definition.Body;
            var blocks = CodeBasicBlock.BuildBasicBlocks(body, out compiler.entryMapping, template: true);
            short locals = checked((short)(definition.Parameters.Count + (definition.HasThis ? 1 : 0)));
            short bottom = checked((short)(locals + body.Variables.Count));
            short count = bottom;
            var code = new List<OpCodeR>();
            var fixes = new List<NeoPatchOperand>();
            int[] address = new int[body.Instructions.Count + 1];
            void Emit(OpCodeR op, NeoPatchOperand fix = default)
            {
                if (op.Code == OpCodeREnum.Nop) return;
                code.Add(op);
                fixes.Add(fix);
            }
            for (short i = locals; i < bottom; i++)
            {
                // A managed pointer is assigned by the first address-producing instruction.
                // Initobj would write through an uninitialized address.
                var local = body.Variables[i - locals].VariableType;
                if (local is PinnedType pinned) local = pinned.ElementType;
                if (local.IsByReference) continue;
                Emit(new OpCodeR { Code = OpCodeREnum.Initobj, Register1 = i, Operand2 = 1 },
                    new NeoPatchOperand { Kind = NeoRelocation.Local, Index = i - locals });
            }

            var ranges = new Dictionary<CodeBasicBlock, (int Start, int End, short Input)>();
            int pc = 0;
            foreach (var block in blocks)
            {
                if (block.Instructions.Count == 0) continue;
                short top = bottom;
                foreach (var predecessor in block.PreviousBlocks)
                    if (predecessor.EndRegister >= 0) { top = predecessor.EndRegister; break; }
                int first = code.Count;
                short input = top;
                address[pc] = first;
                if (compiler.IsCatchHandler(block, body))
                {
                    int clause = Array.FindIndex(info.ExceptionHandlers, e => e.HandlerStart == pc || e.FilterStart == pc);
                    Emit(new OpCodeR { Code = OpCodeREnum.EnterCatch, Register1 = bottom, Operand = clause },
                        new NeoPatchOperand { Kind = NeoRelocation.Catch, Index = clause });
                    top = checked((short)(bottom + 1));
                    count = Math.Max(count, top);
                }
                foreach (var ins in block.Instructions)
                {
                    if (ins != block.Instructions[0]) address[pc] = code.Count;
                    var fix = info.Relocations[pc];
                    var op = info.CodeBodyRegister[pc++];
                    switch (fix.Kind)
                    {
                        case NeoRelocation.Registers:
                            if (ins.OpCode.Code == Code.Readonly) break;
                            int start = block.FinalInstructions.Count;
                            compiler.Translate(block, ins, locals, ref top);
                            for (int i = start; i < block.FinalInstructions.Count; i++)
                                Emit(block.FinalInstructions[i]);
                            break;
                        case NeoRelocation.Branch:
                            if (ins.OpCode.Code == Code.Leave || ins.OpCode.Code == Code.Leave_S) top = bottom;
                            else if (ins.OpCode.StackBehaviourPop == StackBehaviour.Popi) op.Register1 = --top;
                            else if (ins.OpCode.StackBehaviourPop != StackBehaviour.Pop0)
                            {
                                op.Register2 = --top;
                                op.Register1 = --top;
                            }
                            op.Operand = fix.Index;
                            Emit(op, fix);
                            break;
                        case NeoRelocation.Type when ins.OpCode.Code == Code.Constrained:
                            if (ins.Next.OpCode.Code != Code.Callvirt) throw new InvalidProgramException(ins.ToString());
                            break;
                        case NeoRelocation.Switch:
                            op.Register1 = --top;
                            op.Operand = fix.Index;
                            Emit(op, fix);
                            break;
                        case NeoRelocation.Constructor:
                            top -= checked((short)fix.Index);
                            break;
                        case NeoRelocation.Method when ins.OpCode.Code == Code.Call ||
                            ins.OpCode.Code == Code.Callvirt || ins.OpCode.Code == Code.Newobj:
                            var target = (MethodReference)ins.Operand;
#if ENABLE_NEO_MODE
                            if (target.FullName == "System.Type System.Type::GetTypeFromHandle(System.RuntimeTypeHandle)" &&
                                code.Count > 0 && code[code.Count - 1].Code == OpCodeREnum.Ldtoken &&
                                fixes[fixes.Count - 1].Kind == NeoRelocation.Type)
                                break;
#endif
                            if (ins.Previous?.OpCode.Code == Code.Constrained)
                                op.Operand4 = checked(info.Relocations[pc - 2].Index + 1);
                            bool create = ins.OpCode.Code == Code.Newobj;
                            int args = target.Parameters.Count + (!create && target.HasThis ? 1 : 0);
                            top -= checked((short)args);
                            // Match AppDomain's elision of the empty base constructor on an existing receiver.
                            if (!create && target.Name == ".ctor" && target.Parameters.Count == 0 &&
                                (target.DeclaringType.FullName == "System.Object" || target.DeclaringType.FullName == "System.Attribute"))
                                break;
                            op.Register2 = op.Register3 = op.Register4 = -1;
                            int extra = Math.Max(0, args - CallRegisterParamCount);
                            for (int i = 0; i < extra; i++)
                                Emit(new OpCodeR { Code = OpCodeREnum.Push, Register1 = (short)(top + i) });
                            if (args > extra) op.Register2 = (short)(top + extra);
                            if (args > extra + 1) op.Register3 = (short)(top + extra + 1);
                            if (args > extra + 2) op.Register4 = (short)(top + extra + 2);
                            op.Register1 = create || target.ReturnType.MetadataType != MetadataType.Void ? top++ : (short)-1;
                            Emit(op, fix);
                            break;
                        default:
                            AssignTemplateRegisters(ref op, ref top);
                            Emit(op, fix);
                            break;
                    }
                    if (top < bottom) throw new InvalidProgramException(definition.FullName + " " + ins);
                    count = Math.Max(count, top);
                }
                ranges.Add(block, (first, code.Count, input));
                block.EndRegister = top;
            }
            if (pc != body.Instructions.Count) throw new InvalidProgramException(definition.FullName);
            address[pc] = code.Count;
            for (int i = 0; i < fixes.Count; i++)
            {
                var fix = fixes[i];
                if (fix.Kind == NeoRelocation.Branch)
                {
                    var op = code[i];
                    op.Operand = address[fix.Index];
                    code[i] = op;
                    fixes[i] = default;
                }
                if (fix.Kind == NeoRelocation.Switch)
                {
                    var targets = switches[fix.Index];
                    for (int j = 0; j < targets.Length; j++) targets[j] = address[targets[j]];
                }
            }
            for (int i = 0; i < info.ExceptionHandlers.Length; i++)
            {
                ref var e = ref info.ExceptionHandlers[i];
                e.TryStart = address[e.TryStart];
                e.TryEnd = address[e.TryEnd];
                e.HandlerStart = address[e.HandlerStart];
                e.HandlerEnd = address[e.HandlerEnd];
                if (e.FilterStart >= 0) e.FilterStart = address[e.FilterStart];
            }
            info.RegisterCount = Optimizer.AllocateTemplateSlots(blocks, ranges, code, bottom, count, compiler.hasReturn);
            info.CodeBodyRegister = code.ToArray();
            info.Relocations = fixes.ToArray();
        }

        static void AssignTemplateRegisters(ref OpCodeR op, ref short top)
        {
            switch (op.Code)
            {
                case OpCodeREnum.Ldsfld: case OpCodeREnum.Ldsflda: case OpCodeREnum.Ldstr:
                case OpCodeREnum.Ldftn: case OpCodeREnum.Ldtoken: case OpCodeREnum.Sizeof:
                    op.Register1 = top++; break;
                case OpCodeREnum.Initobj: case OpCodeREnum.Stsfld:
                    op.Register1 = --top; break;
                case OpCodeREnum.Stfld: case OpCodeREnum.Stobj: case OpCodeREnum.Cpobj:
                    op.Register2 = --top; op.Register1 = --top; break;
                case OpCodeREnum.Ldelem_Any: case OpCodeREnum.Ldelema:
                    op.Register3 = --top; op.Register1 = op.Register2 = (short)(top - 1); break;
                case OpCodeREnum.Stelem_Any:
                    op.Register3 = --top; op.Register2 = --top; op.Register1 = --top; break;
                case OpCodeREnum.Ldfld: case OpCodeREnum.Ldflda: case OpCodeREnum.Ldobj:
                case OpCodeREnum.Box: case OpCodeREnum.Unbox: case OpCodeREnum.Unbox_Any:
                case OpCodeREnum.Isinst: case OpCodeREnum.Castclass: case OpCodeREnum.Newarr:
                case OpCodeREnum.Ldvirtftn:
                    op.Register1 = op.Register2 = (short)(top - 1); break;
                case OpCodeREnum.Constrained: break;
                default: throw new NotSupportedException(op.Code.ToString());
            }
        }
    }
}
