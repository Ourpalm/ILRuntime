using System.IO;
using ILRuntime.Mono.Cecil;

namespace ILRuntime.Hybrid
{
    internal enum NeoRelocation : byte
    {
        Registers, Method, Field, Type, String, Branch, Switch, Constructor, Local, Catch
    }

    internal struct NeoPatchOperand
    {
        internal NeoRelocation Kind;
        internal int Index;

        internal NeoPatchOperand(BinaryReader reader)
        {
            Kind = (NeoRelocation)reader.ReadByte();
            Index = reader.ReadInt32();
        }

        internal void Write(BinaryWriter writer)
        {
            writer.Write((byte)Kind);
            writer.Write(Index);
        }
    }

    internal sealed class NeoPatchBody
    {
        internal MethodPatchInfo Info;
        internal object[] Bindings;
        internal TypeReference[] Constraints;
        internal TypeReference[] CatchTypes;
    }
}
