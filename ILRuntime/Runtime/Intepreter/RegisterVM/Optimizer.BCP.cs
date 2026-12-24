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
#if ENABLE_NEO_MODE
        // A scalar operation reads its operands before the store. When its only
        // consumer moves the result back to an input, write that local directly.
        // Keep the usual read barrier for calls, conversions, references and
        // non-adjacent instructions (including inline boundaries).
        static bool CanUpdateLocal(OpCodeR producer, short temporary)
        {
            if (producer.Register1 != temporary)
                return false;
            switch (producer.Code)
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
                case OpCodeREnum.Neg:
                case OpCodeREnum.Not:
                    break;
                default:
                    return false;
            }
            return true;
        }

        static bool IsLastUseInBlock(short temporary, CodeBasicBlock block, int move, bool hasReturn)
        {
            for (int k = move + 1; k < block.FinalInstructions.Count; k++)
            {
                if (block.CanRemove.Contains(k)) continue;
                var op = block.FinalInstructions[k];
                if (GetOpcodeSourceRegister(ref op, hasReturn, out var a, out var b, out var c) &&
                    (a == temporary || b == temporary || c == temporary))
                    return false;
                if (GetOpcodeDestRegister(ref op, out var dst) && dst == temporary)
                    break;
            }
            return true;
        }
#endif

        public static void BackwardsCopyPropagation(List<CodeBasicBlock> blocks, bool hasReturn,short stackRegisterBegin)
        {
            foreach (var b in blocks)
            {
                var lst = b.FinalInstructions;
                HashSet<int> canRemove = b.CanRemove;
                //HashSet<int> pendingBCP = b.PendingCP;
                bool isInline = false;

                for (int i = lst.Count - 1; i >= 0; i--)
                {
                    if (canRemove.Contains(i))
                        continue;
                    OpCodeR X = lst[i];
                    if (X.Code == OpCodeREnum.InlineStart)
                    {
                        isInline = false;
                        continue;
                    }
                    if (X.Code == OpCodeREnum.InlineEnd)
                    {
                        isInline = true;
                        continue;
                    }
                    //if (isInline)
                    //    continue;
                    if (X.Code == OpCodeREnum.Nop)
                    {
                        canRemove.Add(i);
                        continue;
                    }
                    if (X.Code == OpCodeREnum.Move)
                    {
#if ENABLE_NEO_MODE
                        // Roslyn can keep a duplicate array on the evaluation stack
                        // across a fixed block. Clearing the pin must not clear that copy.
                        if (i + 1 < lst.Count && lst[i + 1].Code == OpCodeREnum.PinScope)
                            continue;
#endif
                        short xSrc, xSrc2, xSrc3, xDst;
                        GetOpcodeSourceRegister(ref X, hasReturn, out xSrc, out xSrc2, out xSrc3);
                        GetOpcodeDestRegister(ref X, out xDst);
                        if (xDst == xSrc)
                        {
                            canRemove.Add(i);
                            continue;
                        }
                        //Only deal with stack->local
                        if (xSrc < stackRegisterBegin || xDst >= stackRegisterBegin || isInline)
                            continue;
#if ENABLE_NEO_MODE
                        // A duplicated stack value can outlive a store to a local.
                        // Redirecting its producer would alias a later write through &local.
                        if (!IsLastUseInBlock(xSrc, b, i, hasReturn)) continue;
#endif
                        bool ended = false;
                        bool propagationInline = false;
                        for (int j = i - 1; j >= 0; j--)
                        {
                            OpCodeR Y = lst[j];
                            if (Y.Code == OpCodeREnum.InlineStart)
                                propagationInline = false;
                            else if (Y.Code == OpCodeREnum.InlineEnd)
                            {
                                propagationInline = true;
                            }

                            short ySrc, ySrc2, ySrc3;
                            if (GetOpcodeSourceRegister(ref Y, hasReturn, out ySrc, out ySrc2, out ySrc3)
#if ENABLE_NEO_MODE
                                && !(j == i - 1 && (ySrc == xDst || ySrc2 == xDst || ySrc3 == xDst)
                                    && CanUpdateLocal(Y, xSrc))
#endif
                                )
                            {
                                if (ySrc >= 0 && ySrc == xDst)
                                {
                                    break;
                                }
                                if (ySrc2 >= 0 && ySrc2 == xDst)
                                {
                                    break;
                                }
                                if (ySrc3 >= 0 && ySrc3 == xDst)
                                {
                                    break;
                                }
                            }
                            short yDst;
                            if (GetOpcodeDestRegister(ref Y, out yDst))
                            {
                                if (xDst == yDst && !propagationInline)
                                {
                                    ended = true;
                                    break;
                                }
                                if (xSrc == yDst)
                                {
                                    if (propagationInline)
                                    {
                                        ended = true;
                                        break;
                                    }
                                    ReplaceOpcodeDest(ref Y, xDst);
                                    for (int k = j + 1; k < lst.Count; k++)
                                    {
                                        OpCodeR Z = lst[k];
                                        bool replaced = false;
                                        short zSrc, zSrc2, zSrc3;
                                        short zDst;
                                        GetOpcodeDestRegister(ref Z, out zDst);
                                        if (GetOpcodeSourceRegister(ref Z, hasReturn, out zSrc, out zSrc2, out zSrc3))
                                        {
                                            if(zSrc == yDst)
                                            {
                                                replaced = true;
                                                ReplaceOpcodeSource(ref Z, 0, xDst);
                                            }
                                            if (zSrc2 == yDst)
                                            {
                                                replaced = true;
                                                ReplaceOpcodeSource(ref Z, 1, xDst);
                                            }
                                            if (zSrc3 == yDst)
                                            {
                                                replaced = true;
                                                ReplaceOpcodeSource(ref Z, 2, xDst);
                                            }
                                        }
                                        if (replaced)
                                            lst[k] = Z;
                                        if (zDst >= 0)
                                        {
                                            if (zDst == yDst)
                                                break;
                                        }
                                    }
                                    canRemove.Add(i);
                                    ended = true;
                                    lst[j] = Y;
                                    break;
                                }
                            }
                        }

                        /*if (!ended)
                        {
                            if (xDst < stackRegisterBegin)
                            {
                                pendingBCP.Add(i);
                                throw new NotImplementedException();
                            }
                        }*/
                    }
                }
            }
        }
    }
}
