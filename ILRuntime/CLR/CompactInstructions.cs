#if ILRUNTIME_HARDENED
using RegisterCode = System.Int32;
#else
using RegisterCode = ILRuntime.Runtime.Intepreter.OpCodes.OpCodeREnum;
#endif
using System.IO;
using System.Runtime.CompilerServices;
using ILRuntime.Runtime.Intepreter.OpCodes;

namespace ILRuntime
{
    // One 16-bit header: low ten bits are the opcode, high six indicate
    // nonzero operands in wire order. Zero is implicit for an absent operand.
    // Register3/4 cover the same four bytes as Operand; OperandLong covers
    // Operand2/3. Encode these as raw signed integers, including floating bits.
    internal static class CompactInstructions
    {
        const int CodeMask = 0x3ff;

        static int Header(int opcode)
        {
            if ((uint)opcode > CodeMask)
#if DEBUG
                throw new InvalidDataException("ILRN opcode exceeds ten bits");
#else
                throw new InvalidDataException();
#endif
            return opcode;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static int Flag(long value, int slot) => value == 0 ? 0 : 1 << (10 + slot);

        // ZigZag maps small signed values (including the -1 register sentinel)
        // to a single byte. Preserve all 64 bits for long and double constants.
        static void WriteValue(BinaryWriter writer, long value)
        {
            if (value == 0) return;
            ulong bits = unchecked((ulong)((value << 1) ^ (value >> 63)));
            while (bits >= 128)
            {
                writer.Write((byte)((bits & 127) | 128));
                bits >>= 7;
            }
            writer.Write((byte)bits);
        }

        static long ReadValue(BinaryReader reader, int header, int slot)
        {
            if ((header & (1 << (10 + slot))) == 0) return 0;
            ulong bits = 0;
            for (int shift = 0; ; shift += 7)
            {
                byte part = reader.ReadByte();
                if (part == 0 || (shift == 63 && part != 1))
#if DEBUG
                    throw new InvalidDataException("Invalid ILRN operand");
#else
                    throw new InvalidDataException();
#endif
                bits |= (ulong)(part & 127) << shift;
                if (part < 128) return (long)(bits >> 1) ^ -(long)(bits & 1);
            }
        }

        internal static void Write(BinaryWriter writer, OpCode op)
        {
            writer.Write((ushort)(Header((int)op.Code) | Flag(op.TokenInteger, 0) | Flag(op.TokenLong, 1)));
            WriteValue(writer, op.TokenInteger);
            WriteValue(writer, op.TokenLong);
        }

        internal static OpCode ReadStack(BinaryReader reader)
        {
            int header = reader.ReadUInt16();
            if ((header & 0xf000) != 0)
#if DEBUG
                throw new InvalidDataException("Invalid ILRN stack operand mask");
#else
                throw new InvalidDataException();
#endif
            return new OpCode {
                Code = (OpCodeEnum)(header & CodeMask),
                TokenInteger = checked((int)ReadValue(reader, header, 0)),
                TokenLong = ReadValue(reader, header, 1)
            };
        }

        internal static void Write(BinaryWriter writer, OpCodeR op, int[] opcodeIds)
        {
            int code = (int)op.Code;
            if (opcodeIds != null) code = opcodeIds[code];
            writer.Write((ushort)(Header(code) | Flag(op.Register1, 0) | Flag(op.Register2, 1) |
                Flag(op.Register3, 2) | Flag(op.Register4, 3) | Flag(op.OperandLong, 4) | Flag(op.Operand4, 5)));
            WriteValue(writer, op.Register1);
            WriteValue(writer, op.Register2);
            WriteValue(writer, op.Register3);
            WriteValue(writer, op.Register4);
            WriteValue(writer, op.OperandLong);
            WriteValue(writer, op.Operand4);
        }

        internal static OpCodeR ReadRegister(BinaryReader reader)
        {
            int header = reader.ReadUInt16();
            return new OpCodeR {
                Code = (RegisterCode)(header & CodeMask),
                Register1 = checked((short)ReadValue(reader, header, 0)),
                Register2 = checked((short)ReadValue(reader, header, 1)),
                Register3 = checked((short)ReadValue(reader, header, 2)),
                Register4 = checked((short)ReadValue(reader, header, 3)),
                OperandLong = ReadValue(reader, header, 4),
                Operand4 = checked((int)ReadValue(reader, header, 5))
            };
        }
    }
}
