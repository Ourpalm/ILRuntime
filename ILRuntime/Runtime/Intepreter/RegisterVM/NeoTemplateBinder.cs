#if ENABLE_NEO_MODE
using System;
using System.Collections.Generic;
using System.IO;
using ILRuntime.Hybrid;
using ILRuntime.CLR.Method;
using ILRuntime.CLR.TypeSystem;
using ILRuntime.Mono.Cecil;
using ILRuntime.Runtime.Intepreter.OpCodes;
using ClauseKind = ILRuntime.Mono.Cecil.Cil.ExceptionHandlerType;

namespace ILRuntime.Runtime.Intepreter.RegisterVM
{
    partial struct JITCompiler
    {
        internal void BindTemplate(NeoPatchBody template, ref CompiledFrame destination)
        {
            var info = template.Info;
            var code = (OpCodeR[])info.CodeBodyRegister.Clone();
            short registerCount = info.RegisterCount;
            Dictionary<int, ILType> receivers = null;
            var frame = new CompiledFrame {
                SwitchTargets = new Dictionary<int,int[]>(),
                NeoExceptionHandlers = new ExceptionHandler[info.ExceptionHandlers.Length]
            };
            for (int i = 0; i < info.ExceptionHandlers.Length; i++)
            {
                var clause = info.ExceptionHandlers[i];
                frame.NeoExceptionHandlers[i] = new ExceptionHandler {
                    HandlerType = (ClauseKind)clause.HandlerType switch {
                        ClauseKind.Catch => ExceptionHandlerType.Catch,
                        ClauseKind.Filter => ExceptionHandlerType.Filter,
                        ClauseKind.Finally => ExceptionHandlerType.Finally,
                        ClauseKind.Fault => ExceptionHandlerType.Fault,
#if DEBUG
                        _ => throw new InvalidDataException("Unknown handler")
#else
                        _ => throw new InvalidDataException()
#endif
                    },
                    CatchType = template.CatchTypes[i] == null ? null :
                        appdomain.GetType(template.CatchTypes[i], declaringType, method),
                    HandlerStart = clause.HandlerStart, HandlerEnd = clause.HandlerEnd - 1,
                    TryStart = clause.TryStart, TryEnd = clause.TryEnd - 1, FilterStart = clause.FilterStart
                };
            }
            for (int i = 0; i < code.Length; i++)
            {
                var op = code[i];
                var fix = info.Relocations[i];
                object token = template.Bindings[i];
                switch (fix.Kind)
                {
                    case NeoRelocation.Registers: continue;
                    case NeoRelocation.Switch:
                        frame.SwitchTargets.Add(op.Operand, (int[])token);
                        break;
                    case NeoRelocation.Catch:
                        var handler = frame.NeoExceptionHandlers[fix.Index];
                        var caught = handler.HandlerType == ExceptionHandlerType.Filter ? appdomain.ObjectType : handler.CatchType;
                        appdomain.CacheType(caught);
                        op.Operand2 = caught.GetHashCode();
                        break;
                    case NeoRelocation.Local:
                        var local = appdomain.GetType(token, declaringType, method);
                        if (!local.IsValueType && !local.IsByRef) op.Code = OpCodeREnum.Ldnull;
                        op.Operand = method.GetTypeTokenHashCode(token);
                        break;
                    case NeoRelocation.String: op.OperandLong = appdomain.CacheString(token); break;
                    case NeoRelocation.Method:
                        var receiver = BindCall(ref op, token, template.Constraints[i]);
                        if (receiver != null)
                        {
                            int pushes = Math.Max(0, ((MethodReference)token).Parameters.Count + 1 - CallRegisterParamCount);
                            (receivers ??= new Dictionary<int, ILType>()).Add(i - pushes, receiver);
                        }
                        break;
                    case NeoRelocation.Field:
                        if (token is MethodReference)
                        {
                            short fieldReceiver = op.Register1, value = op.Register2;
                            bool store = op.Code == OpCodeREnum.Stfld || op.Code == OpCodeREnum.Stsfld;
                            op = new OpCodeR { Code = OpCodeREnum.Call,
                                Register1 = store ? (short)-1 : fieldReceiver,
                                Register2 = op.Code == OpCodeREnum.Ldsfld ? (short)-1 :
                                    op.Code == OpCodeREnum.Ldfld ? value : fieldReceiver,
                                Register3 = op.Code == OpCodeREnum.Stfld ? value : (short)-1, Register4 = -1 };
                            BindCall(ref op, token);
                        }
                        else switch (op.Code)
                        {
                            case OpCodeREnum.Ldfld: BindLdfld(ref op, token); break;
                            case OpCodeREnum.Ldflda: BindLdflda(ref op, token); break;
                            case OpCodeREnum.Stfld: BindStfld(ref op, token); break;
                            case OpCodeREnum.Ldsflda: BindLdsflda(ref op, token); break;
                            case OpCodeREnum.Ldsfld: case OpCodeREnum.Stsfld: EncodeNeoStaticField(ref op, token); break;
                            case OpCodeREnum.Ldtoken: op.OperandLong = appdomain.GetStaticFieldIndex(token, declaringType, method); break;
                            default:
#if DEBUG
                                throw new InvalidDataException(op.Code.ToString());
#else
                                throw new InvalidDataException();
#endif
                        }
                        break;
                    case NeoRelocation.Type:
                        int type = method.GetTypeTokenHashCode(token);
                        switch (op.Code)
                        {
                            case OpCodeREnum.Ldtoken: op.Operand = 1; op.OperandLong = type; break;
                            case OpCodeREnum.Stelem_Any: case OpCodeREnum.Ldelem_Any: case OpCodeREnum.Ldelema:
                                op.Operand2 = type; break;
                            case OpCodeREnum.Sizeof:
                                var measured = appdomain.GetType(type);
                                if (!measured.IsValueType || measured.NeoValueLayout.ReferenceCount != 0)
                                    throw new NotSupportedException(measured.FullName);
                                op.Code = OpCodeREnum.Ldc_I4;
                                op.Operand = measured.NeoValueLayout.Size;
                                break;
                            case OpCodeREnum.Initobj: case OpCodeREnum.Ldobj: case OpCodeREnum.Stobj:
                            case OpCodeREnum.Cpobj: case OpCodeREnum.Box: case OpCodeREnum.Unbox:
                            case OpCodeREnum.Unbox_Any: case OpCodeREnum.Isinst: case OpCodeREnum.Castclass:
                            case OpCodeREnum.Newarr: op.Operand = type; break;
                            default:
#if DEBUG
                                throw new InvalidDataException(op.Code.ToString());
#else
                                throw new InvalidDataException();
#endif
                        }
                        break;
                    default:
#if DEBUG
                        throw new InvalidDataException(fix.Kind.ToString());
#else
                        throw new InvalidDataException();
#endif
                }
                code[i] = op;
            }
            if (receivers != null)
                code = ExpandInterfaceReceivers(code, receivers, ref registerCount, ref frame);
            short locals = checked((short)(def.Parameters.Count + (def.HasThis ? 1 : 0)));
            short bottom = checked((short)(locals + def.Body.Variables.Count));
            var slots = new List<IType>(BuildInitialRegisterTypes(locals, registerCount));
            for (int i = 0; i < code.Length; i++)
            {
                var op = code[i];
                if (Optimizer.BindSlotType(ref op, slots, appdomain,
                    op.Code == OpCodeREnum.Initobj && op.Operand2 == 1, out var type) && op.Register1 >= bottom)
                    slots[op.Register1] = type;
                code[i] = op;
            }
            frame.StackRegisterCount = registerCount - bottom;
            frame.CodeBody = code;
            BindFrame(ref frame, slots.ToArray(), null);
            destination = frame;
        }

        // A template has already allocated distinct slots for each stack write.
        // Insert the dereference (and value copy) before the first push of this call.
        static OpCodeR[] ExpandInterfaceReceivers(OpCodeR[] code, Dictionary<int, ILType> receivers,
            ref short registerCount, ref CompiledFrame frame)
        {
            var result = new List<OpCodeR>(code.Length + receivers.Count * 2);
            var address = new int[code.Length + 1];
            for (int i = 0; i < code.Length; i++)
            {
                address[i] = result.Count;
                var op = code[i];
                if (receivers.TryGetValue(i, out var type))
                {
                    bool push = op.Code == OpCodeREnum.Push;
                    short source = push ? op.Register1 : op.Register2;
                    int token = type.GetHashCode();
                    checked
                    {
                        short value = registerCount++;
                        result.Add(new OpCodeR { Code = OpCodeREnum.Ldobj, Register1 = value, Register2 = source, Operand = token });
                        if (type.IsValueType)
                        {
                            short box = registerCount++;
                            result.Add(new OpCodeR { Code = OpCodeREnum.Box, Register1 = box, Register2 = value, Operand = token });
                            value = box;
                        }
                        if (push) op.Register1 = value;
                        else op.Register2 = value;
                    }
                }
                result.Add(op);
            }
            address[code.Length] = result.Count;
            var expanded = result.ToArray();
            foreach (ref var op in expanded.AsSpan())
            {
                if (Optimizer.IsBranching(op.Code) || op.Code == OpCodeREnum.Leave || op.Code == OpCodeREnum.Leave_S)
                    op.Operand = address[op.Operand];
                else if (op.Code == OpCodeREnum.Switch)
                    frame.SwitchTargets[op.Operand] = Array.ConvertAll(frame.SwitchTargets[op.Operand], target => address[target]);
            }
            foreach (var handler in frame.NeoExceptionHandlers)
            {
                handler.TryStart = address[handler.TryStart];
                handler.TryEnd = address[handler.TryEnd + 1] - 1;
                handler.HandlerStart = address[handler.HandlerStart];
                handler.HandlerEnd = address[handler.HandlerEnd + 1] - 1;
                if (handler.FilterStart >= 0) handler.FilterStart = address[handler.FilterStart];
            }
            return expanded;
        }

        ILType BindCall(ref OpCodeR op, object token, TypeReference constraint = null)
        {
            var target = ResolveTemplateCall(ref op, token);
            if (constraint != null)
            {
                var receiver = appdomain.GetType(constraint, declaringType, method);
                IMethod implementation;
                if (receiver is ILType il && target.DeclearingType is ILType { IsInterface: true })
                {
                    implementation = il.IsValueType ? il.GetDelegateVirtualMethod(target) : target;
                    if (implementation == null) throw new MissingMethodException(il.FullName, target.Name);
                    if (implementation.DeclearingType.IsInterface)
                    {
                        appdomain.CacheType(il);
                        InitializeCallvirtDispatch(ref op, target);
                        return il;
                    }
                }
                else implementation = receiver.GetVirtualMethod(target);
                if (implementation.DeclearingType != receiver)
                    throw new NotSupportedException($"Constrained call {receiver} -> {target}");
                appdomain.CacheMethod(implementation);
                op.Code = OpCodeREnum.Call;
                op.Operand2 = implementation.GetHashCode();
                op.Operand4 = 0;
            }
            if (op.Code == OpCodeREnum.Ldtoken) op.Operand = 2;
            if (op.Code == OpCodeREnum.Callvirt) InitializeCallvirtDispatch(ref op, target);
            return null;
        }
    }
}
#endif
