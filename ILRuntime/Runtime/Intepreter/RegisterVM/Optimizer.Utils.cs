#if ILRUNTIME_HARDENED
using RegisterCode = System.Int32;
#else
using RegisterCode = ILRuntime.Runtime.Intepreter.OpCodes.OpCodeREnum;
#endif
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using ILRuntime.Mono.Cecil;
using ILRuntime.Mono.Cecil.Cil;

using ILRuntime.CLR.TypeSystem;
using ILRuntime.CLR.Method;
using ILRuntime.Runtime.Intepreter.OpCodes;

namespace ILRuntime.Runtime.Intepreter.RegisterVM
{
    partial class Optimizer
    {
        public static bool SupportIntemediateValue(RegisterCode op)
        {
            switch (op)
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
                case OpCodeREnum.Beq:
                case OpCodeREnum.Beq_S:
                case OpCodeREnum.Bge:
                case OpCodeREnum.Bge_S:
                case OpCodeREnum.Bge_Un:
                case OpCodeREnum.Bge_Un_S:
                case OpCodeREnum.Bgt:
                case OpCodeREnum.Bgt_S:
                case OpCodeREnum.Bgt_Un:
                case OpCodeREnum.Bgt_Un_S:
                case OpCodeREnum.Bne_Un:
                case OpCodeREnum.Bne_Un_S:
                case OpCodeREnum.Ble:
                case OpCodeREnum.Ble_S:
                case OpCodeREnum.Ble_Un:
                case OpCodeREnum.Ble_Un_S:
                case OpCodeREnum.Blt:
                case OpCodeREnum.Blt_S:
                case OpCodeREnum.Blt_Un:
                case OpCodeREnum.Blt_Un_S:
                case OpCodeREnum.Ceq:
                case OpCodeREnum.Cgt:
                case OpCodeREnum.Cgt_Un:
                case OpCodeREnum.Clt:
                case OpCodeREnum.Clt_Un:
                    return true;
                default:
                    return false;
            }
        }

        public static void ReplaceRegisterWithConstant(ref OpCodeR op, ref OpCodeR constant)
        {
            switch (op.Code)
            {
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
                    op.Register3 = 0;
                    break;
                case OpCodeREnum.Beqi:
                case OpCodeREnum.Beq_S:
                case OpCodeREnum.Bgei:
                case OpCodeREnum.Bgei_Un:
                case OpCodeREnum.Bgti:
                case OpCodeREnum.Bgti_Un:
                case OpCodeREnum.Bnei_Un:
                case OpCodeREnum.Blei:
                case OpCodeREnum.Blei_Un:
                case OpCodeREnum.Blti:
                case OpCodeREnum.Blti_Un:
                    op.Register2 = 0;
                    op.Operand4 = op.Operand;
                    break;
            }

            switch (constant.Code)
            {
                case OpCodeREnum.Ldc_I4:
                case OpCodeREnum.Ldc_I4_S:
                    op.Operand = constant.Operand;
                    break;
                case OpCodeREnum.Ldc_I4_0:
                    op.Operand = 0;
                    break;
                case OpCodeREnum.Ldc_I4_1:
                    op.Operand = 1;
                    break;
                case OpCodeREnum.Ldc_I4_2:
                    op.Operand = 2;
                    break;
                case OpCodeREnum.Ldc_I4_3:
                    op.Operand = 3;
                    break;
                case OpCodeREnum.Ldc_I4_4:
                    op.Operand = 4;
                    break;
                case OpCodeREnum.Ldc_I4_5:
                    op.Operand = 5;
                    break;
                case OpCodeREnum.Ldc_I4_6:
                    op.Operand = 6;
                    break;
                case OpCodeREnum.Ldc_I4_7:
                    op.Operand = 7;
                    break;
                case OpCodeREnum.Ldc_I4_8:
                    op.Operand = 8;
                    break;
                case OpCodeREnum.Ldc_I4_M1:
                    op.Operand = -1;
                    break;
                case OpCodeREnum.Ldc_I8:
                    op.OperandLong = constant.OperandLong;
                    break;
                case OpCodeREnum.Ldc_R4:
                    op.OperandFloat = constant.OperandFloat;
                    break;
                case OpCodeREnum.Ldc_R8:
                    op.OperandDouble = constant.OperandDouble;
                    break;
            }
#if ENABLE_NEO_MODE
            // A native-width operation may consume an int32 literal (pointer
            // stride or difference). Preserve both encodings until specialization.
            if ((constant.Code == OpCodeREnum.Ldc_I4_M1 ||
                    constant.Code == OpCodeREnum.Ldc_I4_0 ||
                    constant.Code == OpCodeREnum.Ldc_I4_1 ||
                    constant.Code == OpCodeREnum.Ldc_I4_2 ||
                    constant.Code == OpCodeREnum.Ldc_I4_3 ||
                    constant.Code == OpCodeREnum.Ldc_I4_4 ||
                    constant.Code == OpCodeREnum.Ldc_I4_5 ||
                    constant.Code == OpCodeREnum.Ldc_I4_6 ||
                    constant.Code == OpCodeREnum.Ldc_I4_7 ||
                    constant.Code == OpCodeREnum.Ldc_I4_8 ||
                    constant.Code == OpCodeREnum.Ldc_I4_S ||
                    constant.Code == OpCodeREnum.Ldc_I4))
                op.OperandLong = op.Operand;
#endif
        }

        public static RegisterCode GetIntemediateValueOpcode(RegisterCode op)
        {
            switch (op)
            {
                case OpCodeREnum.Add:
                    return OpCodeREnum.Addi;
                case OpCodeREnum.Sub:
                    return OpCodeREnum.Subi;
                case OpCodeREnum.Mul:
                    return OpCodeREnum.Muli;
                case OpCodeREnum.Div:
                    return OpCodeREnum.Divi;
                case OpCodeREnum.Div_Un:
                    return OpCodeREnum.Divi_Un;
                case OpCodeREnum.Rem:
                    return OpCodeREnum.Remi;
                case OpCodeREnum.Rem_Un:
                    return OpCodeREnum.Remi_Un;
                case OpCodeREnum.And:
                    return OpCodeREnum.Andi;
                case OpCodeREnum.Or:
                    return OpCodeREnum.Ori;
                case OpCodeREnum.Xor:
                    return OpCodeREnum.Xori;
                case OpCodeREnum.Shl:
                    return OpCodeREnum.Shli;
                case OpCodeREnum.Shr:
                    return OpCodeREnum.Shri;
                case OpCodeREnum.Shr_Un:
                    return OpCodeREnum.Shri_Un;
                case OpCodeREnum.Beq:
                case OpCodeREnum.Beq_S:
                    return OpCodeREnum.Beqi;                
                case OpCodeREnum.Bge:
                case OpCodeREnum.Bge_S:
                    return OpCodeREnum.Bgei;
                case OpCodeREnum.Bge_Un:
                case OpCodeREnum.Bge_Un_S:
                    return OpCodeREnum.Bgei_Un;
                case OpCodeREnum.Bgt:
                case OpCodeREnum.Bgt_S:
                    return OpCodeREnum.Bgti;
                case OpCodeREnum.Bgt_Un:
                case OpCodeREnum.Bgt_Un_S:
                    return OpCodeREnum.Bgti_Un;
                case OpCodeREnum.Bne_Un:
                case OpCodeREnum.Bne_Un_S:
                    return OpCodeREnum.Bnei_Un;
                case OpCodeREnum.Ble:
                case OpCodeREnum.Ble_S:
                    return OpCodeREnum.Blei;
                case OpCodeREnum.Ble_Un:
                case OpCodeREnum.Ble_Un_S:
                    return OpCodeREnum.Blei_Un;
                case OpCodeREnum.Blt:
                case OpCodeREnum.Blt_S:
                    return OpCodeREnum.Blti;
                case OpCodeREnum.Blt_Un:
                case OpCodeREnum.Blt_Un_S:
                    return OpCodeREnum.Blti_Un;
                case OpCodeREnum.Ceq:
                    return OpCodeREnum.Ceqi;
                case OpCodeREnum.Cgt:
                    return OpCodeREnum.Cgti;
                case OpCodeREnum.Cgt_Un:
                    return OpCodeREnum.Cgti_Un;
                case OpCodeREnum.Clt:
                    return OpCodeREnum.Clti;
                case OpCodeREnum.Clt_Un:
                    return OpCodeREnum.Clti_Un;
                default:
                    throw new NotSupportedException();
            }
        }

        public static bool SupportOperandSwap(RegisterCode op)
        {
            switch (op)
            {
                case OpCodeREnum.Add:
                case OpCodeREnum.Mul:
                case OpCodeREnum.And:
                case OpCodeREnum.Or:
                case OpCodeREnum.Xor:
                case OpCodeREnum.Beq:
                case OpCodeREnum.Beq_S:
                case OpCodeREnum.Bne_Un:
                case OpCodeREnum.Bne_Un_S:
                case OpCodeREnum.Ceq:
                    return true;
                default:
                    return false;
            }
        }

        public static bool HasInverseOpcode(RegisterCode op)
        {
            switch (op)
            {
                case OpCodeREnum.Bge:
                case OpCodeREnum.Bge_S:
                case OpCodeREnum.Bge_Un:
                case OpCodeREnum.Bge_Un_S:
                case OpCodeREnum.Bgt:
                case OpCodeREnum.Bgt_S:
                case OpCodeREnum.Bgt_Un:
                case OpCodeREnum.Bgt_Un_S:
                case OpCodeREnum.Ble:
                case OpCodeREnum.Ble_S:
                case OpCodeREnum.Ble_Un:
                case OpCodeREnum.Ble_Un_S:
                case OpCodeREnum.Blt:
                case OpCodeREnum.Blt_S:
                case OpCodeREnum.Blt_Un:
                case OpCodeREnum.Blt_Un_S:
                case OpCodeREnum.Cgt:
                case OpCodeREnum.Cgt_Un:
                case OpCodeREnum.Clt:
                case OpCodeREnum.Clt_Un:
                    return true;
                default:
                    return false;
            }
        }

        public static RegisterCode GetInverseOpcode(RegisterCode op)
        {
            switch (op)
            {
                case OpCodeREnum.Bge:
                case OpCodeREnum.Bge_S:
                    return OpCodeREnum.Ble;
                case OpCodeREnum.Bge_Un:
                case OpCodeREnum.Bge_Un_S:
                    return OpCodeREnum.Ble_Un;
                case OpCodeREnum.Bgt:
                case OpCodeREnum.Bgt_S:
                    return OpCodeREnum.Blt;
                case OpCodeREnum.Bgt_Un:
                case OpCodeREnum.Bgt_Un_S:
                    return OpCodeREnum.Blt_Un;
                case OpCodeREnum.Ble:
                case OpCodeREnum.Ble_S:
                    return OpCodeREnum.Bge;
                case OpCodeREnum.Ble_Un:
                case OpCodeREnum.Ble_Un_S:
                    return OpCodeREnum.Bge_Un;
                case OpCodeREnum.Blt:
                case OpCodeREnum.Blt_S:
                    return OpCodeREnum.Bgt;
                case OpCodeREnum.Blt_Un:
                case OpCodeREnum.Blt_Un_S:
                    return OpCodeREnum.Bgt_Un;
                case OpCodeREnum.Cgt:
                    return OpCodeREnum.Clt;
                case OpCodeREnum.Clt:
                    return OpCodeREnum.Cgt;
                case OpCodeREnum.Clt_Un:
                    return OpCodeREnum.Cgt_Un;
                default:
                    throw new NotSupportedException();
            }
        }

        public static bool IsLoadConstant(RegisterCode op)
        {
            switch (op)
            {
                case OpCodeREnum.Ldc_I4:
                case OpCodeREnum.Ldc_I4_0:
                case OpCodeREnum.Ldc_I4_1:
                case OpCodeREnum.Ldc_I4_2:
                case OpCodeREnum.Ldc_I4_3:
                case OpCodeREnum.Ldc_I4_4:
                case OpCodeREnum.Ldc_I4_5:
                case OpCodeREnum.Ldc_I4_6:
                case OpCodeREnum.Ldc_I4_7:
                case OpCodeREnum.Ldc_I4_8:
                case OpCodeREnum.Ldc_I4_M1:
                case OpCodeREnum.Ldc_I4_S:
                case OpCodeREnum.Ldc_I8:
                case OpCodeREnum.Ldc_R4:
                case OpCodeREnum.Ldc_R8:
                    return true;
                default:
                    return false;
            }
        }
        public static bool IsBranching(RegisterCode op)
        {
#if ENABLE_NEO_MODE
            op = NeoNormalizeOpCode(op);
#endif
            switch (op)
            {
                case OpCodeREnum.Br_S:
                case OpCodeREnum.Br:
                case OpCodeREnum.Brtrue:
                case OpCodeREnum.Brtrue_S:
                case OpCodeREnum.Brfalse:
                case OpCodeREnum.Brfalse_S:
                case OpCodeREnum.Blt:
                case OpCodeREnum.Blt_S:
                case OpCodeREnum.Blt_Un:
                case OpCodeREnum.Blt_Un_S:
                case OpCodeREnum.Ble:
                case OpCodeREnum.Ble_S:
                case OpCodeREnum.Ble_Un:
                case OpCodeREnum.Ble_Un_S:
                case OpCodeREnum.Bgt:
                case OpCodeREnum.Bgt_S:
                case OpCodeREnum.Bgt_Un:
                case OpCodeREnum.Bgt_Un_S:
                case OpCodeREnum.Bge:
                case OpCodeREnum.Bge_S:
                case OpCodeREnum.Bge_Un:
                case OpCodeREnum.Bge_Un_S:
                case OpCodeREnum.Beq:
                case OpCodeREnum.Beq_S:
                case OpCodeREnum.Bne_Un:
                case OpCodeREnum.Bne_Un_S:
                    return true;
            }
            return false;
        }
        public static bool IsIntermediateBranching(RegisterCode op)
        {
#if ENABLE_NEO_MODE
            op = NeoNormalizeOpCode(op);
#endif
            switch (op)
            {
                case OpCodeREnum.Beqi:
                case OpCodeREnum.Beq_S:
                case OpCodeREnum.Bgei:
                case OpCodeREnum.Bgei_Un:
                case OpCodeREnum.Bgti:
                case OpCodeREnum.Bgti_Un:
                case OpCodeREnum.Bnei_Un:
                case OpCodeREnum.Blei:
                case OpCodeREnum.Blei_Un:
                case OpCodeREnum.Blti:
                case OpCodeREnum.Blti_Un:
                    return true;
            }
            return false;
        }
        public static bool GetOpcodeSourceRegister(ref OpCodeR op, bool hasReturn, out short r1, out short r2, out short r3)
        {
            r1 = -1;
            r2 = -1;
            r3 = -1;
#if ENABLE_NEO_MODE
            switch (NeoNormalizeOpCode(op.Code))
#else
            switch (op.Code)
#endif
            {
                case OpCodeREnum.Move:
                case OpCodeREnum.Conv_I:
                case OpCodeREnum.Conv_I1:
                case OpCodeREnum.Conv_I2:
                case OpCodeREnum.Conv_I4:
                case OpCodeREnum.Conv_I8:
                case OpCodeREnum.Conv_Ovf_I:
                case OpCodeREnum.Conv_Ovf_I1:
                case OpCodeREnum.Conv_Ovf_I1_Un:
                case OpCodeREnum.Conv_Ovf_I2:
                case OpCodeREnum.Conv_Ovf_I2_Un:
                case OpCodeREnum.Conv_Ovf_I4:
                case OpCodeREnum.Conv_Ovf_I4_Un:
                case OpCodeREnum.Conv_Ovf_I8:
                case OpCodeREnum.Conv_Ovf_I8_Un:
                case OpCodeREnum.Conv_Ovf_I_Un:
                case OpCodeREnum.Conv_Ovf_U:
                case OpCodeREnum.Conv_Ovf_U1:
                case OpCodeREnum.Conv_Ovf_U1_Un:
                case OpCodeREnum.Conv_Ovf_U2:
                case OpCodeREnum.Conv_Ovf_U2_Un:
                case OpCodeREnum.Conv_Ovf_U4:
                case OpCodeREnum.Conv_Ovf_U4_Un:
                case OpCodeREnum.Conv_Ovf_U8:
                case OpCodeREnum.Conv_Ovf_U8_Un:
                case OpCodeREnum.Conv_Ovf_U_Un:
                case OpCodeREnum.Conv_R4:
                case OpCodeREnum.Conv_R8:
                case OpCodeREnum.Conv_R_Un:
                case OpCodeREnum.Conv_U:
                case OpCodeREnum.Conv_U1:
                case OpCodeREnum.Conv_U2:
                case OpCodeREnum.Conv_U4:
                case OpCodeREnum.Conv_U8:
                case OpCodeREnum.Not:
                case OpCodeREnum.Neg:
                case OpCodeREnum.Box:
                case OpCodeREnum.Unbox:
                case OpCodeREnum.Unbox_Any:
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
                case OpCodeREnum.Ldobj:
                case OpCodeREnum.Ldloca:
                case OpCodeREnum.Ldloca_S:
                case OpCodeREnum.Ldarg_S:
                case OpCodeREnum.Ldarga:
                case OpCodeREnum.Ldarga_S:
                case OpCodeREnum.Ldlen:
                case OpCodeREnum.Newarr:
                case OpCodeREnum.Ldfld:
                case OpCodeREnum.Ldflda:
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
                case OpCodeREnum.Ldfld_Value:
                case OpCodeREnum.Ldvirtftn:
                case OpCodeREnum.Isinst:
                case OpCodeREnum.Castclass:
                    r1 = op.Register2;
                    return true;
                case OpCodeREnum.Stind_I:
                case OpCodeREnum.Stind_I1:
                case OpCodeREnum.Stind_I2:
                case OpCodeREnum.Stind_I4:
                case OpCodeREnum.Stind_I8:
                case OpCodeREnum.Stind_R4:
                case OpCodeREnum.Stind_R8:
                case OpCodeREnum.Stind_Ref:
                case OpCodeREnum.Stobj:
#if ENABLE_NEO_MODE
                case OpCodeREnum.Cpobj:
#endif
                case OpCodeREnum.Stfld:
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
                case OpCodeREnum.Stfld_Value:
                    r1 = op.Register1;
                    r2 = op.Register2;
                    return true;
                case OpCodeREnum.Ldc_I4_0:
                case OpCodeREnum.Ldc_I4_1:
                case OpCodeREnum.Ldc_I4_2:
                case OpCodeREnum.Ldc_I4_3:
                case OpCodeREnum.Ldc_I4_4:
                case OpCodeREnum.Ldc_I4_5:
                case OpCodeREnum.Ldc_I4_6:
                case OpCodeREnum.Ldc_I4_7:
                case OpCodeREnum.Ldc_I4_8:
                case OpCodeREnum.Ldc_I4_M1:
                case OpCodeREnum.EnterCatch:
                case OpCodeREnum.Sizeof:
                case OpCodeREnum.Ldnull:
                case OpCodeREnum.Ldc_I4:
                case OpCodeREnum.Ldc_I4_S:
                case OpCodeREnum.Ldc_I8:
                case OpCodeREnum.Ldc_R4:
                case OpCodeREnum.Ldc_R8:
                case OpCodeREnum.Ldstr:
                case OpCodeREnum.Ldtoken:
                case OpCodeREnum.Ldftn:
                case OpCodeREnum.Ldsfld:
                case OpCodeREnum.Ldsflda:
                case OpCodeREnum.Constrained:
                    return false;
                case OpCodeREnum.Callvirt:
                case OpCodeREnum.Callvirt_IL:
                case OpCodeREnum.Callvirt_CLR:
                case OpCodeREnum.Call_Redirect:
                case OpCodeREnum.Call:
                case OpCodeREnum.Newobj:
                    r1 = op.Register2;
                    r2 = op.Register3;
                    r3 = op.Register4;
                    return true;

                case OpCodeREnum.Br_S:
                case OpCodeREnum.Br:
                case OpCodeREnum.Nop:
                case OpCodeREnum.InlineStart:
                case OpCodeREnum.InlineEnd:
                case OpCodeREnum.Readonly:
                case OpCodeREnum.Leave:
                case OpCodeREnum.Leave_S:
                case OpCodeREnum.Endfinally:
                case OpCodeREnum.Volatile:
                case OpCodeREnum.Rethrow:
                    return false;
                case OpCodeREnum.Brtrue:
                case OpCodeREnum.Brtrue_S:
                case OpCodeREnum.Brfalse:
                case OpCodeREnum.Brfalse_S:
                case OpCodeREnum.Push:
                case OpCodeREnum.Initobj:
                case OpCodeREnum.CheckCallReceiver:
                case OpCodeREnum.Endfilter:
                case OpCodeREnum.Throw:
                case OpCodeREnum.Stsfld:
                case OpCodeREnum.Switch:
                case OpCodeREnum.Beqi:
                case OpCodeREnum.Bgei:
                case OpCodeREnum.Bgei_Un:
                case OpCodeREnum.Bgti:
                case OpCodeREnum.Bgti_Un:
                case OpCodeREnum.Bnei_Un:
                case OpCodeREnum.Blei:
                case OpCodeREnum.Blei_Un:
                case OpCodeREnum.Blti:
                case OpCodeREnum.Blti_Un:
                    r1 = op.Register1;
                    return true;
                case OpCodeREnum.Blt:
                case OpCodeREnum.Blt_S:
                case OpCodeREnum.Blt_Un:
                case OpCodeREnum.Blt_Un_S:
                case OpCodeREnum.Ble:
                case OpCodeREnum.Ble_S:
                case OpCodeREnum.Ble_Un:
                case OpCodeREnum.Ble_Un_S:
                case OpCodeREnum.Bgt:
                case OpCodeREnum.Bgt_S:
                case OpCodeREnum.Bgt_Un:
                case OpCodeREnum.Bgt_Un_S:
                case OpCodeREnum.Bge:
                case OpCodeREnum.Bge_S:
                case OpCodeREnum.Bge_Un:
                case OpCodeREnum.Bge_Un_S:
                case OpCodeREnum.Beq:
                case OpCodeREnum.Beq_S:
                case OpCodeREnum.Bne_Un:
                case OpCodeREnum.Bne_Un_S:
                    r1 = op.Register1;
                    r2 = op.Register2;
                    return true;
                case OpCodeREnum.Add:
                case OpCodeREnum.Add_Ovf:
                case OpCodeREnum.Add_Ovf_Un:
                case OpCodeREnum.Sub:
                case OpCodeREnum.Sub_Ovf:
                case OpCodeREnum.Sub_Ovf_Un:
                case OpCodeREnum.Mul:
                case OpCodeREnum.Mul_Ovf:
                case OpCodeREnum.Mul_Ovf_Un:
                case OpCodeREnum.Div:
                case OpCodeREnum.Div_Un:
                case OpCodeREnum.Rem:
                case OpCodeREnum.Rem_Un:
                case OpCodeREnum.Xor:
                case OpCodeREnum.And:
                case OpCodeREnum.Or:
                case OpCodeREnum.Shl:
                case OpCodeREnum.Shr:
                case OpCodeREnum.Shr_Un:
                case OpCodeREnum.Clt:
                case OpCodeREnum.Clt_Un:
                case OpCodeREnum.Cgt:
                case OpCodeREnum.Cgt_Un:
                case OpCodeREnum.Ceq:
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
                    r1 = op.Register2;
                    r2 = op.Register3;
                    return true;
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
                    r1 = op.Register2;
                    return true;
                case OpCodeREnum.Stelem_I:
                case OpCodeREnum.Stelem_I1:
                case OpCodeREnum.Stelem_I2:
                case OpCodeREnum.Stelem_I4:
                case OpCodeREnum.Stelem_I8:
                case OpCodeREnum.Stelem_R4:
                case OpCodeREnum.Stelem_R8:
                case OpCodeREnum.Stelem_Ref:
                case OpCodeREnum.Stelem_Any:
                    r1 = op.Register1;
                    r2 = op.Register2;
                    r3 = op.Register3;
                    return true;
                case OpCodeREnum.Ret:
                    if (hasReturn)
                    {
                        r1 = op.Register1;
                        return true;
                    }
                    else
                        return false;
                default:
                    throw new NotImplementedException();
            }
        }

        public static bool GetOpcodeDestRegister(ref OpCodes.OpCodeR op, out short r1)
        {
            r1 = -1;
#if ENABLE_NEO_MODE
            switch (NeoNormalizeOpCode(op.Code))
#else
            switch (op.Code)
#endif
            {
                case OpCodes.OpCodeREnum.Move:
                case OpCodeREnum.Conv_I:
                case OpCodeREnum.Conv_I1:
                case OpCodeREnum.Conv_I2:
                case OpCodeREnum.Conv_I4:
                case OpCodeREnum.Conv_I8:
                case OpCodeREnum.Conv_Ovf_I:
                case OpCodeREnum.Conv_Ovf_I1:
                case OpCodeREnum.Conv_Ovf_I1_Un:
                case OpCodeREnum.Conv_Ovf_I2:
                case OpCodeREnum.Conv_Ovf_I2_Un:
                case OpCodeREnum.Conv_Ovf_I4:
                case OpCodeREnum.Conv_Ovf_I4_Un:
                case OpCodeREnum.Conv_Ovf_I8:
                case OpCodeREnum.Conv_Ovf_I8_Un:
                case OpCodeREnum.Conv_Ovf_I_Un:
                case OpCodeREnum.Conv_Ovf_U:
                case OpCodeREnum.Conv_Ovf_U1:
                case OpCodeREnum.Conv_Ovf_U1_Un:
                case OpCodeREnum.Conv_Ovf_U2:
                case OpCodeREnum.Conv_Ovf_U2_Un:
                case OpCodeREnum.Conv_Ovf_U4:
                case OpCodeREnum.Conv_Ovf_U4_Un:
                case OpCodeREnum.Conv_Ovf_U8:
                case OpCodeREnum.Conv_Ovf_U8_Un:
                case OpCodeREnum.Conv_Ovf_U_Un:
                case OpCodeREnum.Conv_R4:
                case OpCodeREnum.Conv_R8:
                case OpCodeREnum.Conv_R_Un:
                case OpCodeREnum.Conv_U:
                case OpCodeREnum.Conv_U1:
                case OpCodeREnum.Conv_U2:
                case OpCodeREnum.Conv_U4:
                case OpCodeREnum.Conv_U8:
                case OpCodeREnum.Not:
                case OpCodeREnum.Neg:
                case OpCodeREnum.Box:
                case OpCodeREnum.Unbox:
                case OpCodeREnum.Unbox_Any:
                case OpCodeREnum.Ldc_I4_0:
                case OpCodeREnum.Ldc_I4_1:
                case OpCodeREnum.Ldc_I4_2:
                case OpCodeREnum.Ldc_I4_3:
                case OpCodeREnum.Ldc_I4_4:
                case OpCodeREnum.Ldc_I4_5:
                case OpCodeREnum.Ldc_I4_6:
                case OpCodeREnum.Ldc_I4_7:
                case OpCodeREnum.Ldc_I4_8:
                case OpCodeREnum.Ldc_I4_M1:
                case OpCodeREnum.EnterCatch:
                case OpCodeREnum.Sizeof:
                case OpCodeREnum.Ldnull:
                case OpCodeREnum.Ldc_I4:
                case OpCodeREnum.Ldc_I4_S:
                case OpCodeREnum.Ldc_I8:
                case OpCodeREnum.Ldc_R4:
                case OpCodeREnum.Ldc_R8:
                case OpCodeREnum.Ldstr:
                case OpCodeREnum.Call_Redirect:
                case OpCodeREnum.Callvirt:
                case OpCodeREnum.Callvirt_IL:
                case OpCodeREnum.Callvirt_CLR:
                case OpCodeREnum.Call:
                case OpCodeREnum.Newobj:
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
                case OpCodeREnum.Ldobj:
                case OpCodeREnum.Ldloca:
                case OpCodeREnum.Ldloca_S:
                case OpCodeREnum.Ldarg_S:
                case OpCodeREnum.Ldarga:
                case OpCodeREnum.Ldarga_S:
                case OpCodeREnum.Ldlen:
                case OpCodeREnum.Newarr:
                case OpCodeREnum.Ldfld:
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
                case OpCodeREnum.Ldfld_Value:
                case OpCodeREnum.Ldflda:
                case OpCodeREnum.Ldtoken:
                case OpCodeREnum.Isinst:
                case OpCodeREnum.Castclass:
                case OpCodeREnum.Ldsfld:
                case OpCodeREnum.Ldsflda:
                case OpCodeREnum.Ldftn:
                case OpCodeREnum.Ldvirtftn:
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
                    r1 = op.Register1;
                    return true;
                case OpCodeREnum.Br_S:
                case OpCodeREnum.Br:
                case OpCodeREnum.Brtrue:
                case OpCodeREnum.Brtrue_S:
                case OpCodeREnum.Brfalse:
                case OpCodeREnum.Brfalse_S:
                case OpCodeREnum.Switch:
                case OpCodeREnum.Blt:
                case OpCodeREnum.Blt_S:
                case OpCodeREnum.Blt_Un:
                case OpCodeREnum.Blt_Un_S:
                case OpCodeREnum.Ble:
                case OpCodeREnum.Ble_S:
                case OpCodeREnum.Ble_Un:
                case OpCodeREnum.Ble_Un_S:
                case OpCodeREnum.Bgt:
                case OpCodeREnum.Bgt_S:
                case OpCodeREnum.Bgt_Un:
                case OpCodeREnum.Bgt_Un_S:
                case OpCodeREnum.Bge:
                case OpCodeREnum.Bge_S:
                case OpCodeREnum.Bge_Un:
                case OpCodeREnum.Bge_Un_S:
                case OpCodeREnum.Beq:
                case OpCodeREnum.Beq_S:
                case OpCodeREnum.Bne_Un:
                case OpCodeREnum.Bne_Un_S:
                case OpCodeREnum.Nop:
                case OpCodeREnum.Constrained:
                case OpCodeREnum.Ret:
                case OpCodeREnum.Push:
                case OpCodeREnum.Initobj:
                case OpCodeREnum.InlineStart:
                case OpCodeREnum.InlineEnd:
                case OpCodeREnum.Stind_I:
                case OpCodeREnum.Stind_I1:
                case OpCodeREnum.Stind_I2:
                case OpCodeREnum.Stind_I4:
                case OpCodeREnum.Stind_I8:
                case OpCodeREnum.Stind_R4:
                case OpCodeREnum.Stind_R8:
                case OpCodeREnum.Stind_Ref:
                case OpCodeREnum.Stobj:
#if ENABLE_NEO_MODE
                case OpCodeREnum.Cpobj:
#endif
                case OpCodeREnum.Stelem_I:
                case OpCodeREnum.Stelem_I1:
                case OpCodeREnum.Stelem_I2:
                case OpCodeREnum.Stelem_I4:
                case OpCodeREnum.Stelem_I8:
                case OpCodeREnum.Stelem_R4:
                case OpCodeREnum.Stelem_R8:
                case OpCodeREnum.Stelem_Ref:
                case OpCodeREnum.Stelem_Any:
                case OpCodeREnum.Stfld:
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
                case OpCodeREnum.Stfld_Value:
                case OpCodeREnum.Stsfld:
                case OpCodeREnum.CheckCallReceiver:
                case OpCodeREnum.Endfilter:
                case OpCodeREnum.Throw:
                case OpCodeREnum.Readonly:
                case OpCodeREnum.Leave:
                case OpCodeREnum.Leave_S:
                case OpCodeREnum.Endfinally:
                case OpCodeREnum.Volatile:
                case OpCodeREnum.Rethrow:
                case OpCodeREnum.Beqi:
                case OpCodeREnum.Bgei:
                case OpCodeREnum.Bgei_Un:
                case OpCodeREnum.Bgti:
                case OpCodeREnum.Bgti_Un:
                case OpCodeREnum.Bnei_Un:
                case OpCodeREnum.Blei:
                case OpCodeREnum.Blei_Un:
                case OpCodeREnum.Blti:
                case OpCodeREnum.Blti_Un:
                    return false;
                case OpCodeREnum.Add:
                case OpCodeREnum.Add_Ovf:
                case OpCodeREnum.Add_Ovf_Un:
                case OpCodeREnum.Sub:
                case OpCodeREnum.Sub_Ovf:
                case OpCodeREnum.Sub_Ovf_Un:
                case OpCodeREnum.Mul:
                case OpCodeREnum.Mul_Ovf:
                case OpCodeREnum.Mul_Ovf_Un:
                case OpCodeREnum.Div:
                case OpCodeREnum.Div_Un:
                case OpCodeREnum.Rem:
                case OpCodeREnum.Rem_Un:
                case OpCodeREnum.Xor:
                case OpCodeREnum.And:
                case OpCodeREnum.Or:
                case OpCodeREnum.Shl:
                case OpCodeREnum.Shr:
                case OpCodeREnum.Shr_Un:
                case OpCodeREnum.Clt:
                case OpCodeREnum.Clt_Un:
                case OpCodeREnum.Cgt:
                case OpCodeREnum.Cgt_Un:
                case OpCodeREnum.Ceq:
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
                    r1 = op.Register1;
                    return true;
                default:
                    throw new NotImplementedException(string.Format("GetOpcodeDestRegister does not support opcode {0}", op.Code));
            }
        }

        static bool CanReplaceOpcodeSource(ref OpCodes.OpCodeR op, int idx)
        {
            switch (op.Code)
            {
                case OpCodeREnum.Ldloca:
                case OpCodeREnum.Ldloca_S:
                case OpCodeREnum.Ldarga:
                case OpCodeREnum.Ldarga_S:
                    return false;
            }
            return true;
        }

        static void ReplaceOpcodeSource(ref OpCodes.OpCodeR op, int idx, short src)
        {
#if ENABLE_NEO_MODE
            switch (NeoNormalizeOpCode(op.Code))
#else
            switch (op.Code)
#endif
            {
                case OpCodes.OpCodeREnum.Move:
                case OpCodeREnum.Conv_I:
                case OpCodeREnum.Conv_I1:
                case OpCodeREnum.Conv_I2:
                case OpCodeREnum.Conv_I4:
                case OpCodeREnum.Conv_I8:
                case OpCodeREnum.Conv_Ovf_I:
                case OpCodeREnum.Conv_Ovf_I1:
                case OpCodeREnum.Conv_Ovf_I1_Un:
                case OpCodeREnum.Conv_Ovf_I2:
                case OpCodeREnum.Conv_Ovf_I2_Un:
                case OpCodeREnum.Conv_Ovf_I4:
                case OpCodeREnum.Conv_Ovf_I4_Un:
                case OpCodeREnum.Conv_Ovf_I8:
                case OpCodeREnum.Conv_Ovf_I8_Un:
                case OpCodeREnum.Conv_Ovf_I_Un:
                case OpCodeREnum.Conv_Ovf_U:
                case OpCodeREnum.Conv_Ovf_U1:
                case OpCodeREnum.Conv_Ovf_U1_Un:
                case OpCodeREnum.Conv_Ovf_U2:
                case OpCodeREnum.Conv_Ovf_U2_Un:
                case OpCodeREnum.Conv_Ovf_U4:
                case OpCodeREnum.Conv_Ovf_U4_Un:
                case OpCodeREnum.Conv_Ovf_U8:
                case OpCodeREnum.Conv_Ovf_U8_Un:
                case OpCodeREnum.Conv_Ovf_U_Un:
                case OpCodeREnum.Conv_R4:
                case OpCodeREnum.Conv_R8:
                case OpCodeREnum.Conv_R_Un:
                case OpCodeREnum.Conv_U:
                case OpCodeREnum.Conv_U1:
                case OpCodeREnum.Conv_U2:
                case OpCodeREnum.Conv_U4:
                case OpCodeREnum.Conv_U8:
                case OpCodeREnum.Not:
                case OpCodeREnum.Neg:
                case OpCodeREnum.Box:
                case OpCodeREnum.Unbox:
                case OpCodeREnum.Unbox_Any:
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
                case OpCodeREnum.Ldobj:
                case OpCodeREnum.Ldloca:
                case OpCodeREnum.Ldloca_S:
                case OpCodeREnum.Ldarg_S:
                case OpCodeREnum.Ldarga:
                case OpCodeREnum.Ldarga_S:
                case OpCodeREnum.Ldlen:
                case OpCodeREnum.Newarr:
                case OpCodeREnum.Ldfld:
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
                case OpCodeREnum.Ldfld_Value:
                case OpCodeREnum.Ldflda:
                case OpCodeREnum.Ldvirtftn:
                case OpCodeREnum.Isinst:
                case OpCodeREnum.Castclass:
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
                    op.Register2 = src;
                    break;

                case OpCodeREnum.Stind_I:
                case OpCodeREnum.Stind_I1:
                case OpCodeREnum.Stind_I2:
                case OpCodeREnum.Stind_I4:
                case OpCodeREnum.Stind_I8:
                case OpCodeREnum.Stind_R4:
                case OpCodeREnum.Stind_R8:
                case OpCodeREnum.Stind_Ref:
                case OpCodeREnum.Stobj:
#if ENABLE_NEO_MODE
                case OpCodeREnum.Cpobj:
#endif
                case OpCodeREnum.Stfld:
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
                case OpCodeREnum.Stfld_Value:
                    switch (idx)
                    {
                        case 0:
                            op.Register1 = src;
                            break;
                        case 1:
                            op.Register2 = src;
                            break;
                        default:
                            throw new NotSupportedException();
                    }
                    break;
                case OpCodeREnum.Add:
                case OpCodeREnum.Add_Ovf:
                case OpCodeREnum.Add_Ovf_Un:
                case OpCodeREnum.Sub:
                case OpCodeREnum.Sub_Ovf:
                case OpCodeREnum.Sub_Ovf_Un:
                case OpCodeREnum.Mul:
                case OpCodeREnum.Mul_Ovf:
                case OpCodeREnum.Mul_Ovf_Un:
                case OpCodeREnum.Div:
                case OpCodeREnum.Div_Un:
                case OpCodeREnum.Rem:
                case OpCodeREnum.Rem_Un:
                case OpCodeREnum.Xor:
                case OpCodeREnum.And:
                case OpCodeREnum.Or:
                case OpCodeREnum.Shl:
                case OpCodeREnum.Shr:
                case OpCodeREnum.Shr_Un:
                case OpCodeREnum.Clt:
                case OpCodeREnum.Clt_Un:
                case OpCodeREnum.Cgt:
                case OpCodeREnum.Cgt_Un:
                case OpCodeREnum.Ceq:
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
                    switch (idx)
                    {
                        case 0:
                            op.Register2 = src;
                            break;
                        case 1:
                            op.Register3 = src;
                            break;
                        default:
                            throw new NotSupportedException();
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
                    switch (idx)
                    {
                        case 0:
                            op.Register1 = src;
                            break;
                        case 1:
                            op.Register2 = src;
                            break;
                        case 2:
                            op.Register3 = src;
                            break;
                        default:
                            throw new NotSupportedException();
                    }
                    break;
                case OpCodeREnum.Call:
                case OpCodeREnum.Callvirt:
                case OpCodeREnum.Callvirt_IL:
                case OpCodeREnum.Callvirt_CLR:
                case OpCodeREnum.Call_Redirect:
                case OpCodeREnum.Newobj:

                    switch (idx)
                    {
                        case 0:
                            op.Register2 = src;
                            break;
                        case 1:
                            op.Register3 = src;
                            break;
                        case 2:
                            op.Register4 = src;
                            break;
                        default:
                            throw new NotSupportedException();
                    }
                    break;
                case OpCodeREnum.Brtrue:
                case OpCodeREnum.Brtrue_S:
                case OpCodeREnum.Brfalse:
                case OpCodeREnum.Brfalse_S:
                case OpCodeREnum.Switch:
                case OpCodeREnum.Push:
                case OpCodeREnum.CheckCallReceiver:
                case OpCodeREnum.Endfilter:
                case OpCodeREnum.Throw:
                case OpCodeREnum.Stsfld:
                case OpCodeREnum.Initobj:
                case OpCodeREnum.Beqi:
                case OpCodeREnum.Bgei:
                case OpCodeREnum.Bgei_Un:
                case OpCodeREnum.Bgti:
                case OpCodeREnum.Bgti_Un:
                case OpCodeREnum.Bnei_Un:
                case OpCodeREnum.Blei:
                case OpCodeREnum.Blei_Un:
                case OpCodeREnum.Blti:
                case OpCodeREnum.Blti_Un:
                    op.Register1 = src;
                    break;
                case OpCodeREnum.Blt:
                case OpCodeREnum.Blt_S:
                case OpCodeREnum.Blt_Un:
                case OpCodeREnum.Blt_Un_S:
                case OpCodeREnum.Ble:
                case OpCodeREnum.Ble_S:
                case OpCodeREnum.Ble_Un:
                case OpCodeREnum.Ble_Un_S:
                case OpCodeREnum.Bgt:
                case OpCodeREnum.Bgt_S:
                case OpCodeREnum.Bgt_Un:
                case OpCodeREnum.Bgt_Un_S:
                case OpCodeREnum.Bge:
                case OpCodeREnum.Bge_S:
                case OpCodeREnum.Bge_Un:
                case OpCodeREnum.Bge_Un_S:
                case OpCodeREnum.Beq:
                case OpCodeREnum.Beq_S:
                case OpCodeREnum.Bne_Un:
                case OpCodeREnum.Bne_Un_S:
                    switch (idx)
                    {
                        case 0:
                            op.Register1 = src;
                            break;
                        case 1:
                            op.Register2 = src;
                            break;
                        default:
                            throw new NotSupportedException();
                    }
                    break;
                case OpCodeREnum.Ret:
                    op.Register1 = src;
                    break;
                default:
                    throw new NotImplementedException();
            }
        }
        static void ReplaceOpcodeDest(ref OpCodes.OpCodeR op, short dst)
        {
#if ENABLE_NEO_MODE
            switch (NeoNormalizeOpCode(op.Code))
#else
            switch (op.Code)
#endif
            {
                case OpCodes.OpCodeREnum.Move:
                case OpCodeREnum.Ldc_I4_0:
                case OpCodeREnum.Ldc_I4_1:
                case OpCodeREnum.Ldc_I4_2:
                case OpCodeREnum.Ldc_I4_3:
                case OpCodeREnum.Ldc_I4_4:
                case OpCodeREnum.Ldc_I4_5:
                case OpCodeREnum.Ldc_I4_6:
                case OpCodeREnum.Ldc_I4_7:
                case OpCodeREnum.Ldc_I4_8:
                case OpCodeREnum.Ldc_I4_M1:
                case OpCodeREnum.EnterCatch:
                case OpCodeREnum.Sizeof:
                case OpCodeREnum.Ldnull:
                case OpCodeREnum.Ldc_I4:
                case OpCodeREnum.Ldc_I4_S:
                case OpCodeREnum.Ldc_I8:
                case OpCodeREnum.Ldc_R4:
                case OpCodeREnum.Ldc_R8:
                case OpCodeREnum.Ldstr:
                case OpCodeREnum.Add:
                case OpCodeREnum.Add_Ovf:
                case OpCodeREnum.Add_Ovf_Un:
                case OpCodeREnum.Sub:
                case OpCodeREnum.Sub_Ovf:
                case OpCodeREnum.Sub_Ovf_Un:
                case OpCodeREnum.Mul:
                case OpCodeREnum.Mul_Ovf:
                case OpCodeREnum.Mul_Ovf_Un:
                case OpCodeREnum.Div:
                case OpCodeREnum.Div_Un:
                case OpCodeREnum.Rem:
                case OpCodeREnum.Rem_Un:
                case OpCodeREnum.Xor:
                case OpCodeREnum.And:
                case OpCodeREnum.Or:
                case OpCodeREnum.Shl:
                case OpCodeREnum.Shr:
                case OpCodeREnum.Shr_Un:
                case OpCodeREnum.Clt:
                case OpCodeREnum.Clt_Un:
                case OpCodeREnum.Cgt:
                case OpCodeREnum.Cgt_Un:
                case OpCodeREnum.Ceq:
                case OpCodeREnum.Conv_I:
                case OpCodeREnum.Conv_I1:
                case OpCodeREnum.Conv_I2:
                case OpCodeREnum.Conv_I4:
                case OpCodeREnum.Conv_I8:
                case OpCodeREnum.Conv_Ovf_I:
                case OpCodeREnum.Conv_Ovf_I1:
                case OpCodeREnum.Conv_Ovf_I1_Un:
                case OpCodeREnum.Conv_Ovf_I2:
                case OpCodeREnum.Conv_Ovf_I2_Un:
                case OpCodeREnum.Conv_Ovf_I4:
                case OpCodeREnum.Conv_Ovf_I4_Un:
                case OpCodeREnum.Conv_Ovf_I8:
                case OpCodeREnum.Conv_Ovf_I8_Un:
                case OpCodeREnum.Conv_Ovf_I_Un:
                case OpCodeREnum.Conv_Ovf_U:
                case OpCodeREnum.Conv_Ovf_U1:
                case OpCodeREnum.Conv_Ovf_U1_Un:
                case OpCodeREnum.Conv_Ovf_U2:
                case OpCodeREnum.Conv_Ovf_U2_Un:
                case OpCodeREnum.Conv_Ovf_U4:
                case OpCodeREnum.Conv_Ovf_U4_Un:
                case OpCodeREnum.Conv_Ovf_U8:
                case OpCodeREnum.Conv_Ovf_U8_Un:
                case OpCodeREnum.Conv_Ovf_U_Un:
                case OpCodeREnum.Conv_R4:
                case OpCodeREnum.Conv_R8:
                case OpCodeREnum.Conv_R_Un:
                case OpCodeREnum.Conv_U:
                case OpCodeREnum.Conv_U1:
                case OpCodeREnum.Conv_U2:
                case OpCodeREnum.Conv_U4:
                case OpCodeREnum.Conv_U8:
                case OpCodeREnum.Not:
                case OpCodeREnum.Neg:
                case OpCodeREnum.Box:
                case OpCodeREnum.Unbox:
                case OpCodeREnum.Unbox_Any:
                case OpCodeREnum.Call:
                case OpCodeREnum.Callvirt:
                case OpCodeREnum.Callvirt_IL:
                case OpCodeREnum.Callvirt_CLR:
                case OpCodeREnum.Call_Redirect:
                case OpCodeREnum.Newobj:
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
                case OpCodeREnum.Ldobj:
                case OpCodeREnum.Ldloca:
                case OpCodeREnum.Ldloca_S:
                case OpCodeREnum.Ldarg_S:
                case OpCodeREnum.Ldarga:
                case OpCodeREnum.Ldarga_S:
                case OpCodeREnum.Ldlen:
                case OpCodeREnum.Newarr:
                case OpCodeREnum.Ldfld:
                case OpCodeREnum.Ldflda:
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
                case OpCodeREnum.Ldfld_Value:
                case OpCodeREnum.Ldsfld:
                case OpCodeREnum.Ldsflda:
                case OpCodeREnum.Ldtoken:
                case OpCodeREnum.Ldftn:
                case OpCodeREnum.Ldvirtftn:
                case OpCodeREnum.Isinst:
                case OpCodeREnum.Castclass:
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
                    op.Register1 = dst;
                    break;
                case OpCodeREnum.Br_S:
                case OpCodeREnum.Br:
                case OpCodeREnum.Brtrue:
                case OpCodeREnum.Brtrue_S:
                case OpCodeREnum.Brfalse:
                case OpCodeREnum.Brfalse_S:
                case OpCodeREnum.Switch:
                case OpCodeREnum.Blt:
                case OpCodeREnum.Blt_S:
                case OpCodeREnum.Blt_Un:
                case OpCodeREnum.Blt_Un_S:
                case OpCodeREnum.Ble:
                case OpCodeREnum.Ble_S:
                case OpCodeREnum.Ble_Un:
                case OpCodeREnum.Ble_Un_S:
                case OpCodeREnum.Bgt:
                case OpCodeREnum.Bgt_S:
                case OpCodeREnum.Bgt_Un:
                case OpCodeREnum.Bgt_Un_S:
                case OpCodeREnum.Bge:
                case OpCodeREnum.Bge_S:
                case OpCodeREnum.Bge_Un:
                case OpCodeREnum.Bge_Un_S:
                case OpCodeREnum.Beq:
                case OpCodeREnum.Beq_S:
                case OpCodeREnum.Bne_Un:
                case OpCodeREnum.Bne_Un_S:
                case OpCodeREnum.Nop:
                case OpCodeREnum.Ret:
                case OpCodeREnum.Push:
                case OpCodeREnum.Constrained:
                    break;
                default:
                    throw new NotImplementedException();
            }
        }

#if ENABLE_NEO_MODE
        // The Neo JIT emits typed opcode variants (Add_I8, Beqi_R8, etc.) but
        // the Register/Operand layout for each variant is identical to its
        // untyped sibling (Add, Beqi). Optimizer passes only need the layout,
        // so we collapse every Neo-only suffix back to the base opcode for
        // switch dispatch. Keep this in sync whenever a new typed variant is
        // added in OpCodeREnum.cs.
        static RegisterCode NeoNormalizeOpCode(RegisterCode code)
        {
            switch (code)
            {
                case OpCodeREnum.Localloc: return OpCodeREnum.Conv_U;
                case OpCodeREnum.PinScope: return OpCodeREnum.Nop;
                // Three-slot arithmetic _I8 / _R4 / _R8
                case OpCodeREnum.Add_I8: case OpCodeREnum.Add_R4: case OpCodeREnum.Add_R8: return OpCodeREnum.Add;
                case OpCodeREnum.Sub_I8: case OpCodeREnum.Sub_R4: case OpCodeREnum.Sub_R8: return OpCodeREnum.Sub;
                case OpCodeREnum.Mul_I8: case OpCodeREnum.Mul_R4: case OpCodeREnum.Mul_R8: return OpCodeREnum.Mul;
                case OpCodeREnum.Div_I8: case OpCodeREnum.Div_R4: case OpCodeREnum.Div_R8: return OpCodeREnum.Div;
                case OpCodeREnum.Div_Un_I8: return OpCodeREnum.Div_Un;
                case OpCodeREnum.Rem_I8: case OpCodeREnum.Rem_R4: case OpCodeREnum.Rem_R8: return OpCodeREnum.Rem;
                case OpCodeREnum.Rem_Un_I8: return OpCodeREnum.Rem_Un;
                case OpCodeREnum.And_I8: return OpCodeREnum.And;
                case OpCodeREnum.Or_I8:  return OpCodeREnum.Or;
                case OpCodeREnum.Xor_I8: return OpCodeREnum.Xor;
                case OpCodeREnum.Shl_I8: return OpCodeREnum.Shl;
                case OpCodeREnum.Shr_I8: return OpCodeREnum.Shr;
                case OpCodeREnum.Shr_Un_I8: return OpCodeREnum.Shr_Un;

                // Unary
                case OpCodeREnum.Neg_I8: case OpCodeREnum.Neg_R4: case OpCodeREnum.Neg_R8: return OpCodeREnum.Neg;
                case OpCodeREnum.Not_I8: return OpCodeREnum.Not;

                // Compare
                case OpCodeREnum.Ceq_I8: case OpCodeREnum.Ceq_R4: case OpCodeREnum.Ceq_R8: case OpCodeREnum.Ceq_Ref: return OpCodeREnum.Ceq;
                case OpCodeREnum.Cgt_I8: case OpCodeREnum.Cgt_R4: case OpCodeREnum.Cgt_R8: return OpCodeREnum.Cgt;
                case OpCodeREnum.Cgt_Un_I8: case OpCodeREnum.Cgt_Un_R4: case OpCodeREnum.Cgt_Un_R8: case OpCodeREnum.Cgt_Un_Ref: return OpCodeREnum.Cgt_Un;
                case OpCodeREnum.Clt_I8: case OpCodeREnum.Clt_R4: case OpCodeREnum.Clt_R8: return OpCodeREnum.Clt;
                case OpCodeREnum.Clt_Un_I8: case OpCodeREnum.Clt_Un_R4: case OpCodeREnum.Clt_Un_R8: return OpCodeREnum.Clt_Un;

                // Two-source typed branches
                case OpCodeREnum.Beq_Ref: case OpCodeREnum.Beq_I8: case OpCodeREnum.Beq_R4: case OpCodeREnum.Beq_R8: return OpCodeREnum.Beq;
                case OpCodeREnum.Bne_Un_Ref: case OpCodeREnum.Bne_Un_I8: case OpCodeREnum.Bne_Un_R4: case OpCodeREnum.Bne_Un_R8: return OpCodeREnum.Bne_Un;
                case OpCodeREnum.Blt_I8: case OpCodeREnum.Blt_R4: case OpCodeREnum.Blt_R8: return OpCodeREnum.Blt;
                case OpCodeREnum.Blt_Un_I8: case OpCodeREnum.Blt_Un_R4: case OpCodeREnum.Blt_Un_R8: return OpCodeREnum.Blt_Un;
                case OpCodeREnum.Bgt_I8: case OpCodeREnum.Bgt_R4: case OpCodeREnum.Bgt_R8: return OpCodeREnum.Bgt;
                case OpCodeREnum.Bgt_Un_I8: case OpCodeREnum.Bgt_Un_R4: case OpCodeREnum.Bgt_Un_R8: return OpCodeREnum.Bgt_Un;
                case OpCodeREnum.Ble_I8: case OpCodeREnum.Ble_R4: case OpCodeREnum.Ble_R8: return OpCodeREnum.Ble;
                case OpCodeREnum.Ble_Un_I8: case OpCodeREnum.Ble_Un_R4: case OpCodeREnum.Ble_Un_R8: return OpCodeREnum.Ble_Un;
                case OpCodeREnum.Bge_I8: case OpCodeREnum.Bge_R4: case OpCodeREnum.Bge_R8: return OpCodeREnum.Bge;
                case OpCodeREnum.Bge_Un_I8: case OpCodeREnum.Bge_Un_R4: case OpCodeREnum.Bge_Un_R8: return OpCodeREnum.Bge_Un;

                // Immediate arithmetic
                case OpCodeREnum.Addi_I8: case OpCodeREnum.Addi_R4: case OpCodeREnum.Addi_R8: return OpCodeREnum.Addi;
                case OpCodeREnum.Subi_I8: case OpCodeREnum.Subi_R4: case OpCodeREnum.Subi_R8: return OpCodeREnum.Subi;
                case OpCodeREnum.Muli_I8: case OpCodeREnum.Muli_R4: case OpCodeREnum.Muli_R8: return OpCodeREnum.Muli;
                case OpCodeREnum.Divi_I8: case OpCodeREnum.Divi_R4: case OpCodeREnum.Divi_R8: return OpCodeREnum.Divi;
                case OpCodeREnum.Divi_Un_I8: return OpCodeREnum.Divi_Un;
                case OpCodeREnum.Remi_I8: case OpCodeREnum.Remi_R4: case OpCodeREnum.Remi_R8: return OpCodeREnum.Remi;
                case OpCodeREnum.Remi_Un_I8: return OpCodeREnum.Remi_Un;
                case OpCodeREnum.Andi_I8: return OpCodeREnum.Andi;
                case OpCodeREnum.Ori_I8: return OpCodeREnum.Ori;
                case OpCodeREnum.Xori_I8: return OpCodeREnum.Xori;
                case OpCodeREnum.Shli_I8: return OpCodeREnum.Shli;
                case OpCodeREnum.Shri_I8: return OpCodeREnum.Shri;
                case OpCodeREnum.Shri_Un_I8: return OpCodeREnum.Shri_Un;

                // Immediate compare
                case OpCodeREnum.Ceqi_I8: case OpCodeREnum.Ceqi_R4: case OpCodeREnum.Ceqi_R8: return OpCodeREnum.Ceqi;
                case OpCodeREnum.Cgti_I8: case OpCodeREnum.Cgti_R4: case OpCodeREnum.Cgti_R8: return OpCodeREnum.Cgti;
                case OpCodeREnum.Cgti_Un_I8: case OpCodeREnum.Cgti_Un_R4: case OpCodeREnum.Cgti_Un_R8: return OpCodeREnum.Cgti_Un;
                case OpCodeREnum.Clti_I8: case OpCodeREnum.Clti_R4: case OpCodeREnum.Clti_R8: return OpCodeREnum.Clti;
                case OpCodeREnum.Clti_Un_I8: case OpCodeREnum.Clti_Un_R4: case OpCodeREnum.Clti_Un_R8: return OpCodeREnum.Clti_Un;

                // Immediate branch
                case OpCodeREnum.Beqi_I8: case OpCodeREnum.Beqi_R4: case OpCodeREnum.Beqi_R8: return OpCodeREnum.Beqi;
                case OpCodeREnum.Bnei_Un_I8: case OpCodeREnum.Bnei_Un_R4: case OpCodeREnum.Bnei_Un_R8: return OpCodeREnum.Bnei_Un;
                case OpCodeREnum.Blti_I8: case OpCodeREnum.Blti_R4: case OpCodeREnum.Blti_R8: return OpCodeREnum.Blti;
                case OpCodeREnum.Blti_Un_I8: case OpCodeREnum.Blti_Un_R4: case OpCodeREnum.Blti_Un_R8: return OpCodeREnum.Blti_Un;
                case OpCodeREnum.Bgti_I8: case OpCodeREnum.Bgti_R4: case OpCodeREnum.Bgti_R8: return OpCodeREnum.Bgti;
                case OpCodeREnum.Bgti_Un_I8: case OpCodeREnum.Bgti_Un_R4: case OpCodeREnum.Bgti_Un_R8: return OpCodeREnum.Bgti_Un;
                case OpCodeREnum.Blei_I8: case OpCodeREnum.Blei_R4: case OpCodeREnum.Blei_R8: return OpCodeREnum.Blei;
                case OpCodeREnum.Blei_Un_I8: case OpCodeREnum.Blei_Un_R4: case OpCodeREnum.Blei_Un_R8: return OpCodeREnum.Blei_Un;
                case OpCodeREnum.Bgei_I8: case OpCodeREnum.Bgei_R4: case OpCodeREnum.Bgei_R8: return OpCodeREnum.Bgei;
                case OpCodeREnum.Bgei_Un_I8: case OpCodeREnum.Bgei_Un_R4: case OpCodeREnum.Bgei_Un_R8: return OpCodeREnum.Bgei_Un;

                default:
                    return code;
            }
        }
#endif
    }
}
