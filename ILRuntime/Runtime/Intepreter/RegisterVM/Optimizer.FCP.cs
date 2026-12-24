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
        public static void ForwardCopyPropagation(List<CodeBasicBlock> blocks, bool hasReturn,short stackRegisterBegin)
        {
            foreach (var b in blocks)
            {
                var lst = b.FinalInstructions;
                HashSet<int> canRemove = b.CanRemove;
                HashSet<int> pendingFCP = b.PendingCP;
                bool isInline = false;
                for (int i = 0; i < lst.Count; i++)
                {
                    if (canRemove.Contains(i))
                        continue;
                    OpCodeR X = lst[i];
                    if(X.Code == OpCodeREnum.InlineStart)
                    {
                        isInline = true;
                        continue;
                    }
                    if (X.Code == OpCodeREnum.InlineEnd)
                    {
                        isInline = false;
                        continue;
                    }
                    //if (isInline)
                    //    continue;
                    if (X.Code == OpCodeREnum.Nop || X.Code == OpCodeREnum.Readonly || X.Code == OpCodeREnum.Volatile)
                    {
                        canRemove.Add(i);
                        continue;
                    }
                    if (X.Code == OpCodeREnum.Move)
                    {
                        short xSrc, xSrc2, xSrc3, xDst;
                        GetOpcodeSourceRegister(ref X, hasReturn, out xSrc, out xSrc2, out xSrc3);
                        GetOpcodeDestRegister(ref X, out xDst);
                        if (xDst == xSrc)
                        {
                            canRemove.Add(i);
                            continue;
                        }
                        //Only deal with local->stack, local->local, stack->stack
                        if (xSrc >= stackRegisterBegin && xDst < stackRegisterBegin || isInline)
                            continue;
                        bool postPropagation = false;
                        bool ended = false;
                        bool propagationInline = false;
                        // Tracks byref registers whose value currently points at xSrc's storage
                        // (produced by Ldloca/Ldarga(xSrc), Ldflda(alias), Move(alias) within the
                        // propagation window). An indirect write through any alias is semantically
                        // equivalent to a direct write to xSrc, so it must terminate propagation
                        // just like `yDst == xSrc` below. Preserves struct copy propagation while
                        // preventing use-after-source-mutation reads from being rewritten.
                        HashSet<short> xSrcAliases = null;
                        for (int j = i + 1; j < lst.Count; j++)
                        {
                            OpCodeR Y = lst[j];
                            if (Y.Code == OpCodeREnum.InlineStart)
                                propagationInline = true;
                            else if (Y.Code == OpCodeREnum.InlineEnd)
                            {
                                propagationInline = false;
                            }
                            short ySrc, ySrc2, ySrc3;
                            bool hasYSrc = GetOpcodeSourceRegister(ref Y, hasReturn, out ySrc, out ySrc2, out ySrc3);
                            // Update alias set BEFORE consuming Y so that a producer instruction
                            // adds its dest, and an alias-consuming write in the same instruction
                            // (writer receiver ∈ aliases) is detected together with alias updates.
                            bool indirectWriteToXSrc = false;
                            switch (Y.Code)
                            {
                                case OpCodeREnum.Ldloca:
                                case OpCodeREnum.Ldloca_S:
                                case OpCodeREnum.Ldarga:
                                case OpCodeREnum.Ldarga_S:
                                    if (Y.Register2 == xSrc || (xSrcAliases != null && xSrcAliases.Contains(Y.Register2)))
                                    {
                                        if (xSrcAliases == null) xSrcAliases = new HashSet<short>();
                                        xSrcAliases.Add(Y.Register1);
                                    }
                                    else if (xSrcAliases != null)
                                    {
                                        xSrcAliases.Remove(Y.Register1);
                                    }
                                    break;
#if ENABLE_NEO_MODE
                                case OpCodeREnum.Conv_I:
                                case OpCodeREnum.Conv_U:
#endif
                                case OpCodeREnum.Ldflda:
                                    if (xSrcAliases != null && xSrcAliases.Contains(Y.Register2))
                                    {
                                        xSrcAliases.Add(Y.Register1);
                                    }
                                    else if (xSrcAliases != null)
                                    {
                                        xSrcAliases.Remove(Y.Register1);
                                    }
                                    break;
                                case OpCodeREnum.Move:
                                    if (xSrcAliases != null && xSrcAliases.Contains(Y.Register2))
                                    {
                                        xSrcAliases.Add(Y.Register1);
                                    }
                                    else if (xSrcAliases != null)
                                    {
                                        xSrcAliases.Remove(Y.Register1);
                                    }
                                    break;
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
                                case OpCodeREnum.Initobj:
                                    if (xSrcAliases != null && xSrcAliases.Contains(Y.Register1))
                                        indirectWriteToXSrc = true;
                                    break;
                                case OpCodeREnum.Call:
                                case OpCodeREnum.Callvirt:
                                case OpCodeREnum.Callvirt_IL:
                                case OpCodeREnum.Callvirt_CLR:
                                case OpCodeREnum.Call_Redirect:
                                case OpCodeREnum.Newobj:
                                    if (xSrcAliases != null && (
                                        xSrcAliases.Contains(Y.Register2) ||
                                        xSrcAliases.Contains(Y.Register3) ||
                                        xSrcAliases.Contains(Y.Register4)))
                                        indirectWriteToXSrc = true;
                                    break;
                            }
                            if (indirectWriteToXSrc)
                                postPropagation = true;
                            if (hasYSrc)
                            {
                                bool replaced = false;
                                if (ySrc >= 0 && ySrc == xDst)
                                {
                                    if (postPropagation)
                                    {
                                        postPropagation = false;
                                        ended = true;
                                        break;
                                    }
                                    if(propagationInline)
                                    {
                                        ended = true;
                                        break;
                                    }
                                    if (CanReplaceOpcodeSource(ref Y, 0))
                                    {
                                        ReplaceOpcodeSource(ref Y, 0, xSrc);
                                        replaced = true;
                                    }
                                    else
                                    {
                                        ended = true;
                                        break;
                                    }
                                }
                                if (ySrc2 >= 0 && ySrc2 == xDst)
                                {
                                    if (postPropagation)
                                    {
                                        postPropagation = false;
                                        ended = true;
                                        break;
                                    }
                                    if (propagationInline)
                                    {
                                        ended = true;
                                        break;
                                    }
                                    if (CanReplaceOpcodeSource(ref Y, 1))
                                    {
                                        ReplaceOpcodeSource(ref Y, 1, xSrc);
                                        replaced = true;
                                    }
                                    else
                                    {
                                        ended = true;
                                        break;
                                    }
                                }
                                if (ySrc3 >= 0 && ySrc3 == xDst)
                                {
                                    if (postPropagation)
                                    {
                                        postPropagation = false;
                                        ended = true;
                                        break;
                                    }
                                    if (propagationInline)
                                    {
                                        ended = true;
                                        break;
                                    }
                                    if (CanReplaceOpcodeSource(ref Y, 2))
                                    {
                                        ReplaceOpcodeSource(ref Y, 2, xSrc);
                                        replaced = true;
                                    }
                                    else
                                    {
                                        ended = true;
                                        break;
                                    }
                                }

                                if (replaced)
                                    lst[j] = Y;
                            }
                            short yDst;
                            if (GetOpcodeDestRegister(ref Y, out yDst))
                            {
                                if (xSrc == yDst)
                                {
                                    postPropagation = true;
                                }
                                if (xDst == yDst)
                                {
                                    postPropagation = false;
                                    ended = true;
                                    if (!propagationInline)
                                        canRemove.Add(i);
                                    break;
                                }
                            }

                            if(Y.Code == OpCodeREnum.Ret && !propagationInline)
                            {
                                postPropagation = false;
                                canRemove.Add(i);
                                ended = true;
                                break;
                            }
                        }

                        if (postPropagation || !ended)
                        {
                            if (xDst >= stackRegisterBegin)
                                pendingFCP.Add(i);
                        }
                    }
                }
            }

            foreach(var b in blocks)
            {
                var pendingFCP = b.PendingCP;

                if (pendingFCP.Count > 0)
                {
                    var originBlock = b;
                    HashSet<CodeBasicBlock> processedBlocks = new HashSet<CodeBasicBlock>();
                    Queue<CodeBasicBlock> pendingBlocks = new Queue<CodeBasicBlock>();

                    foreach (var idx in pendingFCP)
                    {
                        var X = originBlock.FinalInstructions[idx];
                        short xDst, xSrc, xSrc2, xSrc3;
                        GetOpcodeDestRegister(ref X, out xDst);
                        GetOpcodeSourceRegister(ref X, hasReturn, out xSrc, out xSrc2, out xSrc3);
                        pendingBlocks.Clear();
                        bool cannotRemove = false;
                        bool isAbort = false;
                        processedBlocks.Clear();
                        foreach (var nb in originBlock.NextBlocks)
                            pendingBlocks.Enqueue(nb);
                        processedBlocks.Add(originBlock);
                        while (pendingBlocks.Count > 0)
                        {
                            var cur = pendingBlocks.Dequeue();

                            var ins = cur.FinalInstructions;
                            bool propagationInline = false;

                            for (int j = 0; j < ins.Count; j++)
                            {
                                if(cur == originBlock && j == idx)
                                {
                                    isAbort = true;
                                    break;
                                }
                                var Y = ins[j];
                                if (Y.Code == OpCodeREnum.InlineStart)
                                    propagationInline = true;
                                else if (Y.Code == OpCodeREnum.InlineEnd)
                                {
                                    propagationInline = false;
                                }
                                short ySrc, ySrc2, ySrc3, yDst;
                                if (GetOpcodeSourceRegister(ref Y, hasReturn, out ySrc, out ySrc2, out ySrc3))
                                {
                                    bool replaced = false;
                                    if (ySrc == xDst)
                                    {
                                        if (propagationInline || cur.PreviousBlocks.Count > 1)
                                        {
                                            cannotRemove = true;
                                            break;
                                        }
                                        if (CanReplaceOpcodeSource(ref Y, 0))
                                        {
                                            replaced = true;
                                            ReplaceOpcodeSource(ref Y, 0, xSrc);
                                        }
                                        else
                                        {
                                            cannotRemove = true;
                                            break;
                                        }
                                    }
                                    if (ySrc2 == xDst)
                                    {
                                        if (propagationInline || cur.PreviousBlocks.Count > 1)
                                        {
                                            cannotRemove = true;
                                            break;
                                        }
                                        if (CanReplaceOpcodeSource(ref Y, 1))
                                        {
                                            replaced = true;
                                            ReplaceOpcodeSource(ref Y, 1, xSrc);
                                        }
                                        else
                                        {
                                            cannotRemove = true;
                                            break;
                                        }
                                    }
                                    if (ySrc3 == xDst)
                                    {
                                        if (propagationInline || cur.PreviousBlocks.Count > 1)
                                        {
                                            cannotRemove = true;
                                            break;
                                        }
                                        if (CanReplaceOpcodeSource(ref Y, 2))
                                        {
                                            replaced = true;
                                            ReplaceOpcodeSource(ref Y, 2, xSrc);
                                        }
                                        else
                                        {
                                            cannotRemove = true;
                                            break;
                                        }
                                    }

                                    if (replaced)
                                        ins[j] = Y;
                                }
                                if(GetOpcodeDestRegister(ref Y, out yDst))
                                {
                                    if(yDst == xDst)
                                    {
                                        isAbort = true;
                                        break;
                                    }
                                }
                                if(Y.Code == OpCodeREnum.Ret && !propagationInline)
                                {
                                    isAbort = true;
                                    break;
                                }
                            }

                            if (cannotRemove)
                                break;

                            processedBlocks.Add(cur);
                            if (!isAbort)
                            {
                                foreach (var nb in cur.NextBlocks)
                                {
                                    if (!processedBlocks.Contains(nb))
                                        pendingBlocks.Enqueue(nb);
                                }
                            }
                        }
                        if(!cannotRemove)
                        {
                            originBlock.CanRemove.Add(idx);
                        }
                    }
                    pendingFCP.Clear();
                }
            }
        }

        
    }
}
