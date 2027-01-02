#if ENABLE_NEO_MODE
using System;
using System.IO;
using System.Collections.Generic;
using ILRuntime.CLR.TypeSystem;
using ILRuntime.Runtime.Intepreter.RegisterVM;

namespace ILRuntime.Metadata
{
    // The compiler may emit symbols even when built in Release. Keep this
    // transient information out of the Release interpreter's frames and maps.
    internal sealed class OfflineFrame
    {
        internal bool UsesNativeWidth;
        internal int Outgoing;
        internal readonly List<(short[] Sources, StackSlotInfo[] Destinations)> Calls;
        internal readonly List<(int Instruction, int Local, int Register)> Moves;

        internal OfflineFrame(bool symbols)
        {
            if (symbols)
            {
                Calls = new List<(short[], StackSlotInfo[])>();
                Moves = new List<(int, int, int)>();
            }
        }

        internal void RemoveInstruction(int pc)
        {
            if (Moves == null) return;
            for (int i = 0; i < Moves.Count; i++)
            {
                var m = Moves[i];
                if (m.Instruction > pc) Moves[i] = (m.Instruction - 1, m.Local, m.Register);
            }
        }
    }

    // Encode while the compiler still owns its type table. Opcodes are written
    // separately because the target's opcode map is selected at image emission.
    internal sealed class FrameWriter : BinaryWriter
    {
        readonly Func<IType, int> index;
        FrameWriter(Stream stream, Func<IType, int> index) : base(stream) => this.index = index;

        void Signed(int n) => Write7BitEncodedInt(unchecked((n << 1) ^ (n >> 31)));
        void TypeId(IType type) => Write7BitEncodedInt(type == null ? 0 : checked(index(type) + 1));
        void Items<T>(T[] items, Action<T> write)
        {
            Write7BitEncodedInt(items == null ? 0 : checked(items.Length + 1));
            if (items != null) foreach (var item in items) write(item);
        }
        void Slot(StackSlotInfo s)
        {
            Signed(s.Offset);
            Signed(s.RefOffset);
            Write7BitEncodedInt(s.Size);
            Write7BitEncodedInt(s.RefCount);
            Write(s.IsRef);
        }
        void Indices(ushort[] values) => Items(values, n => Write7BitEncodedInt(n));

        void Map(NeoCallParamMap m)
        {
            var d = m.DelegateLayout;
            Write((byte)((m.TemporaryResult ? 1 : 0) | (m.ForwardResult ? 2 : 0) |
                (d != null ? 4 : 0) | (m.NewobjLayout != null ? 8 : 0) |
                (m.RedirectReceiverScratch.Size != 0 ? 16 : 0)));
            Items(m.InterfaceSources, Slot);
            Indices(m.PrimitiveSrc);
            Indices(m.PrimitiveDst);
            Indices(m.PrimitiveSize);
            Indices(m.RefSrc);
            Indices(m.RefDst);
            Slot(m.NewobjScratch);
            if (m.NewobjLayout != null) TypeId(m.NewobjLayout.Type);
            if (m.RedirectReceiverScratch.Size != 0) Slot(m.RedirectReceiverScratch);
            Signed(m.RedirectReceiverOffset);
            Write7BitEncodedInt(m.NewobjArgumentRefCount);
            Write7BitEncodedInt(m.ManagedArgumentCount);
            Items(m.ValueArguments, a => { TypeId(a.Layout.Type); Slot(a.Slot); Signed(a.SourceRefOffset); });
            if (d != null)
            {
                Items(d.Slots, Slot);
                Items(d.References, Write);
                Write7BitEncodedInt(d.ArgumentBytes);
                Signed(d.PackedBytes);
                Write(d.RequiresMarshalling);
                Write(d.HasErasedValues);
            }
        }

        internal static byte[] Encode(CompiledFrame f, Func<IType,int> index, OfflineFrame diagnostics, int[] addresses)
        {
            using var data = new MemoryStream();
            using var w = new FrameWriter(data, index);
            w.Write7BitEncodedInt(f.StackRegisterCount);
            w.Write7BitEncodedInt(f.TotalStructSize);
            w.Write7BitEncodedInt(f.TotalRefSize);
            w.Write7BitEncodedInt(f.ParamPrimitiveSize);
            w.Write7BitEncodedInt(f.ParamReferenceCount);
            w.Write7BitEncodedInt(f.LocalsPrimitiveSize);
            w.Write7BitEncodedInt(f.LocalsReferenceCount);
            w.Write7BitEncodedInt(f.ReturnPrimitiveSize);
            w.Write7BitEncodedInt(f.ReturnRefCount);
            w.Write7BitEncodedInt(diagnostics.Outgoing);
            w.Write(f.ReturnsByRef);
            w.TypeId(f.NeoReturnLayout?.Type);
            w.Items(f.LocalInfos, w.Slot);
            w.Items(f.ParamInfos, w.Slot);
            w.Items(f.LocalIsReference, w.Write);
            w.Items(f.LocalTypes, w.TypeId);
            w.Items(f.NeoValueLayouts, l => w.TypeId(l?.Type));
            w.Items(f.NeoCallParams, w.Map);
            w.Items(f.NeoDependencies, w.Write7BitEncodedInt);
            w.Items(f.Redirections, w.Write7BitEncodedInt);
            w.Items(f.VirtualCalls, w.Write7BitEncodedInt);
            w.Items(f.NeoExceptionHandlers, h => {
                w.Write((byte)h.HandlerType);
                w.TypeId(h.CatchType);
                w.Write7BitEncodedInt(h.TryStart);
                w.Write7BitEncodedInt(h.TryEnd);
                w.Write7BitEncodedInt(h.HandlerStart);
                w.Write7BitEncodedInt(h.HandlerEnd);
                w.Signed(h.FilterStart);
                w.Signed(h.ExceptionOffset);
                w.Signed(h.ExceptionRefOffset);
            });
            w.Write7BitEncodedInt(f.SwitchTargets.Count);
            foreach (var pair in f.SwitchTargets)
            {
                w.Signed(pair.Key);
                w.Items(pair.Value, w.Write7BitEncodedInt);
            }
            if (diagnostics.Calls != null)
            {
                w.Items(addresses, w.Write7BitEncodedInt);
                w.Items(diagnostics.Moves.ToArray(), m => {
                    w.Signed(m.Instruction); w.Signed(m.Local); w.Signed(m.Register);
                });
                foreach (var call in diagnostics.Calls)
                {
                    w.Items(call.Sources, r => w.Signed(r));
                    w.Items(call.Destinations, w.Slot);
                }
            }
            return data.ToArray();
        }
    }
}
#endif
