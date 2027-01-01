#if ENABLE_NEO_MODE
using System;
using System.Runtime.CompilerServices;
using ILRuntime.CLR.Method;
using ILRuntime.CLR.TypeSystem;
using ILRuntime.Runtime.Intepreter.OpCodes;
using ILRuntime.Runtime.Intepreter.RegisterVM;

namespace ILRuntime.Runtime.Async
{
    // Decide at compile time which CLR results are only borrowed by generated code.
    // Ordinary calls, user-visible boxes and results returned to the host stay owned.
    internal static class AsyncTemporaries
    {
        internal static void Mark(ILMethod method, ref CompiledFrame frame, System.Collections.Generic.List<int> positions = null)
        {
            var domain = method.DeclearingType.AppDomain;
            var code = frame.NeoExecuteBody;
            bool move = method.Name == "MoveNext" && method.DeclearingType is ILType { IsValueType: true } state &&
                state.Implements is IType[] interfaces && Array.Exists(interfaces, i => i.TypeForCLR == typeof(IAsyncStateMachine)) &&
                HasAttribute(state.TypeDefinition, typeof(CompilerGeneratedAttribute));
            bool kickoff = HasAttribute(method.Definition, typeof(AsyncStateMachineAttribute));

            for (int n = 0; n < (positions?.Count ?? code.Length); n++)
            {
                int i = positions == null ? n : positions[n];
                ref var op = ref code[i];
                if (op.Code != OpCodeREnum.Call && op.Code != OpCodeREnum.Callvirt_CLR) continue;
                var target = domain.GetMethod(op.Operand2);
                if (target == null || target.IsDelegateInvoke || target.ParameterCount != 0 && target is CLRMethod ||
                    !(target.ReturnType is CLRType { IsValueType: true, StructStorage: StructStorage.Boxed } result)) continue;
                ref var map = ref frame.NeoCallParams[op.Operand];
                // Class state machines retain their builder directly, without frame promotion.
                if (kickoff && target.Name == "Create" && target.DeclearingType == result &&
                    i + 1 < code.Length && code[i + 1].Code == OpCodeREnum.Stfld_Ref &&
                    code[i + 1].Operand4 > 0 && code[i + 1].Operand4 != OpCodeR.ILHeapReceiver)
                {
                    map.TemporaryResult = true;
                    continue;
                }
                if (kickoff && target.Name == "get_Task" && i + 1 < code.Length && code[i + 1].Code == OpCodeREnum.Ret &&
                    code[i + 1].DstOffset == op.DstOffset)
                {
                    map.ForwardResult = true;
                    continue;
                }
                if (i + 2 >= code.Length || !TakesAddress(code[i + 1], op.DstOffset) ||
                    code[i + 2].Code != OpCodeREnum.Call) continue;
                var consumer = domain.GetMethod(code[i + 2].Operand2);
                if (consumer == null || consumer.DeclearingType != result || consumer.ParameterCount != 0 ||
                    consumer.ReturnType.IsByRef || !consumer.HasThis) continue;

                bool awaiter = move && target.Name == "GetAwaiter" && consumer.Name == "get_IsCompleted" &&
                    typeof(INotifyCompletion).IsAssignableFrom(result.TypeForCLR);
                if (!awaiter && consumer.Name != "GetAwaiter" && consumer.Name != "GetResult") continue;
                // Only the compiler's spill to the state machine may retain the awaiter.
                // Promotion relinquishes all borrowed boxes before registering a continuation.
                short reg = frame.CodeBody[i].Register1;
                bool local = true;
                for (int j = 0; j < frame.CodeBody.Length; j++)
                {
                    ref var use = ref frame.CodeBody[j];
                    if (!Optimizer.GetOpcodeSourceRegister(ref use, method.ReturnType != domain.VoidType,
                        out var a, out var b, out var c) || (reg != a && reg != b && reg != c)) continue;
                    if (j == i + 1) continue;
                    if (awaiter && (TakesAddress(code[j], op.DstOffset) ||
                        code[j].Code == OpCodeREnum.Stfld_Ref && code[j].Operand4 < 0)) continue;
                    local = false;
                    break;
                }
                map.TemporaryResult = local;
            }
        }

        internal static bool HasAttribute(Mono.Cecil.ICustomAttributeProvider provider, Type attributeType)
        {
            if (!provider.HasCustomAttributes) return false;
            foreach (var attribute in provider.CustomAttributes)
                if (attribute.AttributeType.FullName == attributeType.FullName) return true;
            return false;
        }

        static bool TakesAddress(OpCodeR op, int offset) =>
            (op.Code == OpCodeREnum.Ldloca || op.Code == OpCodeREnum.Ldloca_S) && op.SrcOffset == offset;
    }
}
#endif
