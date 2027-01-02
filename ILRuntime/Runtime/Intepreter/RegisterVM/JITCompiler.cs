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
#if ENABLE_NEO_MODE
    internal enum NeoPrimitiveTypeTag : int
    {
        PinnedString = -2,
        ManagedAddress = -1,
        I4 = 0,
        U4 = 1,
        I8 = 2,
        U8 = 3,
        R4 = 4,
        R8 = 5,
    }

    internal enum NeoStaticFieldKind : int
    {
        I1 = 0,
        U1 = 1,
        I2 = 2,
        U2 = 3,
        I4 = 4,
        U4 = 5,
        I8 = 6,
        U8 = 7,
        R4 = 8,
        R8 = 9,
        Boolean = 10,
        Reference = 11,
        Value = 12,
    }

    // One immutable description per Invoke site. Slot zero holds the delegate itself.
    sealed class NeoDelegateLayout
    {
        internal readonly StackSlotInfo[] Slots;
        internal readonly bool[] References;
        internal readonly int ArgumentBytes;
        internal readonly int PackedBytes;
        internal readonly NeoNativeInvoker Native;
        internal readonly bool RequiresMarshalling;

        internal readonly bool HasErasedValues;

        internal NeoDelegateLayout(StackSlotInfo[] slots, bool[] references, int bytes, int packed,
            bool marshal, bool erased, NeoNativeInvoker native)
        {
            Slots = slots;
            References = references;
            ArgumentBytes = bytes;
            PackedBytes = packed;
            RequiresMarshalling = marshal;
            HasErasedValues = erased;
            Native = native;
        }

        internal NeoDelegateLayout(IMethod signature, StackSlotInfo[] slots, Enviorment.AppDomain domain, IType[] delegateParameters)
        {
            Slots = slots;
            HasErasedValues = delegateParameters != null;
            if (signature is CLRMethod clr) Native = domain.DelegateManager.GetNativeInvoker(clr);
            References = new bool[slots.Length];
            int bytes = 0;
            bool packed = true;
            for (int i = 1; i < slots.Length; i++)
            {
                var type = delegateParameters?[i] ?? signature.Parameters[i - 1];
                packed &= slots[i].RefCount == 0 && slots[i].Offset == slots[1].Offset + bytes;
                bytes += slots[i].Size;
                References[i] = !type.IsValueType && !type.IsByRef;
                RequiresMarshalling |= !References[i] && slots[i].RefCount != 0;
            }
            PackedBytes = packed ? bytes : -1;
            var last = slots[slots.Length - 1];
            ArgumentBytes = last.Offset + last.Size;
        }
    }

    struct NeoCallParamMap
    {
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
        public short[] SourceRegisters;
        public StackSlotInfo[] Destinations;
#endif
        public NeoDelegateLayout DelegateLayout;
        public StackSlotInfo[] InterfaceSources;
        public bool TemporaryResult, ForwardResult;
        public ushort[] PrimitiveSrc;
        public ushort[] PrimitiveDst;
        public ushort[] PrimitiveSize;
        public ushort[] RefSrc;
        public ushort[] RefDst;
        public StackSlotInfo NewobjScratch;
        public NeoValueLayout NewobjLayout;
        // The redirection reads the receiver's caller-frame offset and reference base after its arguments.
        public StackSlotInfo RedirectReceiverScratch;
        public int RedirectReceiverOffset;
        public int NewobjArgumentRefCount;
        public int ManagedArgumentCount;
        public (NeoValueLayout Layout, StackSlotInfo Slot, int SourceRefOffset)[] ValueArguments;
    }
#endif
    struct StackSlotInfo
    {
        public int Offset;
        public int RefOffset;
        public int Size;
        public int RefCount;
#if ENABLE_NEO_MODE
        // Neo mode: true when this slot holds an 8-byte Ref Slot (managed pointer,
        // (objectIndex:int, offset:int)). Produced by ldloca/ldarga/ldflda/ldsflda
        // and struct-this params. Lets Ldfld_*/Stfld_* lowering pick the
        // Ref-Slot-receiver variant without a runtime table lookup (design §2.5/§15).
        public bool IsRef;
#endif
    }
    struct CompiledFrame
    {
        public OpCodeR[] CodeBody;
        public int StackRegisterCount;
        public Dictionary<int, int[]> SwitchTargets;
        public Dictionary<int, RegisterVMSymbol> Symbols;
        public StackSlotInfo[] LocalInfos;
        public int TotalStructSize;
        public int TotalRefSize;
#if !ENABLE_NEO_MODE
        public CLR.Method.ExceptionHandler[] TemplateHandlers;
#else
        public NeoCallParamMap[] NeoCallParams;
        public int[] NeoDependencies;
        public int[] Redirections;
        public int[] VirtualCalls;
#if DEBUG
        public int MaxOutgoingBytes;
#endif
        public NeoValueLayout[] NeoValueLayouts;
        public NeoValueLayout NeoReturnLayout;
        public bool ReturnsByRef;
        public CLR.Method.ExceptionHandler[] NeoExceptionHandlers;
        public StackSlotInfo[] ParamInfos;
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
        public List<(int Instruction, int Local, int Register)> DebugLocalMoves;
#endif
        public int ParamPrimitiveSize;
        public int ParamReferenceCount;
        public int LocalsPrimitiveSize;
        public int LocalsReferenceCount;
        public int ReturnPrimitiveSize;
        public int ReturnRefCount;
        public bool[] LocalIsReference;
        // Register-index -> IType for pretty printing (OpCodeR.ToString reverse-lookups
        // receiver register byte offsets back to the owning IType so field-access opcodes
        // can display `; Class.FieldName`). Populated by AllocateLocalStackSpaces.
        public IType[] LocalTypes;
        // Body executed by ExecuteNeo. Same opcode shape as CodeBody but with
        // Register1/2/3 lowered to byte offsets via LowerNeoOffsets. CodeBody
        // itself stays in register-index form so inliner / debugger / future
        // AOT serialization can keep operating on a stable representation.
        public OpCodeR[] NeoExecuteBody;
#endif
    }
    partial struct JITCompiler
    {
        [ThreadStatic] internal static Action<ILMethod, Array> ObserveRegisters;
        public const int CallRegisterParamCount = 3;
        Enviorment.AppDomain appdomain;
        ILType declaringType;
        ILMethod method;
        MethodDefinition def;
        bool hasReturn;
        Dictionary<Instruction, int> entryMapping;
        Dictionary<int, int[]> jumptables;
        SymbolicBody symbolic;
#if ENABLE_NEO_MODE
        TemplateSet offline;
#endif

        public JITCompiler(Enviorment.AppDomain appDomain, ILType declaringType, ILMethod method)
        {
            this.appdomain = appDomain;
            this.declaringType = declaringType;
            this.method = method;
            def = method.Definition;
            hasReturn = method.ReturnType != appdomain.VoidType;
            entryMapping = null;
            jumptables = null;
            symbolic = null;
#if ENABLE_NEO_MODE
            offline = null;
#endif
        }

        bool CheckNeedInitObj(CodeBasicBlock block, short reg, bool hasReturn, HashSet<CodeBasicBlock> visited)
        {
            if (visited.Contains(block))
                return false;
            visited.Add(block);
            for (int i = 0; i < block.FinalInstructions.Count; i++)
            {
                var ins = block.FinalInstructions[i];
                short r1, r2, r3, rw;
                Optimizer.GetOpcodeDestRegister(ref ins, out rw);
                if (Optimizer.GetOpcodeSourceRegister(ref ins, hasReturn, out r1, out r2, out r3))
                {
                    if (r1 == reg || r2 == reg || r3 == reg)
                    {
                        if (ins.Code == OpCodeREnum.Ldloca || ins.Code == OpCodeREnum.Ldloca_S)
                        {
                            if (i < block.FinalInstructions.Count - 1)
                            {
                                var next = block.FinalInstructions[i + 1];
                                if (next.Code == OpCodeREnum.Initobj && next.Register1 == rw)
                                    return false;
                            }
                            return true;
                        }
                        else
                            return rw != reg;
                    }
                }
                if (rw == reg)
                    return false;
            }
            if (block.NextBlocks != null && block.NextBlocks.Count > 0)
            {
                foreach (var i in block.NextBlocks)
                {
                    if (CheckNeedInitObj(i, reg, hasReturn, visited))
                        return true;
                }
            }

            return false;
        }

        bool IsCatchHandler(CodeBasicBlock block, MethodBody body)
        {
            if (body.HasExceptionHandlers)
            {
                var firstIns = block.Instructions[0];
                foreach(var eh in body.ExceptionHandlers)
                {
#if ENABLE_NEO_MODE
                    if (eh.HandlerType == Mono.Cecil.Cil.ExceptionHandlerType.Filter &&
                        (eh.FilterStart == firstIns || eh.HandlerStart == firstIns))
                        return true;
#endif
                    if(eh.HandlerType == Mono.Cecil.Cil.ExceptionHandlerType.Catch)
                    {
                        if (eh.HandlerStart == firstIns)
                            return true;
                    }
                }
                return false;
            }
            else
                return false;
        }

        public void Compile(Dictionary<Instruction, int> addr, ref CompiledFrame frame)
        {
#if ENABLE_NEO_MODE
            if (method.Template != null)
                throw new InvalidOperationException($"Precompiled patch entered JIT: {method}");
            foreach (var clause in def.Body.ExceptionHandlers)
                if (clause.HandlerType != Mono.Cecil.Cil.ExceptionHandlerType.Catch &&
                    clause.HandlerType != Mono.Cecil.Cil.ExceptionHandlerType.Filter &&
                    clause.HandlerType != Mono.Cecil.Cil.ExceptionHandlerType.Finally &&
                    clause.HandlerType != Mono.Cecil.Cil.ExceptionHandlerType.Fault)
                    throw new NotSupportedException($"The {clause.HandlerType} exception clause is not supported in {method}.");
#endif
#if DEBUG && !NO_PROFILER
            if (System.Threading.Thread.CurrentThread.ManagedThreadId == method.AppDomain.UnityMainThreadID)

#if UNITY_5_5_OR_NEWER
                UnityEngine.Profiling.Profiler.BeginSample("JITCompiler.Compile");
#else
                UnityEngine.Profiler.BeginSample("JITCompiler.Compile");
#endif

#endif
            try
            {
#if ENABLE_NEO_MODE
                CompiledFrame result = default;
                CompileCore(addr, ref result);
                frame = result;
#else
                CompileCore(addr, ref frame);
#endif
            }
            finally
            {
#if DEBUG && !NO_PROFILER
            if (System.Threading.Thread.CurrentThread.ManagedThreadId == method.AppDomain.UnityMainThreadID)
#if UNITY_5_5_OR_NEWER
                UnityEngine.Profiling.Profiler.EndSample();
#else
                UnityEngine.Profiler.EndSample();
#endif
#endif
            }
        }

        void CompileCore(Dictionary<Instruction, int> addr, ref CompiledFrame frame, bool registersOnly = false)
        {
            var body = def.Body;
            if (symbolic == null) method.Compiling = true;
            Dictionary<int, RegisterVMSymbol> symbols = new Dictionary<int, RegisterVMSymbol>();
            short locVarRegStart = (short)def.Parameters.Count;
            if (!def.IsStatic)
                locVarRegStart++;
            short baseRegIdx = (short)(locVarRegStart + body.Variables.Count);
            short baseRegStart = baseRegIdx;

            var blocks = CodeBasicBlock.BuildBasicBlocks(body, out entryMapping, template: symbolic != null);

            foreach (var i in blocks)
            {
                baseRegIdx = baseRegStart;
                if (IsCatchHandler(i, body))
                {
#if ENABLE_NEO_MODE
                    var clause = body.ExceptionHandlers.First(e =>
                        e.HandlerStart == i.Instructions[0] || e.FilterStart == i.Instructions[0]);
                    if (symbolic == null && clause.HandlerType == Mono.Cecil.Cil.ExceptionHandlerType.Filter)
                        appdomain.CacheType(appdomain.ObjectType);
                    i.FinalInstructions.Add(new OpCodeR {
                        Code = OpCodeREnum.EnterCatch, Register1 = baseRegIdx,
                        Operand = body.ExceptionHandlers.IndexOf(clause),
                        Operand2 = symbolic != null ? 0 : clause.HandlerType == Mono.Cecil.Cil.ExceptionHandlerType.Filter
                            ? appdomain.ObjectType.GetHashCode() : method.GetTypeTokenHashCode(clause.CatchType)
                    });
#endif
                    baseRegIdx++;
                }
                else
                {
                    if (i.PreviousBlocks.Count > 0)
                    {
                        foreach (var j in i.PreviousBlocks)
                        {
                            if (j.EndRegister >= 0)
                            {
                                baseRegIdx = j.EndRegister;
                                break;
                            }
                        }
                    }
                }
                foreach (var ins in i.Instructions)
                {
                    Translate(i, ins, locVarRegStart, ref baseRegIdx);
                    if (symbolic != null && baseRegIdx < baseRegStart)
                        throw new InvalidProgramException(def.FullName + " " + ins);
                }
                i.EndRegister = baseRegIdx;
            }

            //Append init local
            var first = blocks[0];
            int idx = 0;
            int appendIdx = 0;
            HashSet<CodeBasicBlock> visitedBlocks = body.Variables.Count > 0 ? new HashSet<CodeBasicBlock>() : null;
            for (short r = locVarRegStart; r < locVarRegStart + body.Variables.Count; r++)
            {
                visitedBlocks.Clear();
                foreach (var b in blocks)
                {
                    if (b.PreviousBlocks.Count == 0)
                    {
                        var lt = def.Body.Variables[r - locVarRegStart];
                        bool needInitOjb = false;
                        if (symbolic != null && (lt.VariableType.IsByReference ||
                            lt.VariableType is PinnedType pinned && pinned.ElementType.IsByReference)) break;
                        if (symbolic != null && lt.VariableType.IsGenericParameter)
                            needInitOjb = true;
                        else if (lt.VariableType.IsGenericParameter)
                        {
                            var gt = method.FindGenericArgument(lt.VariableType.Name);
                            needInitOjb = gt.IsValueType && !gt.IsPrimitive;
                        }
                        else
                            needInitOjb = lt.VariableType.IsValueType && !lt.VariableType.IsPrimitive;
#if ENABLE_NEO_MODE
                        // A boxed local fully defined on every incoming path needs no temporary default box.
                        if (symbolic == null && needInitOjb && appdomain.GetType(lt.VariableType, declaringType, method)
                            is CLRType { StructStorage: StructStorage.Boxed })
                            needInitOjb = false;
#endif
                        if (needInitOjb || CheckNeedInitObj(b, r, hasReturn, visitedBlocks))
                        {
                            OpCodeR code = new OpCodeR();
                            code.Code = OpCodeREnum.Initobj;
                            code.Register1 = r;
                            if (symbolic != null) code.Operand = idx;
                            else
                            {
#if ENABLE_NEO_MODE
                                // EH roots have no normal predecessor. Reference locals start as null.
                                var localType = appdomain.GetType(lt.VariableType, declaringType, method);
                                if (!localType.IsValueType && !localType.IsByRef)
                                    code.Code = OpCodeREnum.Ldnull;
#endif
                                code.Operand = method.GetTypeTokenHashCode(lt.VariableType);
                            }
                            code.Operand2 = 1;
                            first.FinalInstructions.Insert(appendIdx++, code);
                            break;
                        }
                    }
                }

                idx++;
            }
            for (idx = first.FinalInstructions.Count - 1; idx >= 0; idx--)
            {
                if (idx >= appendIdx)
                {
                    RegisterVMSymbol symbol;

                    if (first.InstructionMapping.TryGetValue(idx - appendIdx, out symbol))
                    {
                        first.InstructionMapping[idx] = symbol;
                    }
                    else first.InstructionMapping.Remove(idx);
                }
                else
                    first.InstructionMapping.Remove(idx);
            }

#if OUTPUT_JIT_RESULT
            if (symbolic == null) DumpBlocks("JIT", blocks, method);
            static void DumpBlocks(string stage, List<CodeBasicBlock> items, ILMethod owner)
            {
                int cnt = 1;
                Console.WriteLine($"{stage} Results for {owner}:");
                foreach (var b in items)
                {
                    Console.WriteLine($"Block {cnt++}, Instructions:{b.FinalInstructions.Count}");
                    for (int i = 0; i < b.FinalInstructions.Count; i++)
                    {
                        string canRemove = b.CanRemove.Contains(i) ? "(x)" : "";
                        Console.WriteLine($"    {i}:{canRemove}{b.FinalInstructions[i].ToString(owner)}");
                    }
                }
            }
#endif

#if ENABLE_NEO_MODE
            // Resolve adjacent box/type-test patterns while both operands still carry
            // their concrete metadata tokens. The pass only performs transformations
            // that preserve Neo's flat-value/reference-slot representation.
            Optimizer.FoldBoxTypeTests(blocks, appdomain, symbolic?.Set);
#endif
            Optimizer.ForwardCopyPropagation(blocks, hasReturn, baseRegStart);
            Optimizer.BackwardsCopyPropagation(blocks, hasReturn, baseRegStart);
            Optimizer.ForwardCopyPropagation(blocks, hasReturn, baseRegStart);
            Optimizer.EliminateConstantLoad(blocks, hasReturn);
#if ENABLE_NEO_MODE
            // Neo Step 12c: fold `Ldloca V, R` + <Ldfld/Stfld/Initobj> R into a single
            // inline-direct instruction that references V directly. Uses the same CanRemove
            // channel as BCP/FCP, so the emit loop below handles addr / symbols / branch
            // remap automatically.
            Optimizer.FoldLdlocaFieldAccess(blocks, hasReturn);
#endif

#if OUTPUT_JIT_RESULT
            if (symbolic == null) DumpBlocks("Optimizer", blocks, method);
#endif

            List<OpCodeR> res = new List<OpCodeR>();
            Dictionary<int, int> jumpTargets = new Dictionary<int, int>();
            int bIdx = 0;
            HashSet<int> inlinedBranches = new HashSet<int>();
            int curIndex = 0;
            foreach (var b in blocks)
            {
                jumpTargets[bIdx++] = res.Count;
                bool isInline = false;
                int inlineOffset = 0;
                bool inlineAddressSet = false;
                for (idx = 0; idx < b.FinalInstructions.Count; idx++)
                {
                    RegisterVMSymbol oriIns;
                    bool hasOri = b.InstructionMapping.TryGetValue(idx, out oriIns);
                    if (hasOri)
                    {
                        if (isInline)
                        {
                            if (!inlineAddressSet)
                            {
                                var caller = oriIns;
                                while (caller.ParentSymbol != null)
                                    caller = caller.ParentSymbol.Value;
                                addr[caller.Instruction] = curIndex;
                                inlineAddressSet = true;
                            }
                        }
                        else
                            addr[oriIns.Instruction] = curIndex;
                    }
                    if (b.CanRemove.Contains(idx))
                    {
                        if (isInline)
                            inlineOffset--;
                        continue;
                    }
                    var ins = b.FinalInstructions[idx];
                    if (ins.Code == OpCodeREnum.InlineStart)
                    {
                        inlineAddressSet = false;
                        isInline = true;
                        inlineOffset = res.Count;
                    }
                    else if (ins.Code == OpCodeREnum.InlineEnd)
                    {
                        isInline = false;
                    }
                    else
                    {
                        if (isInline)
                        {
                            if (Optimizer.IsBranching(ins.Code))
                            {
                                ins.Operand += inlineOffset;
                                inlinedBranches.Add(res.Count);
                            }
                            else if (Optimizer.IsIntermediateBranching(ins.Code))
                            {
                                ins.Operand4 += inlineOffset;
                                inlinedBranches.Add(res.Count);
                            }
                            else if (ins.Code == OpCodeREnum.Switch)
                            {
                                int[] targets = jumptables[ins.Operand];
                                for (int j = 0; j < targets.Length; j++)
                                {
                                    targets[j] = targets[j] + inlineOffset;
                                }
                                inlinedBranches.Add(res.Count);
                            }
                        }
                        if (hasOri)
                            symbols.Add(res.Count, oriIns);
                        curIndex++;
                        symbolic?.Record(ins, oriIns);
                        res.Add(ins);
                    }
                }
            }
#if !ENABLE_NEO_MODE
            if (symbolic != null)
#endif
            foreach (var clause in body.ExceptionHandlers)
            {
                addr[clause.TryStart] = jumpTargets[entryMapping[clause.TryStart]];
                if (clause.TryEnd != null) addr[clause.TryEnd] = jumpTargets[entryMapping[clause.TryEnd]];
                addr[clause.HandlerStart] = jumpTargets[entryMapping[clause.HandlerStart]];
                if (clause.FilterStart != null) addr[clause.FilterStart] = jumpTargets[entryMapping[clause.FilterStart]];
                if (clause.HandlerEnd != null) addr[clause.HandlerEnd] = jumpTargets[entryMapping[clause.HandlerEnd]];
            }
            for (int i = 0; i < res.Count; i++)
            {
                var op = res[i];
                if (Optimizer.IsBranching(op.Code) && !inlinedBranches.Contains(i))
                {
                    op.Operand = jumpTargets[op.Operand];
                    res[i] = op;
                }
                else if (Optimizer.IsIntermediateBranching(op.Code) && !inlinedBranches.Contains(i))
                {
                    op.Operand4 = jumpTargets[op.Operand4];
                    res[i] = op;
                }
                else if (op.Code == OpCodeREnum.Switch && !inlinedBranches.Contains(i))
                {
                    int[] targets = jumptables[op.Operand];
                    for (int j = 0; j < targets.Length; j++)
                    {
                        targets[j] = jumpTargets[targets[j]];
                    }
                }
                else if(op.Code == OpCodeREnum.Leave || op.Code == OpCodeREnum.Leave_S)
                {
                    var target = (Instruction)symbols[i].Instruction.Operand;
                    op.Operand = symbolic == null ? addr[target] : jumpTargets[entryMapping[target]];
                    res[i] = op;
                }
            }
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
            //FixSymbol(symbols);
#else
            symbols = null;
#endif
            frame = new CompiledFrame();
            frame.SwitchTargets = jumptables;
            frame.Symbols = symbols;
#if ENABLE_NEO_MODE
            int reserved = baseRegStart;
#else
            int reserved = locVarRegStart;
#endif
            // Preserve contiguous parameter and local slots for each inline frame.
            if (symbolic?.Debug != null) reserved = symbolic.Set.DebugSlots(def);
            var totalRegCnt = Optimizer.CleanupRegister(res, reserved, hasReturn);
            frame.StackRegisterCount = Math.Max(totalRegCnt - baseRegStart, 0);
            if (symbolic != null || registersOnly)
            {
                frame.CodeBody = res.ToArray();
                return;
            }
            FinishRegisters(res, locVarRegStart, baseRegStart, totalRegCnt, ref frame, addr);
        }

#if ENABLE_NEO_MODE
        IType[] SpecializeRegisters(List<OpCodeR> res, short locVarRegStart, short baseRegStart,
            int totalRegCnt, ref CompiledFrame frame)
        {
            var initialTypes = BuildInitialRegisterTypes(locVarRegStart, totalRegCnt);
            int newTotalRegCnt;
            var registerTypes = Optimizer.TypeSpecializeAndRenameNeoRegisters(
                res, locVarRegStart, baseRegStart, totalRegCnt, initialTypes, appdomain, method, ref frame, out newTotalRegCnt);
            frame.StackRegisterCount = Math.Max(newTotalRegCnt - baseRegStart, 0);
            frame.CodeBody = res.ToArray();
            return registerTypes;
        }
#endif

        void FinishRegisters(List<OpCodeR> res, short locVarRegStart, short baseRegStart,
            int totalRegCnt, ref CompiledFrame frame, Dictionary<Instruction, int> addr)
        {
#if ENABLE_NEO_MODE
            var registerTypes = SpecializeRegisters(res, locVarRegStart, baseRegStart, totalRegCnt, ref frame);
#endif
#if OUTPUT_JIT_RESULT
            Console.WriteLine($"Final Results for {method}:");

            for (int i = 0; i < res.Count; i++)
            {
                Console.WriteLine($"    {i}:{res[i].ToString(method)}");
            }

#endif
#if !ENABLE_NEO_MODE
            frame.CodeBody = res.ToArray();
            ObserveRegisters?.Invoke(method, (Array)frame.CodeBody.Clone());
#endif
#if ENABLE_NEO_MODE
            var candidates = BindFrame(ref frame, registerTypes, addr, null);
            BindClrRedirections(frame.NeoExecuteBody, candidates, declaringType.ModuleIndices.Methods);
#if OUTPUT_JIT_RESULT
            Console.WriteLine($"Neo Lowered Results for {method}:");
            for (int i = 0; i < frame.NeoExecuteBody.Length; i++)
                Console.WriteLine($"    {i}: {frame.NeoExecuteBody[i].ToString(method, frame)}");
#endif
#endif
            method.Compiling = false;
        }

#if ENABLE_NEO_MODE

        static int Measure(IType type)
        {
            if (type.TypeForCLR == typeof(IntPtr) || type.TypeForCLR == typeof(UIntPtr))
                return IntPtr.Size;
            if (!type.IsValueType || type.NeoValueLayout.ReferenceCount != 0)
                throw new NotSupportedException(type.FullName);
            return type.NeoValueLayout.Size;
        }

        void BindLdfld(ref OpCodeR op, object token)
        {
            var offset = appdomain.GetFieldOffset(token, declaringType, method, out IType type, out IType fieldType);
            var owner = type as CLRType;
            if (type is ILType || owner != null && owner.StructStorage == StructStorage.Inline)
            {
                op.Code = GetLdfldCodeForType(fieldType);
                // A native integer uses the I8/U8 field access but retains platform arithmetic.
                if (op.Code == OpCodeREnum.Ldfld_I8 || op.Code == OpCodeREnum.Ldfld_U8)
                    op.Operand = fieldType == appdomain.IntPtrType ? NeoArrayKind.IntPtr :
                        fieldType == appdomain.UIntPtrType ? NeoArrayKind.UIntPtr : 0;
                op.Operand2 = offset.PrimitiveOffset;
                op.Operand3 = offset.ReferenceOffset;
                if (op.Code == OpCodeREnum.Ldfld_Value || op.Code == OpCodeREnum.Ldfld_Ref)
                {
                    // Keep the type token until register specialization has
                    // assigned a distinct slot to each incompatible layout.
                    appdomain.CacheType(fieldType);
                    op.Operand = fieldType.GetHashCode();
                }
                op.Operand4 = NeoFieldReceiverKind(type);
            }
            else
            {
                // CLR field identifiers are not byte offsets, even on IL-derived objects.
                op.OperandLong = ((long)type.GetHashCode() << 32) | (uint)offset.PrimitiveOffset;
                op.Operand4 = 0;
            }
        }

        void BindLdflda(ref OpCodeR op, object token)
        {
            var offset = appdomain.GetFieldOffset(token, declaringType, method, out IType type, out IType fieldType);
            appdomain.CacheType(fieldType);
            op.Operand = fieldType.GetHashCode();
            op.Operand2 = offset.PrimitiveOffset;
            op.Operand3 = offset.ReferenceOffset;
            // A CLR base field uses the adaptor even if the receiver
            // register holds the derived IL type.
            appdomain.CacheType(type);
            op.Operand4 = type.GetHashCode();
        }

        void BindStfld(ref OpCodeR op, object token)
        {
            var offset = appdomain.GetFieldOffset(token, declaringType, method, out IType type, out IType fieldType);
            if(type is ILType)
            {
                op.Code = GetStfldCodeForType(fieldType);
                if (op.Code == OpCodeREnum.Stfld_Value)
                {
                    int fieldPrimitiveSize;
                    int fieldReferenceCount;
                    if (fieldType is ILType ilFieldType)
                    {
                        fieldPrimitiveSize = ilFieldType.TotalPrimitiveSize;
                        fieldReferenceCount = ilFieldType.TotalReferenceCount;
                    }
                    else if (fieldType is CLRType clrFieldType &&
                             clrFieldType.StructStorage == StructStorage.Inline)
                    {
                        fieldPrimitiveSize = clrFieldType.TotalPrimitiveSize;
                        fieldReferenceCount = clrFieldType.TotalReferenceCount;
                    }
                    else
                    {
                        throw new InvalidOperationException(
                            "Stfld_Value requires an Inline value type.");
                    }
                    op.Operand = fieldPrimitiveSize;
                    op.Operand2 = offset.PrimitiveOffset;
                    op.Operand3 = ((fieldReferenceCount & 0xFFFF) << 16) | (offset.ReferenceOffset & 0xFFFF);
                }
                else
                {
                    op.Operand2 = offset.PrimitiveOffset;
                    op.Operand3 = offset.ReferenceOffset;
                }
                // Candidate only; the receiver slot layout decides the
                // final heap / inline / Ref Slot variant during lowering.
                op.Operand4 = NeoFieldReceiverKind(type);
            }
            else if (type is CLRType clrRecvT2 && clrRecvT2.StructStorage == StructStorage.Inline)
            {
                op.Code = GetStfldCodeForType(fieldType);
                if (op.Code == OpCodeREnum.Stfld_Value)
                {
                    int fieldPrimSize;
                    int fieldRefCount;
                    if (fieldType is ILType ilFieldType)
                    {
                        fieldPrimSize = ilFieldType.TotalPrimitiveSize;
                        fieldRefCount = ilFieldType.TotalReferenceCount;
                    }
                    else
                    {
                        var clrFieldType = (CLRType)fieldType;
                        fieldPrimSize = clrFieldType.TotalPrimitiveSize;
                        fieldRefCount = clrFieldType.TotalReferenceCount;
                    }
                    op.Operand = fieldPrimSize;
                    op.Operand2 = offset.PrimitiveOffset;
                    op.Operand3 = ((fieldRefCount & 0xFFFF) << 16) | (offset.ReferenceOffset & 0xFFFF);
                }
                else
                {
                    op.Operand2 = offset.PrimitiveOffset;
                    op.Operand3 = offset.ReferenceOffset;
                }
                op.Operand4 = 1; // inline direct candidate
            }
            else
            {
                // Preserve the CLR declaring type for address and adaptor resolution.
                op.OperandLong = ((long)type.GetHashCode() << 32) | (uint)offset.PrimitiveOffset;
                op.Operand4 = 0;
            }
        }

        void BindLdsflda(ref OpCodeR op, object token)
        {
            var offset = appdomain.GetStaticFieldOffset(token, declaringType, method, out IType type, out IType fieldType);
            op.Operand = method.GetTypeTokenHashCode(((FieldReference)token).FieldType);
            op.Operand2 = type is CLRType staticClr ? staticClr.GetFieldIndex(token) : offset.PrimitiveOffset;
            op.Operand3 = type.GetHashCode();
        }

        int[] BindFrame(ref CompiledFrame frame, IType[] registerTypes, Dictionary<Instruction,int> addr,
            int?[] fileIndices)
        {
            ObserveRegisters?.Invoke(method, (Array)frame.CodeBody.Clone());
            AllocateLocalStackSpaces(ref frame, registerTypes);
            PropagateByRefReferentOffsets(ref frame);
            // Keep frame.CodeBody in register-index form (used by inliner,
            // debugger, optimization passes when this method is later inlined).
            // ExecuteNeo runs against a lowered copy where Register1/2/3 hold
            // byte offsets after LowerNeoOffsets.
            frame.NeoExecuteBody = (OpCodeR[])frame.CodeBody.Clone();
            if (addr != null) BuildNeoExceptionHandlers(ref frame, addr);
            else if (frame.NeoExceptionHandlers != null) SetHandlerOffsets(ref frame, frame.NeoExceptionHandlers);
            Optimizer.LowerNeoOffsets(ref frame, appdomain, method, method.ReturnType != appdomain.VoidType, fileIndices);
            Async.AsyncTemporaries.Mark(method, ref frame);
            // CodeBody exists only to feed Optimizer.InlineMethod when this method is later
            // considered as an inline callee. Methods above the inline threshold will never
            // qualify, so drop the pre-lowered copy to halve the JIT-time memory footprint.
            if (!FitsNeoInlineBudget(frame.CodeBody))
            {
                frame.CodeBody = null;
            }
            // Only the executable copy uses indices. Inlining and async analysis use tokens.
            var indices = declaringType.ModuleIndices;
            List<int> dependencies = null;
            List<int> candidates = null;
            List<int> virtualCalls = null;
            var output = offline;
            int TypeIndex(IType type, int? index = null) => output == null
                ? indices.AddType(type, index) : index ?? output.TypeIndex(type);
            int FieldIndex(CLRType type, int id, int? index) => output == null
                ? indices.AddField(type, id, index) : index.Value;
            for (int pc = 0; pc < frame.NeoExecuteBody.Length; pc++)
            {
                ref var op = ref frame.NeoExecuteBody[pc];
                var fileIndex = fileIndices?[pc];
                switch (op.Code)
                {
                    case OpCodeREnum.Box:
                    case OpCodeREnum.Unbox:
                    case OpCodeREnum.Unbox_Any:
                    case OpCodeREnum.Unbox_NullableFrame:
                    case OpCodeREnum.Isinst:
                    case OpCodeREnum.Castclass:
                    case OpCodeREnum.Newarr:
                    case OpCodeREnum.Initobj:
                    case OpCodeREnum.Ldobj:
                    case OpCodeREnum.Stobj:
                    case OpCodeREnum.Cpobj:
                        op.Operand = TypeIndex(appdomain.GetType(op.Operand), fileIndex);
                        break;
                    case OpCodeREnum.Ldtoken when op.Operand == 1:
                        if (appdomain.ComputingPrecompiledLayout) break;
                        goto case OpCodeREnum.EnterCatch;
                    case OpCodeREnum.EnterCatch:
                        op.Operand2 = TypeIndex(appdomain.GetType(op.Operand2), fileIndex);
                        break;
                    case OpCodeREnum.Ldtoken when op.Operand == 0:
                        op.Operand4 = TypeIndex(appdomain.GetType(op.Operand4));
                        break;
                    case OpCodeREnum.Ldfld:
                    case OpCodeREnum.Stfld:
                        op.Operand2 = FieldIndex((CLRType)appdomain.GetType(op.Operand3), op.Operand2, fileIndex);
                        op.Operand3 = 0;
                        break;
                    case OpCodeREnum.Ldflda:
                    {
                        var owner = appdomain.GetType(op.Operand);
                        op.Operand = TypeIndex(owner);
                        if (owner is CLRType clrOwner && clrOwner.StructStorage != StructStorage.Inline)
                            op.Operand2 = FieldIndex(clrOwner, op.Operand2, fileIndex);
                        break;
                    }
                    case OpCodeREnum.Ldsfld:
                    case OpCodeREnum.Stsfld:
                    {
                        var owner = appdomain.GetType(op.Operand2);
                        // Ldsfld no longer needs its field type token after specialization.
                        // Stsfld uses the same word for a source reference offset.
                        if (op.Code == OpCodeREnum.Ldsfld) op.Operand = 0;
                        op.Operand2 = TypeIndex(owner);
                        if (owner is CLRType clrOwner)
                            op.Operand3 = FieldIndex(clrOwner, op.Operand3, fileIndex);
                        break;
                    }
                    case OpCodeREnum.Ldsflda:
                    {
                        var owner = appdomain.GetType(op.Operand3);
                        op.Operand3 = TypeIndex(owner);
                        op.Operand = TypeIndex(appdomain.GetType(op.Operand));
                        if (owner is CLRType clrOwner)
                            op.Operand2 = FieldIndex(clrOwner, op.Operand2, fileIndex);
                        break;
                    }
                    case OpCodeREnum.Call:
                    case OpCodeREnum.Callvirt:
                    case OpCodeREnum.Callvirt_IL:
                    case OpCodeREnum.Callvirt_CLR:
                    case OpCodeREnum.Newobj:
                    case OpCodeREnum.EventAdd:
                    case OpCodeREnum.EventRemove:
                    case OpCodeREnum.Ldftn:
                    case OpCodeREnum.Ldvirtftn:
                    case OpCodeREnum.Ldtoken when op.Operand == 2:
                        if (op.Operand2 == 0)
                        {
                            if (offline == null) op.Operand2 = indices.IgnoredCall;
                            else op = new OpCodeR { Code = OpCodeREnum.Nop };
                            break;
                        }
                        var target = appdomain.ResolveNeoMethodToken(op.Operand2);
                        op.Operand2 = offline == null ? indices.AddMethod(target, fileIndex) :
                            fileIndex ?? offline.MethodIndex(target);
                        if (offline != null && (op.Code == OpCodeREnum.Callvirt || op.Code == OpCodeREnum.Callvirt_IL ||
                            op.Code == OpCodeREnum.Callvirt_CLR) && offline.RequiresDispatch(target))
                            (virtualCalls ??= new List<int>()).Add(pc);
                        if (target is ILMethod && op.Code != OpCodeREnum.Ldtoken)
                            (dependencies ??= new List<int>()).Add(op.Operand2);
                        // Async result ownership is final only after AsyncTemporaries.Mark.
                        if ((op.Code == OpCodeREnum.Call || op.Code == OpCodeREnum.Callvirt_CLR) &&
                            target is CLRMethod clr && !clr.IsDelegateInvoke)
                        {
                            ref var map = ref frame.NeoCallParams[op.Operand];
                            if (map.ManagedArgumentCount == 0 && map.RedirectReceiverScratch.Size == 0 &&
                                !map.TemporaryResult && !map.ForwardResult)
                                (candidates ??= new List<int>()).Add(pc);
                        }
                        break;
                }
            }
            frame.VirtualCalls = virtualCalls?.ToArray();
            frame.NeoDependencies = dependencies == null ? Array.Empty<int>() : dependencies.ToArray();
            return candidates == null ? Array.Empty<int>() : candidates.ToArray();
        }

        // Apply host registrations only to the instance's executable copy.
        internal static void BindClrRedirections(OpCodeR[] body, int[] candidates, IMethod[] methods)
        {
            foreach (int pc in candidates)
            {
                ref var op = ref body[pc];
                // An external declaration can resolve to an already loaded IL module.
                if (methods[op.Operand2] is ILMethod) continue;
                if (((CLRMethod)methods[op.Operand2]).RedirectionNeo == null) continue;
                op.Code = op.Code switch
                {
                    OpCodeREnum.Call => OpCodeREnum.Call_CLR_Bound,
                    OpCodeREnum.Callvirt_CLR => OpCodeREnum.Callvirt_CLR_Bound,
                    _ => throw new InvalidProgramException()
                };
            }
        }

        void BuildNeoExceptionHandlers(ref CompiledFrame frame, Dictionary<Instruction, int> addr)
        {
            var clauses = def.Body.ExceptionHandlers;
            if (clauses.Count == 0) return;
            var handlers = new CLR.Method.ExceptionHandler[clauses.Count];
            for (int i = 0; i < clauses.Count; i++)
            {
                var clause = clauses[i];
                handlers[i] = new CLR.Method.ExceptionHandler {
                    TryStart = addr[clause.TryStart],
                    TryEnd = (clause.TryEnd == null ? frame.CodeBody.Length : addr[clause.TryEnd]) - 1,
                    HandlerStart = addr[clause.HandlerStart],
                    FilterStart = clause.FilterStart == null ? -1 : addr[clause.FilterStart],
                    HandlerEnd = (clause.HandlerEnd == null ? frame.CodeBody.Length : addr[clause.HandlerEnd]) - 1,
                    HandlerType = clause.HandlerType == Mono.Cecil.Cil.ExceptionHandlerType.Filter
                        ? CLR.Method.ExceptionHandlerType.Filter :
                        clause.HandlerType == Mono.Cecil.Cil.ExceptionHandlerType.Catch
                        ? CLR.Method.ExceptionHandlerType.Catch :
                        clause.HandlerType == Mono.Cecil.Cil.ExceptionHandlerType.Fault
                            ? CLR.Method.ExceptionHandlerType.Fault : CLR.Method.ExceptionHandlerType.Finally,
                    CatchType = clause.CatchType == null ? null : appdomain.GetType(clause.CatchType, declaringType, method)
                };
            }
            SetHandlerOffsets(ref frame, handlers);
        }

        void SetHandlerOffsets(ref CompiledFrame frame, CLR.Method.ExceptionHandler[] handlers)
        {
            foreach (var handler in handlers)
                if (handler.HandlerType == CLR.Method.ExceptionHandlerType.Catch ||
                    handler.HandlerType == CLR.Method.ExceptionHandlerType.Filter)
                {
                    var op = frame.CodeBody[handler.HandlerStart];
                    if (op.Code != OpCodeREnum.EnterCatch)
                        throw new InvalidProgramException($"Missing handler input: {method}");
                    var slot = frame.LocalInfos[op.Register1];
                    if (slot.RefCount != 1 || slot.Size != 4)
                        throw new InvalidProgramException($"Catch input is not a reference slot: {method}");
                    handler.ExceptionOffset = slot.Offset;
                    handler.ExceptionRefOffset = slot.RefOffset;
                }
            frame.NeoExceptionHandlers = handlers;
        }

        void AllocateLocalStackSpaces(ref CompiledFrame frame, IType[] registerTypes)
        {
            var body = def.Body;
            int varCnt = body.Variables.Count;

            // 1) Parameter slots
            int paramCnt = method.ParameterCount + (method.HasThis ? 1 : 0);
            int baseRegStart = paramCnt + varCnt;
            int locVarRegStart = paramCnt;
            int totalRegSlots = paramCnt + varCnt + frame.StackRegisterCount;
            StackSlotInfo[] localInfo = new StackSlotInfo[totalRegSlots];
            bool[] localIsRef = new bool[localInfo.Length];
            var parameters = method.NeoParameters;
            parameters.Slots.CopyTo(localInfo, 0);
            for (int i = 0; i < paramCnt; i++)
            {
                if (method.HasThis && i == 0)
                    localIsRef[i] = !declaringType.IsValueType;
                else
                {
                    var type = method.Parameters[i - (method.HasThis ? 1 : 0)];
                    localIsRef[i] = !type.IsByRef && !type.IsPrimitive && !type.IsValueType;
                }
            }
            frame.ParamInfos = parameters.Slots;
            int offset = frame.ParamPrimitiveSize = parameters.Bytes;
            int refOffset = frame.ParamReferenceCount = parameters.References;

            int localsPrimStart = offset;
            int localsRefStart = refOffset;

            // 2) Local + stack register slots
            //
            // In Neo mode, user-declared locals participate in SSA rename together with stack
            // temporaries: their real slot layout comes from `registerTypes[]` (populated by
            // TypeSpecializeAndRenameNeoRegisters), not the IL-declared VariableType. CopyPropagation
            // may store a callvirt/call result into a register whose IL type differs, and SSA rename
            // routes such incompatible writes to a fresh virtual register; the resulting per-register
            // slot layout is what we honor here. Registers never observed (dead) fall back to a minimal
            // primitive slot.
            for (int reg = locVarRegStart; reg < totalRegSlots; reg++)
            {
                StackSlotInfo slot = default;
                IType regType = (registerTypes != null && reg < registerTypes.Length) ? registerTypes[reg] : null;
                if (regType != null)
                {
                    slot = AllocateSlotForType(regType, ref offset, ref refOffset);
                    if (!slot.IsRef && !regType.IsPrimitive && !regType.IsValueType)
                    {
                        localIsRef[reg] = true;
                    }
                }
                else
                {
                    // Register never observed to hold a value (dead/eliminated); reserve minimal primitive slot.
                    slot = default;
                    slot.Offset = offset;
                    slot.RefOffset = refOffset;
                    slot.Size = 4;
                    slot.RefCount = 0;
                    offset += 4;
                }
                localInfo[reg] = slot;
            }
            frame.LocalInfos = localInfo;
            frame.LocalIsReference = localIsRef;
            frame.LocalTypes = registerTypes;
            frame.TotalStructSize = offset;
            frame.TotalRefSize = refOffset;
            frame.LocalsPrimitiveSize = offset - localsPrimStart;
            frame.LocalsReferenceCount = refOffset - localsRefStart;

            // 3) Return value
            int retPrim = 0, retRef = 0;
            var retType = method.ReturnType;
            frame.ReturnsByRef = retType != null && retType.IsByRef;
            if (retType != null && retType != appdomain.VoidType)
            {
                int dummyOffset = 0, dummyRef = 0;
                AllocateSlotForType(retType, ref dummyOffset, ref dummyRef);
                retPrim = dummyOffset;
                retRef = dummyRef;
                if (retRef != 0 && NeoValueLayout.IsInlineValue(retType))
                    frame.NeoReturnLayout = retType.NeoValueLayout;
            }
            frame.ReturnPrimitiveSize = retPrim;
            frame.ReturnRefCount = retRef;
        }

        // Fill IsRef=true byref slots' RefOffset field with the referent struct's RefOffset,
        // which is the Neo Ref-Slot encoding's "receiverStructRefOffset" (see Optimizer.Neo.cs
        // lowering: Operand4 = -1 - localInfos[reg].RefOffset for Ref-Slot receivers).
        //
        // Producers of byref slots and how the referent RefOffset is derived:
        //   Ldloca/Ldarga: RefOffset of the source local/parameter slot
        //   Ldflda:        RefOffset of the receiver + field.ReferenceOffset
        //                  (encoded on the ldflda op at translate time)
        //   Ldsflda:       0 (static storage lives on ILType.StaticInstance heap)
        void PropagateByRefReferentOffsets(ref CompiledFrame frame)
        {
            var body = frame.CodeBody;
            var locals = frame.LocalInfos;
            for (int i = 0; i < body.Length; i++)
            {
                var op = body[i];
                switch (op.Code)
                {
                    case OpCodeREnum.Ldloca:
                    case OpCodeREnum.Ldloca_S:
                    case OpCodeREnum.Ldarga:
                    case OpCodeREnum.Ldarga_S:
                        {
                            short dst = op.Register1;
                            short src = op.Register2;
                            if (dst >= 0 && dst < locals.Length && src >= 0 && src < locals.Length && locals[dst].IsRef)
                            {
                                var slot = locals[dst];
                                slot.RefOffset = locals[src].RefOffset;
                                locals[dst] = slot;
                            }
                        }
                        break;
                    case OpCodeREnum.Ldflda:
                        {
                            short dst = op.Register1;
                            short src = op.Register2;
                            if (dst >= 0 && dst < locals.Length && locals[dst].IsRef)
                            {
                                var slot = locals[dst];
                                int receiverRefOffset = 0;
                                if (src >= 0 && src < locals.Length)
                                    receiverRefOffset = locals[src].RefOffset;
                                slot.RefOffset = receiverRefOffset + op.Operand3;
                                locals[dst] = slot;
                            }
                        }
                        break;
                    case OpCodeREnum.Ldsflda:
                        {
                            short dst = op.Register1;
                            if (dst >= 0 && dst < locals.Length && locals[dst].IsRef)
                            {
                                var slot = locals[dst];
                                slot.RefOffset = 0;
                                locals[dst] = slot;
                            }
                        }
                        break;
                }
            }
        }

        StackSlotInfo AllocateSlotForType(IType t, ref int offset, ref int refOffset)
            => AllocateNeoFrameSlot(t, ref offset, ref refOffset, appdomain);

        internal static StackSlotInfo AllocateNeoFrameSlot(IType t, ref int offset, ref int refOffset, Enviorment.AppDomain appdomain)
        {
            StackSlotInfo slot = default;
            if (t.IsByRef)
            {
                // Managed pointer (&T): an 8-byte Ref Slot holding (objectIndex:int, offset:int).
                // Produced by ldloca/ldarga/ldflda/ldsflda. Design §15.5: byref slot is 8 bytes,
                // no managed reference count (frame refs stay positional in mStack).
                //
                // For IsRef=true slots, StackSlotInfo.RefOffset is repurposed: it stores the
                // referent struct's RefOffset (used by Neo Ref-Slot receiver encoding), not the
                // allocator's counter. The real value is filled in later by
                // PropagateByRefReferentOffsets after scanning ldloca/ldarga/ldflda producers.
                slot.Offset = offset;
                slot.RefOffset = 0;
                slot.Size = 8;
                slot.RefCount = 0;
                slot.IsRef = true;
                offset += 8;
            }
            else if (t.IsPrimitive || t.IsEnum)
            {
                // Enums (IL or CLR) are represented on the Neo evaluation stack as their
                // underlying primitive (typically int32). Both live in a plain primitive
                // slot with zero mStack ref count; falling through to the boxed-CLR-value
                // branch below would incorrectly allocate an extra ref slot and desync
                // the return-value marshalling paths (see Ret handler enum coverage).
                int size;
                if (t.IsEnum)
                {
                    // IL enum: fieldTypes[0] is the underlying primitive IType.
                    // CLR enum: TypeForCLR is the enum type; Enum.GetUnderlyingType gives us
                    //          the raw primitive, which we look up in the AppDomain type table.
                    IType underlying;
                    if (t is ILType ilEnum)
                        underlying = ilEnum.FieldTypes[0];
                    else
                        underlying = appdomain.GetType(Enum.GetUnderlyingType(t.TypeForCLR));
                    size = appdomain.GetPrimitiveSize(underlying);
                }
                else
                {
                    size = appdomain.GetPrimitiveSize(t);
                }
                // Neo stack slots widen sub-int primitives (bool / byte / sbyte / short / ushort / char)
                // to 4 bytes so slot layout matches CIL evaluation-stack semantics and the SSA-rename
                // pass's SlotLayoutCompatible check. Runtime read/write of these values uses
                // int-width instructions (see Ceq / Clt / Brtrue handlers), which would otherwise
                // overwrite adjacent slots.
                if (size < 4)
                    size = 4;
                offset = AlignNeoOffset(offset, GetNeoNaturalAlignment(t, size));
                slot.Offset = offset;
                slot.RefOffset = refOffset;
                slot.Size = size;
                slot.RefCount = 0;
                offset += size;
            }
            else if (t.IsValueType && t is ILType il)
            {
                offset = AlignNeoOffset(offset, il.NeoPrimitiveAlignment);
                int size = il.TotalPrimitiveSize;
                int refSize = il.TotalReferenceCount;
                slot.Offset = offset;
                slot.RefOffset = refOffset;
                slot.Size = size;
                slot.RefCount = refSize;
                offset += size;
                refOffset += refSize;
            }
            else if (t.IsValueType && !t.IsEnum && t is ILRuntime.CLR.TypeSystem.CLRType clr && clr.StructStorage == ILRuntime.CLR.TypeSystem.StructStorage.Inline)
            {
                // CLR Inline values use their flattened CLR layout, including the
                // struct's natural alignment and its separate reference segment.
                offset = AlignNeoOffset(offset, clr.MaxAlignment);
                int size = clr.TotalPrimitiveSize;
                int refSize = clr.TotalReferenceCount;
                slot.Offset = offset;
                slot.RefOffset = refOffset;
                slot.Size = size;
                slot.RefCount = refSize;
                offset += size;
                refOffset += refSize;
            }
            else
            {
                // CLR value type (Boxed) / reference type -> stored as reference (mStack index).
                // Byte-identical to a reference-type slot: 4-byte primitive slot + 1 mStack ref slot.
                offset = AlignNeoOffset(offset, 4);
                slot.Offset = offset;
                slot.RefOffset = refOffset;
                slot.Size = 4; // Need 4 bytes to store the mStack index in the primitive frame
                slot.RefCount = 1;
                offset += 4;
                refOffset++;
            }
            return slot;
        }

        internal static int AlignNeoOffset(int offset, int alignment)
        {
            if (alignment < 1)
                alignment = 1;
            return (offset + alignment - 1) & ~(alignment - 1);
        }

        internal static int GetNeoNaturalAlignment(IType type, int slotSize)
        {
            Type clrType = type.TypeForCLR;
            int alignment;
            if (clrType == typeof(long) || clrType == typeof(ulong) || clrType == typeof(double))
                alignment = 8;
            else if (clrType == typeof(IntPtr) || clrType == typeof(UIntPtr))
                alignment = 8;
            else if (clrType == typeof(short) || clrType == typeof(ushort) ||
                     clrType == typeof(char))
                alignment = 2;
            else if (clrType == typeof(bool) || clrType == typeof(byte) ||
                     clrType == typeof(sbyte))
                alignment = 1;
            else
                alignment = 4;

            // Narrow primitives occupy an int-width frame slot, so their slot
            // start must still be at least 4-byte aligned.
            return Math.Max(alignment, Math.Min(slotSize, 4));
        }
#endif
        void PrepareJumpTable(object token)
        {
            int hashCode = token.GetHashCode();

            if (jumptables == null)
                jumptables = new Dictionary<int, int[]>();
            if (jumptables.ContainsKey(hashCode))
                return;
            Mono.Cecil.Cil.Instruction[] e = token as Mono.Cecil.Cil.Instruction[];
            int[] addrs = new int[e.Length];
            for (int i = 0; i < e.Length; i++)
            {
                addrs[i] = entryMapping[e[i]];
            }

            jumptables[hashCode] = addrs;
        }

        public static void FixSymbol(Dictionary<int, RegisterVMSymbol> symbol)
        {
            HashSet<Instruction> includedIns = new HashSet<Instruction>();
            foreach(var i in symbol.ToArray())
            {
                RegisterVMSymbol cur = i.Value;
                RegisterVMSymbolLink link = null;
                while (cur.ParentSymbol != null)
                {
                    link = cur.ParentSymbol;
                    cur = cur.ParentSymbol.Value;
                }
                var sm = cur.Method.Definition.DebugInformation.GetSequencePointMapping();
                var sq = FindSequencePoint(cur.Instruction, sm);
                if(sq != null && !includedIns.Contains(sq))
                {
                    includedIns.Add(sq);
                    cur.Instruction = sq;
                    if (link != null)
                        link.Value = cur;
                    else
                    {
                        symbol[i.Key] = cur;
                    }
                }
            }
        }

        static Instruction FindSequencePoint(Instruction ins, IDictionary<Instruction, SequencePoint> seqMapping)
        {
            Mono.Cecil.Cil.Instruction cur = ins;
            Mono.Cecil.Cil.SequencePoint sp;
            while (!seqMapping.TryGetValue(cur, out sp) && cur.Previous != null)
                cur = cur.Previous;

            return cur;
        }
        void Translate(CodeBasicBlock block, Instruction ins, short locVarRegStart, ref short baseRegIdx)
        {
            List<OpCodeR> lst = block.FinalInstructions;
            OpCodeR op = new OpCodeR();
            var code = ins.OpCode;
            var token = ins.Operand;
#if ENABLE_NEO_MODE
            ILType unboxResult = null;
#endif
            op.Code = RegisterOpcodes.FromCecil(code.Code);
            bool hasRet;
            switch (code.Code)
            {
                case Code.Br_S:
                case Code.Br:
                    op.Operand = entryMapping[(Mono.Cecil.Cil.Instruction)token];
                    break;
                case Code.Brtrue:
                case Code.Brtrue_S:
                case Code.Brfalse:
                case Code.Brfalse_S:
                    op.Register1 = --baseRegIdx;
                    op.Operand = entryMapping[(Mono.Cecil.Cil.Instruction)token];
                    break;
                case Code.Switch:
                    op.Register1 = --baseRegIdx;
                    PrepareJumpTable(token);
                    op.Operand = token.GetHashCode();
                    break;
                case Code.Blt:
                case Code.Blt_S:
                case Code.Blt_Un:
                case Code.Blt_Un_S:
                case Code.Ble:
                case Code.Ble_S:
                case Code.Ble_Un:
                case Code.Ble_Un_S:
                case Code.Bgt:
                case Code.Bgt_S:
                case Code.Bgt_Un:
                case Code.Bgt_Un_S:
                case Code.Bge:
                case Code.Bge_S:
                case Code.Bge_Un:
                case Code.Bge_Un_S:
                case Code.Beq:
                case Code.Beq_S:
                case Code.Bne_Un:
                case Code.Bne_Un_S:
                    op.Register1 = (short)(baseRegIdx - 2);
                    op.Register2 = (short)(baseRegIdx - 1);
                    baseRegIdx -= 2;
                    op.Operand = entryMapping[(Mono.Cecil.Cil.Instruction)token];
                    break;
                case Code.Ldc_I4_0:
                case Code.Ldc_I4_1:
                case Code.Ldc_I4_2:
                case Code.Ldc_I4_3:
                case Code.Ldc_I4_4:
                case Code.Ldc_I4_5:
                case Code.Ldc_I4_6:
                case Code.Ldc_I4_7:
                case Code.Ldc_I4_8:
                case Code.Ldc_I4_M1:
                case Code.Ldnull:
                    op.Register1 = baseRegIdx++;
                    break;
#if ENABLE_NEO_MODE
                case Code.Sizeof:
                    op.Register1 = baseRegIdx++;
                    if (symbolic != null)
                    {
                        if (!symbolic.Set.TryMeasure((TypeReference)token, out int size)) break;
                        symbolic.References[ins] = default;
                        op.Operand = size;
                    }
                    else op.Operand = Measure(appdomain.GetType(token, declaringType, method));
                    op.Code = OpCodeREnum.Ldc_I4;
                    break;
                case Code.Localloc:
                    op.Register1 = op.Register2 = (short)(baseRegIdx - 1);
                    break;
#endif
                case Code.Ldc_I4:
                    op.Register1 = baseRegIdx++;
                    op.Operand = (int)token;
                    break;
                case Code.Ldc_I4_S:
                    op.Register1 = baseRegIdx++;
                    op.Operand = (sbyte)token;
                    break;
                case Code.Ldc_I8:
                    op.Register1 = baseRegIdx++;
                    op.OperandLong = (long)token;
                    break;
                case Code.Ldc_R4:
                    op.Register1 = baseRegIdx++;
                    op.OperandFloat = (float)token;
                    break;
                case Code.Ldc_R8:
                    op.Register1 = baseRegIdx++;
                    op.OperandDouble = (double)token;
                    break;
                case Code.Ldstr:
                    op.Register1 = baseRegIdx++;
#if ENABLE_NEO_MODE
                    if (symbolic == null) op.OperandLong = declaringType.ModuleIndices.AddString((string)token);
#else
                    if (symbolic == null) op.OperandLong = appdomain.CacheString(token);
#endif
                    break;
                case Code.Newobj:
                    {
                        bool canInline, isILMethod;
                        ILMethod toInline;
                        IMethod m;
                        var pCnt = InitializeFunctionParam(ref op, token, out hasRet, out canInline, out m, out toInline, out isILMethod);
                        int pushCnt = Math.Max(pCnt - CallRegisterParamCount, 0);
                        for (int i = pCnt; i > pCnt - pushCnt; i--)
                        {
                            OpCodes.OpCodeR op2 = new OpCodes.OpCodeR();
                            op2.Code = OpCodes.OpCodeREnum.Push;
                            op2.Register1 = (short)(baseRegIdx - i);
                            lst.Add(op2);
                        }
                        if (pushCnt < pCnt)
                        {
                            switch (pCnt - pushCnt)
                            {
                                case 1:
                                    op.Register2 = (short)(baseRegIdx - 1);
                                    break;
                                case 2:
                                    op.Register3 = (short)(baseRegIdx - 1);
                                    op.Register2 = (short)(baseRegIdx - 2);
                                    break;
                                case 3:
                                    op.Register4 = (short)(baseRegIdx - 1);
                                    op.Register3 = (short)(baseRegIdx - 2);
                                    op.Register2 = (short)(baseRegIdx - 3);
                                    break;
                            }
                        }
                        baseRegIdx -= (short)pCnt;
                        op.Register1 = baseRegIdx++;
#if !ENABLE_NEO_MODE
                        BindRedirection(ref op, m, false);
#endif
                    }
                    break;
                case Code.Call:
                case Code.Callvirt:
                    {
#if ENABLE_NEO_MODE
                        // C# typeof uses a type token followed by the core library conversion.
                        // The Neo token already carries the reflection Type, including logical types.
                        if (code.Code == Code.Call && lst.Count != 0 && lst[lst.Count - 1].Code == OpCodeREnum.Ldtoken &&
                            lst[lst.Count - 1].Operand == 1 && token is MethodReference typeFromHandle &&
                            typeFromHandle.Name == "GetTypeFromHandle" && !typeFromHandle.HasThis &&
                            typeFromHandle.Parameters.Count == 1 &&
                            typeFromHandle.Parameters[0].ParameterType.FullName == typeof(RuntimeTypeHandle).FullName &&
                            (symbolic != null ? typeFromHandle.DeclaringType.FullName == typeof(Type).FullName :
                                appdomain.GetType(typeFromHandle.DeclaringType, declaringType, method) is CLRType systemType &&
                                systemType.TypeForCLR == typeof(Type)))
                            return;
#endif
                        bool canInline, isILMethod;
                        ILMethod toInline;
                        IMethod m;
                        var pCnt = InitializeFunctionParam(ref op, token, out hasRet, out canInline, out m, out toInline, out isILMethod);
                        if (symbolic != null)
                        {
                            var target = (MethodReference)token;
                            if (symbolic.References[ins].Kind == Metadata.RelocationKind.Constructor ||
                                target.Name == ".ctor" && target.Parameters.Count == 0 &&
                                (target.DeclaringType.FullName == "System.Object" || target.DeclaringType.FullName == "System.Attribute"))
                            {
                                baseRegIdx -= checked((short)pCnt);
                                return;
                            }
                            if (ins.Previous?.OpCode.Code == Code.Constrained)
                                op.Operand4 = checked(symbolic.References[ins.Previous].Index + 1);
                        }
                        bool hasConstrained = false;
                        int constrainIdx = -1;
                        if (lst.Count > 0)
                        {
                            constrainIdx = lst.Count - 1;
                            hasConstrained = lst[constrainIdx].Code == OpCodeREnum.Constrained;
                        }
#if ENABLE_NEO_MODE
                        if (hasConstrained && m is CLRMethod contract && contract.DeclearingType.IsInterface &&
                            appdomain.GetType(lst[constrainIdx].Operand) is IType { IsValueType: true } receiver &&
                            appdomain.SupportsILInterfaceDispatch(contract.DeclearingType.TypeForCLR))
                        {
                            if (receiver is ILType ilReceiver)
                                m = ilReceiver.ResolveNeoContract(contract);
                            else
                            {
                                var mapping = receiver.TypeForCLR.GetInterfaceMap(contract.DeclearingType.TypeForCLR);
                                int slot = Array.IndexOf(mapping.InterfaceMethods, contract.MethodInfo);
                                if (slot < 0) throw new MissingMethodException(receiver.FullName, contract.Name);
                                var implementation = mapping.TargetMethods[slot];
                                if (implementation.DeclaringType != receiver.TypeForCLR)
                                    throw new NotSupportedException($"Default interface implementation: {implementation}");
                                m = new CLRMethod(implementation, (CLRType)receiver, appdomain);
                            }
                            appdomain.CacheMethod(m);
                            op.Operand2 = m.GetHashCode();
                            op.Code = OpCodeREnum.Call;
                            isILMethod = m is ILMethod;
                            lst.RemoveAt(constrainIdx);
                            block.InstructionMapping.Remove(constrainIdx);
                            hasConstrained = false;
                        }
                        var valueType = hasConstrained ? appdomain.GetType(lst[constrainIdx].Operand) as CLRType : null;
                        var overrideMethod = valueType != null && valueType.IsValueType ? valueType.GetVirtualMethod(m) as CLRMethod : null;
                        if (overrideMethod != null &&
                            (overrideMethod.NullableBinding != null ||
                             overrideMethod.MethodInfo.DeclaringType == valueType.TypeForCLR && overrideMethod.MethodInfo.IsVirtual))
                        {
                            m = overrideMethod;
                            appdomain.CacheMethod(m);
                            op.Operand2 = m.GetHashCode();
                            op.Code = OpCodeREnum.Call;
                            lst.RemoveAt(constrainIdx);
                            block.InstructionMapping.Remove(constrainIdx);
                            hasConstrained = false;
                        }
                        if (hasConstrained)
                        {
                            var prefix = lst[constrainIdx];
                            var constrainedType = appdomain.GetType(prefix.Operand);
                            ILMethod implementation = null;
                            if (constrainedType.IsValueType && constrainedType is ILType ilType)
                                implementation = ilType.GetDelegateVirtualMethod(m) as ILMethod;
                            if (implementation != null && implementation.DeclearingType == constrainedType)
                            {
                                m = implementation;
                                appdomain.CacheMethod(m);
                                op.Operand2 = m.GetHashCode();
                                op.Code = OpCodeREnum.Call;
                                isILMethod = true;
                                lst.RemoveAt(constrainIdx);
                                block.InstructionMapping.Remove(constrainIdx);
                                hasConstrained = false;
                            }
                            else if (!constrainedType.IsValueType || m.DeclearingType == appdomain.ObjectType ||
                                implementation?.DeclearingType.IsInterface == true ||
                                constrainedType.IsEnum && m.DeclearingType.TypeForCLR == typeof(Enum))
                            {
                                // ECMA-335 III.2.1: dereference a class receiver, or
                                // box a copy for an inherited object or IL interface body.
                                prefix.Code = OpCodeREnum.Ldobj;
                                prefix.Register1 = prefix.Register2 = (short)(baseRegIdx - pCnt);
                                lst[constrainIdx] = prefix;
                                if (constrainedType.IsValueType)
                                {
                                    prefix.Code = OpCodeREnum.Box;
                                    lst.Add(prefix);
                                }
                                hasConstrained = false;
                            }
                        }
                        if (m is CLRMethod bound && bound.NullableBinding != null)
                            op.Code = OpCodeREnum.Call;
                        if (m is CLRMethod && !m.IsConstructor && !m.IsDelegateInvoke && ((CLRMethod)m).NullableBinding == null)
                        {
                            var call = (MethodReference)token;
                            for (int i = 0; i < m.ParameterCount; i++)
                            {
                                if (!(m.Parameters[i] is CLRType) || m.Parameters[i].TypeForCLR != typeof(ILTypeInstance)) continue;
                                var argument = GetNeoGenericStruct(call, call.Parameters[i].ParameterType);
                                if (argument == null) continue;
                                short reg = (short)(baseRegIdx - m.ParameterCount + i);
                                lst.Add(new OpCodeR { Code = OpCodeREnum.Box, Register1 = reg,
                                    Register2 = reg, Operand = argument.GetHashCode() });
                            }
                            if (m.ReturnType is CLRType && m.ReturnType.TypeForCLR == typeof(ILTypeInstance))
                                unboxResult = GetNeoGenericStruct(call, call.ReturnType);
                        }
                        if (!hasConstrained && op.Code == OpCodeREnum.Callvirt &&
                            m is ILMethod fixedTarget && HasFixedVirtualTarget(fixedTarget))
                        {
#if DEBUG
                            // Only Debug checks the receiver before a devirtualized method runs.
                            block.InstructionMapping.Add(lst.Count, new RegisterVMSymbol { Instruction = ins, Method = method });
                            lst.Add(new OpCodeR { Code = OpCodeREnum.CheckCallReceiver, Register1 = (short)(baseRegIdx - pCnt) });
#endif
                            op.Code = OpCodeREnum.Call;
                        }
#endif
                        bool needInline = canInline && !hasConstrained;
#if ENABLE_NEO_MODE && DEBUG && !DISABLE_ILRUNTIME_DEBUG
                        // Inlined temporaries have no stable parameter/local layout after SSA.
                        needInline = false;
#endif
                        if (symbolic != null && ins.Previous?.OpCode.Code != Code.Constrained &&
                            symbolic.Set.TryInline(def, ins, (MethodReference)token, block, checked((short)(baseRegIdx - pCnt)),
                                hasRet, ref jumptables, symbolic.References))
                        {
                            baseRegIdx = checked((short)(baseRegIdx - pCnt + (hasRet ? 1 : 0)));
                            return;
                        }
                        OpCodeR[] inlineBody = null;
                        if (needInline)
                        {
#if ENABLE_NEO_MODE
                            inlineBody = InlineRegisters(toInline);
                            if (!FitsNeoInlineBudget(inlineBody))
#else
                            inlineBody = toInline.BodyRegister;
                            if (inlineBody == null || inlineBody.Length > Optimizer.MaximalInlineInstructionCount / 2)
#endif
                                needInline = false;
                        }
                        if (!needInline)
                        {
                            if (code.Code == Code.Callvirt && m is ILMethod)
                            {
                                ILMethod ilm = (ILMethod)m;
                                if (!ilm.Definition.IsAbstract && !ilm.Definition.IsVirtual && !ilm.DeclearingType.IsInterface)
                                    op.Code = OpCodeREnum.Call;
                            }
#if ENABLE_NEO_MODE
                            if (symbolic == null && code.Code == Code.Callvirt && op.Code == OpCodeREnum.Callvirt && !hasConstrained)
                            {
                                InitializeCallvirtDispatch(ref op, m);
                            }
#endif
                            int pushCnt = hasConstrained ? pCnt : Math.Max(pCnt - CallRegisterParamCount, 0);
                            for (int i = pCnt; i > pCnt - pushCnt; i--)
                            {
                                OpCodes.OpCodeR op2 = new OpCodes.OpCodeR();
                                op2.Code = OpCodes.OpCodeREnum.Push;
                                op2.Operand = isILMethod ? 1 : 0;
                                op2.Register1 = (short)(baseRegIdx - i);
                                lst.Add(op2);
                            }
                            if (pushCnt < pCnt)
                            {
                                switch(pCnt - pushCnt)
                                {
                                    case 1:
                                        op.Register2 = (short)(baseRegIdx - 1);
                                        break;
                                    case 2:
                                        op.Register3 = (short)(baseRegIdx - 1);
                                        op.Register2 = (short)(baseRegIdx - 2);
                                        break;
                                    case 3:
                                        op.Register4 = (short)(baseRegIdx - 1);
                                        op.Register3 = (short)(baseRegIdx - 2);
                                        op.Register2 = (short)(baseRegIdx - 3);
                                        break;
                                }
                            }
                            if (hasConstrained)
                            {
                                op.Operand4 = 1;
                                var old = lst[constrainIdx];
                                lst.RemoveAt(constrainIdx);
                                old.Operand2 = op.Operand2;
                                var symbol = block.InstructionMapping[constrainIdx];
                                block.InstructionMapping.Remove(constrainIdx);
                                block.InstructionMapping.Add(lst.Count, symbol);
                                lst.Add(old);
                            }
                            baseRegIdx -= (short)pCnt;

                            if (hasRet)
                                op.Register1 = baseRegIdx++;
                            else
                                op.Register1 = -1;
                            BindRedirection(ref op, m, hasConstrained);
                        }
                        else
                        {
                            baseRegIdx -= (short)pCnt;
                            RegisterVMSymbolLink link = null;
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
                            link = new RegisterVMSymbolLink();
                            link.BaseRegisterIndex = baseRegIdx;
                            link.Value.Instruction = ins;
                            link.Value.Method = method;
                            // The callee may never execute separately. Resolve its first
                            // surviving sequence points before copying its symbols.
                            toInline.FixRegisterVMSymbol();
#else
                            RegisterVMSymbol vmS = new RegisterVMSymbol()
                            {
                                Instruction = ins,
                                Method = method
                            };
                            block.InstructionMapping.Add(lst.Count,vmS);
#endif
#if DEBUG && !NO_PROFILER
            if (System.Threading.Thread.CurrentThread.ManagedThreadId == method.AppDomain.UnityMainThreadID)

#if UNITY_5_5_OR_NEWER
                UnityEngine.Profiling.Profiler.BeginSample("JITCompiler.InlineMethod");
#else
                UnityEngine.Profiler.BeginSample("JITCompiler.InlineMethod");
#endif

#endif
                            Optimizer.InlineMethod(block, toInline, link, ref jumptables, baseRegIdx, hasRet, inlineBody);
#if DEBUG && !NO_PROFILER
            if (System.Threading.Thread.CurrentThread.ManagedThreadId == method.AppDomain.UnityMainThreadID)
#if UNITY_5_5_OR_NEWER
                UnityEngine.Profiling.Profiler.EndSample();
#else
                UnityEngine.Profiler.EndSample();
#endif
#endif
                            if (hasRet)
                                baseRegIdx++;
                            return;
                        }
                    }
                    break;
                case Code.Ldsfld:
                    op.Register1 = baseRegIdx++;
#if ENABLE_NEO_MODE
                    if (symbolic == null) EncodeNeoStaticField(ref op, token);
#else
                    if (symbolic == null) op.OperandLong = appdomain.GetStaticFieldIndex(token, declaringType, method);
#endif
                    break;
                case Code.Ldsflda:
                    op.Register1 = baseRegIdx++;
#if ENABLE_NEO_MODE
                    if (symbolic == null) BindLdsflda(ref op, token);
#else
                    if (symbolic == null) op.OperandLong = appdomain.GetStaticFieldIndex(token, declaringType, method);
#endif
                    break;
                case Code.Stsfld:
                    op.Register1 = --baseRegIdx;
#if ENABLE_NEO_MODE
                    if (symbolic == null) EncodeNeoStaticField(ref op, token);
#else
                    if (symbolic == null) op.OperandLong = appdomain.GetStaticFieldIndex(token, declaringType, method);
#endif
                    break;
                case Code.Initobj:
                    op.Register1 = --baseRegIdx;
                    if (symbolic == null) op.Operand = method.GetTypeTokenHashCode(token);
                    break;
                case Code.Ret:
                    if (hasReturn)
                        op.Register1 = --baseRegIdx;
                    break;
#if ENABLE_NEO_MODE
                case Code.Endfilter:
#endif
                case Code.Throw:
                    op.Register1 = --baseRegIdx;
                    break;
                case Code.Add:
                case Code.Add_Ovf:
                case Code.Add_Ovf_Un:
                case Code.Sub:
                case Code.Sub_Ovf:
                case Code.Sub_Ovf_Un:
                case Code.Mul:
                case Code.Mul_Ovf:
                case Code.Mul_Ovf_Un:
                case Code.Div:
                case Code.Div_Un:
                case Code.Rem:
                case Code.Rem_Un:
                case Code.Shr:
                case Code.Shr_Un:
                case Code.Shl:
                case Code.Xor:
                case Code.Or:
                case Code.And:
                case Code.Clt:
                case Code.Clt_Un:
                case Code.Cgt:
                case Code.Cgt_Un:
                case Code.Ceq:
                case Code.Ldelema:
                case Code.Ldelem_I1:
                case Code.Ldelem_U1:
                case Code.Ldelem_I2:
                case Code.Ldelem_U2:
                case Code.Ldelem_I4:
                case Code.Ldelem_U4:
                case Code.Ldelem_I8:
#if ENABLE_NEO_MODE
                case Code.Ldelem_I:
#endif
                case Code.Ldelem_R4:
                case Code.Ldelem_R8:
                case Code.Ldelem_Any:
                case Code.Ldelem_Ref:
                    op.Register1 = (short)(baseRegIdx - 2); //explicit use dest register for optimization
                    op.Register2 = (short)(baseRegIdx - 2);
                    op.Register3 = (short)(baseRegIdx - 1);
#if ENABLE_NEO_MODE
                    if (code.Code == Code.Ldelem_Any || code.Code == Code.Ldelema)
                        if (symbolic == null) op.Operand2 = method.GetTypeTokenHashCode(token);
#endif
                    baseRegIdx--;
                    break;
                case Code.Nop:
                case Code.Readonly:
                case Code.Volatile:
                case Code.Endfinally:
                case Code.Rethrow:
                    break;
                case Code.Leave:
                case Code.Leave_S:
                    baseRegIdx = checked((short)(locVarRegStart + def.Body.Variables.Count));
                    break;
                case Code.Stloc_0:
                    op.Code = OpCodes.OpCodeREnum.Move;
                    op.Register1 = locVarRegStart;
                    op.Register2 = --baseRegIdx;
                    break;
                case Code.Stloc_1:
                    op.Code = OpCodes.OpCodeREnum.Move;
                    op.Register1 = (short)(locVarRegStart + 1);
                    op.Register2 = --baseRegIdx;
                    break;
                case Code.Stloc_2:
                    op.Code = OpCodes.OpCodeREnum.Move;
                    op.Register1 = (short)(locVarRegStart + 2);
                    op.Register2 = --baseRegIdx;
                    break;
                case Code.Stloc_3:
                    op.Code = OpCodes.OpCodeREnum.Move;
                    op.Register1 = (short)(locVarRegStart + 3);
                    op.Register2 = --baseRegIdx;
                    break;
                case Code.Stloc:
                case Code.Stloc_S:
                    op.Code = OpCodes.OpCodeREnum.Move;
                    op.Register1 = (short)(locVarRegStart + ((VariableDefinition)ins.Operand).Index);
                    op.Register2 = --baseRegIdx;
                    break;
                case Code.Ldloc_0:
                    op.Code = OpCodes.OpCodeREnum.Move;
                    op.Register1 = baseRegIdx++;
                    op.Register2 = locVarRegStart;
                    break;
                case Code.Ldloc_1:
                    op.Code = OpCodes.OpCodeREnum.Move;
                    op.Register1 = baseRegIdx++;
                    op.Register2 = (short)(locVarRegStart + 1);
                    break;
                case Code.Ldloc_2:
                    op.Code = OpCodes.OpCodeREnum.Move;
                    op.Register1 = baseRegIdx++;
                    op.Register2 = (short)(locVarRegStart + 2);
                    break;
                case Code.Ldloc_3:
                    op.Code = OpCodes.OpCodeREnum.Move;
                    op.Register1 = baseRegIdx++;
                    op.Register2 = (short)(locVarRegStart + 3);
                    break;
                case Code.Ldloc:
                case Code.Ldloc_S:
                    op.Code = OpCodes.OpCodeREnum.Move;
                    op.Register1 = baseRegIdx++;
                    op.Register2 = (short)(locVarRegStart + ((VariableDefinition)ins.Operand).Index);
                    break;
                case Code.Ldloca:
                case Code.Ldloca_S:
                    op.Register1 = baseRegIdx++;
                    op.Register2 = (short)(locVarRegStart + ((VariableDefinition)ins.Operand).Index);
                    break;
                case Code.Ldarg_0:
                case Code.Ldarg_1:
                case Code.Ldarg_2:
                case Code.Ldarg_3:
                    op.Code = OpCodes.OpCodeREnum.Move;
                    op.Register1 = baseRegIdx++;
                    op.Register2 = (short)(code.Code - (Code.Ldarg_0));
                    break;
                case Code.Ldarg_S:
                    op.Code = OpCodes.OpCodeREnum.Move;
                    op.Register1 = baseRegIdx++;
                    op.Register2 = (short)((ParameterDefinition)ins.Operand).Index;
                    if (def.HasThis)
                    {
                        op.Register2++;
                    }
                    break;
                case Code.Ldarga:
                case Code.Ldarga_S:
                    op.Register1 = baseRegIdx++;
                    op.Register2 = (short)((ParameterDefinition)ins.Operand).Index;
                    if (def.HasThis)
                    {
                        op.Register2++;
                    }
                    break;
                case Code.Starg:
                case Code.Starg_S:
                    op.Code = OpCodes.OpCodeREnum.Move;
                    op.Register2 = --baseRegIdx;
                    op.Register1 = (short)((ParameterDefinition)ins.Operand).Index;
                    if (def.HasThis)
                    {
                        op.Register1++;
                    }
                    break;
                case Code.Newarr:
                    op.Register1 = (short)(baseRegIdx - 1);
                    op.Register2 = (short)(baseRegIdx - 1);
                    if (symbolic == null) op.Operand = method.GetTypeTokenHashCode(token);
                    break;
                case Code.Dup:
                    op.Code = OpCodes.OpCodeREnum.Move;
                    op.Register2 = (short)(baseRegIdx - 1);
                    op.Register1 = baseRegIdx++;
                    break;
                case Code.Stelem_I:
                case Code.Stelem_I1:
                case Code.Stelem_I2:
                case Code.Stelem_I4:
                case Code.Stelem_I8:
                case Code.Stelem_R4:
                case Code.Stelem_R8:
                case Code.Stelem_Ref:
                case Code.Stelem_Any:
#if ENABLE_NEO_MODE
                    if (code.Code == Code.Stelem_Any)
                        if (symbolic == null) op.Operand2 = method.GetTypeTokenHashCode(token);
#endif
                    op.Register1 = (short)(baseRegIdx - 3);
                    op.Register2 = (short)(baseRegIdx - 2);
                    op.Register3 = (short)(baseRegIdx - 1);
                    baseRegIdx -= 3;
                    break;
                case Code.Stind_I:
                case Code.Stind_I1:
                case Code.Stind_I2:
                case Code.Stind_I4:
                case Code.Stind_I8:
                case Code.Stind_R4:
                case Code.Stind_R8:
                case Code.Stind_Ref:
                    op.Register1 = (short)(baseRegIdx - 2);
                    op.Register2 = (short)(baseRegIdx - 1);
                    baseRegIdx -= 2;
                    break;
                case Code.Stobj:
#if ENABLE_NEO_MODE
                case Code.Cpobj:
#endif
                    op.Register1 = (short)(baseRegIdx - 2);
                    op.Register2 = (short)(baseRegIdx - 1);
                    if (symbolic == null) op.Operand = method.GetTypeTokenHashCode(token);
                    baseRegIdx -= 2;
                    break;
                case Code.Conv_I:
                case Code.Conv_I1:
                case Code.Conv_I2:
                case Code.Conv_I4:
                case Code.Conv_I8:
                case Code.Conv_Ovf_I:
                case Code.Conv_Ovf_I1:
                case Code.Conv_Ovf_I1_Un:
                case Code.Conv_Ovf_I2:
                case Code.Conv_Ovf_I2_Un:
                case Code.Conv_Ovf_I4:
                case Code.Conv_Ovf_I4_Un:
                case Code.Conv_Ovf_I8:
                case Code.Conv_Ovf_I8_Un:
                case Code.Conv_Ovf_I_Un:
                case Code.Conv_Ovf_U:
                case Code.Conv_Ovf_U1:
                case Code.Conv_Ovf_U1_Un:
                case Code.Conv_Ovf_U2:
                case Code.Conv_Ovf_U2_Un:
                case Code.Conv_Ovf_U4:
                case Code.Conv_Ovf_U4_Un:
                case Code.Conv_Ovf_U8:
                case Code.Conv_Ovf_U8_Un:
                case Code.Conv_Ovf_U_Un:
                case Code.Conv_R4:
                case Code.Conv_R8:
                case Code.Conv_R_Un:
                case Code.Conv_U:
                case Code.Conv_U1:
                case Code.Conv_U2:
                case Code.Conv_U4:
                case Code.Conv_U8:
                case Code.Ldlen:
                case Code.Ldind_I:
                case Code.Ldind_I1:
                case Code.Ldind_I2:
                case Code.Ldind_I4:
                case Code.Ldind_I8:
                case Code.Ldind_R4:
                case Code.Ldind_R8:
                case Code.Ldind_U1:
                case Code.Ldind_U2:
                case Code.Ldind_U4:
                case Code.Ldind_Ref:
                case Code.Neg:
                case Code.Not:
                    op.Register1 = (short)(baseRegIdx - 1);
                    op.Register2 = (short)(baseRegIdx - 1);
                    break;
                case Code.Ldobj:
                    op.Register1 = (short)(baseRegIdx - 1);
                    op.Register2 = (short)(baseRegIdx - 1);
                    if (symbolic == null) op.Operand = method.GetTypeTokenHashCode(token);
                    break;
                case Code.Ldfld:
#if ENABLE_NEO_MODE
                    op.Register1 = (short)(baseRegIdx - 1);
                    op.Register2 = (short)(baseRegIdx - 1);
                    if (symbolic == null) BindLdfld(ref op, token);
                    else if (((FieldReference)token).DeclaringType is TypeDefinition { IsValueType: true, IsEnum: false })
                        op.Operand4 = 1;
                    break;
#endif
                case Code.Ldflda:
                    // Ldflda pops the receiver and pushes a managed pointer,
                    // so the CIL stack height is unchanged and Register1/Register2
                    // must reuse the same stack slot to preserve stack->register
                    // semantics. When the receiver is an inline value the result
                    // Ref Slot has a different slot layout than the receiver;
                    // Optimizer.TypeSpecializeAndRenameNeoRegisters detects this
                    // via SlotLayoutCompatible and allocates a fresh virtual
                    // register for Register1 so the byref does not overwrite the
                    // inline payload.
                    op.Register2 = (short)(baseRegIdx - 1);
                    op.Register1 = (short)(baseRegIdx - 1);
#if ENABLE_NEO_MODE
                    if (symbolic == null) BindLdflda(ref op, token);
#else
                    if (symbolic == null) op.OperandLong = appdomain.GetStaticFieldIndex(token, declaringType, method);
#endif
                    break;
                case Code.Stfld:
                    op.Register1 = (short)(baseRegIdx - 2);
                    op.Register2 = (short)(baseRegIdx - 1);
#if ENABLE_NEO_MODE
                    if (symbolic == null) BindStfld(ref op, token);
                    else if (((FieldReference)token).DeclaringType is TypeDefinition { IsValueType: true, IsEnum: false })
                        op.Operand4 = 1;
#else
                    if (symbolic == null) op.OperandLong = appdomain.GetStaticFieldIndex(token, declaringType, method);
#endif
                    baseRegIdx -= 2;
                    break;
                case Code.Box:
                case Code.Unbox:
                case Code.Unbox_Any:
                case Code.Isinst:
                case Code.Castclass:
                    op.Register1 = (short)(baseRegIdx - 1);
                    op.Register2 = (short)(baseRegIdx - 1);
                    if (symbolic == null) op.Operand = method.GetTypeTokenHashCode(token);
                    break;
                case Code.Constrained:
                    if (symbolic != null)
                    {
                        if (ins.Next.OpCode.Code != Code.Callvirt) throw new InvalidProgramException(ins.ToString());
                        return;
                    }
                    op.Operand = method.GetTypeTokenHashCode(token);
                    break;
                case Code.Ldtoken:
                    op.Register1 = baseRegIdx++;
                    if (symbolic != null) { op.Operand = token is TypeReference ? 1 : token is MethodReference ? 2 : 0; break; }
                    if (token is FieldReference)
                    {
                        op.Operand = 0;
                        op.OperandLong = appdomain.GetStaticFieldIndex(token, declaringType, method);
                    }
                    else if (token is TypeReference)
                    {
                        op.Operand = 1;
                        op.OperandLong = method.GetTypeTokenHashCode(token);
                    }
#if ENABLE_NEO_MODE
                    else if (token is MethodReference)
                    {
                        bool hasReturn, canInline, isILMethod;
                        ILMethod toInline;
                        IMethod target;
                        InitializeFunctionParam(ref op, token, out hasReturn, out canInline, out target, out toInline, out isILMethod);
                        op.Operand = 2;
                    }
#endif
                    else
                        throw new NotImplementedException();
                    break;
                case Code.Ldftn:
                    {
                        op.Register1 = baseRegIdx++;
                        bool hasReturn, canInline, isILMethod;
                        ILMethod toInline;
                        IMethod m;
                        InitializeFunctionParam(ref op, token, out hasReturn, out canInline, out m, out toInline, out isILMethod);
                    }
                    break;

                case Code.Ldvirtftn:
                    {
                        bool hasReturn, canInline, isILMethod;
                        ILMethod toInline;
                        IMethod m;
                        InitializeFunctionParam(ref op, token, out hasReturn, out canInline, out m, out toInline, out isILMethod);
                        op.Register1 = (short)(baseRegIdx - 1);
                        op.Register2 = (short)(baseRegIdx - 1);
                    }
                    break;
                case Code.Pop:
                    baseRegIdx--;
                    op.Code = OpCodeREnum.Nop;
                    break;
                default:
                    throw new NotImplementedException(string.Format("Unknown Opcode:{0}", code.Code));
            }
            RegisterVMSymbol s = new RegisterVMSymbol()
            {
                Instruction = ins,
                Method = method
            };
            block.InstructionMapping.Add(lst.Count, s);
            lst.Add(op);
#if ENABLE_NEO_MODE
            if (op.Code == OpCodeREnum.Move && op.Register1 >= locVarRegStart &&
                op.Register1 < locVarRegStart + def.Body.Variables.Count &&
                def.Body.Variables[op.Register1 - locVarRegStart].VariableType.IsPinned)
            {
                int key = op.Register1 - locVarRegStart + 1;
                bool clear = ins.Previous.OpCode.Code == Code.Ldnull ||
                    (ins.Previous.OpCode.Code == Code.Conv_U && ins.Previous.Previous.OpCode.Code == Code.Ldc_I4_0);
                lst.Add(new OpCodeR { Code = OpCodeREnum.PinScope, Operand = clear ? -key : key });
            }
            if (unboxResult != null)
                lst.Add(new OpCodeR { Code = OpCodeREnum.Unbox_Any, Register1 = op.Register1,
                    Register2 = op.Register1, Operand = unboxResult.GetHashCode() });
#endif
            if (!block.NeedLoadConstantElimination)
                block.NeedLoadConstantElimination = Optimizer.IsLoadConstant(op.Code);
        }

        void BindRedirection(ref OpCodeR op, IMethod target, bool constrained)
        {
            if (!(target is CLRMethod clr) || clr.Redirection == null) return;
#if ENABLE_NEO_MODE
            if (clr.IsConstructor || clr.NullableBinding != null || clr.RedirectionNeo != null) return;
#endif
            int count = clr.ParameterCount;
            if (op.Code == OpCodeREnum.Newobj)
            {
                if (clr.DeclearingType.IsDelegate) return;
                op.Operand4 = 2;
            }
            else
            {
                if (op.Code != OpCodeREnum.Call || clr.IsDelegateInvoke || clr.IsDelegateDynamicInvoke) return;
                if (clr.HasThis) count++;
                op.Operand4 = constrained ? 1 : 0;
                if (clr.ReturnType != appdomain.VoidType && !clr.IsConstructor) op.Operand4 |= 4;
            }
            op.Code = OpCodeREnum.Call_Redirect;
            op.Operand4 |= Math.Min(count, CallRegisterParamCount) << 16;
        }

        internal IMethod ResolveCallTarget(OpCodeR op, object token, out bool invalidToken)
        {
            // A newobj requires a result even though the resolver elides object::.ctor on an existing receiver.
            if (op.Code == OpCodeREnum.Newobj && token is MethodReference constructor && constructor.Name == ".ctor" &&
                constructor.DeclaringType.MetadataType == MetadataType.Object && constructor.Parameters.Count == 0)
            {
                var target = appdomain.ObjectType.GetConstructor(new List<IType>());
                appdomain.CacheMethod(target);
                invalidToken = true;
                return target;
            }
            return appdomain.GetMethod(token, declaringType, method, out invalidToken);
        }

        // Branches and protected regions refer to the original template. Keep conversions
        // inside the call's region and outside any branch to the following instruction.
        internal static OpCodeR[] ExpandTemplate(OpCodeR[] code, Dictionary<int, List<OpCodeR>> before,
            Dictionary<int, OpCodeR> after, HashSet<int> omitted, Dictionary<int, int[]> switches,
            CLR.Method.ExceptionHandler[] handlers, out int[] boundaries
#if ENABLE_NEO_MODE
            , ref int?[] fileIndices
#endif
            )
        {
            var branches = new List<int>();
            int count = code.Length - (omitted?.Count ?? 0) + (after?.Count ?? 0);
            if (before != null)
                foreach (var prefix in before.Values) count = checked(count + prefix.Count);
            var expanded = new OpCodeR[count];
#if ENABLE_NEO_MODE
            var expandedIndices = new int?[count];
#endif
            var address = new int[code.Length + 1];
            int next = 0;
            for (int i = 0; i < code.Length; i++)
            {
                address[i] = next;
                if (omitted != null && omitted.Contains(i)) continue;
                if (before != null && before.TryGetValue(i, out var prefix))
                {
                    prefix.CopyTo(expanded, next);
                    next += prefix.Count;
                }
                var kind = code[i].Code;
                if (Optimizer.IsBranching(kind) || Optimizer.IsIntermediateBranching(kind) ||
                    kind == OpCodeREnum.Leave || kind == OpCodeREnum.Leave_S || kind == OpCodeREnum.Switch)
                    branches.Add(next);
#if ENABLE_NEO_MODE
                expandedIndices[next] = fileIndices[i];
#endif
                expanded[next++] = code[i];
                if (after != null && after.TryGetValue(i, out var suffix)) expanded[next++] = suffix;
            }
            if (next != count) throw new InvalidProgramException("Overlapping template edits");
            address[code.Length] = next;
            boundaries = address;
#if ENABLE_NEO_MODE
            fileIndices = expandedIndices;
#endif
            foreach (int pc in branches)
            {
                ref var op = ref expanded[pc];
                if (Optimizer.IsBranching(op.Code) || op.Code == OpCodeREnum.Leave || op.Code == OpCodeREnum.Leave_S)
                    op.Operand = address[op.Operand];
                else if (op.Code == OpCodeREnum.Switch)
                    switches[op.Operand] = Array.ConvertAll(switches[op.Operand], target => address[target]);
                else if (Optimizer.IsIntermediateBranching(op.Code))
                    op.Operand4 = address[op.Operand4];
            }
            if (handlers == null) return expanded;
            // Runtime ends are inclusive. Map the boundary after the last instruction,
            // including its suffix, then convert back to an instruction address.
            foreach (var handler in handlers)
            {
                handler.TryStart = address[handler.TryStart];
                handler.TryEnd = address[handler.TryEnd + 1] - 1;
                handler.HandlerStart = address[handler.HandlerStart];
                handler.HandlerEnd = address[handler.HandlerEnd + 1] - 1;
#if ENABLE_NEO_MODE
                if (handler.FilterStart >= 0) handler.FilterStart = address[handler.FilterStart];
#endif
            }
            return expanded;
        }

        IMethod ResolveTemplateCall(ref OpCodeR op, object token)
        {
            var target = ResolveCallTarget(op, token, out bool invalid);
            if (target == null) throw new MissingMethodException(token.ToString());
            op.Operand2 = invalid ? target.GetHashCode() : token.GetHashCode();
            if (op.Code == OpCodeREnum.Callvirt && target is ILMethod il && !il.Definition.IsAbstract &&
                !il.Definition.IsVirtual && !il.DeclearingType.IsInterface)
                op.Code = OpCodeREnum.Call;
            return target;
        }

        int InitializeFunctionParam(ref OpCodes.OpCodeR op, object token, out bool hasReturn, out bool canInline, out IMethod m, out ILMethod toInline, out bool isILMethod)
        {
            if (symbolic != null)
            {
                var reference = (MethodReference)token;
                m = toInline = null;
                isILMethod = canInline = false;
                hasReturn = reference.ReturnType.MetadataType != MetadataType.Void;
                op.Register2 = op.Register3 = op.Register4 = -1;
                return reference.Parameters.Count + (reference.HasThis && op.Code != OpCodeREnum.Newobj ? 1 : 0);
            }
            bool invalidToken;
            int pCnt = 0;
            m = ResolveCallTarget(op, token, out invalidToken);
            toInline = null;
            canInline = false;
            op.Register2 = -1;
            op.Register3 = -1;
            op.Register4 = -1;
            if (m != null)
            {
                if (invalidToken)
                    op.Operand2 = m.GetHashCode();
                else
                    op.Operand2 = token.GetHashCode();
                pCnt = m.ParameterCount;
                if (!m.IsStatic && op.Code != OpCodeREnum.Newobj)
                    pCnt++;
                hasReturn = m.ReturnType != appdomain.VoidType && !(m.IsConstructor && op.Code == OpCodeREnum.Call);
                if (m is ILMethod)
                {
                    isILMethod = !m.IsDelegateInvoke;
                    var ilm = (ILMethod)m;
#if ENABLE_NEO_MODE
                    if (!ilm.IsDelegateInvoke && !ilm.Compiling && !ilm.IsEventAdd && !ilm.IsEventRemove &&
                        CanInlineNeo(def, ilm.Definition, ilm.JITFlags, ilm.IsRegisterBodyReady))
                    {
                        canInline = true;
                        toInline = ilm;
                    }
#else
                    bool noJIT = (ilm.JITFlags & ILRuntimeJITFlags.NoJIT) != ILRuntimeJITFlags.None;
                    bool fixedTarget = !ilm.IsVirtual;
                    bool forceInline = (ilm.JITFlags & ILRuntimeJITFlags.ForceInline) != ILRuntimeJITFlags.None;
                    bool hasExceptionHandler = ilm.Definition.HasBody && ilm.Definition.Body.HasExceptionHandlers;
                    if (!ilm.IsDelegateInvoke && fixedTarget && !noJIT && !hasExceptionHandler && !ilm.Compiling && !ilm.IsEventAdd && !ilm.IsEventRemove)
                    {
                        var def = ilm.Definition;
                        if (!def.HasBody || forceInline)
                        {
                            canInline = true;
                            toInline = ilm;
                        }
                        else
                        {
                            // For already-JITed methods, BodyRegister returns null when the
                            // body was released post-JIT for being over the inline threshold —
                            // fall through to codeSizeOK=false. Un-JITed methods fall back to
                            // the raw IL instruction count.
                            bool codeSizeOK;
                            if (ilm.IsRegisterBodyReady)
                            {
                                var cbody = ilm.BodyRegister;
                                codeSizeOK = cbody != null && cbody.Length <= Optimizer.MaximalInlineInstructionCount / 2;
                            }
                            else
                            {
                                codeSizeOK = def.Body.Instructions.Count <= Optimizer.MaximalInlineInstructionCount;
                            }
                            if(codeSizeOK)
                            {
                                canInline = true;
                                toInline = ilm;
                            }
                        }
                    }
#endif
                }
                else
                    isILMethod = false;
            }
            else
            {
                isILMethod = false;
                //Cannot find method or the method is dummy
                MethodReference _ref = (MethodReference)token;
                pCnt = _ref.HasParameters ? _ref.Parameters.Count : 0;
                if (_ref.HasThis && op.Code != OpCodeREnum.Newobj)
                    pCnt++;
                op.Operand3 = pCnt;
                hasReturn = false;
            }
            return pCnt;
        }
    }
}
