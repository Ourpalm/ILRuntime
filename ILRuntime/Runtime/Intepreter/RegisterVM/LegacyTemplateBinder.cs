#if !ENABLE_NEO_MODE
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
        internal void BindTemplate(NeoPatchBody template, ref CompiledFrame destination)
        {
            var info = template.Info;
            var code = (OpCodeR[])info.CodeBodyRegister.Clone();
            var handlers = new ExceptionHandler[info.ExceptionHandlers.Length];
            var switches = new Dictionary<int, int[]>();
            for (int i = 0; i < handlers.Length; i++)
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
                    case NeoRelocation.Registers: break;
                    case NeoRelocation.Switch: switches.Add(op.Operand, (int[])token); break;
                    // Legacy exception dispatch writes the exception register itself.
                    case NeoRelocation.Catch: break;
                    case NeoRelocation.String: op.OperandLong = appdomain.CacheString(token); break;
                    case NeoRelocation.Method:
                        var target = ResolveTemplateCall(ref op, token);
                        if (template.Constraints[i] != null)
                        {
                            var receiver = appdomain.GetType(template.Constraints[i], declaringType, method);
                            target = receiver.GetVirtualMethod(target);
                            appdomain.CacheMethod(target);
                            op.Code = OpCodeREnum.Call;
                            op.Operand4 = 0;
                            op.Operand2 = target.GetHashCode();
                        }
                        break;
                    case NeoRelocation.Field:
                        op.OperandLong = appdomain.GetStaticFieldIndex(token, declaringType, method);
                        break;
                    case NeoRelocation.Local:
                    case NeoRelocation.Type:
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
            destination = new CompiledFrame {
                CodeBody = code, SwitchTargets = switches, TemplateHandlers = handlers,
                StackRegisterCount = info.RegisterCount - def.Parameters.Count - (def.HasThis ? 1 : 0) - def.Body.Variables.Count
            };
        }
    }
}
#endif
