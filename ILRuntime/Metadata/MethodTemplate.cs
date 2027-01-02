using System.IO;
using ILRuntime.Mono.Cecil;

namespace ILRuntime.Metadata
{
    internal enum RelocationKind : byte
    {
        Registers, Method, Field, Type, String, Branch, Switch, Constructor, Local, Catch
    }

    internal struct Relocation
    {
        internal RelocationKind Kind;
        internal int Index;

        internal Relocation(BinaryReader reader)
        {
            Kind = (RelocationKind)reader.ReadByte();
            Index = reader.ReadNumber();
        }

        internal void Write(BinaryWriter writer)
        {
            writer.Write((byte)Kind);
            writer.WriteNumber(Index);
        }
    }

    internal sealed class MethodBodyData
    {
        // Patch templates arrive bound. Full assemblies publish all three arrays
        // together; instantiated methods still apply their own generic arguments.
        internal volatile ModuleBuilder Pending;
        internal MethodDefinition Owner;

        internal void EnsureBound()
        {
            var builder = Pending;
            if (builder == null) return;
            // The module also owns the mutable cache of external Cecil references.
            lock (builder)
            {
                if (Pending == null) return;
                builder.Assembly.BindReferences(this, builder);
                Owner = null;
                Pending = null;
            }
        }

#if ENABLE_NEO_MODE && DEBUG && !DISABLE_ILRUNTIME_DEBUG
        // Shared boundaries are independent of each closed method's symbol objects.
        internal int[] SymbolAddresses;
#endif
        internal MethodMetadata Info;
        internal object[] Bindings;
        internal TypeReference[] Constraints;
        internal TypeReference[] CatchTypes;
    }
}
