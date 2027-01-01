#if ILRUNTIME_HARDENED
using RegisterCode = System.Int32;
#else
using RegisterCode = ILRuntime.Runtime.Intepreter.OpCodes.OpCodeREnum;
#endif
using System;
using System.Collections.Generic;

using ILRuntime.CLR.TypeSystem;
using ILRuntime.Runtime.Intepreter.OpCodes;

namespace ILRuntime.Runtime.Intepreter.RegisterVM
{
#if ENABLE_NEO_MODE
    // TypeCode has no native-int entries; these tags occupy values outside its range.
    internal static class NeoArrayKind
    {
        internal const int IntPtr = 100;
        internal const int UIntPtr = 101;
    }

    partial class Optimizer
    {
        // Only these entries have a single, known incoming register map. A switch
        // or a second edge makes the target a join, not a branch-local block.
        internal static int[] FindNeoBranchEntries(IList<OpCodeR> body, Dictionary<int, int[]> switches)
        {
            int[] targets = null;
            int[] sources = null;
            void Record(int source, int target)
            {
                if (target == 0 || target == body.Count) return;
                var end = body[target - 1].Code;
                if (end != OpCodeREnum.Br && end != OpCodeREnum.Br_S &&
                    end != OpCodeREnum.Ret && end != OpCodeREnum.Throw) return;
                sources ??= new int[body.Count];
                targets ??= new int[body.Count];
                if (sources[target] > 0)
                    targets[sources[target] - 1] = 0;
                if (sources[target] == 0 && source >= 0 && source < target)
                {
                    targets[source] = target;
                    sources[target] = source + 1;
                }
                else
                    sources[target] = -1;
            }

            for (int i = 0; i < body.Count; i++)
            {
                var op = body[i];
                if (IsBranching(op.Code)) Record(i, op.Operand);
                else if (IsIntermediateBranching(op.Code)) Record(i, op.Operand4);
                else if (op.Code == OpCodeREnum.Switch)
                    foreach (int target in switches[op.Operand]) Record(-1, target);
            }
            return targets;
        }

        // NEW: merged type-specialize + SSA-rename pass for Neo mode.
        //
        // Contract:
        //   body            - instruction list AFTER CleanupRegister; mutated in place
        //                     (opcodes may be specialized, register numbers may be rewritten).
        //   paramRegEnd     - end (exclusive) of the parameter/`this` region. Registers < paramRegEnd
        //                     are NEVER renamed because their slot layout is fixed by the caller ABI.
        //                     Locals and stack temporaries (index >= paramRegEnd) participate in rename;
        //                     when a write's type is slot-layout-incompatible with the register's
        //                     currently-tracked type, a new virtual register is allocated for the write
        //                     and subsequent reads.
        //   totalRegCnt     - total register count BEFORE rename (paramCnt + varCnt + StackRegisterCount).
        //   initialTypes    - length == totalRegCnt; entries for this / params / locals pre-filled by
        //                     JITCompiler.BuildInitialRegisterTypes. Stack-register slots may be null.
        //   appdomain       - used for type inference (ObjectType / IntType / GetType / GetMethod).
        //   newTotalRegCnt  - out; possibly-expanded total register count after rename.
        //
        // Returns: IType[] of length newTotalRegCnt, entry per (possibly-renamed) register.
        internal static IType[] TypeSpecializeAndRenameNeoRegisters(
            IList<OpCodeR> body,
            short paramRegEnd,
            short localRegEnd,
            int totalRegCnt,
            IType[] initialTypes,
            Enviorment.AppDomain appdomain,
            CLR.Method.ILMethod method,
            ref CompiledFrame frame,
            out int newTotalRegCnt, TemplateRegisters schedule = null)
        {
            // The DLL path visits the complete body. A definition supplies only the
            // operations that can change types, aliases or incoming branch state.
            schedule?.Initialize(initialTypes, appdomain);
            short[] renameMap = new short[totalRegCnt];
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
            bool trackInline = frame.Symbols != null && frame.Symbols.Count > 0 ||
                method.DebugSymbols?.HasInline(method.Definition) == true;
#endif
            for (int i = 0; i < totalRegCnt; i++)
                renameMap[i] = (short)i;
            List<IType> currentTypes = new List<IType>(initialTypes);
            int nextVirtualReg = totalRegCnt;
            // A forward branch can skip a block that reuses an evaluation slot
            // (e.g. receiver?.Count ?? 0). Keep the incoming values separate from
            // the last allocated destinations so both arms can write the same result.
            var branchEntries = schedule != null ? schedule.BranchEntries :
                totalRegCnt > localRegEnd ? FindNeoBranchEntries(body, frame.SwitchTargets) : null;
            Dictionary<int, short[]> incoming = null;
            short[] destinations = null;
            List<(int Target, short[] Slots)> joins = null;

            var work = schedule?.Work;
            int count = work == null ? body.Count : work.Length;
            for (int n = 0; n < count; n++)
            {
                int i = work == null ? n : work[n];
                OpCodeR op = body[i];
                if (joins != null)
                {
                    for (int j = joins.Count - 1; j >= 0; j--)
                        if (joins[j].Target <= i) joins.RemoveAt(j);
                }
                if (incoming != null && incoming.TryGetValue(i, out var entry))
                {
                    destinations ??= (short[])renameMap.Clone();
                    entry.CopyTo(renameMap, localRegEnd);
                    incoming.Remove(i);
                }

                // Both an explicit jump over the second arm (?:) and a conditional
                // jump over the right operand (??) can carry a value into a join.
                // Single-predecessor entries are restored separately below.
                int target = IsBranching(op.Code) ? op.Operand :
                    IsIntermediateBranching(op.Code) ? op.Operand4 : 0;
                if (totalRegCnt > localRegEnd && target > i + 1 && target < body.Count
                    && (branchEntries == null || branchEntries[i] == 0))
                {
                    joins ??= new List<(int, short[])>();
                    var slots = new short[totalRegCnt - localRegEnd];
                    Array.Copy(renameMap, localRegEnd, slots, 0, slots.Length);
                    joins.Add((target, slots));
                }

                if (branchEntries != null && branchEntries[i] != 0)
                {
                    incoming ??= new Dictionary<int, short[]>();
                    var slots = new short[totalRegCnt - localRegEnd];
                    Array.Copy(renameMap, localRegEnd, slots, 0, slots.Length);
                    incoming.Add(branchEntries[i], slots);
                }

                // A local first used by address (e.g. default(T)) has no preceding store.
                if ((op.Code == OpCodeREnum.Ldloca || op.Code == OpCodeREnum.Ldloca_S ||
                     op.Code == OpCodeREnum.Ldarga || op.Code == OpCodeREnum.Ldarga_S) && op.Operand != 0)
                {
                    var declared = appdomain.GetType(op.Operand);
                    short slot = renameMap[op.Register2];
                    if (currentTypes[slot] != null && !SlotLayoutCompatible(currentTypes[slot], declared))
                    {
                        slot = checked((short)nextVirtualReg++);
                        renameMap[op.Register2] = slot;
                        if (destinations != null) destinations[op.Register2] = slot;
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
                        if (op.Register2 < localRegEnd)
                            (frame.DebugLocalMoves ??= new List<(int, int, int)>()).Add((i, op.Register2, slot));
#endif
                        currentTypes.Add(declared);
                    }
                    else
                        currentTypes[slot] = declared;
                    op.Operand = 0;
                }

                // Remap source register operands. Use GetOpcodeSourceRegister so we only touch fields
                // that actually carry register indices, not opcodes like Brtrue/Brfalse where the union
                // slot aliases a branch target (op.Operand shares its low bytes with Register3).
                short s1, s2, s3;
                // JIT-inserted local initialization defines a slot, including
                // inlined locals that reuse a caller's temporary register.
                bool initializesLocal = op.Code == OpCodeREnum.Initobj && op.Operand2 == 1;
                if (!initializesLocal && GetOpcodeSourceRegister(ref op, true, out s1, out s2, out s3))
                {
                    if (s1 >= 0 && s1 < renameMap.Length)
                    {
                        short mapped = renameMap[s1];
                        if (mapped != s1)
                            ReplaceOpcodeSource(ref op, 0, mapped);
                    }
                    if (s2 >= 0 && s2 < renameMap.Length)
                    {
                        short mapped = renameMap[s2];
                        if (mapped != s2)
                            ReplaceOpcodeSource(ref op, 1, mapped);
                    }
                    if (s3 >= 0 && s3 < renameMap.Length)
                    {
                        short mapped = renameMap[s3];
                        if (mapped != s3)
                            ReplaceOpcodeSource(ref op, 2, mapped);
                    }
                }

                bool hasResult = schedule == null
                    ? BindSlotType(ref op, currentTypes, appdomain, initializesLocal, out var resultType)
                    : TemplateRegisters.Bind(ref op, schedule.Steps[i], currentTypes, appdomain, initializesLocal, out resultType);
                if (hasResult && op.Register1 >= 0)
                {
                    short dstOrig = op.Register1;
                    if (dstOrig < paramRegEnd)
                    {
                        if (resultType != null && dstOrig < currentTypes.Count)
                            currentTypes[dstOrig] = resultType;
                    }
                    else
                    {
                        short curReg = (destinations ?? renameMap)[dstOrig];
                        // Reuse the first arm's result register across nested joins.
                        // Incompatible intermediate writes still get their own layout.
                        if (dstOrig >= localRegEnd && joins != null && resultType != null)
                        {
                            foreach (var join in joins)
                            {
                                short candidate = join.Slots[dstOrig - localRegEnd];
                                var type = currentTypes[candidate];
                                if (type == null || !SlotLayoutCompatible(type, resultType)) continue;
                                curReg = candidate;
                                if (destinations != null) destinations[dstOrig] = curReg;
                                break;
                            }
                        }
                        IType existing = curReg < currentTypes.Count ? currentTypes[curReg] : null;
                        if (existing == null || SlotLayoutCompatible(existing, resultType))
                        {
                            if (resultType != null && curReg < currentTypes.Count)
                                currentTypes[curReg] = resultType;
                            op.Register1 = curReg;
                            renameMap[dstOrig] = curReg;
                        }
                        else
                        {
                            if (nextVirtualReg >= short.MaxValue)
                                throw new NotSupportedException("SSA rename: virtual register count exceeds Int16.MaxValue.");
                            short newReg = (short)nextVirtualReg++;
                            currentTypes.Add(resultType);
                            renameMap[dstOrig] = newReg;
                            if (destinations != null) destinations[dstOrig] = newReg;
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
                            // Inlined parameters and locals occupy caller temporaries.
                            if (dstOrig < localRegEnd || trackInline)
                                (frame.DebugLocalMoves ??= new List<(int, int, int)>()).Add((i, dstOrig, newReg));
#endif
                            op.Register1 = newReg;
                        }
                    }
                }

                body[i] = op;
            }

            newTotalRegCnt = currentTypes.Count;
            return currentTypes.ToArray();
        }

        // Shared by the online compiler and the preallocated ILRN frame binder.
        internal static bool BindSlotType(ref OpCodeR op, List<IType> currentTypes,
            Enviorment.AppDomain appdomain, bool initializesLocal, out IType resultType)
        {
            resultType = null;
            bool hasResult = false;

            TagNeoArrayAccess(ref op, currentTypes);

            switch (op.Code)
            {
                case OpCodeREnum.Initobj:
                    if (initializesLocal)
                    {
                        resultType = appdomain.GetType(op.Operand);
                        hasResult = true;
                    }
                    break;
                case OpCodeREnum.Ldc_I4_M1:
                case OpCodeREnum.Ldc_I4_0:
                case OpCodeREnum.Ldc_I4_1:
                case OpCodeREnum.Ldc_I4_2:
                case OpCodeREnum.Ldc_I4_3:
                case OpCodeREnum.Ldc_I4_4:
                case OpCodeREnum.Ldc_I4_5:
                case OpCodeREnum.Ldc_I4_6:
                case OpCodeREnum.Ldc_I4_7:
                case OpCodeREnum.Ldc_I4_8:
                case OpCodeREnum.Ldc_I4:
                case OpCodeREnum.Ldc_I4_S:
                    resultType = appdomain.IntType;
                    hasResult = true;
                    break;
                case OpCodeREnum.Ldc_I8:
                    resultType = appdomain.LongType;
                    hasResult = true;
                    break;
                case OpCodeREnum.Ldc_R4:
                    resultType = appdomain.FloatType;
                    hasResult = true;
                    break;
                case OpCodeREnum.Ldc_R8:
                    resultType = appdomain.DoubleType;
                    hasResult = true;
                    break;
                case OpCodeREnum.EnterCatch:
                    resultType = appdomain.GetType(op.Operand2);
                    hasResult = true;
                    break;
                case OpCodeREnum.Ldnull:
                    resultType = appdomain.ObjectType;
                    hasResult = true;
                    break;
                case OpCodeREnum.Ldstr:
                    resultType = appdomain.GetType(typeof(string));
                    hasResult = true;
                    break;
                case OpCodeREnum.Move:
                    {
                        IType srcType = GetRegisterTypeFromList(currentTypes, op.Register2);
                        resultType = srcType;
                        hasResult = true;
                    }
                    break;
                case OpCodeREnum.Neg:
                case OpCodeREnum.Not:
                    {
                        IType srcType = GetRegisterTypeFromList(currentTypes, op.Register2);
                        op.Code = GetTypedUnaryOpcode(op.Code, InferPrimTag(srcType, appdomain));
                        resultType = srcType;
                        hasResult = true;
                    }
                    break;
                case OpCodeREnum.Add:
                case OpCodeREnum.Sub:
                case OpCodeREnum.Mul:
                case OpCodeREnum.Div:
                case OpCodeREnum.Div_Un:
                case OpCodeREnum.Rem:
                case OpCodeREnum.Rem_Un:
                case OpCodeREnum.And:
                case OpCodeREnum.Or:
                case OpCodeREnum.Xor:
                case OpCodeREnum.Shl:
                case OpCodeREnum.Shr:
                case OpCodeREnum.Shr_Un:
                    {
                        IType srcType = GetRegisterTypeFromList(currentTypes, op.Register2);
                        op.Code = GetTypedBinaryOpcode(op.Code, InferPrimTag(srcType, appdomain));
                        resultType = srcType;
                        hasResult = true;
                    }
                    break;
                case OpCodeREnum.Ceq:
                case OpCodeREnum.Cgt:
                case OpCodeREnum.Cgt_Un:
                case OpCodeREnum.Clt:
                case OpCodeREnum.Clt_Un:
                    {
                        IType srcType = GetRegisterTypeFromList(currentTypes, op.Register2);
                        IType otherType = GetRegisterTypeFromList(currentTypes, op.Register3);
                        if (IsNeoReferenceType(srcType) || IsNeoReferenceType(otherType))
                        {
                            if (op.Code == OpCodeREnum.Ceq)
                                op.Code = OpCodeREnum.Ceq_Ref;
                            else if (op.Code == OpCodeREnum.Cgt_Un)
                                op.Code = OpCodeREnum.Cgt_Un_Ref;
                            else
                                throw new InvalidProgramException("Only ceq and cgt.un are valid managed-reference comparisons.");
                        }
                        else
                            op.Code = GetTypedCompareOpcode(op.Code, InferPrimTag(srcType, appdomain));
                        resultType = appdomain.IntType;
                        hasResult = true;
                    }
                    break;
                case OpCodeREnum.Ceq_Ref:
                case OpCodeREnum.Cgt_Un_Ref:
                    // Inlining runs before this pass and can import an already-specialized
                    // callee body. Preserve the opcode while still teaching SSA rename that
                    // its result is a 4-byte Boolean/int32 slot.
                    resultType = appdomain.IntType;
                    hasResult = true;
                    break;
                case OpCodeREnum.Beq:
                case OpCodeREnum.Beq_S:
                case OpCodeREnum.Bne_Un:
                case OpCodeREnum.Bne_Un_S:
                case OpCodeREnum.Blt:
                case OpCodeREnum.Blt_S:
                case OpCodeREnum.Blt_Un:
                case OpCodeREnum.Blt_Un_S:
                case OpCodeREnum.Bgt:
                case OpCodeREnum.Bgt_S:
                case OpCodeREnum.Bgt_Un:
                case OpCodeREnum.Bgt_Un_S:
                case OpCodeREnum.Ble:
                case OpCodeREnum.Ble_S:
                case OpCodeREnum.Ble_Un:
                case OpCodeREnum.Ble_Un_S:
                case OpCodeREnum.Bge:
                case OpCodeREnum.Bge_S:
                case OpCodeREnum.Bge_Un:
                case OpCodeREnum.Bge_Un_S:
                    {
                        // Register1 is a source for these branches; already remapped by the loop
                        // prologue via GetOpcodeSourceRegister/ReplaceOpcodeSource.
                        var branch = NormalizeBranchOpcode(op.Code);
                        var left = GetRegisterTypeFromList(currentTypes, op.Register1);
                        if ((branch == OpCodeREnum.Beq || branch == OpCodeREnum.Bne_Un) &&
                            (IsNeoReferenceType(left) || IsNeoReferenceType(GetRegisterTypeFromList(currentTypes, op.Register2))))
                            op.Code = branch == OpCodeREnum.Beq ? OpCodeREnum.Beq_Ref : OpCodeREnum.Bne_Un_Ref;
                        else
                            op.Code = GetTypedBranchOpcode(branch, InferPrimTag(left, appdomain));
                    }
                    break;
                case OpCodeREnum.Addi:
                case OpCodeREnum.Subi:
                case OpCodeREnum.Muli:
                case OpCodeREnum.Divi:
                case OpCodeREnum.Divi_Un:
                case OpCodeREnum.Remi:
                case OpCodeREnum.Remi_Un:
                case OpCodeREnum.Andi:
                case OpCodeREnum.Ori:
                case OpCodeREnum.Xori:
                case OpCodeREnum.Shli:
                case OpCodeREnum.Shri:
                case OpCodeREnum.Shri_Un:
                    {
                        IType srcType = GetRegisterTypeFromList(currentTypes, op.Register2);
                        op.Code = GetTypedImmediateBinaryOpcode(op.Code, InferPrimTag(srcType, appdomain));
                        resultType = srcType;
                        hasResult = true;
                    }
                    break;
                case OpCodeREnum.Ceqi:
                case OpCodeREnum.Cgti:
                case OpCodeREnum.Cgti_Un:
                case OpCodeREnum.Clti:
                case OpCodeREnum.Clti_Un:
                    {
                        IType srcType = GetRegisterTypeFromList(currentTypes, op.Register2);
                        op.Code = GetTypedImmediateCompareOpcode(op.Code, InferPrimTag(srcType, appdomain));
                        resultType = appdomain.IntType;
                        hasResult = true;
                    }
                    break;
                case OpCodeREnum.Beqi:
                case OpCodeREnum.Bnei_Un:
                case OpCodeREnum.Blti:
                case OpCodeREnum.Blti_Un:
                case OpCodeREnum.Bgti:
                case OpCodeREnum.Bgti_Un:
                case OpCodeREnum.Blei:
                case OpCodeREnum.Blei_Un:
                case OpCodeREnum.Bgei:
                case OpCodeREnum.Bgei_Un:
                    {
                        short r1 = op.Register1;
                        op.Code = GetTypedImmediateBranchOpcode(op.Code, InferPrimTag(GetRegisterTypeFromList(currentTypes, r1), appdomain));
                    }
                    break;
                case OpCodeREnum.Mul_Ovf_Un:
                    resultType = GetRegisterTypeFromList(currentTypes, op.Register2);
                    op.Operand2 = (int)InferPrimTag(resultType, appdomain);
                    op.Operand3 = (int)InferPrimTag(GetRegisterTypeFromList(currentTypes, op.Register3), appdomain);
                    hasResult = true;
                    break;
                case OpCodeREnum.Localloc:
                    op.Operand2 = (int)InferPrimTag(GetRegisterTypeFromList(currentTypes, op.Register2), appdomain);
                    resultType = appdomain.IntPtrType;
                    hasResult = true;
                    break;
                case OpCodeREnum.Conv_I:
                case OpCodeREnum.Conv_I1:
                case OpCodeREnum.Conv_I2:
                case OpCodeREnum.Conv_I4:
                case OpCodeREnum.Conv_I8:
                case OpCodeREnum.Conv_R4:
                case OpCodeREnum.Conv_R8:
                case OpCodeREnum.Conv_R_Un:
                case OpCodeREnum.Conv_U:
                case OpCodeREnum.Conv_U1:
                case OpCodeREnum.Conv_U2:
                case OpCodeREnum.Conv_U4:
                case OpCodeREnum.Conv_U8:
                    {
                        IType srcType = GetRegisterTypeFromList(currentTypes, op.Register2);
                        if ((op.Code == OpCodeREnum.Conv_U || op.Code == OpCodeREnum.Conv_I) && srcType?.IsByRef == true)
                            op.Operand2 = (int)NeoPrimitiveTypeTag.ManagedAddress;
                        else if (op.Code == OpCodeREnum.Conv_U && srcType?.TypeForCLR == typeof(string))
                            op.Operand2 = (int)NeoPrimitiveTypeTag.PinnedString;
                        else
                            op.Operand2 = (int)InferPrimTag(srcType, appdomain);
                        resultType = GetConvResultType(op.Code, appdomain);
                        hasResult = true;
                    }
                    break;
                case OpCodeREnum.Ldfld_I1:
                case OpCodeREnum.Ldfld_I2:
                case OpCodeREnum.Ldfld_I4:
                case OpCodeREnum.Ldfld_U1:
                case OpCodeREnum.Ldfld_U2:
                case OpCodeREnum.Ldfld_U4:
                case OpCodeREnum.Ldlen:
                    resultType = appdomain.IntType;
                    hasResult = true;
                    break;
                case OpCodeREnum.Ldfld_I8:
                case OpCodeREnum.Ldfld_U8:
                    resultType = op.Operand == NeoArrayKind.IntPtr ? appdomain.IntPtrType :
                        op.Operand == NeoArrayKind.UIntPtr ? appdomain.UIntPtrType : appdomain.LongType;
                    hasResult = true;
                    break;
                case OpCodeREnum.Ldfld_R4:
                    resultType = appdomain.FloatType;
                    hasResult = true;
                    break;
                case OpCodeREnum.Ldfld_R8:
                    resultType = appdomain.DoubleType;
                    hasResult = true;
                    break;
                case OpCodeREnum.Ldfld_Ref:
                    resultType = op.Operand == 0 ? appdomain.ObjectType : appdomain.GetType(op.Operand);
                    hasResult = true;
                    break;
                case OpCodeREnum.Ldind_I:
                    resultType = op.Operand4 == NeoArrayKind.UIntPtr ? appdomain.UIntPtrType : appdomain.IntPtrType;
                    hasResult = true;
                    break;
                case OpCodeREnum.Ldind_I1:
                case OpCodeREnum.Ldind_I2:
                case OpCodeREnum.Ldind_I4:
                case OpCodeREnum.Ldind_U1:
                case OpCodeREnum.Ldind_U2:
                case OpCodeREnum.Ldind_U4:
                    resultType = appdomain.IntType;
                    hasResult = true;
                    break;
                case OpCodeREnum.Ldind_I8:
                    resultType = appdomain.LongType;
                    hasResult = true;
                    break;
                case OpCodeREnum.Ldind_R4:
                    resultType = appdomain.FloatType;
                    hasResult = true;
                    break;
                case OpCodeREnum.Ldind_R8:
                    resultType = appdomain.DoubleType;
                    hasResult = true;
                    break;
                case OpCodeREnum.Ldind_Ref:
                    resultType = appdomain.ObjectType;
                    hasResult = true;
                    break;
                case OpCodeREnum.Ldfld_Value:
                    {
                        var t = appdomain.GetType(op.Operand);
                        if (t != null)
                        {
                            resultType = t;
                            hasResult = true;
                        }
                    }
                    break;
                case OpCodeREnum.Call:
                case OpCodeREnum.Callvirt:
                case OpCodeREnum.Callvirt_IL:
                case OpCodeREnum.Callvirt_CLR:
                case OpCodeREnum.Call_Redirect:
                    if (op.Register1 >= 0)
                    {
                        var callee = appdomain.GetMethod(op.Operand2);
                        if (callee != null && callee.ReturnType != null && callee.ReturnType != appdomain.VoidType)
                        {
                            resultType = callee.ReturnType;
                            hasResult = true;
                        }
                    }
                    break;
                case OpCodeREnum.Newobj:
                    {
                        var ctor = appdomain.GetMethod(op.Operand2);
                        if (ctor != null && ctor.DeclearingType != null)
                        {
                            resultType = ctor.DeclearingType;
                            hasResult = true;
                        }
                    }
                    break;
                case OpCodeREnum.Box:
                    resultType = appdomain.ObjectType;
                    hasResult = true;
                    break;
                case OpCodeREnum.Unbox:
                case OpCodeREnum.Unbox_Any:
                    {
                        var t = appdomain.GetType(op.Operand);
                        if (t != null)
                        {
                            resultType = op.Code == OpCodeREnum.Unbox && t is CLRType { IsNeoNullable: true } ? t.MakeByRefType() : t;
                            hasResult = true;
                        }
                    }
                    break;
                case OpCodeREnum.Isinst:
                case OpCodeREnum.Castclass:
                    // Both instructions produce an O (managed-reference) stack value,
                    // including `isinst` whose metadata target is a boxed value type.
                    // The target token controls the check, not the destination layout.
                    resultType = appdomain.ObjectType;
                    hasResult = true;
                    break;
                case OpCodeREnum.Ldfld:
                    {
                        var owner = (CLRType)appdomain.GetType(op.Operand3);
                        resultType = appdomain.GetType(owner.Fields[op.Operand2].FieldType);
                        hasResult = true;
                    }
                    break;
                case OpCodeREnum.Ldobj:
                case OpCodeREnum.Ldsfld:
                    {
                        var t = appdomain.GetType(op.Operand);
                        if (t != null)
                        {
                            resultType = t;
                            hasResult = true;
                        }
                    }
                    break;
                case OpCodeREnum.Ldsflda:
                    {
                        var t = appdomain.GetType(op.Operand);
                        if (t != null)
                        {
                            resultType = t.MakeByRefType();
                            hasResult = true;
                        }
                    }
                    break;
                case OpCodeREnum.Ldtoken:
                    resultType = appdomain.ObjectType;
                    hasResult = true;
                    break;
                case OpCodeREnum.Newarr:
                    resultType = appdomain.GetType(op.Operand)?.MakeArrayType(1);
                    hasResult = true;
                    break;
                case OpCodeREnum.Ldftn:
                case OpCodeREnum.Ldvirtftn:
                    resultType = appdomain.ObjectType;
                    hasResult = true;
                    break;
                case OpCodeREnum.Ldelem_I1:
                case OpCodeREnum.Ldelem_U1:
                case OpCodeREnum.Ldelem_I2:
                case OpCodeREnum.Ldelem_U2:
                case OpCodeREnum.Ldelem_I4:
                case OpCodeREnum.Ldelem_U4:
                    resultType = appdomain.IntType;
                    hasResult = true;
                    break;
                case OpCodeREnum.Ldelem_I:
                    resultType = op.Operand4 == NeoArrayKind.UIntPtr ? appdomain.UIntPtrType : appdomain.IntPtrType;
                    hasResult = true;
                    break;
                case OpCodeREnum.Ldelem_I8:
                    resultType = appdomain.LongType;
                    hasResult = true;
                    break;
                case OpCodeREnum.Ldelem_R4:
                    resultType = appdomain.FloatType;
                    hasResult = true;
                    break;
                case OpCodeREnum.Ldelem_R8:
                    resultType = appdomain.DoubleType;
                    hasResult = true;
                    break;
                case OpCodeREnum.Ldelem_Ref:
                    {
                        IType arrayType = GetRegisterTypeFromList(currentTypes, op.Register2);
                        IType elementType = arrayType != null && arrayType.IsArray ? arrayType.ElementType : null;
                        resultType = elementType != null && !elementType.IsValueType
                            ? elementType : appdomain.ObjectType;
                    }
                    hasResult = true;
                    break;
                case OpCodeREnum.Ldelem_Any:
                    {
                        var t = appdomain.GetType(op.Operand2);
                        resultType = t ?? appdomain.ObjectType;
                        hasResult = true;
                    }
                    break;
                case OpCodeREnum.Ldloca:
                case OpCodeREnum.Ldloca_S:
                case OpCodeREnum.Ldarga:
                case OpCodeREnum.Ldarga_S:
                    {
                        IType srcType = GetRegisterTypeFromList(currentTypes, op.Register2);
                        resultType = srcType.MakeByRefType();
                        hasResult = true;
                    }
                    break;
                case OpCodeREnum.Ldelema:
                    resultType = appdomain.GetType(op.Operand2)?.MakeByRefType();
                    hasResult = true;
                    break;
                case OpCodeREnum.Ldflda:
                    {
                        var t = appdomain.GetType(op.Operand);
                        if (t != null)
                        {
                            resultType = GetRegisterTypeFromList(currentTypes, op.Register2) == appdomain.IntPtrType
                                ? appdomain.IntPtrType : t.MakeByRefType();
                            hasResult = true;
                        }
                    }
                    break;
                case OpCodeREnum.Dup:
                    resultType = GetRegisterTypeFromList(currentTypes, op.Register2);
                    hasResult = true;
                    break;
            }

            return hasResult;
        }

        // Tag CLR array storage for the existing typed element opcodes. Indirect
        // accesses keep the kind because the receiver may be a frame slot or field.
        static void TagNeoArrayAccess(ref OpCodeR op, List<IType> currentTypes)
        {
            IType container;
            switch (op.Code)
            {
                case OpCodeREnum.Ldelem_I1:
                case OpCodeREnum.Ldelem_U1:
                case OpCodeREnum.Ldelem_I2:
                case OpCodeREnum.Ldelem_U2:
                case OpCodeREnum.Ldelem_I4:
                case OpCodeREnum.Ldelem_U4:
                case OpCodeREnum.Ldelem_I8:
                case OpCodeREnum.Ldelem_I:
                case OpCodeREnum.Ldelem_R4:
                case OpCodeREnum.Ldelem_R8:
                case OpCodeREnum.Ldelem_Any:
                case OpCodeREnum.Ldelem_Ref:
                case OpCodeREnum.Ldelema:
                    container = GetRegisterTypeFromList(currentTypes, op.Register2);
                    op.Operand4 = container != null && container.IsArray
                        ? GetNeoArrayPrimitiveKind(container.ElementType) : 0;
                    if (op.Code == OpCodeREnum.Ldelem_Any)
                    {
                        if (container != null && container.IsArray &&
                            container.ElementType != null && !container.ElementType.IsValueType)
                            op.Code = OpCodeREnum.Ldelem_Ref;
                        else
                            op.Code = SpecializeNeoArrayLoad(op.Operand4);
                    }
                    return;
                case OpCodeREnum.Stelem_I:
                case OpCodeREnum.Stelem_I1:
                case OpCodeREnum.Stelem_I2:
                case OpCodeREnum.Stelem_I4:
                case OpCodeREnum.Stelem_I8:
                case OpCodeREnum.Stelem_R4:
                case OpCodeREnum.Stelem_R8:
                case OpCodeREnum.Stelem_Any:
                case OpCodeREnum.Stelem_Ref:
                    container = GetRegisterTypeFromList(currentTypes, op.Register1);
                    op.Operand4 = container != null && container.IsArray
                        ? GetNeoArrayPrimitiveKind(container.ElementType) : 0;
                    if (op.Code == OpCodeREnum.Stelem_Any)
                    {
                        if (container != null && container.IsArray &&
                            container.ElementType != null && !container.ElementType.IsValueType)
                            op.Code = OpCodeREnum.Stelem_Ref;
                        else
                            op.Code = SpecializeNeoArrayStore(op.Operand4);
                    }
                    return;
                case OpCodeREnum.Ldind_I:
                case OpCodeREnum.Ldind_I1:
                case OpCodeREnum.Ldind_U1:
                case OpCodeREnum.Ldind_I2:
                case OpCodeREnum.Ldind_U2:
                case OpCodeREnum.Ldind_I4:
                case OpCodeREnum.Ldind_U4:
                case OpCodeREnum.Ldind_I8:
                case OpCodeREnum.Ldind_R4:
                case OpCodeREnum.Ldind_R8:
                case OpCodeREnum.Ldind_Ref:
                    container = GetRegisterTypeFromList(currentTypes, op.Register2);
                    op.Operand4 = container != null && container.IsByRef
                        ? GetNeoArrayPrimitiveKind(container.ElementType) : 0;
                    return;
                case OpCodeREnum.Stind_I:
                case OpCodeREnum.Stind_I1:
                case OpCodeREnum.Stind_I2:
                case OpCodeREnum.Stind_I4:
                case OpCodeREnum.Stind_I8:
                case OpCodeREnum.Stind_R4:
                case OpCodeREnum.Stind_R8:
                case OpCodeREnum.Stind_Ref:
                    container = GetRegisterTypeFromList(currentTypes, op.Register1);
                    op.Operand4 = container != null && container.IsByRef
                        ? GetNeoArrayPrimitiveKind(container.ElementType) : 0;
                    return;
            }
        }

        // Only ldelem.any / stelem.any need a compile-time choice of an existing typed opcode.
        static RegisterCode SpecializeNeoArrayLoad(int kind)
        {
            switch (kind)
            {
                case (int)TypeCode.Boolean:
                case (int)TypeCode.Byte: return OpCodeREnum.Ldelem_U1;
                case (int)TypeCode.SByte: return OpCodeREnum.Ldelem_I1;
                case (int)TypeCode.Char:
                case (int)TypeCode.UInt16: return OpCodeREnum.Ldelem_U2;
                case (int)TypeCode.Int16: return OpCodeREnum.Ldelem_I2;
                case (int)TypeCode.Int32: return OpCodeREnum.Ldelem_I4;
                case (int)TypeCode.UInt32: return OpCodeREnum.Ldelem_U4;
                case (int)TypeCode.Int64:
                case (int)TypeCode.UInt64: return OpCodeREnum.Ldelem_I8;
                case (int)TypeCode.Single: return OpCodeREnum.Ldelem_R4;
                case (int)TypeCode.Double: return OpCodeREnum.Ldelem_R8;
                case NeoArrayKind.IntPtr:
                case NeoArrayKind.UIntPtr: return OpCodeREnum.Ldelem_I;
                default: return OpCodeREnum.Ldelem_Any;
            }
        }

        static RegisterCode SpecializeNeoArrayStore(int kind)
        {
            switch (kind)
            {
                case (int)TypeCode.Boolean:
                case (int)TypeCode.SByte:
                case (int)TypeCode.Byte: return OpCodeREnum.Stelem_I1;
                case (int)TypeCode.Char:
                case (int)TypeCode.Int16:
                case (int)TypeCode.UInt16: return OpCodeREnum.Stelem_I2;
                case (int)TypeCode.Int32:
                case (int)TypeCode.UInt32: return OpCodeREnum.Stelem_I4;
                case (int)TypeCode.Int64:
                case (int)TypeCode.UInt64: return OpCodeREnum.Stelem_I8;
                case (int)TypeCode.Single: return OpCodeREnum.Stelem_R4;
                case (int)TypeCode.Double: return OpCodeREnum.Stelem_R8;
                case NeoArrayKind.IntPtr:
                case NeoArrayKind.UIntPtr: return OpCodeREnum.Stelem_I;
                default: return OpCodeREnum.Stelem_Any;
            }
        }

        static int GetNeoArrayPrimitiveKind(IType elementType)
        {
            if (elementType == null || elementType is ILType || elementType.IsEnum)
                return 0;
            Type clr = elementType.TypeForCLR;
            if (clr == typeof(IntPtr)) return NeoArrayKind.IntPtr;
            if (clr == typeof(UIntPtr)) return NeoArrayKind.UIntPtr;
            switch (Type.GetTypeCode(clr))
            {
                case TypeCode.Boolean:
                case TypeCode.Char:
                case TypeCode.SByte:
                case TypeCode.Byte:
                case TypeCode.Int16:
                case TypeCode.UInt16:
                case TypeCode.Int32:
                case TypeCode.UInt32:
                case TypeCode.Int64:
                case TypeCode.UInt64:
                case TypeCode.Single:
                case TypeCode.Double:
                    return (int)Type.GetTypeCode(clr);
                default:
                    return 0;
            }
        }

        // A CLR delegate can expose a hotfix enum as its underlying primitive.
        // Match the storage used by JITCompiler when allocating Neo stack slots.
        static IType NeoEnumStorage(IType type)
        {
            if (!type.IsEnum) return type;
            return type is ILType il ? il.FieldTypes[0]
                : type.AppDomain.GetType(Enum.GetUnderlyingType(type.TypeForCLR));
        }

        static bool SlotLayoutCompatible(IType a, IType b)
        {
            if (a == null || b == null) return true;
            if (ReferenceEquals(a, b)) return true;
            if (a.IsByRef || b.IsByRef)
                return a.IsByRef && b.IsByRef;
            // LowerNativeAccess uses the final type of a slot for every use.
            // A later integer result must not erase an earlier native address.
            if (IsNativeInteger(a) != IsNativeInteger(b)) return false;
            a = NeoEnumStorage(a);
            b = NeoEnumStorage(b);
            int aSize, aRef, bSize, bRef;
            ClassifySlot(a, out aSize, out aRef);
            ClassifySlot(b, out bSize, out bRef);
            if (aSize != bSize || aRef != bRef) return false;
            bool aStruct = a.IsValueType && !a.IsPrimitive;
            bool bStruct = b.IsValueType && !b.IsPrimitive;
            if (aStruct || bStruct) return ReferenceEquals(a, b);
            return true;
        }

        static bool IsNativeInteger(IType type) =>
            type is CLRType clr && (clr.TypeForCLR == typeof(IntPtr) || clr.TypeForCLR == typeof(UIntPtr));

        static bool IsNeoReferenceType(IType type)
        {
            return type != null && !type.IsByRef && !type.IsValueType && !type.IsPrimitive;
        }

        static void ClassifySlot(IType t, out int size, out int refCount)
        {
            if (t.IsByRef)
            {
                size = 8;
                refCount = 0;
                return;
            }
            if (t.IsPrimitive)
            {
                var clr = t.TypeForCLR;
                if (clr == typeof(long) || clr == typeof(ulong) || clr == typeof(double))
                {
                    size = 8;
                    refCount = 0;
                    return;
                }
                if (clr == typeof(IntPtr) || clr == typeof(UIntPtr))
                {
                    size = 8;
                    refCount = 0;
                    return;
                }
                size = 4;
                refCount = 0;
                return;
            }
            if (t.IsValueType && t is ILType il)
            {
                size = il.TotalPrimitiveSize;
                refCount = il.TotalReferenceCount;
                return;
            }
            if (t.IsValueType && t is CLRType inlineClr &&
                inlineClr.StructStorage == StructStorage.Inline)
            {
                size = inlineClr.TotalPrimitiveSize;
                refCount = inlineClr.TotalReferenceCount;
                return;
            }
            size = 4;
            refCount = 1;
        }

        static IType GetRegisterType(IType[] registerTypes, short reg)
        {
            if (reg >= 0 && reg < registerTypes.Length)
                return registerTypes[reg];
            return null;
        }

        static void SetRegisterType(IType[] registerTypes, short reg, IType type)
        {
            if (reg >= 0 && reg < registerTypes.Length)
                registerTypes[reg] = type;
        }

        static IType GetRegisterTypeFromList(List<IType> types, short reg)
        {
            if (reg >= 0 && reg < types.Count)
                return types[reg];
            return null;
        }

        static IType GetConvResultType(RegisterCode code, Enviorment.AppDomain appdomain)
        {
            switch (code)
            {
                case OpCodeREnum.Conv_I8:
                    return appdomain.LongType;
                case OpCodeREnum.Conv_U8:
                    return appdomain.ULongType;
                case OpCodeREnum.Conv_R4:
                    return appdomain.FloatType;
                case OpCodeREnum.Conv_R8:
                case OpCodeREnum.Conv_R_Un:
                    return appdomain.DoubleType;
                case OpCodeREnum.Conv_I:
                case OpCodeREnum.Conv_U:
                    return appdomain.IntPtrType;
                case OpCodeREnum.Conv_U4:
                    return appdomain.UIntType;
                default:
                    return appdomain.IntType;
            }
        }

        internal static NeoPrimitiveTypeTag InferPrimTag(IType t, Enviorment.AppDomain appdomain)
        {
            if (t == null)
                return NeoPrimitiveTypeTag.I4;

            var clr = NeoEnumStorage(t).TypeForCLR;
            if (clr == typeof(bool) || clr == typeof(byte) || clr == typeof(sbyte)
                || clr == typeof(short) || clr == typeof(ushort) || clr == typeof(char)
                || clr == typeof(int))
                return NeoPrimitiveTypeTag.I4;
            if (clr == typeof(uint))
                return NeoPrimitiveTypeTag.U4;
            if (clr == typeof(long))
                return NeoPrimitiveTypeTag.I8;
            if (clr == typeof(ulong))
                return NeoPrimitiveTypeTag.U8;
            if (clr == typeof(float))
                return NeoPrimitiveTypeTag.R4;
            if (clr == typeof(double))
                return NeoPrimitiveTypeTag.R8;
            if (clr == typeof(UIntPtr))
                return IntPtr.Size == 8 ? NeoPrimitiveTypeTag.U8 : NeoPrimitiveTypeTag.U4;
            if (clr == typeof(IntPtr))
                return IntPtr.Size == 8 ? NeoPrimitiveTypeTag.I8 : NeoPrimitiveTypeTag.I4;

            return NeoPrimitiveTypeTag.I4;
        }

        static RegisterCode NormalizeBranchOpcode(RegisterCode code)
        {
            switch (code)
            {
                case OpCodeREnum.Beq_S:
                    return OpCodeREnum.Beq;
                case OpCodeREnum.Bne_Un_S:
                    return OpCodeREnum.Bne_Un;
                case OpCodeREnum.Blt_S:
                    return OpCodeREnum.Blt;
                case OpCodeREnum.Blt_Un_S:
                    return OpCodeREnum.Blt_Un;
                case OpCodeREnum.Bgt_S:
                    return OpCodeREnum.Bgt;
                case OpCodeREnum.Bgt_Un_S:
                    return OpCodeREnum.Bgt_Un;
                case OpCodeREnum.Ble_S:
                    return OpCodeREnum.Ble;
                case OpCodeREnum.Ble_Un_S:
                    return OpCodeREnum.Ble_Un;
                case OpCodeREnum.Bge_S:
                    return OpCodeREnum.Bge;
                case OpCodeREnum.Bge_Un_S:
                    return OpCodeREnum.Bge_Un;
                default:
                    return code;
            }
        }

        static RegisterCode GetTypedBinaryOpcode(RegisterCode code, NeoPrimitiveTypeTag tag)
        {
            switch (tag)
            {
                case NeoPrimitiveTypeTag.I8:
                case NeoPrimitiveTypeTag.U8:
                    switch (code)
                    {
                        case OpCodeREnum.Add: return OpCodeREnum.Add_I8;
                        case OpCodeREnum.Sub: return OpCodeREnum.Sub_I8;
                        case OpCodeREnum.Mul: return OpCodeREnum.Mul_I8;
                        case OpCodeREnum.Div: return OpCodeREnum.Div_I8;
                        case OpCodeREnum.Div_Un: return OpCodeREnum.Div_Un_I8;
                        case OpCodeREnum.Rem: return OpCodeREnum.Rem_I8;
                        case OpCodeREnum.Rem_Un: return OpCodeREnum.Rem_Un_I8;
                        case OpCodeREnum.And: return OpCodeREnum.And_I8;
                        case OpCodeREnum.Or: return OpCodeREnum.Or_I8;
                        case OpCodeREnum.Xor: return OpCodeREnum.Xor_I8;
                        case OpCodeREnum.Shl: return OpCodeREnum.Shl_I8;
                        case OpCodeREnum.Shr: return OpCodeREnum.Shr_I8;
                        case OpCodeREnum.Shr_Un: return OpCodeREnum.Shr_Un_I8;
                    }
                    break;
                case NeoPrimitiveTypeTag.R4:
                    switch (code)
                    {
                        case OpCodeREnum.Add: return OpCodeREnum.Add_R4;
                        case OpCodeREnum.Sub: return OpCodeREnum.Sub_R4;
                        case OpCodeREnum.Mul: return OpCodeREnum.Mul_R4;
                        case OpCodeREnum.Div: return OpCodeREnum.Div_R4;
                        case OpCodeREnum.Rem: return OpCodeREnum.Rem_R4;
                    }
                    break;
                case NeoPrimitiveTypeTag.R8:
                    switch (code)
                    {
                        case OpCodeREnum.Add: return OpCodeREnum.Add_R8;
                        case OpCodeREnum.Sub: return OpCodeREnum.Sub_R8;
                        case OpCodeREnum.Mul: return OpCodeREnum.Mul_R8;
                        case OpCodeREnum.Div: return OpCodeREnum.Div_R8;
                        case OpCodeREnum.Rem: return OpCodeREnum.Rem_R8;
                    }
                    break;
            }
            return code;
        }

        static RegisterCode GetTypedUnaryOpcode(RegisterCode code, NeoPrimitiveTypeTag tag)
        {
            if (code == OpCodeREnum.Neg)
            {
                if (tag == NeoPrimitiveTypeTag.I8 || tag == NeoPrimitiveTypeTag.U8)
                    return OpCodeREnum.Neg_I8;
                if (tag == NeoPrimitiveTypeTag.R4)
                    return OpCodeREnum.Neg_R4;
                if (tag == NeoPrimitiveTypeTag.R8)
                    return OpCodeREnum.Neg_R8;
            }
            else if (code == OpCodeREnum.Not && (tag == NeoPrimitiveTypeTag.I8 || tag == NeoPrimitiveTypeTag.U8))
            {
                return OpCodeREnum.Not_I8;
            }
            return code;
        }

        static RegisterCode GetTypedCompareOpcode(RegisterCode code, NeoPrimitiveTypeTag tag)
        {
            switch (tag)
            {
                case NeoPrimitiveTypeTag.I8:
                case NeoPrimitiveTypeTag.U8:
                    switch (code)
                    {
                        case OpCodeREnum.Ceq: return OpCodeREnum.Ceq_I8;
                        case OpCodeREnum.Cgt: return OpCodeREnum.Cgt_I8;
                        case OpCodeREnum.Cgt_Un: return OpCodeREnum.Cgt_Un_I8;
                        case OpCodeREnum.Clt: return OpCodeREnum.Clt_I8;
                        case OpCodeREnum.Clt_Un: return OpCodeREnum.Clt_Un_I8;
                    }
                    break;
                case NeoPrimitiveTypeTag.R4:
                    switch (code)
                    {
                        case OpCodeREnum.Ceq: return OpCodeREnum.Ceq_R4;
                        case OpCodeREnum.Cgt: return OpCodeREnum.Cgt_R4;
                        case OpCodeREnum.Cgt_Un: return OpCodeREnum.Cgt_Un_R4;
                        case OpCodeREnum.Clt: return OpCodeREnum.Clt_R4;
                        case OpCodeREnum.Clt_Un: return OpCodeREnum.Clt_Un_R4;
                    }
                    break;
                case NeoPrimitiveTypeTag.R8:
                    switch (code)
                    {
                        case OpCodeREnum.Ceq: return OpCodeREnum.Ceq_R8;
                        case OpCodeREnum.Cgt: return OpCodeREnum.Cgt_R8;
                        case OpCodeREnum.Cgt_Un: return OpCodeREnum.Cgt_Un_R8;
                        case OpCodeREnum.Clt: return OpCodeREnum.Clt_R8;
                        case OpCodeREnum.Clt_Un: return OpCodeREnum.Clt_Un_R8;
                    }
                    break;
            }
            return code;
        }

        static RegisterCode GetTypedBranchOpcode(RegisterCode code, NeoPrimitiveTypeTag tag)
        {
            if (tag == NeoPrimitiveTypeTag.I8 || tag == NeoPrimitiveTypeTag.U8)
            {
                switch (code)
                {
                    case OpCodeREnum.Beq: return OpCodeREnum.Beq_I8;
                    case OpCodeREnum.Bne_Un: return OpCodeREnum.Bne_Un_I8;
                    case OpCodeREnum.Blt: return OpCodeREnum.Blt_I8;
                    case OpCodeREnum.Blt_Un: return OpCodeREnum.Blt_Un_I8;
                    case OpCodeREnum.Bgt: return OpCodeREnum.Bgt_I8;
                    case OpCodeREnum.Bgt_Un: return OpCodeREnum.Bgt_Un_I8;
                    case OpCodeREnum.Ble: return OpCodeREnum.Ble_I8;
                    case OpCodeREnum.Ble_Un: return OpCodeREnum.Ble_Un_I8;
                    case OpCodeREnum.Bge: return OpCodeREnum.Bge_I8;
                    case OpCodeREnum.Bge_Un: return OpCodeREnum.Bge_Un_I8;
                }
            }
            if (tag == NeoPrimitiveTypeTag.R4)
            {
                switch (code)
                {
                    case OpCodeREnum.Beq: return OpCodeREnum.Beq_R4;
                    case OpCodeREnum.Bne_Un: return OpCodeREnum.Bne_Un_R4;
                    case OpCodeREnum.Blt: return OpCodeREnum.Blt_R4;
                    case OpCodeREnum.Blt_Un: return OpCodeREnum.Blt_Un_R4;
                    case OpCodeREnum.Bgt: return OpCodeREnum.Bgt_R4;
                    case OpCodeREnum.Bgt_Un: return OpCodeREnum.Bgt_Un_R4;
                    case OpCodeREnum.Ble: return OpCodeREnum.Ble_R4;
                    case OpCodeREnum.Ble_Un: return OpCodeREnum.Ble_Un_R4;
                    case OpCodeREnum.Bge: return OpCodeREnum.Bge_R4;
                    case OpCodeREnum.Bge_Un: return OpCodeREnum.Bge_Un_R4;
                }
            }
            if (tag == NeoPrimitiveTypeTag.R8)
            {
                switch (code)
                {
                    case OpCodeREnum.Beq: return OpCodeREnum.Beq_R8;
                    case OpCodeREnum.Bne_Un: return OpCodeREnum.Bne_Un_R8;
                    case OpCodeREnum.Blt: return OpCodeREnum.Blt_R8;
                    case OpCodeREnum.Blt_Un: return OpCodeREnum.Blt_Un_R8;
                    case OpCodeREnum.Bgt: return OpCodeREnum.Bgt_R8;
                    case OpCodeREnum.Bgt_Un: return OpCodeREnum.Bgt_Un_R8;
                    case OpCodeREnum.Ble: return OpCodeREnum.Ble_R8;
                    case OpCodeREnum.Ble_Un: return OpCodeREnum.Ble_Un_R8;
                    case OpCodeREnum.Bge: return OpCodeREnum.Bge_R8;
                    case OpCodeREnum.Bge_Un: return OpCodeREnum.Bge_Un_R8;
                }
            }
            return code;
        }

        static RegisterCode GetTypedImmediateBinaryOpcode(RegisterCode code, NeoPrimitiveTypeTag tag)
        {
            switch (tag)
            {
                case NeoPrimitiveTypeTag.I8:
                case NeoPrimitiveTypeTag.U8:
                    switch (code)
                    {
                        case OpCodeREnum.Addi: return OpCodeREnum.Addi_I8;
                        case OpCodeREnum.Subi: return OpCodeREnum.Subi_I8;
                        case OpCodeREnum.Muli: return OpCodeREnum.Muli_I8;
                        case OpCodeREnum.Divi: return OpCodeREnum.Divi_I8;
                        case OpCodeREnum.Divi_Un: return OpCodeREnum.Divi_Un_I8;
                        case OpCodeREnum.Remi: return OpCodeREnum.Remi_I8;
                        case OpCodeREnum.Remi_Un: return OpCodeREnum.Remi_Un_I8;
                        case OpCodeREnum.Andi: return OpCodeREnum.Andi_I8;
                        case OpCodeREnum.Ori: return OpCodeREnum.Ori_I8;
                        case OpCodeREnum.Xori: return OpCodeREnum.Xori_I8;
                        case OpCodeREnum.Shli: return OpCodeREnum.Shli_I8;
                        case OpCodeREnum.Shri: return OpCodeREnum.Shri_I8;
                        case OpCodeREnum.Shri_Un: return OpCodeREnum.Shri_Un_I8;
                    }
                    break;
                case NeoPrimitiveTypeTag.R4:
                    switch (code)
                    {
                        case OpCodeREnum.Addi: return OpCodeREnum.Addi_R4;
                        case OpCodeREnum.Subi: return OpCodeREnum.Subi_R4;
                        case OpCodeREnum.Muli: return OpCodeREnum.Muli_R4;
                        case OpCodeREnum.Divi: return OpCodeREnum.Divi_R4;
                        case OpCodeREnum.Remi: return OpCodeREnum.Remi_R4;
                    }
                    break;
                case NeoPrimitiveTypeTag.R8:
                    switch (code)
                    {
                        case OpCodeREnum.Addi: return OpCodeREnum.Addi_R8;
                        case OpCodeREnum.Subi: return OpCodeREnum.Subi_R8;
                        case OpCodeREnum.Muli: return OpCodeREnum.Muli_R8;
                        case OpCodeREnum.Divi: return OpCodeREnum.Divi_R8;
                        case OpCodeREnum.Remi: return OpCodeREnum.Remi_R8;
                    }
                    break;
            }
            return code;
        }

        static RegisterCode GetTypedImmediateCompareOpcode(RegisterCode code, NeoPrimitiveTypeTag tag)
        {
            switch (tag)
            {
                case NeoPrimitiveTypeTag.I8:
                case NeoPrimitiveTypeTag.U8:
                    switch (code)
                    {
                        case OpCodeREnum.Ceqi: return OpCodeREnum.Ceqi_I8;
                        case OpCodeREnum.Cgti: return OpCodeREnum.Cgti_I8;
                        case OpCodeREnum.Cgti_Un: return OpCodeREnum.Cgti_Un_I8;
                        case OpCodeREnum.Clti: return OpCodeREnum.Clti_I8;
                        case OpCodeREnum.Clti_Un: return OpCodeREnum.Clti_Un_I8;
                    }
                    break;
                case NeoPrimitiveTypeTag.R4:
                    switch (code)
                    {
                        case OpCodeREnum.Ceqi: return OpCodeREnum.Ceqi_R4;
                        case OpCodeREnum.Cgti: return OpCodeREnum.Cgti_R4;
                        case OpCodeREnum.Cgti_Un: return OpCodeREnum.Cgti_Un_R4;
                        case OpCodeREnum.Clti: return OpCodeREnum.Clti_R4;
                        case OpCodeREnum.Clti_Un: return OpCodeREnum.Clti_Un_R4;
                    }
                    break;
                case NeoPrimitiveTypeTag.R8:
                    switch (code)
                    {
                        case OpCodeREnum.Ceqi: return OpCodeREnum.Ceqi_R8;
                        case OpCodeREnum.Cgti: return OpCodeREnum.Cgti_R8;
                        case OpCodeREnum.Cgti_Un: return OpCodeREnum.Cgti_Un_R8;
                        case OpCodeREnum.Clti: return OpCodeREnum.Clti_R8;
                        case OpCodeREnum.Clti_Un: return OpCodeREnum.Clti_Un_R8;
                    }
                    break;
            }
            return code;
        }

        static RegisterCode GetTypedImmediateBranchOpcode(RegisterCode code, NeoPrimitiveTypeTag tag)
        {
            if (tag == NeoPrimitiveTypeTag.I8 || tag == NeoPrimitiveTypeTag.U8)
            {
                switch (code)
                {
                    case OpCodeREnum.Beqi: return OpCodeREnum.Beqi_I8;
                    case OpCodeREnum.Bnei_Un: return OpCodeREnum.Bnei_Un_I8;
                    case OpCodeREnum.Blti: return OpCodeREnum.Blti_I8;
                    case OpCodeREnum.Blti_Un: return OpCodeREnum.Blti_Un_I8;
                    case OpCodeREnum.Bgti: return OpCodeREnum.Bgti_I8;
                    case OpCodeREnum.Bgti_Un: return OpCodeREnum.Bgti_Un_I8;
                    case OpCodeREnum.Blei: return OpCodeREnum.Blei_I8;
                    case OpCodeREnum.Blei_Un: return OpCodeREnum.Blei_Un_I8;
                    case OpCodeREnum.Bgei: return OpCodeREnum.Bgei_I8;
                    case OpCodeREnum.Bgei_Un: return OpCodeREnum.Bgei_Un_I8;
                }
            }
            if (tag == NeoPrimitiveTypeTag.R4)
            {
                switch (code)
                {
                    case OpCodeREnum.Beqi: return OpCodeREnum.Beqi_R4;
                    case OpCodeREnum.Bnei_Un: return OpCodeREnum.Bnei_Un_R4;
                    case OpCodeREnum.Blti: return OpCodeREnum.Blti_R4;
                    case OpCodeREnum.Blti_Un: return OpCodeREnum.Blti_Un_R4;
                    case OpCodeREnum.Bgti: return OpCodeREnum.Bgti_R4;
                    case OpCodeREnum.Bgti_Un: return OpCodeREnum.Bgti_Un_R4;
                    case OpCodeREnum.Blei: return OpCodeREnum.Blei_R4;
                    case OpCodeREnum.Blei_Un: return OpCodeREnum.Blei_Un_R4;
                    case OpCodeREnum.Bgei: return OpCodeREnum.Bgei_R4;
                    case OpCodeREnum.Bgei_Un: return OpCodeREnum.Bgei_Un_R4;
                }
            }
            if (tag == NeoPrimitiveTypeTag.R8)
            {
                switch (code)
                {
                    case OpCodeREnum.Beqi: return OpCodeREnum.Beqi_R8;
                    case OpCodeREnum.Bnei_Un: return OpCodeREnum.Bnei_Un_R8;
                    case OpCodeREnum.Blti: return OpCodeREnum.Blti_R8;
                    case OpCodeREnum.Blti_Un: return OpCodeREnum.Blti_Un_R8;
                    case OpCodeREnum.Bgti: return OpCodeREnum.Bgti_R8;
                    case OpCodeREnum.Bgti_Un: return OpCodeREnum.Bgti_Un_R8;
                    case OpCodeREnum.Blei: return OpCodeREnum.Blei_R8;
                    case OpCodeREnum.Blei_Un: return OpCodeREnum.Blei_Un_R8;
                    case OpCodeREnum.Bgei: return OpCodeREnum.Bgei_R8;
                    case OpCodeREnum.Bgei_Un: return OpCodeREnum.Bgei_Un_R8;
                }
            }
            return code;
        }
    }
#endif
}
