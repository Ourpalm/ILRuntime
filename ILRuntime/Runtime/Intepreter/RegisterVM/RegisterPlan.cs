#if ENABLE_NEO_MODE
using System;
using System.Collections.Generic;
using ILRuntime.CLR.Method;
using ILRuntime.CLR.TypeSystem;
using ILRuntime.Runtime.Intepreter.OpCodes;
using Domain = ILRuntime.Runtime.Enviorment.AppDomain;

namespace ILRuntime.Runtime.Intepreter.RegisterVM
{
    // Register identity and opcode specialization are independent of a closed
    // struct's storage. Preserve runtime tokens when replaying the register edits.
    internal sealed class RegisterPlan
    {
        [Flags]
        internal enum Axis { None = 0, Bytes = 1, References = 2, Shape = 4 }

        internal readonly struct Slot
        {
            internal readonly string Name;
            internal readonly Type Clr;
            internal readonly StackSlotInfo Fixed;
            internal readonly int Alignment;
            internal readonly Axis Changes;

            internal Slot(IType type, StackSlotInfo value, int alignment, Axis changes)
            {
                Name = type?.FullName;
                Clr = type is CLRType { IsNeoNullable: false, IsGenericInstance: false } ? type.TypeForCLR : null;
                Fixed = value;
                Alignment = alignment;
                Changes = changes;
            }

            internal IType Resolve(Domain domain)
            {
                if (Name == null) return null; // eliminated register
                if (Clr != null) return domain.GetType(Clr);
                return domain.GetType(Name) ?? throw new TypeLoadException(Name);
            }
        }

        [Flags]
        enum Edit { Code = 1, R1 = 2, R2 = 4, Operand = 8, Operand2 = 16, Operand3 = 32, Operand4 = 64 }
        readonly List<(int Pc, Edit Mask, OpCodeR Value)> edits = new List<(int, Edit, OpCodeR)>();
        internal readonly struct Offsets
        {
            internal readonly int Count;
            internal readonly ushort First, Second, Third;
            internal readonly byte Pending;

            internal Offsets(OpCodeR op, Slot[] slots)
            {
                Count = Optimizer.OffsetOperands(op.Code);
                byte pending = 0;
                ushort Encode(int n, short reg)
                {
                    ref readonly var slot = ref slots[reg];
                    if ((slot.Changes & (Axis.Bytes | Axis.Shape)) == 0)
                        return checked((ushort)slot.Fixed.Offset);
                    pending |= (byte)(1 << n);
                    return checked((ushort)reg);
                }
                First = Count >= 1 ? Encode(0, op.Register1) : (ushort)0;
                Second = Count >= 2 ? Encode(1, op.Register2) : (ushort)0;
                Third = Count >= 3 ? Encode(2, op.Register3) : (ushort)0;
                Pending = pending;
            }
        }
        internal readonly Offsets[] Operands;
        internal readonly Slot[] Slots;
        readonly int length;
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
        readonly (int Instruction, int Local, int Register)[] moves;
#endif

        // Only caller offsets can move for a fixed signature. Never retain layouts
        // containing compiler-domain types or write into a shared source array.
        internal sealed class Call
        {
            internal readonly StackSlotInfo[] Parameters;
            internal readonly int ArgumentRefs;
            internal readonly short[] Sources;
            readonly NeoCallParamMap map;
            readonly Axis changes;

            internal Call(StackSlotInfo[] parameters, int refs, short[] sources = null, NeoCallParamMap value = default, Axis axes = 0)
            {
                Parameters = parameters;
                ArgumentRefs = refs;
                Sources = sources;
                map = value;
                changes = axes;
            }

            internal NeoCallParamMap Bind(StackSlotInfo[] slots)
            {
                var result = map;
                bool bytes = (changes & Axis.Bytes) != 0 && map.PrimitiveSrc != null;
                bool refs = (changes & Axis.References) != 0 && map.RefSrc != null;
                if (!bytes && !refs) return result;
                if (bytes) result.PrimitiveSrc = new ushort[map.PrimitiveSrc.Length];
                if (refs) result.RefSrc = new ushort[map.RefSrc.Length];
                int b = 0, r = 0;
                int first = Parameters.Length - Sources.Length;
                for (int i = 0; i < Sources.Length; i++)
                {
                    var dst = Parameters[first + i];
                    var src = slots[Sources[i]];
                    if (bytes && dst.Size > 0) result.PrimitiveSrc[b++] = checked((ushort)src.Offset);
                    if (refs)
                        for (int j = 0; j < dst.RefCount; j++)
                            result.RefSrc[r++] = checked((ushort)(src.RefOffset + j));
                }
                return result;
            }
        }

        internal readonly Dictionary<int, Call> Calls = new Dictionary<int, Call>();

        static bool Variable(IType type) => !type.IsByRef && type.IsValueType && !type.IsPrimitive &&
            !type.IsEnum && (type is CLRType || type is ILType il && JITCompiler.TemplateSet.NeedsLayout(il.TypeDefinition));

        static bool FixedParameters(IMethod target, bool ctor) =>
            !target.IsDelegateInvoke &&
            // Nullable signatures require CLR validation at method initialization,
            // including the explicit rejection of ref/out and byref returns.
            !(target is CLRMethod clr && (clr.NullableBinding != null ||
                clr.ReturnType is CLRType { IsNeoNullable: true } ||
                clr.Parameters.Exists(p => p is CLRType { IsNeoNullable: true }))) &&
            !(target is ILMethod accessor && (accessor.IsEventAdd || accessor.IsEventRemove)) &&
            !(ctor && Variable(target.DeclearingType)) && !target.Parameters.Exists(Variable);

        internal void PlanParameters(int pc, IMethod target, Domain domain)
        {
            if (FixedParameters(target, false))
                Calls.Add(pc, new Call(Optimizer.GetCallParameters(target, false, null, domain, out int refs), refs));
        }

        internal void PlanCalls(in CompiledFrame frame, Domain domain)
        {
            var pushed = new List<short>();
            for (int pc = 0; pc < length; pc++)
            {
                var op = frame.CodeBody[pc];
                if (op.Code == OpCodeREnum.Push) pushed.Add(op.Register1);
                if (op.Code is not (OpCodeREnum.Call or OpCodeREnum.Callvirt or OpCodeREnum.Callvirt_IL or
                    OpCodeREnum.Callvirt_CLR or OpCodeREnum.Newobj)) continue;
                var target = domain.GetMethod(op.Operand2);
                if (target == null) continue; // ignored Object constructor
                var sources = Optimizer.CallSources(op, target, out int count);
                while (count > 0)
                {
                    sources[--count] = pushed[pushed.Count - 1];
                    pushed.RemoveAt(pushed.Count - 1);
                }
                bool ctor = op.Code == OpCodeREnum.Newobj;
                if (!FixedParameters(target, ctor)) continue;
                var parameters = Optimizer.GetCallParameters(target, ctor, null, domain, out int refs);
                Axis changes = 0;
                foreach (short src in sources) changes |= Slots[src].Changes;
                if ((changes & Axis.Shape) == 0 && !target.DeclearingType.IsInterface)
                {
                    var map = Optimizer.BuildCallMap(target, ctor, false, sources, frame.LocalInfos,
                        frame.LocalTypes, parameters, null, domain);
                    if (map.ValueArguments == null)
                    {
                        Calls.Add(pc, new Call(parameters, refs, sources, map, changes));
                        continue;
                    }
                }
                Calls.Add(pc, new Call(parameters, refs));
            }
        }

        internal readonly int[] Lower;
        readonly List<int> direct = new List<int>();

        internal static Slot[] Describe(IList<IType> types, Domain domain, StackSlotInfo[] fixedSlots = null)
        {
            int bytes = 0, refs = 0;
            var slots = new Slot[types.Count];
            Axis pending = 0;
            for (int i = 0; i < slots.Length; i++)
            {
                var type = types[i];
                if (fixedSlots == null && type == null)
                {
                    slots[i] = new Slot(null, default, 0, pending | Axis.Shape);
                    pending |= Axis.Bytes | Axis.References;
                    continue;
                }
                var value = fixedSlots != null ? fixedSlots[i] :
                    JITCompiler.AllocateNeoFrameSlot(type, ref bytes, ref refs, domain);
                if (type != null && !value.IsRef && Variable(type))
                {
                    slots[i] = new Slot(type, default, 0, pending | Axis.Shape);
                    pending |= Axis.Bytes | Axis.References;
                    continue;
                }
                int alignment = type == null || value.IsRef ? 1 : type.IsPrimitive || type.IsEnum
                    ? JITCompiler.GetNeoNaturalAlignment(type, value.Size)
                    : type is ILType valueType && valueType.IsValueType ? valueType.NeoPrimitiveAlignment : 4;
                var changes = value.IsRef ? pending & ~Axis.References : pending;
                if ((changes & Axis.Bytes) != 0) value.Offset = 0;
                if ((changes & Axis.References) != 0) value.RefOffset = 0;
                slots[i] = new Slot(type, value, alignment, changes);
            }
            return slots;
        }

        internal RegisterPlan(OpCodeR[] code, Slot[] slots, int[] work)
        {
            Slots = slots;
            length = code.Length;
            Operands = new Offsets[length];
            var lower = new List<int>();
            int next = 0;
            for (int pc = 0; pc < length; pc++)
            {
                if (work != null && next < work.Length && work[next] == pc)
                {
                    next++;
                    lower.Add(pc);
                    continue;
                }
                var op = code[pc];
                if (op.Code is OpCodeREnum.Leave or OpCodeREnum.Leave_S or OpCodeREnum.Rethrow or
                    OpCodeREnum.Endfinally or OpCodeREnum.Br or OpCodeREnum.Br_S or OpCodeREnum.PinScope or
                    OpCodeREnum.Nop or OpCodeREnum.Push) continue;
                Operands[pc] = new Offsets(op, slots);
                if (Operands[pc].Count == 0) lower.Add(pc);
                else direct.Add(pc);
            }
            Lower = lower.ToArray();
        }

        internal RegisterPlan(OpCodeR[] original, in CompiledFrame frame, Slot[] slots)
            : this(frame.CodeBody, slots, null)
        {
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
            moves = frame.DebugLocalMoves?.ToArray();
#endif
            for (int pc = 0; pc < length; pc++)
            {
                ref var a = ref original[pc];
                var b = frame.CodeBody[pc];

                Edit mask = 0;
                if (a.Code != b.Code) mask |= Edit.Code;
                if (a.Register1 != b.Register1) mask |= Edit.R1;
                if (a.Register2 != b.Register2) mask |= Edit.R2;
                if (a.Operand != b.Operand) mask |= Edit.Operand;
                if (a.Operand2 != b.Operand2) mask |= Edit.Operand2;
                if (a.Operand3 != b.Operand3) mask |= Edit.Operand3;
                if (a.Operand4 != b.Operand4) mask |= Edit.Operand4;
                if (mask != 0) edits.Add((pc, mask, b));
            }
        }

        internal void BindOffsets(OpCodeR[] body, StackSlotInfo[] slots)
        {
            foreach (int pc in direct) BindOffsets(ref body[pc], Operands[pc], slots);
        }

        static void BindOffsets(ref OpCodeR op, in Offsets offsets, StackSlotInfo[] slots)
        {
            op.DstOffset = (offsets.Pending & 1) == 0 ? offsets.First : checked((ushort)slots[offsets.First].Offset);
            if (offsets.Count >= 2)
                op.SrcOffset = (offsets.Pending & 2) == 0 ? offsets.Second : checked((ushort)slots[offsets.Second].Offset);
            if (offsets.Count >= 3)
                op.OperandOffset = (offsets.Pending & 4) == 0 ? offsets.Third : checked((ushort)slots[offsets.Third].Offset);
        }

        internal IType[] Apply(OpCodeR[] code, int bottom, Domain domain, ref CompiledFrame frame)
        {
            if (code.Length != length) throw new InvalidProgramException("Register plan instruction count changed");
            foreach (var (pc, mask, value) in edits)
            {
                ref var op = ref code[pc];
                if ((mask & Edit.Code) != 0) op.Code = value.Code;
                if ((mask & Edit.R1) != 0) op.Register1 = value.Register1;
                if ((mask & Edit.R2) != 0) op.Register2 = value.Register2;
                if ((mask & Edit.Operand) != 0) op.Operand = value.Operand;
                if ((mask & Edit.Operand2) != 0) op.Operand2 = value.Operand2;
                if ((mask & Edit.Operand3) != 0) op.Operand3 = value.Operand3;
                if ((mask & Edit.Operand4) != 0) op.Operand4 = value.Operand4;
            }
            frame.CodeBody = code;
            frame.StackRegisterCount = Slots.Length - bottom;
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
            if (moves != null) frame.DebugLocalMoves = new List<(int, int, int)>(moves);
#endif
            return Array.ConvertAll(Slots, slot => slot.Resolve(domain));
        }

        internal StackSlotInfo Allocate(int register, IType type, ref int bytes, ref int references, Domain domain)
        {
            ref readonly var slot = ref Slots[register];
            if ((slot.Changes & Axis.Shape) != 0)
                return JITCompiler.AllocateNeoFrameSlot(type, ref bytes, ref references, domain);
            var value = slot.Fixed;
            if ((slot.Changes & Axis.Bytes) != 0)
                value.Offset = JITCompiler.AlignNeoOffset(bytes, slot.Alignment);
            if ((slot.Changes & Axis.References) != 0)
                value.RefOffset = references;
            bytes = checked(value.Offset + value.Size);
            references = checked(references + value.RefCount);
            return value;
        }
    }

    partial struct JITCompiler
    {
        RegisterPlan PlanRegisters(OpCodeR[] code, short count, ref CompiledFrame frame)
        {
            short parameters = checked((short)(def.Parameters.Count + (def.HasThis ? 1 : 0)));
            short bottom = checked((short)(parameters + def.Body.Variables.Count));
            var types = SpecializeRegisters(new List<OpCodeR>(code), parameters, bottom, count, ref frame);
            // Take the JIT's slot order and ABI verbatim. Never retain a compiler-host
            // size or offset on an axis that depends on the execution host.
            AllocateLocalStackSpaces(ref frame, types, null);
            var slots = RegisterPlan.Describe(types, appdomain, frame.LocalInfos);
            var result = new RegisterPlan(code, frame, slots);
            result.PlanCalls(frame, appdomain);
            return result;
        }
    }
}
#endif
