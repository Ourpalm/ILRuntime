#if !ENABLE_NEO_MODE
using ILRuntime.Metadata;
using System;
using System.IO;
using System.Collections.Generic;
using ILRuntime.CLR.Method;
using ILRuntime.Hybrid;
using ILRuntime.Runtime.Intepreter.OpCodes;

namespace ILRuntime.Runtime.Intepreter.RegisterVM
{
    partial struct JITCompiler
    {
        internal void BindTemplate(MethodBodyData template, ref CompiledFrame destination)
        {
            var info = template.Info;
            var code = (OpCodeR[])info.CodeBodyRegister.Clone();
            var handlers = info.ExceptionHandlers.Length == 0 ? null : new ExceptionHandler[info.ExceptionHandlers.Length];
            var switches = new Dictionary<int, int[]>();
            Dictionary<int, List<OpCodeR>> before = null;
            HashSet<int> omitted = null;
            for (int i = 0; i < info.ExceptionHandlers.Length; i++)
            {
                var clause = info.ExceptionHandlers[i];
                handlers[i] = new ExceptionHandler {
                    HandlerType = (ExceptionHandlerType)clause.HandlerType,
                    CatchType = template.CatchTypes[i] == null ? null :
                        appdomain.GetType(template.CatchTypes[i], declaringType, method),
                    TryStart = clause.TryStart, TryEnd = clause.TryEnd - 1,
                    HandlerStart = clause.HandlerStart, HandlerEnd = clause.HandlerEnd - 1
                };
            }
            for (int i = 0; i < code.Length; i++)
            {
                ref var op = ref code[i];
                var token = template.Bindings[i];
                switch (info.Relocations[i].Kind)
                {
                    case RelocationKind.Registers:
                        // Older templates retained the CIL prefix as a standalone instruction.
                        if (op.Code == OpCodeREnum.Readonly) (omitted ??= new HashSet<int>()).Add(i);
                        break;
                    case RelocationKind.Switch: switches.Add(op.Operand, (int[])token); break;
                    // Legacy exception dispatch writes the exception register itself.
                    case RelocationKind.Catch: break;
                    case RelocationKind.String: op.OperandLong = appdomain.BindString(token, info.Relocations[i].Index); break;
                    case RelocationKind.Method:
                        var target = ResolveTemplateCall(ref op, token);
                        if (template.Constraints[i] != null)
                        {
                            var receiver = appdomain.GetType(template.Constraints[i], declaringType, method);
                            appdomain.CacheType(receiver);
                            var prefix = new List<OpCodeR>();
                            int count = target.ParameterCount + 1;
                            for (int p = 0; p < Math.Min(count, CallRegisterParamCount); p++)
                                prefix.Add(new OpCodeR { Code = OpCodeREnum.Push,
                                    Operand = target is ILMethod ? 1 : 0,
                                    Register1 = p == 0 ? op.Register2 : p == 1 ? op.Register3 : op.Register4 });
                            prefix.Add(new OpCodeR { Code = OpCodeREnum.Constrained,
                                Operand = receiver.GetHashCode(), Operand2 = op.Operand2 });
                            (before ??= new Dictionary<int, List<OpCodeR>>()).Add(i, prefix);
                            op.Operand4 = 1;
                        }
                        BindRedirection(ref op, target, template.Constraints[i] != null);
                        break;
                    case RelocationKind.Field:
                        op.OperandLong = appdomain.GetStaticFieldIndex(token, declaringType, method);
                        break;
                    case RelocationKind.Local:
                    case RelocationKind.Type:
                        int type = method.GetTypeTokenHashCode(token);
                        switch (op.Code)
                        {
                            case OpCodeREnum.Ldtoken: op.Operand = 1; op.OperandLong = type; break;
                            case OpCodeREnum.Ldelem_Any: case OpCodeREnum.Stelem_Any: case OpCodeREnum.Ldelema: break;
                            case OpCodeREnum.Sizeof: throw new NotSupportedException("Legacy sizeof");
                            default: op.Operand = type; break;
                        }
                        break;
                    default:
#if DEBUG
                        throw new InvalidDataException(info.Relocations[i].Kind.ToString());
#else
                        throw new InvalidDataException();
#endif
                }
            }
            if (before != null || omitted != null)
            {
                code = ExpandTemplate(code, before, null, omitted, switches, handlers, out var boundaries);
                method.SetSymbolAddresses(boundaries);
            }
            ObserveRegisters?.Invoke(method, (Array)code.Clone());
            destination = new CompiledFrame {
                CodeBody = code, SwitchTargets = switches, TemplateHandlers = handlers,
                StackRegisterCount = info.RegisterCount - def.Parameters.Count - (def.HasThis ? 1 : 0) - def.Body.Variables.Count
            };
        }
    }
}
#endif
