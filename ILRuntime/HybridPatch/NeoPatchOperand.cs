using System.IO;
using System.Runtime.CompilerServices;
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
        internal static readonly ConditionalWeakTable<MethodDefinition, NeoPatchBody> Bodies =
            new ConditionalWeakTable<MethodDefinition, NeoPatchBody>();
        internal MethodPatchInfo Info;
        internal object[] Bindings;
        internal TypeReference[] Constraints;
        internal TypeReference[] CatchTypes;
        internal EmbeddedSymbols.MethodMap Symbols;
    }
}
