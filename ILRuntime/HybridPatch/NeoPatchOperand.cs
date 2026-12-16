#if ENABLE_NEO_MODE
using System.IO;
using System.Runtime.CompilerServices;
using ILRuntime.Mono.Cecil;
using ILRuntime.Mono.Cecil.Cil;
using ILRuntime.Runtime.Intepreter.OpCodes;

namespace ILRuntime.Hybrid
{
    internal enum NeoRelocation : byte
    {
        Registers, Method, Field, Type, String, Branch, Switch, Constructor
    }

    internal struct NeoPatchOperand
    {
        internal NeoRelocation Kind;
        internal Code Source;
        internal int Index;
        internal short Delta;

        internal NeoPatchOperand(BinaryReader reader)
        {
            Kind = (NeoRelocation)reader.ReadByte();
            Source = (Code)reader.ReadUInt16();
            Index = reader.ReadInt32();
            Delta = reader.ReadInt16();
        }

        internal void Write(BinaryWriter writer)
        {
            writer.Write((byte)Kind);
            writer.Write((ushort)Source);
            writer.Write(Index);
            writer.Write(Delta);
        }
    }

    internal sealed class NeoPatchBody
    {
        internal static readonly ConditionalWeakTable<MethodDefinition, NeoPatchBody> Bodies =
            new ConditionalWeakTable<MethodDefinition, NeoPatchBody>();
        internal MethodPatchInfo Info;
    }
}

namespace ILRuntime.Runtime.Intepreter.RegisterVM
{
    using ILRuntime.Hybrid;

    partial struct JITCompiler
    {
        // Temporary registers are relative to the evaluation stack top. Argument
        // and local registers are absolute. Symbolic operands bind per instantiation.
        internal static OpCodeR CompilePatchOp(MethodDefinition definition, Instruction instruction,
            ref NeoPatchOperand relocation)
        {
            var compiler = new JITCompiler { def = definition,
                hasReturn = definition.ReturnType.MetadataType != MetadataType.Void };
            var block = new CodeBasicBlock();
            short locals = checked((short)(definition.Parameters.Count + (definition.HasThis ? 1 : 0)));
            short top = -1;
            compiler.Translate(block, instruction, locals, ref top);
            relocation.Delta = (short)(top + 1);
            return block.FinalInstructions[0];
        }

        bool BindPatchOp(NeoPatchBody patch, CodeBasicBlock block, Instruction ins, ref short top)
        {
            var relocation = patch.Info.Relocations[ins.Offset];
            if (relocation.Kind == NeoRelocation.Constructor)
            {
                top -= checked((short)relocation.Index);
                block.InstructionMapping.Add(block.FinalInstructions.Count,
                    new RegisterVMSymbol { Instruction = ins, Method = method });
                block.FinalInstructions.Add(new OpCodeR { Code = OpCodeREnum.Nop });
                return true;
            }
            if (relocation.Kind != NeoRelocation.Registers) return false;
            var op = patch.Info.CodeBodyRegister[ins.Offset];
            if (op.Register1 < 0) op.Register1 += (short)(top + 1);
            if (op.Register2 < 0) op.Register2 += (short)(top + 1);
            if (op.Register3 < 0 && ins.OpCode.OperandType == OperandType.InlineNone)
                op.Register3 += (short)(top + 1);
            top += relocation.Delta;
            block.InstructionMapping.Add(block.FinalInstructions.Count,
                new RegisterVMSymbol { Instruction = ins, Method = method });
            block.FinalInstructions.Add(op);
            block.NeedLoadConstantElimination |= Optimizer.IsLoadConstant(op.Code);
            return true;
        }
    }
}
#endif
