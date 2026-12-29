﻿﻿﻿﻿﻿﻿﻿﻿﻿﻿﻿﻿﻿﻿﻿﻿﻿﻿﻿﻿﻿﻿﻿﻿﻿﻿﻿﻿﻿﻿﻿﻿﻿﻿﻿#if ENABLE_NEO_MODE
using ILRuntime.CLR.TypeSystem;
using ILRuntime.CLR.Method;
using ILRuntime.Runtime.Intepreter.OpCodes;
#if ILRUNTIME_HARDENED
using RegisterCode = System.Int32;
#else
using RegisterCode = ILRuntime.Runtime.Intepreter.OpCodes.OpCodeREnum;
#endif
using System;
using System.Collections.Generic;
using System.Text;

namespace ILRuntime.Runtime.Intepreter.RegisterVM
{
    partial class Optimizer
    {
        internal static void FoldBoxTypeTests(List<CodeBasicBlock> blocks, Enviorment.AppDomain domain,
            JITCompiler.TemplateSet templates)
        {
            foreach (var block in blocks)
            {
                var body = block.FinalInstructions;
                for (int i = 0; i + 1 < body.Count; i++)
                {
                    OpCodeR box = body[i];
                    OpCodeR test = body[i + 1];
                    if (box.Code != OpCodeREnum.Box ||
                        (test.Code != OpCodeREnum.Isinst && test.Code != OpCodeREnum.Castclass) ||
                        box.Register1 != test.Register2)
                        continue;

                    IType boxedType = templates == null ? domain.GetType(box.Operand) : templates.ResolveTypeTest(block, i);
                    IType targetType = templates == null ? domain.GetType(test.Operand) : templates.ResolveTypeTest(block, i + 1);
                    if (boxedType == null || targetType == null || !boxedType.IsValueType ||
                        boxedType is CLRType { IsNeoNullable: true } || targetType is CLRType { IsNeoNullable: true } ||
                        Nullable.GetUnderlyingType(boxedType.TypeForCLR) != null)
                        continue;

                    bool compatible = boxedType.CanAssignTo(targetType);
                    if (compatible && i + 2 < body.Count)
                    {
                        OpCodeR unbox = body[i + 2];
                        if (unbox.Code == OpCodeREnum.Unbox_Any &&
                            unbox.Register2 == test.Register1 &&
                            (templates == null ? domain.GetType(unbox.Operand) : templates.ResolveTypeTest(block, i + 2)) == boxedType)
                        {
                            // The complete round trip is an identity operation over the
                            // original flat value. Keeping the original register also
                            // avoids allocating an otherwise immediately-discarded box.
                            body[i] = new OpCodeR { Code = OpCodeREnum.Nop };
                            body[i + 1] = new OpCodeR { Code = OpCodeREnum.Nop };
                            body[i + 2] = new OpCodeR { Code = OpCodeREnum.Nop };
                            i += 2;
                            continue;
                        }
                    }

                    if (compatible)
                    {
                        // The box is still required because the result of isinst/castclass
                        // is an object reference. Only the now-redundant check is removed.
                        body[i + 1] = new OpCodeR { Code = OpCodeREnum.Nop };
                    }
                    else if (test.Code == OpCodeREnum.Isinst)
                    {
                        // A boxed non-nullable T can never satisfy the requested type.
                        // Materialize the specified null result without allocating a box.
                        body[i] = new OpCodeR { Code = OpCodeREnum.Nop };
                        body[i + 1] = new OpCodeR {
                            Code = OpCodeREnum.Ldnull,
                            Register1 = test.Register1
                        };
                    }
                    // An incompatible castclass is intentionally retained so its runtime
                    // failure remains an InvalidCastException at the original IL point.
                }
            }
        }

        public static void LowerNeoOffsets(ref CompiledFrame frame, Enviorment.AppDomain domain, CLR.Method.ILMethod method, bool hasReturn)
        {
            if (frame.TotalStructSize > ushort.MaxValue)
            {
                throw new NotSupportedException(string.Format("Frame primitive size {0} exceeds maximum byte offset {1}.", frame.TotalStructSize, ushort.MaxValue));
            }

            var localIsRef = frame.LocalIsReference;
            var localInfos = frame.LocalInfos;
            var body = frame.NeoExecuteBody;
            SelectFrameNullableUnboxes(ref frame, domain, hasReturn);
            List<NeoCallParamMap> callParams = new List<NeoCallParamMap>();
            List<(StackSlotInfo Slot, IType Type)> temporaryValueSlots = null;
            List<NeoValueLayout> valueLayouts = null;
            for (int i = 0; i < body.Length; i++)
            {
                OpCodeR op = body[i];
                if (LowerNativeAccess(ref op, ref frame, domain))
                {
                    body[i] = op;
                    continue;
                }
                bool handled = true;
                switch (op.Code)
                {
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
                    case OpCodeREnum.Ceq:
                    case OpCodeREnum.Ceq_Ref:
                    case OpCodeREnum.Cgt:
                    case OpCodeREnum.Cgt_Un:
                    case OpCodeREnum.Cgt_Un_Ref:
                    case OpCodeREnum.Clt:
                    case OpCodeREnum.Clt_Un:
                    case OpCodeREnum.Div_I8:
                    case OpCodeREnum.Div_Un_I8:
                    case OpCodeREnum.Rem_I8:
                    case OpCodeREnum.Rem_Un_I8:
                    case OpCodeREnum.And_I8:
                    case OpCodeREnum.Or_I8:
                    case OpCodeREnum.Xor_I8:
                    case OpCodeREnum.Shl_I8:
                    case OpCodeREnum.Shr_I8:
                    case OpCodeREnum.Shr_Un_I8:
                    case OpCodeREnum.Add_R4:
                    case OpCodeREnum.Sub_R4:
                    case OpCodeREnum.Mul_Ovf_Un:
                    case OpCodeREnum.Mul_R4:
                    case OpCodeREnum.Div_R4:
                    case OpCodeREnum.Rem_R4:
                    case OpCodeREnum.Add_R8:
                    case OpCodeREnum.Sub_R8:
                    case OpCodeREnum.Mul_R8:
                    case OpCodeREnum.Div_R8:
                    case OpCodeREnum.Rem_R8:
                    case OpCodeREnum.Ceq_I8:
                    case OpCodeREnum.Cgt_I8:
                    case OpCodeREnum.Cgt_Un_I8:
                    case OpCodeREnum.Clt_I8:
                    case OpCodeREnum.Clt_Un_I8:
                    case OpCodeREnum.Ceq_R4:
                    case OpCodeREnum.Cgt_R4:
                    case OpCodeREnum.Cgt_Un_R4:
                    case OpCodeREnum.Clt_R4:
                    case OpCodeREnum.Clt_Un_R4:
                    case OpCodeREnum.Ceq_R8:
                    case OpCodeREnum.Cgt_R8:
                    case OpCodeREnum.Cgt_Un_R8:
                    case OpCodeREnum.Clt_R8:
                    case OpCodeREnum.Clt_Un_R8:
                        LowerR1R2R3(ref op, localInfos);
                        break;

                    case OpCodeREnum.Neg:
                    case OpCodeREnum.Not:
                    case OpCodeREnum.Neg_I8:
                    case OpCodeREnum.Not_I8:
                    case OpCodeREnum.Neg_R4:
                    case OpCodeREnum.Neg_R8:
                        LowerR1R2(ref op, localInfos);
                        break;
                    case OpCodeREnum.Add_I8:
                    case OpCodeREnum.Sub_I8:
                    case OpCodeREnum.Mul_I8:
                        op.Operand4 = localInfos[op.Register3].Size;
                        LowerR1R2R3(ref op, localInfos);
                        break;
                    case OpCodeREnum.Move:
                        {
                            int srcReg = op.Register2;
                            int dstReg = op.Register1;
                            int srcSz  = (srcReg >= 0 && srcReg < localInfos.Length) ? localInfos[srcReg].Size : 0;
                            int srcRef = (srcReg >= 0 && srcReg < localInfos.Length) ? localInfos[srcReg].RefCount : 0;
#if DEBUG
                            int dstSz  = (dstReg >= 0 && dstReg < localInfos.Length) ? localInfos[dstReg].Size : 0;
                            int dstRef = (dstReg >= 0 && dstReg < localInfos.Length) ? localInfos[dstReg].RefCount : 0;
                            if (srcSz != dstSz || srcRef != dstRef)
                                throw new System.Exception($"Move layout mismatch: src(sz={srcSz},ref={srcRef}) dst(sz={dstSz},ref={dstRef})");
#endif
                            CLR.TypeSystem.IType srcType = (frame.LocalTypes != null && srcReg >= 0 && srcReg < frame.LocalTypes.Length)
                                ? frame.LocalTypes[srcReg]
                                : null;
                            bool isBoxedClrValue = srcType is CLR.TypeSystem.CLRType boxedClr &&
                                boxedClr.StructStorage == CLR.TypeSystem.StructStorage.Boxed;
                            bool isStandaloneRef = srcRef == 1 && srcSz == 4 &&
                                (localIsRef == null ||
                                 (srcReg >= 0 && srcReg < localIsRef.Length && localIsRef[srcReg]) ||
                                 isBoxedClrValue);
                            int sz = srcSz;
                            LowerR1R2(ref op, localInfos);
                            op.Operand = srcRef;
                            op.Operand2 = sz;
                            op.Operand3 = (dstReg >= 0 && dstReg < localInfos.Length) ? localInfos[dstReg].RefOffset : 0;
                            op.Operand4 = isStandaloneRef ? -1 : ((srcReg >= 0 && srcReg < localInfos.Length) ? localInfos[srcReg].RefOffset : 0);
                            if (srcRef != 0 && (NeoValueLayout.IsInlineValue(srcType) || isBoxedClrValue && srcType.IsValueType))
                            {
                                op.Code = OpCodeREnum.Move_Value;
                                op.Operand4 = localInfos[srcReg].RefOffset;
                                op.Operand2 = CacheNeoValueLayout(srcType, ref valueLayouts);
                            }
                            // A byref parameter already points into caller-owned storage.
                            // Re-rooting a boxed local would redirect stobj to a private copy.
                            if (localInfos[srcReg].IsRef && srcReg >= frame.ParamInfos.Length)
                            {
                                // Keep the pointed-to owner alive independently of a
                                // producer's scratch anchor when a ref local is copied.
                                op.Operand = 1;
                                op.Operand3 = frame.TotalRefSize++;
                                op.Operand4 = -1;
                                frame.LocalsReferenceCount++;
                            }
                        }
                        break;
                    case OpCodeREnum.Localloc:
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
                    case OpCodeREnum.Ceqi:
                    case OpCodeREnum.Cgti:
                    case OpCodeREnum.Cgti_Un:
                    case OpCodeREnum.Clti:
                    case OpCodeREnum.Clti_Un:
                    case OpCodeREnum.Addi_I8:
                    case OpCodeREnum.Subi_I8:
                    case OpCodeREnum.Muli_I8:
                    case OpCodeREnum.Divi_I8:
                    case OpCodeREnum.Divi_Un_I8:
                    case OpCodeREnum.Remi_I8:
                    case OpCodeREnum.Remi_Un_I8:
                    case OpCodeREnum.Andi_I8:
                    case OpCodeREnum.Ori_I8:
                    case OpCodeREnum.Xori_I8:
                    case OpCodeREnum.Shli_I8:
                    case OpCodeREnum.Shri_I8:
                    case OpCodeREnum.Shri_Un_I8:
                    case OpCodeREnum.Addi_R4:
                    case OpCodeREnum.Subi_R4:
                    case OpCodeREnum.Muli_R4:
                    case OpCodeREnum.Divi_R4:
                    case OpCodeREnum.Remi_R4:
                    case OpCodeREnum.Addi_R8:
                    case OpCodeREnum.Subi_R8:
                    case OpCodeREnum.Muli_R8:
                    case OpCodeREnum.Divi_R8:
                    case OpCodeREnum.Remi_R8:
                    case OpCodeREnum.Ceqi_I8:
                    case OpCodeREnum.Cgti_I8:
                    case OpCodeREnum.Cgti_Un_I8:
                    case OpCodeREnum.Clti_I8:
                    case OpCodeREnum.Clti_Un_I8:
                    case OpCodeREnum.Ceqi_R4:
                    case OpCodeREnum.Cgti_R4:
                    case OpCodeREnum.Cgti_Un_R4:
                    case OpCodeREnum.Clti_R4:
                    case OpCodeREnum.Clti_Un_R4:
                    case OpCodeREnum.Ceqi_R8:
                    case OpCodeREnum.Cgti_R8:
                    case OpCodeREnum.Cgti_Un_R8:
                    case OpCodeREnum.Clti_R8:
                    case OpCodeREnum.Clti_Un_R8:
                        LowerR1R2(ref op, localInfos);
                        break;

                    case OpCodeREnum.Beq:
                    case OpCodeREnum.Bne_Un:
                    case OpCodeREnum.Blt:
                    case OpCodeREnum.Blt_Un:
                    case OpCodeREnum.Bgt:
                    case OpCodeREnum.Bgt_Un:
                    case OpCodeREnum.Ble:
                    case OpCodeREnum.Ble_Un:
                    case OpCodeREnum.Bge:
                    case OpCodeREnum.Bge_Un:
                    case OpCodeREnum.Beq_Ref:
                    case OpCodeREnum.Bne_Un_Ref:
                    case OpCodeREnum.Beq_I8:
                    case OpCodeREnum.Bne_Un_I8:
                    case OpCodeREnum.Blt_I8:
                    case OpCodeREnum.Blt_Un_I8:
                    case OpCodeREnum.Bgt_I8:
                    case OpCodeREnum.Bgt_Un_I8:
                    case OpCodeREnum.Ble_I8:
                    case OpCodeREnum.Ble_Un_I8:
                    case OpCodeREnum.Bge_I8:
                    case OpCodeREnum.Bge_Un_I8:
                    case OpCodeREnum.Beq_R4:
                    case OpCodeREnum.Bne_Un_R4:
                    case OpCodeREnum.Blt_R4:
                    case OpCodeREnum.Blt_Un_R4:
                    case OpCodeREnum.Bgt_R4:
                    case OpCodeREnum.Bgt_Un_R4:
                    case OpCodeREnum.Ble_R4:
                    case OpCodeREnum.Ble_Un_R4:
                    case OpCodeREnum.Bge_R4:
                    case OpCodeREnum.Bge_Un_R4:
                    case OpCodeREnum.Beq_R8:
                    case OpCodeREnum.Bne_Un_R8:
                    case OpCodeREnum.Blt_R8:
                    case OpCodeREnum.Blt_Un_R8:
                    case OpCodeREnum.Bgt_R8:
                    case OpCodeREnum.Bgt_Un_R8:
                    case OpCodeREnum.Ble_R8:
                    case OpCodeREnum.Ble_Un_R8:
                    case OpCodeREnum.Bge_R8:
                    case OpCodeREnum.Bge_Un_R8:
                        LowerR1R2(ref op, localInfos);
                        break;

                    case OpCodeREnum.Brtrue:
                    case OpCodeREnum.Brtrue_S:
                    case OpCodeREnum.Brfalse:
                    case OpCodeREnum.Brfalse_S:
                        {
                            short r1 = op.Register1;
                            int size = localInfos[r1].Size;
                            int off1 = localInfos[r1].Offset;
                            var type = frame.LocalTypes[r1];
                            op.Operand2 = type != null && !type.IsValueType && !type.IsByRef && !type.IsPrimitive ? -1 : size;
                            op.DstOffset = (ushort)off1;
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
                    case OpCodeREnum.Beqi_I8:
                    case OpCodeREnum.Bnei_Un_I8:
                    case OpCodeREnum.Blti_I8:
                    case OpCodeREnum.Blti_Un_I8:
                    case OpCodeREnum.Bgti_I8:
                    case OpCodeREnum.Bgti_Un_I8:
                    case OpCodeREnum.Blei_I8:
                    case OpCodeREnum.Blei_Un_I8:
                    case OpCodeREnum.Bgei_I8:
                    case OpCodeREnum.Bgei_Un_I8:
                    case OpCodeREnum.Beqi_R4:
                    case OpCodeREnum.Bnei_Un_R4:
                    case OpCodeREnum.Blti_R4:
                    case OpCodeREnum.Blti_Un_R4:
                    case OpCodeREnum.Bgti_R4:
                    case OpCodeREnum.Bgti_Un_R4:
                    case OpCodeREnum.Blei_R4:
                    case OpCodeREnum.Blei_Un_R4:
                    case OpCodeREnum.Bgei_R4:
                    case OpCodeREnum.Bgei_Un_R4:
                    case OpCodeREnum.Beqi_R8:
                    case OpCodeREnum.Bnei_Un_R8:
                    case OpCodeREnum.Blti_R8:
                    case OpCodeREnum.Blti_Un_R8:
                    case OpCodeREnum.Bgti_R8:
                    case OpCodeREnum.Bgti_Un_R8:
                    case OpCodeREnum.Blei_R8:
                    case OpCodeREnum.Blei_Un_R8:
                    case OpCodeREnum.Bgei_R8:
                    case OpCodeREnum.Bgei_Un_R8:
                    case OpCodeREnum.Ldnull:
                    case OpCodeREnum.Ldstr:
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
                    case OpCodeREnum.Ldc_I8:
                    case OpCodeREnum.Ldc_R4:
                    case OpCodeREnum.Ldc_R8:
                        if (op.Code == OpCodeREnum.Ldstr)
                            op.Operand = localInfos[op.Register1].RefOffset;
                        LowerR1(ref op, localInfos);
                        break;
                    case OpCodeREnum.Initobj:
                        {
                            short r1 = op.Register1;
                            op.DstOffset = (ushort)localInfos[r1].Offset;
                            op.Operand3 = localInfos[r1].RefOffset;
                            var type = domain.GetType(op.Operand);
                            op.Operand2 = NeoValueLayout.IsInlineValue(type) ? CacheNeoValueLayout(type, ref valueLayouts) : -1;
                            // Initobj 三态编码同 Ldfld/Stfld（design §2.5 / §15，Step 12b）：
                            //   Operand4 == 0  → boxed（Step 13）
                            //   Operand4 >  0  → same-frame inline direct，值 = struct.RefOffset + 1
                            //   Operand4 <  0  → Ref-Slot receiver，值 = -1 - receiverStructRefOffset
                            if (localInfos[r1].IsRef)
                                op.Operand4 = -1 - localInfos[r1].RefOffset;
                            else
                                op.Operand4 = localInfos[r1].RefOffset + 1;
                        }
                        break;
                    case OpCodeREnum.Ret:
                        if (op.Register1 >= 0 && frame.ReturnPrimitiveSize > 0)
                        {
                            short r1 = op.Register1;
                            LowerR1(ref op, localInfos);
                            if (r1 < localInfos.Length)
                                op.Operand3 = localInfos[r1].RefOffset;
                        }
                        break;
                    case OpCodeREnum.Ldobj:
                    case OpCodeREnum.Stobj:
                    case OpCodeREnum.Cpobj:
                        {
                            short r1 = op.Register1, r2 = op.Register2;
                            op.DstOffset = (ushort)localInfos[r1].Offset;
                            op.SrcOffset = (ushort)localInfos[r2].Offset;
                            op.Operand3 = localInfos[op.Code == OpCodeREnum.Ldobj ? r1 : r2].RefOffset;
                            var type = domain.GetType(op.Operand);
                            op.Operand2 = NeoValueLayout.IsInlineValue(type) ? CacheNeoValueLayout(type, ref valueLayouts) : -1;
                        }
                        break;
                    case OpCodeREnum.Ldtoken:
                        // Operand3 holds the declaring type in the original field token.
                        if (op.Operand == 0)
                            op.Operand4 = op.Operand3;
                        op.Operand3 = localInfos[op.Register1].RefOffset;
                        LowerR1(ref op, localInfos);
                        break;
                    case OpCodeREnum.Ldftn:
                    case OpCodeREnum.Ldvirtftn:
                        op.Operand3 = localInfos[op.Register1].RefOffset;
                        if (op.Code == OpCodeREnum.Ldvirtftn)
                            op.SrcOffset = (ushort)localInfos[op.Register2].Offset;
                        LowerR1(ref op, localInfos);
                        break;
                    case OpCodeREnum.Box:
                    case OpCodeREnum.Unbox:
                    case OpCodeREnum.Unbox_NullableFrame:
                    case OpCodeREnum.Unbox_Any:
                    case OpCodeREnum.Isinst:
                    case OpCodeREnum.Castclass:
                        {
                            short r1 = op.Register1;
                            short r2 = op.Register2;
                            int off1 = localInfos[r1].Offset;
                            int off2 = localInfos[r2].Offset;
                            int ref1 = localInfos[r1].RefOffset;
                            int ref2 = localInfos[r2].RefOffset;
                            op.DstOffset = (ushort)off1;
                            op.SrcOffset = (ushort)off2;
                            op.Operand3 = ref1;
                            op.Operand4 = ref2;
                            if (op.Code == OpCodeREnum.Unbox_NullableFrame)
                            {
                                var type = (CLRType)domain.GetType(op.Operand);
                                var layout = type.NeoValueLayout;
                                var slot = CreateNeoTemporarySlot(ref frame, layout.Size, layout.Alignment, layout.ReferenceCount);
                                if (AlignNeoCallOffset(slot.Offset + slot.Size, 8) <= ushort.MaxValue &&
                                    slot.RefOffset + slot.RefCount <= ushort.MaxValue)
                                {
                                    op.Operand2 = slot.Offset;
                                    op.Operand3 = slot.RefOffset;
                                    CommitNeoTemporarySlot(ref frame, slot);
                                    if (temporaryValueSlots == null)
                                        temporaryValueSlots = new List<(StackSlotInfo, IType)>();
                                    temporaryValueSlots.Add((slot, type));
                                }
                                else
                                    op.Code = OpCodeREnum.Unbox;
                            }
                            if (op.Code == OpCodeREnum.Unbox && domain.GetType(op.Operand) is CLRType { IsNeoNullable: true })
                            {
                                op.Operand3 = frame.TotalRefSize++;
                                frame.LocalsReferenceCount++;
                            }
                        }
                        break;
                    case OpCodeREnum.Ldloca:
                    case OpCodeREnum.Ldloca_S:
                    case OpCodeREnum.Ldarga:
                    case OpCodeREnum.Ldarga_S:
                        {
                            short r1 = op.Register1;
                            short r2 = op.Register2;
                            op.DstOffset = (ushort)localInfos[r1].Offset;
                            op.SrcOffset = (ushort)localInfos[r2].Offset;
                            // Operand4 tags what the source local's primitive slot holds so the
                            // runtime handler can choose the right receiver form:
                            //   0 → flat-bytes value (primitive / IL value type / CLR Inline value type
                            //       / a reference type when the intent is "byref into the slot itself")
                            //       → produce a FRAME_REF Ref Slot (objectIndex = -1, offset = frame bytes).
                            //   1 → the slot stores an mStack index into a boxed IL/CLR value that owns
                            //       its own primitive/reference buffers → produce a heap-style Ref Slot
                            //       (objectIndex = the stored index, offset = 0). Ldfld/Stfld with
                            //       Operand4 < 0 will then take the objIndex-based branch and dispatch
                            //       through fieldIns / clrType.
                            var localTypes = frame.LocalTypes;
                            ILRuntime.CLR.TypeSystem.IType srcType = (localTypes != null && r2 >= 0 && r2 < localTypes.Length) ? localTypes[r2] : null;
                            bool holdsMStackIndex = false;
                            if (srcType != null && !srcType.IsPrimitive && !srcType.IsByRef)
                            {
                                if (!srcType.IsValueType)
                                    holdsMStackIndex = false; // ref addresses the variable, not its current object
                                else if (srcType is ILRuntime.CLR.TypeSystem.CLRType clrSrc &&
                                         clrSrc.StructStorage == ILRuntime.CLR.TypeSystem.StructStorage.Boxed)
                                    holdsMStackIndex = true;
                            }
                            op.Operand4 = holdsMStackIndex ? 1 : 0;
                        }
                        break;
                    case OpCodeREnum.Ldsfld:
                        {
                            short r1 = op.Register1;
                            op.DstOffset = (ushort)localInfos[r1].Offset;
                            op.Register2 = (short)localInfos[r1].RefOffset;
                        }
                        break;
                    case OpCodeREnum.Stsfld:
                        {
                            short r1 = op.Register1;
                            op.SrcOffset = (ushort)localInfos[r1].Offset;
                            // Register2 aliases SrcOffset in OpCodeR. Keep the
                            // primitive source offset there and carry the source
                            // ref-slot base in Operand instead.
                            op.Operand = localInfos[r1].RefOffset;
                        }
                        break;
                    case OpCodeREnum.Ldflda:
                        {
                            op.Operand3 = frame.TotalRefSize++;
                            frame.LocalsReferenceCount++;
                            short r1 = op.Register1;
                            short r2 = op.Register2;
                            var receiverType = domain.GetType(op.Operand4);
                            op.Operand = op.Operand4;

                            op.DstOffset = (ushort)localInfos[r1].Offset;
                            op.SrcOffset = (ushort)localInfos[r2].Offset;
                            op.Operand4 = localInfos[r2].IsRef ? 1 :
                                receiverType.IsValueType && !(receiverType is CLRType boxed && boxed.StructStorage == StructStorage.Boxed) ? 3 : 0;
                        }
                        break;
                    case OpCodeREnum.Ldsflda:
                        {
                            short r1 = op.Register1;
                            op.DstOffset = (ushort)localInfos[r1].Offset;
                            // Keep the Ref Slot itself at Size=8/RefCount=0. The static
                            // instance needs one stable mStack anchor for the lifetime
                            // of this frame, allocated here and encoded directly.
                            op.Operand4 = frame.TotalRefSize++;
                            frame.LocalsReferenceCount++;
                        }
                        break;
                    case OpCodeREnum.Ldind_I:
                    case OpCodeREnum.Ldind_I1:
                    case OpCodeREnum.Ldind_I2:
                    case OpCodeREnum.Ldind_I4:
                    case OpCodeREnum.Ldind_I8:
                    case OpCodeREnum.Ldind_R4:
                    case OpCodeREnum.Ldind_R8:
                    case OpCodeREnum.Ldind_U1:
                    case OpCodeREnum.Ldind_U2:
                    case OpCodeREnum.Ldind_U4:
                    case OpCodeREnum.Ldind_Ref:
                        {
                            short r1 = op.Register1;
                            short r2 = op.Register2;
                            op.DstOffset = (ushort)localInfos[r1].Offset;
                            op.SrcOffset = (ushort)localInfos[r2].Offset;
                            if (op.Code == OpCodeREnum.Ldind_Ref)
                                op.Operand = localInfos[r1].RefOffset;
                        }
                        break;
                    case OpCodeREnum.Stind_I:
                    case OpCodeREnum.Stind_I1:
                    case OpCodeREnum.Stind_I2:
                    case OpCodeREnum.Stind_I4:
                    case OpCodeREnum.Stind_I8:
                    case OpCodeREnum.Stind_R4:
                    case OpCodeREnum.Stind_R8:
                    case OpCodeREnum.Stind_Ref:
                        {
                            short r1 = op.Register1;
                            short r2 = op.Register2;
                            op.DstOffset = (ushort)localInfos[r1].Offset;
                            op.SrcOffset = (ushort)localInfos[r2].Offset;
                            if (op.Code == OpCodeREnum.Stind_Ref)
                                op.Operand = localInfos[r2].RefOffset;
                        }
                        break;
                    case OpCodeREnum.Newarr:
                        {
                            short r1 = op.Register1;
                            short r2 = op.Register2;
                            op.DstOffset = (ushort)localInfos[r1].Offset;
                            op.SrcOffset = (ushort)localInfos[r2].Offset;
                            op.Operand3 = localInfos[r1].RefOffset;
                        }
                        break;
                    case OpCodeREnum.Ldlen:
                        LowerR1R2(ref op, localInfos);
                        break;
                    case OpCodeREnum.Ldelema:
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
                    case OpCodeREnum.Ldelem_Ref:
                    case OpCodeREnum.Ldelem_Any:
                        {
                            short r1 = op.Register1;
                            op.Operand3 = localInfos[r1].RefOffset;
                            if (op.Code == OpCodeREnum.Ldelem_Any || op.Code == OpCodeREnum.Ldelema)
                                op.Operand2 = CacheNeoValueLayout(domain.GetType(op.Operand2), ref valueLayouts);
                            if (op.Code == OpCodeREnum.Ldelema)
                            {
                                op.Operand3 = frame.TotalRefSize++;
                                frame.LocalsReferenceCount++;
                            }
                            LowerR1R2R3(ref op, localInfos);
                        }
                        break;
                    case OpCodeREnum.Stelem_I:
                    case OpCodeREnum.Stelem_I1:
                    case OpCodeREnum.Stelem_I2:
                    case OpCodeREnum.Stelem_I4:
                    case OpCodeREnum.Stelem_I8:
                    case OpCodeREnum.Stelem_R4:
                    case OpCodeREnum.Stelem_R8:
                    case OpCodeREnum.Stelem_Ref:
                    case OpCodeREnum.Stelem_Any:
                        {
                            short valueReg = op.Register3;
                            op.Operand3 = localInfos[valueReg].RefOffset;
                            if (op.Code == OpCodeREnum.Stelem_Any)
                                op.Operand2 = CacheNeoValueLayout(domain.GetType(op.Operand2), ref valueLayouts);
                            LowerR1R2R3(ref op, localInfos);
                        }
                        break;
                    case OpCodeREnum.Ldfld:
                    case OpCodeREnum.Stfld:
                        {
                            short r1 = op.Register1, r2 = op.Register2;
                            bool load = op.Code == OpCodeREnum.Ldfld;
                            op.Operand = localInfos[load ? r1 : r2].RefOffset;
                            op.Operand4 = localInfos[load ? r2 : r1].IsRef ? -1 : 0;
                            LowerR1R2(ref op, localInfos);
                        }
                        break;
                    case OpCodeREnum.Ldfld_I1:
                    case OpCodeREnum.Ldfld_I2:
                    case OpCodeREnum.Ldfld_I4:
                    case OpCodeREnum.Ldfld_I8:
                    case OpCodeREnum.Ldfld_U1:
                    case OpCodeREnum.Ldfld_U2:
                    case OpCodeREnum.Ldfld_U4:
                    case OpCodeREnum.Ldfld_U8:
                    case OpCodeREnum.Ldfld_R4:
                    case OpCodeREnum.Ldfld_R8:
                    case OpCodeREnum.Ldfld_Ref:
                        {
                            short r1 = op.Register1;
                            short r2 = op.Register2;
                            if (op.Code == OpCodeREnum.Ldfld_Ref)
                            {
                                // A boxed struct loaded by value needs its own box. Preserve
                                // that distinction from object fields in the slot encoding.
                                int slot = localInfos[r1].RefOffset;
                                op.Operand = domain.GetType(op.Operand) is CLRType { IsValueType: true, StructStorage: StructStorage.Boxed }
                                    ? ~slot : slot;
                            }
                            op.DstOffset = (ushort)localInfos[r1].Offset;
                            op.SrcOffset = (ushort)localInfos[r2].Offset;
                            // Ldfld/Stfld receiver encoding (Ref Slots take precedence over declaring type):
                            //   ILHeapReceiver → statically known IL class
                            //   Operand4 == 0  → heap mStack index
                            //   Operand4 >  0  → same-frame inline direct，值 = receiver struct 的 RefOffset + 1
                            //   Operand4 <  0  → Ref-Slot receiver，值 = -1 - receiverStructRefOffset
                            //                    receiverStructRefOffset 只在 FRAME_REF + same-method 场景有效
                            if (localInfos[r2].IsRef)
                                op.Operand4 = -1 - localInfos[r2].RefOffset;
                            else if (op.Operand4 == 1)
                                op.Operand4 = localInfos[r2].RefOffset + 1;
                            else if (op.Operand4 != OpCodeR.ILHeapReceiver)
                                op.Operand4 = 0;
                        }
                        break;
                    case OpCodeREnum.Ldfld_Value:
                        {
                            short r1 = op.Register1;
                            short r2 = op.Register2;
                            op.DstOffset = (ushort)localInfos[r1].Offset;
                            op.SrcOffset = (ushort)localInfos[r2].Offset;
                            int fpo = op.Operand2 & 0xFFFF;
                            var layout = domain.GetType(op.Operand).NeoValueLayout;
                            op.Operand = layout.Size;
                            op.Operand3 = (layout.ReferenceCount << 16) | (op.Operand3 & 0xFFFF);
                            op.Operand2 = (localInfos[r1].RefOffset << 16) | fpo;
                            if (localInfos[r2].IsRef)
                                op.Operand4 = -1 - localInfos[r2].RefOffset;
                            else if (op.Operand4 == 1)
                                op.Operand4 = localInfos[r2].RefOffset + 1;
                            else
                                op.Operand4 = 0;
                        }
                        break;
                    case OpCodeREnum.Stfld_I1:
                    case OpCodeREnum.Stfld_I2:
                    case OpCodeREnum.Stfld_I4:
                    case OpCodeREnum.Stfld_I8:
                    case OpCodeREnum.Stfld_U1:
                    case OpCodeREnum.Stfld_U2:
                    case OpCodeREnum.Stfld_U4:
                    case OpCodeREnum.Stfld_U8:
                    case OpCodeREnum.Stfld_R4:
                    case OpCodeREnum.Stfld_R8:
                    case OpCodeREnum.Stfld_Ref:
                        {
                            short r1 = op.Register1;
                            short r2 = op.Register2;
                            op.DstOffset = (ushort)localInfos[r1].Offset;
                            op.SrcOffset = (ushort)localInfos[r2].Offset;
                            if (op.Code == OpCodeREnum.Stfld_Ref)
                                op.Operand = localInfos[r2].RefOffset;
                            if (localInfos[r1].IsRef)
                                op.Operand4 = -1 - localInfos[r1].RefOffset;
                            else if (op.Operand4 == 1)
                                op.Operand4 = localInfos[r1].RefOffset + 1;
                            else if (op.Operand4 != OpCodeR.ILHeapReceiver)
                                op.Operand4 = 0;
                        }
                        break;
                    case OpCodeREnum.Stfld_Value:
                        {
                            short r1 = op.Register1;
                            short r2 = op.Register2;
                            op.DstOffset = (ushort)localInfos[r1].Offset;
                            op.SrcOffset = (ushort)localInfos[r2].Offset;
                            int fpo = op.Operand2 & 0xFFFF;
                            op.Operand2 = (localInfos[r2].RefOffset << 16) | fpo;
                            if (localInfos[r1].IsRef)
                                op.Operand4 = -1 - localInfos[r1].RefOffset;
                            else if (op.Operand4 == 1)
                                op.Operand4 = localInfos[r1].RefOffset + 1;
                            else
                                op.Operand4 = 0;
                        }
                        break;
                    case OpCodeREnum.EnterCatch:
                        op.Operand3 = localInfos[op.Register1].RefOffset;
                        LowerR1(ref op, localInfos);
                        break;
                    case OpCodeREnum.Switch:
                    case OpCodeREnum.CheckCallReceiver:
                    case OpCodeREnum.Endfilter:
                    case OpCodeREnum.Throw:
                        LowerR1(ref op, localInfos);
                        break;
                    case OpCodeREnum.Leave:
                    case OpCodeREnum.Leave_S:
                    case OpCodeREnum.Rethrow:
                    case OpCodeREnum.Endfinally:
                    case OpCodeREnum.Br:
                    case OpCodeREnum.Br_S:
                    case OpCodeREnum.PinScope:
                    case OpCodeREnum.Nop:
                        break;
                    case OpCodeREnum.Call:
                    case OpCodeREnum.Callvirt:
                    case OpCodeREnum.Callvirt_IL:
                    case OpCodeREnum.Callvirt_CLR:
                    case OpCodeREnum.Newobj:
                        {
                            var targetMethod = domain.GetMethod(op.Operand2);
                            if (targetMethod == null)
                                break;

                            int pCnt = targetMethod.ParameterCount;
                            bool isNewobj = op.Code == OpCodeREnum.Newobj;
                            var constructedType = isNewobj ? targetMethod.DeclearingType : null;
                            bool isValueNewobj = constructedType != null && constructedType.IsValueType;
                            int newobjArgumentRefCount = 0;
                            if (targetMethod.HasThis && op.Code != OpCodeREnum.Newobj) pCnt++;

                            // 接口 callvirt 已在 InitializeCallvirtDispatch 里把接口内 slot 编入 Operand4 低 16 位。
                            // 若同时被 constrained 判定命中会误吞 slot=1 的接口方法，因此这里显式排除接口目标。
                            bool targetIsInterface = targetMethod.DeclearingType != null && targetMethod.DeclearingType.IsInterface;
                            bool hasConstrained = op.Code != OpCodeREnum.Callvirt_IL &&
                                op.Code != OpCodeREnum.Callvirt_CLR &&
                                !(op.Code == OpCodeREnum.Callvirt && targetIsInterface) &&
                                op.Operand4 == 1;
                            int pushCnt = hasConstrained ? pCnt : Math.Max(pCnt - 3, 0);
                            int regCnt = pCnt - pushCnt;

                            short[] srcRegs = new short[pCnt];
                            if (regCnt > 0) srcRegs[pCnt - regCnt] = op.Register2;
                            if (regCnt > 1) srcRegs[pCnt - regCnt + 1] = op.Register3;
                            if (regCnt > 2) srcRegs[pCnt - regCnt + 2] = op.Register4;

                            int foundPushes = 0;
                            int scanIdx = i - 1;
                            while (scanIdx >= 0 && foundPushes < pushCnt)
                            {
                                if (body[scanIdx].Code == OpCodeREnum.Push)
                                {
                                    srcRegs[pushCnt - 1 - foundPushes] = body[scanIdx].Register1;
                                    // 彻底删除该指令，避免解释器 Nop 带来的 Dispatch 开销
                                    for (int j = scanIdx; j < body.Length - 1; j++)
                                    {
                                        body[j] = body[j + 1];
                                    }
                                    Array.Resize(ref body, body.Length - 1);
                                    FixBranchTargetsAfterRemove(body, scanIdx, frame.SwitchTargets, frame.Symbols);
                                    method.RemoveSymbolAddress(scanIdx, body.Length + 1);
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
                                    if (frame.DebugLocalMoves != null)
                                        for (int k = 0; k < frame.DebugLocalMoves.Count; k++)
                                        {
                                            var move = frame.DebugLocalMoves[k];
                                            if (move.Instruction > scanIdx)
                                                frame.DebugLocalMoves[k] = (move.Instruction - 1, move.Local, move.Register);
                                        }
#endif
                                    if (frame.NeoExceptionHandlers != null)
                                        foreach (var eh in frame.NeoExceptionHandlers)
                                        {
                                            if (eh.TryStart > scanIdx) eh.TryStart--;
                                            if (eh.TryEnd >= scanIdx) eh.TryEnd--;
                                            if (eh.HandlerStart > scanIdx) eh.HandlerStart--;
                                            if (eh.FilterStart > scanIdx) eh.FilterStart--;
                                            if (eh.HandlerEnd >= scanIdx) eh.HandlerEnd--;
                                        }
                                    // 因为当前指令(Call)的位置前移了，我们需要更新外层循环的 i 和当前 op
                                    i--;
                                    op = body[i];
                                    foundPushes++;
                                    // 不减少 scanIdx，因为后面的指令已经补上来了，当前 scanIdx 就是前一条指令
                                    continue;
                                }
                                scanIdx--;
                            }

                            if (foundPushes != pushCnt)
                                throw new Exception("Could not find the expected Push instructions for Call/Newobj.");

                            if (targetMethod is ILMethod eventAccessor && (eventAccessor.IsEventAdd || eventAccessor.IsEventRemove))
                            {
                                // Use the same backing-field operation as Legacy for field-like events.
                                op.Code = eventAccessor.IsEventAdd ? OpCodeREnum.EventAdd : OpCodeREnum.EventRemove;
                                var eventType = (ILType)eventAccessor.DeclearingType;
                                var slot = eventAccessor.IsStatic ? eventType.GetStaticFieldOffset(eventAccessor.EventFieldIndex) :
                                    eventType.GetFieldOffset(eventAccessor.EventFieldIndex);
                                op.Operand3 = slot.ReferenceOffset;
                                if (eventAccessor.HasThis)
                                    op.DstOffset = (ushort)localInfos[srcRegs[0]].Offset;
                                op.SrcOffset = (ushort)localInfos[srcRegs[pCnt - 1]].Offset;
                                break;
                            }

                            StackSlotInfo[] paramInfos = null;
                            IType[] delegateParameters = null;
                            if (targetMethod is ILRuntime.CLR.Method.ILMethod ilm)
                            {
                                // 接口方法无 body，CompiledFrame.ParamInfos 为 null。
                                // 按 CLRMethod 分支思路手工分配 param slots；运行时会解析成实现方法（同签名），layout 兼容。
                                if (ilm.Definition == null || !ilm.Definition.HasBody)
                                {
                                    paramInfos = BuildParamInfosForBodylessILMethod(ilm, pCnt, op.Code, domain);
                                }
                                else
                                {
                                    paramInfos = ilm.CompiledFrame.ParamInfos;
                                }
                            }
                            else if (targetMethod is CLRMethod clrMethod)
                            {
                                clrMethod.ValidateNeoNullableSignature();
                                var declaringClrType = clrMethod.RectangularArrayType == null ?
                                    clrMethod.MethodInfo?.DeclaringType : null;
                                // Generate contiguous paramInfos for CLRMethod
                                int totalParams = pCnt + (op.Code == OpCodeREnum.Newobj ? 1 : 0);
                                paramInfos = new StackSlotInfo[totalParams];
                                int curPrim = 0, curRef = 0;
                                if (op.Code == OpCodeREnum.Newobj)
                                {
                                    int thisSize = targetMethod.DeclearingType is CLRType { IsNeoNullable: true } ? 0 : 4;
                                    paramInfos[0] = new StackSlotInfo { Offset = curPrim, Size = thisSize, RefOffset = curRef, RefCount = 1 };
                                    curPrim += thisSize;
                                    if (!isValueNewobj)
                                        curRef += 1;
                                }
                                for (int p = 0; p < pCnt; p++)
                                {
                                    int dstIndex = (op.Code == OpCodeREnum.Newobj) ? p + 1 : p;
                                    CLR.TypeSystem.IType paramType;
                                    if (targetMethod.HasThis && op.Code != OpCodeREnum.Newobj && p == 0)
                                    {
                                        paramType = targetMethod.DeclearingType;
                                        // ECMA-335 III.3.19: value-type instance methods receive `this`
                                        // as a managed pointer (T&). The caller's `ldloca`/`ldarga`
                                        // produces an 8-byte Ref Slot for `this` in that case, so the
                                        // callee param must be classified as byref to keep the
                                        // srcInfo.IsRef == dstInfo.IsRef ABI check consistent.
                                        if (paramType.IsValueType)
                                            paramType = paramType.MakeByRefType();
                                    }
                                    else
                                        paramType = targetMethod.Parameters[p - ((targetMethod.HasThis && op.Code != OpCodeREnum.Newobj) ? 1 : 0)];

                                    if ((isNewobj && constructedType.IsDelegate && p == 1) ||
                                        declaringClrType == typeof(System.Reflection.MethodBase) &&
                                        clrMethod.Name == "GetMethodFromHandle" ||
                                        declaringClrType == typeof(System.Runtime.CompilerServices.RuntimeHelpers) &&
                                        clrMethod.Name == "InitializeArray" && p == 1)
                                        paramType = domain.ObjectType;
                                    // CLR generic delegates erase interpreted structs to ILTypeInstance.
                                    // The interpreted target still takes the complete value by copy.
                                    if (p > 0 && clrMethod.IsDelegateInvoke && paramType.TypeForCLR == typeof(ILTypeInstance) &&
                                        frame.LocalTypes[srcRegs[p]] is ILType { IsValueType: true, IsByRef: false, IsEnum: false } valueType)
                                    {
                                        delegateParameters ??= new IType[totalParams];
                                        delegateParameters[dstIndex] = paramType = valueType;
                                    }
                                    paramInfos[dstIndex] = AllocateNeoCallParamSlot(paramType, ref curPrim, ref curRef, domain);
                                }
                                if (isValueNewobj)
                                    newobjArgumentRefCount = curRef;
                            }

                            if (paramInfos != null)
                            {
                                List<ushort> primSrc = new List<ushort>();
                                List<ushort> primDst = new List<ushort>();
                                List<ushort> primSize = new List<ushort>();
                                List<ushort> refSrc = new List<ushort>();
                                List<ushort> refDst = new List<ushort>();
                                List<(NeoValueLayout, StackSlotInfo, int)> valueArguments = null;
                                bool needsArgumentRoots = false;
                                int managedArgumentCount = 0;

                                for (int p = 0; p < pCnt; p++)
                                {
                                    var srcInfo = localInfos[srcRegs[p]];
                                    int dstIndex = (op.Code == OpCodeREnum.Newobj) ? p + 1 : p;
                                    var dstInfo = paramInfos[dstIndex];
                                    managedArgumentCount = Math.Max(managedArgumentCount, dstInfo.RefOffset + dstInfo.RefCount);
                                    var argumentType = frame.LocalTypes[srcRegs[p]];
                                    needsArgumentRoots |= argumentType is CLRType argument && !argument.IsByRef &&
                                        (argument.IsNeoNullable || dstInfo.RefCount > 0 && argument.IsValueType &&
                                         argument.StructStorage == StructStorage.Inline);

                                    if (srcInfo.IsRef != dstInfo.IsRef)
                                        throw new InvalidProgramException(
                                            $"Argument {p} ({argumentType}) does not match the Ref Slot ABI of {targetMethod}.");
                                    if (dstInfo.IsRef && (srcInfo.Size != 8 || dstInfo.Size != 8 ||
                                        srcInfo.RefCount != 0 || dstInfo.RefCount != 0))
                                        throw new InvalidProgramException(
                                            "Managed-pointer arguments must use an 8-byte Ref Slot.");

                                    if (dstInfo.Size > 0)
                                    {
                                        primSrc.Add((ushort)srcInfo.Offset);
                                        primDst.Add((ushort)dstInfo.Offset);
                                        primSize.Add((ushort)dstInfo.Size);
                                    }
                                    if (targetMethod is ILMethod && dstInfo.RefCount != 0 && argumentType.IsValueType &&
                                        !argumentType.IsByRef && !argumentType.IsPrimitive && !argumentType.IsEnum)
                                    {
                                        valueArguments ??= new List<(NeoValueLayout, StackSlotInfo, int)>();
                                        valueArguments.Add((argumentType.NeoValueLayout, dstInfo, srcInfo.RefOffset));
                                    }
                                    else
                                    {
                                        for (int r = 0; r < dstInfo.RefCount; r++)
                                        {
                                            refSrc.Add((ushort)(srcInfo.RefOffset + r));
                                            refDst.Add((ushort)(dstInfo.RefOffset + r));
                                        }
                                    }
                                }

                                NeoCallParamMap map = new NeoCallParamMap();
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
                                map.SourceRegisters = srcRegs;
                                map.Destinations = paramInfos;
#endif
                                if (op.Code == OpCodeREnum.Callvirt && targetMethod.DeclearingType.IsInterface &&
                                    (targetMethod is ILMethod || domain.SupportsILInterfaceDispatch(targetMethod.DeclearingType.TypeForCLR)))
                                {
                                    map.InterfaceSources = new StackSlotInfo[pCnt];
                                    for (int p = 0; p < pCnt; p++) map.InterfaceSources[p] = localInfos[srcRegs[p]];
                                }
                                if (targetMethod.IsDelegateInvoke && targetMethod.HasThis && !isNewobj)
                                    map.DelegateLayout = new NeoDelegateLayout(targetMethod, paramInfos, domain, delegateParameters);
                                map.ValueArguments = valueArguments?.ToArray();
                                if (targetMethod.IsDelegateInvoke || needsArgumentRoots ||
                                    targetMethod is CLRMethod bound && (bound.NullableBinding != null ||
                                        bound.RectangularArrayType != null && managedArgumentCount > 1 && !isNewobj))
                                    map.ManagedArgumentCount = managedArgumentCount;
                                if (primSrc.Count > 0)
                                {
                                    map.PrimitiveSrc = primSrc.ToArray();
                                    map.PrimitiveDst = primDst.ToArray();
                                    map.PrimitiveSize = primSize.ToArray();
                                }
                                if (refSrc.Count > 0)
                                {
                                    map.RefSrc = refSrc.ToArray();
                                    map.RefDst = refDst.ToArray();
                                }
                                if (targetMethod is CLRMethod clrTarget && clrTarget.NullableBinding?.IlComparer != null)
                                {
                                    var binding = clrTarget.NullableBinding;
                                    var layout = binding.NullableType.NeoNullableLayout;
                                    var slot = CreateNeoTemporarySlot(ref frame, layout.PayloadSize, layout.Alignment, layout.ReferenceCount);
                                    map.RedirectReceiverScratch = slot;
                                    map.RedirectReceiverOffset = binding.ComparerReceiverOffset;
                                    CommitNeoTemporarySlot(ref frame, slot);
                                    if (temporaryValueSlots == null)
                                        temporaryValueSlots = new List<(StackSlotInfo, IType)>();
                                    temporaryValueSlots.Add((slot, binding.NullableType.NeoNullableUnderlyingType));
                                }
                                if (isValueNewobj)
                                {
                                    var targetSlot = localInfos[op.Register1];
                                    map.NewobjLayout = constructedType.NeoValueLayout;
                                    var slot = CreateNeoTemporarySlot(ref frame, targetSlot.Size,
                                        map.NewobjLayout.Alignment, targetSlot.RefCount);
                                    map.NewobjScratch = slot;
                                    map.NewobjArgumentRefCount = newobjArgumentRefCount;
                                    CommitNeoTemporarySlot(ref frame, slot, newobjArgumentRefCount);
                                    if (targetMethod is CLR.Method.ILMethod)
                                    {
                                        if (temporaryValueSlots == null)
                                            temporaryValueSlots = new List<(StackSlotInfo, IType)>();
                                        temporaryValueSlots.Add((slot, constructedType));
                                    }
                                }

#if DEBUG
                                // Arguments are written before the callee can check its own frame.
                                foreach (var parameter in paramInfos)
                                    frame.MaxOutgoingBytes = Math.Max(frame.MaxOutgoingBytes, parameter.Offset + parameter.Size);
                                if (map.RedirectReceiverScratch.Size != 0)
                                    frame.MaxOutgoingBytes = Math.Max(frame.MaxOutgoingBytes, map.RedirectReceiverOffset + 8);
#endif
                                op.Operand = callParams.Count;
                                callParams.Add(map);
                            }

                            if (op.Code == OpCodeREnum.Newobj)
                            {
                                short r1 = op.Register1; // Destination
                                int off1 = localInfos[r1].Offset;
                                int ref1 = localInfos[r1].RefOffset;
                                op.DstOffset = (ushort)off1;
                                op.Operand3 = ref1;
                            }
                            else
                            {
                                if (op.Register1 >= 0)
                                {
                                    short r1 = op.Register1;
                                    op.Operand3 = localInfos[r1].RefOffset;
                                    if (targetMethod.ReturnType.IsByRef)
                                    {
                                        op.Operand3 = frame.TotalRefSize++;
                                        frame.LocalsReferenceCount++;
                                    }
                                    LowerR1(ref op, localInfos);
                                }
                            }
                        }
                        break;
                    default:
                        handled = false;
                        break;
                }
                WarnUnhandledNeoLoweringOpcode(op.Code, handled);
                body[i] = op;
            }
            int alignedSize = AlignNeoCallOffset(frame.TotalStructSize, 8);
            if (alignedSize > ushort.MaxValue)
                throw new NotSupportedException($"Frame primitive size {alignedSize} exceeds maximum byte offset {ushort.MaxValue}.");
            if (frame.TotalRefSize > ushort.MaxValue)
                throw new NotSupportedException($"Frame reference size {frame.TotalRefSize} exceeds maximum reference offset {ushort.MaxValue}.");
            if (temporaryValueSlots != null)
            {
                // Managed pointers to temporary value receivers resolve through the caller's slot layout.
                int index = localInfos.Length;
                int size = index + temporaryValueSlots.Count;
                Array.Resize(ref frame.LocalInfos, size);
                Array.Resize(ref frame.LocalTypes, size);
                Array.Resize(ref frame.LocalIsReference, size);
                foreach (var entry in temporaryValueSlots)
                {
                    frame.LocalInfos[index] = entry.Slot;
                    frame.LocalTypes[index] = entry.Type;
                    index++;
                }
            }
            frame.LocalsPrimitiveSize += alignedSize - frame.TotalStructSize;
            frame.TotalStructSize = alignedSize;
            frame.NeoExecuteBody = body;
            frame.NeoValueLayouts = valueLayouts?.ToArray();
            if (callParams.Count > 0)
            {
                frame.NeoCallParams = callParams.ToArray();
            }
        }

        static StackSlotInfo CreateNeoTemporarySlot(ref CompiledFrame frame, int size, int alignment, int refCount)
        {
            return new StackSlotInfo
            {
                Offset = AlignNeoCallOffset(frame.TotalStructSize, alignment),
                Size = size,
                RefOffset = frame.TotalRefSize,
                RefCount = refCount
            };
        }

        static void CommitNeoTemporarySlot(ref CompiledFrame frame, StackSlotInfo slot, int extraReferences = 0)
        {
            int end = slot.Offset + slot.Size;
            frame.LocalsPrimitiveSize += end - frame.TotalStructSize;
            frame.TotalStructSize = end;
            frame.TotalRefSize += slot.RefCount + extraReferences;
            frame.LocalsReferenceCount += slot.RefCount + extraReferences;
        }

        static int CacheNeoValueLayout(IType type, ref List<NeoValueLayout> layouts)
        {
            layouts ??= new List<NeoValueLayout>();
            var layout = type.NeoValueLayout;
            int index = layouts.IndexOf(layout);
            if (index >= 0)
                return index;
            layouts.Add(layout);
            return layouts.Count - 1;
        }

        static void SelectFrameNullableUnboxes(ref CompiledFrame frame, Enviorment.AppDomain domain, bool hasReturn)
        {
            var body = frame.NeoExecuteBody;
            bool hasNullableUnbox = false;
            foreach (var op in body)
            {
                if (op.Code == OpCodeREnum.Unbox && domain.GetType(op.Operand) is CLRType { IsNeoNullable: true })
                {
                    hasNullableUnbox = true;
                    break;
                }
            }
            if (!hasNullableUnbox)
                return;

            // An instruction can run twice in a frame only if control can move backward across it.
            // Exception handlers have implicit transfers, so treat those bodies conservatively.
            bool hasHandlers = frame.NeoExceptionHandlers != null;
            bool mayDeriveAddress = false;
            int[] reentry = new int[body.Length];
            if (!hasHandlers)
            {
                for (int i = 0; i < body.Length; i++)
                {
                    var op = body[i];
                    // A field address or a byref result can outlive the original pointer.
                    mayDeriveAddress |= op.Code == OpCodeREnum.Ldflda ||
                        (op.Code == OpCodeREnum.Call || op.Code == OpCodeREnum.Callvirt ||
                         op.Code == OpCodeREnum.Callvirt_IL || op.Code == OpCodeREnum.Callvirt_CLR ||
                         op.Code == OpCodeREnum.Call_Redirect) &&
                        op.Register1 >= 0 && frame.LocalInfos[op.Register1].IsRef;
                    if (op.Code == OpCodeREnum.Switch)
                    {
                        foreach (int target in frame.SwitchTargets[op.Operand])
                            MarkBackwardTransfer(reentry, i, target);
                    }
                    else if (IsBranching(op.Code) || op.Code == OpCodeREnum.Leave || op.Code == OpCodeREnum.Leave_S)
                        MarkBackwardTransfer(reentry, i, op.Operand);
                    else if (IsIntermediateBranching(op.Code))
                        MarkBackwardTransfer(reentry, i, op.Operand4);
                }
            }

            int[] uses = null;
            int backwardTransfers = 0;
            for (int i = 0; i < body.Length; i++)
            {
                backwardTransfers += reentry[i];
                ref var op = ref body[i];
                if (op.Code != OpCodeREnum.Unbox || !(domain.GetType(op.Operand) is CLRType { IsNeoNullable: true }))
                    continue;

                if (!hasHandlers && !mayDeriveAddress && backwardTransfers == 0)
                {
                    op.Code = OpCodeREnum.Unbox_NullableFrame;
                    continue;
                }

                // These operations consume the address without retaining it or producing an alias.
                if (i + 1 == body.Length || !ConsumesNullableAddress(body[i + 1], op.Register1) ||
                    domain.GetType(body[i + 1].Operand) != domain.GetType(op.Operand))
                    continue;
                if (!hasHandlers && NullableAddressDiesBeforeBranch(frame.CodeBody, i + 2, op.Register1, hasReturn))
                {
                    op.Code = OpCodeREnum.Unbox_NullableFrame;
                    continue;
                }
                if (uses == null)
                {
                    uses = new int[frame.LocalInfos.Length];
                    foreach (var original in frame.CodeBody)
                    {
                        var instruction = original;
                        if (!GetOpcodeSourceRegister(ref instruction, hasReturn, out short first, out short second, out short third))
                            continue;
                        if (first >= 0) uses[first]++;
                        if (second >= 0) uses[second]++;
                        if (third >= 0) uses[third]++;
                    }
                }
                if (uses[op.Register1] == 1)
                    op.Code = OpCodeREnum.Unbox_NullableFrame;
            }
        }

        static void MarkBackwardTransfer(int[] changes, int source, int target)
        {
            if ((uint)target < (uint)source)
            {
                changes[target]++;
                changes[source]--;
            }
        }

        static bool NullableAddressDiesBeforeBranch(OpCodeR[] body, int start, short address, bool hasReturn)
        {
            // Register slots can be reused. A straight-line overwrite ends this address's
            // lifetime even when the same register is read again with a different value.
            for (int i = start; i < body.Length; i++)
            {
                var op = body[i];
                if (GetOpcodeSourceRegister(ref op, hasReturn, out short first, out short second, out short third) &&
                    (first == address || second == address || third == address))
                    return false;
                if (op.Code == OpCodeREnum.Ret || op.Code == OpCodeREnum.Throw ||
                    GetOpcodeDestRegister(ref op, out short destination) && destination == address)
                    return true;
                if (IsBranching(op.Code) || IsIntermediateBranching(op.Code) || op.Code == OpCodeREnum.Switch ||
                    op.Code == OpCodeREnum.Leave || op.Code == OpCodeREnum.Leave_S)
                    return false;
            }
            return false;
        }

        static bool ConsumesNullableAddress(OpCodeR op, short address)
        {
            switch (op.Code)
            {
                case OpCodeREnum.Ldobj: return op.Register2 == address;
                case OpCodeREnum.Cpobj: return op.Register2 == address && op.Register1 != address;
                default: return false;
            }
        }

        static void LowerR1(ref OpCodeR op, StackSlotInfo[] localInfos)
        {
            short r1 = op.Register1;
            int off1 = localInfos[r1].Offset;
            op.DstOffset = (ushort)off1;
        }

        static StackSlotInfo[] BuildParamInfosForBodylessILMethod(CLR.Method.ILMethod ilm, int pCnt, RegisterCode opCode, Enviorment.AppDomain domain)
        {
            // 用于接口方法（无 body）等场景：按签名手工分配 param slot 布局。
            // 运行时会解析成实现方法（同签名），layout 兼容；实现方法的 CompiledFrame.ParamInfos 应产出相同 offset/size。
            bool isNewobj = opCode == OpCodeREnum.Newobj;
            int totalParams = pCnt + (isNewobj ? 1 : 0);
            var infos = new StackSlotInfo[totalParams];
            int curPrim = 0, curRef = 0;
            if (isNewobj)
            {
                infos[0] = new StackSlotInfo { Offset = curPrim, Size = 4, RefOffset = curRef, RefCount = 1 };
                curPrim += 4;
                curRef += 1;
            }
            for (int p = 0; p < pCnt; p++)
            {
                int dstIndex = isNewobj ? p + 1 : p;
                CLR.TypeSystem.IType paramType;
                if (ilm.HasThis && !isNewobj && p == 0)
                    paramType = ilm.DeclearingType.IsValueType
                        ? ilm.DeclearingType.MakeByRefType()
                        : ilm.DeclearingType;
                else
                    paramType = ilm.Parameters[p - ((ilm.HasThis && !isNewobj) ? 1 : 0)];

                if (isNewobj && ilm.DeclearingType.IsDelegate && p == 1)
                    paramType = domain.ObjectType;
                // Dispatch resolves to an IL implementation. Use its frame layout,
                // including widened narrow integers and managed pointer offsets.
                infos[dstIndex] = JITCompiler.AllocateNeoFrameSlot(paramType, ref curPrim, ref curRef, domain);
            }
            return infos;
        }

        internal static StackSlotInfo AllocateNeoCallParamSlot(CLR.TypeSystem.IType type, ref int offset, ref int refOffset, Enviorment.AppDomain domain)
        {
            StackSlotInfo slot = default;
            slot.RefOffset = refOffset;

            if (type.IsByRef)
            {
                slot.Size = 8;
                slot.RefCount = 0;
                slot.IsRef = true;
                slot.Offset = AlignNeoCallOffset(offset, 8);
                offset = slot.Offset + slot.Size;
            }
            else if (type.IsPrimitive || type.IsEnum)
            {
                IType storageType = type.IsEnum
                    ? type is ILType ilEnum ? ilEnum.FieldTypes[0] : domain.GetType(Enum.GetUnderlyingType(type.TypeForCLR))
                    : type;
                slot.Size = domain.GetPrimitiveSize(storageType);
                slot.Offset = AlignNeoCallOffset(offset, GetNeoCallNaturalAlignment(storageType, slot.Size));
                offset = slot.Offset + slot.Size;
            }
            else if (type is CLR.TypeSystem.ILType il && type.IsValueType)
            {
                slot.Size = il.TotalPrimitiveSize;
                slot.RefCount = il.TotalReferenceCount;
                slot.Offset = AlignNeoCallOffset(offset, il.NeoPrimitiveAlignment);
                offset = slot.Offset + slot.Size;
                refOffset += slot.RefCount;
            }
            else if (type is CLR.TypeSystem.CLRType clr && type.IsValueType &&
                     clr.StructStorage == CLR.TypeSystem.StructStorage.Inline)
            {
                slot.Size = clr.TotalPrimitiveSize;
                slot.RefCount = clr.TotalReferenceCount;
                slot.Offset = AlignNeoCallOffset(offset, clr.MaxAlignment);
                offset = slot.Offset + slot.Size;
                refOffset += slot.RefCount;
            }
            else if (type.IsValueType)
            {
                // Boxed CLR value types use the reference slot ABI: the primitive
                // region stores an mStack index and the ref region roots the object.
                slot.Size = 4;
                slot.RefCount = 1;
                slot.Offset = AlignNeoCallOffset(offset, 4);
                offset = slot.Offset + slot.Size;
                refOffset++;
            }
            else
            {
                slot.Size = 4;
                slot.RefCount = 1;
                slot.Offset = AlignNeoCallOffset(offset, 4);
                offset = slot.Offset + slot.Size;
                refOffset++;
            }

            return slot;
        }

        static int AlignNeoCallOffset(int offset, int alignment)
        {
            if (alignment < 1)
                alignment = 1;
            return (offset + alignment - 1) & ~(alignment - 1);
        }

        static int GetNeoCallNaturalAlignment(CLR.TypeSystem.IType type, int slotSize)
        {
            Type clrType = type.TypeForCLR;
            int alignment;
            if (clrType == typeof(long) || clrType == typeof(ulong) || clrType == typeof(double))
                alignment = 8;
            else if (clrType == typeof(IntPtr) || clrType == typeof(UIntPtr))
                alignment = IntPtr.Size;
            else if (clrType == typeof(short) || clrType == typeof(ushort) ||
                     clrType == typeof(char))
                alignment = 2;
            else if (clrType == typeof(bool) || clrType == typeof(byte) ||
                     clrType == typeof(sbyte))
                alignment = 1;
            else
                alignment = 4;
            return Math.Max(alignment, Math.Min(slotSize, 4));
        }

        static void FixBranchTargetsAfterRemove(OpCodeR[] body, int removedIndex, Dictionary<int, int[]> jumpTables, Dictionary<int, RegisterVMSymbol> symbols)
        {
            for (int i = 0; i < body.Length; i++)
            {
                var op = body[i];
                if (IsBranching(op.Code) || op.Code == OpCodeREnum.Leave || op.Code == OpCodeREnum.Leave_S)
                {
                    if (op.Operand > removedIndex)
                    {
                        op.Operand--;
                        body[i] = op;
                    }
                }
                else if (IsIntermediateBranching(op.Code))
                {
                    if (op.Operand4 > removedIndex)
                    {
                        op.Operand4--;
                        body[i] = op;
                    }
                }
                else if (op.Code == OpCodeREnum.Switch && jumpTables != null && jumpTables.TryGetValue(op.Operand, out var targets))
                {
                    for (int j = 0; j < targets.Length; j++)
                    {
                        if (targets[j] > removedIndex)
                            targets[j]--;
                    }
                }
            }

            if (symbols != null && symbols.Count > 0)
            {
                var oldSymbols = new List<KeyValuePair<int, RegisterVMSymbol>>(symbols);
                symbols.Clear();
                foreach (var item in oldSymbols)
                {
                    if (item.Key < removedIndex)
                    {
                        symbols[item.Key] = item.Value;
                    }
                    else if (item.Key > removedIndex)
                    {
                        symbols[item.Key - 1] = item.Value;
                    }
                }
            }
        }

        static void LowerR1R2(ref OpCodeR op, StackSlotInfo[] localInfos)
        {
            short r1 = op.Register1;
            short r2 = op.Register2;
            int off1 = localInfos[r1].Offset;
            int off2 = localInfos[r2].Offset;
            op.DstOffset = (ushort)off1;
            op.SrcOffset = (ushort)off2;
        }

        static void LowerR1R2R3(ref OpCodeR op, StackSlotInfo[] localInfos)
        {
            short r1 = op.Register1;
            short r2 = op.Register2;
            short r3 = op.Register3;
            int off1 = localInfos[r1].Offset;
            int off2 = localInfos[r2].Offset;
            int off3 = localInfos[r3].Offset;
            op.DstOffset = (ushort)off1;
            op.SrcOffset = (ushort)off2;
            op.OperandOffset = (ushort)off3;
        }

        static void WarnUnhandledNeoLoweringOpcode(RegisterCode code, bool handled)
        {
            // Do not throw during incremental steps because Prewarm compiles the whole assembly
        }
    }
}
#endif
