#if ENABLE_NEO_MODE
using ILRuntime.Metadata;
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
        internal void BindTemplate(MethodBodyData template, ref CompiledFrame destination)
        {
            var candidates = LowerTemplate(template, out var frame);
            BindClrRedirections(frame.NeoExecuteBody, candidates, declaringType.ModuleIndices.Methods);
            destination = frame;
            method.Compiling = false;
        }

        int[] LowerTemplate(MethodBodyData template, out CompiledFrame frame)
        {
            var info = template.Info;
            var code = (OpCodeR[])info.CodeBodyRegister.Clone();
            var fileIndices = new int?[code.Length];
            short registerCount = info.RegisterCount;
            Dictionary<int, List<OpCodeR>> before = null;
            Dictionary<int, OpCodeR> after = null;
            HashSet<int> omitted = null;
            frame = new CompiledFrame {
                SwitchTargets = new Dictionary<int,int[]>(),
                NeoExceptionHandlers = info.ExceptionHandlers.Length == 0 ? null : new ExceptionHandler[info.ExceptionHandlers.Length]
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
                    case RelocationKind.Registers:
                        if (op.Code == OpCodeREnum.Readonly) (omitted ??= new HashSet<int>()).Add(i);
                        continue;
                    case RelocationKind.Switch:
                        frame.SwitchTargets.Add(op.Operand, (int[])((int[])token).Clone());
                        break;
                    case RelocationKind.Catch:
                        var handler = frame.NeoExceptionHandlers[fix.Index];
                        if (handler.HandlerType == ExceptionHandlerType.Catch &&
                            !template.CatchTypes[fix.Index].ContainsGenericParameter)
                            fileIndices[i] = info.ExceptionHandlers[fix.Index].CatchTypeIndex;
                        var caught = handler.HandlerType == ExceptionHandlerType.Filter ? appdomain.ObjectType : handler.CatchType;
                        appdomain.CacheType(caught);
                        op.Operand2 = caught.GetHashCode();
                        break;
                    case RelocationKind.Local:
                        var local = appdomain.GetType(token, declaringType, method);
                        // Older producers emitted local initializers even for managed pointers.
                        // Only a CIL initobj (Type relocation) may write through an address.
                        if (local.IsByRef)
                        {
                            (omitted ??= new HashSet<int>()).Add(i);
                            continue;
                        }
                        if (!local.IsValueType) op.Code = OpCodeREnum.Ldnull;
                        appdomain.CacheType(local);
                        op.Operand = local.GetHashCode();
                        break;
                    case RelocationKind.String: op.OperandLong = fix.Index; break;
                    case RelocationKind.Method:
                        if (template.Constraints[i] == null && !ModuleBuilder.DependsOnInstance((MethodReference)token))
                            fileIndices[i] = fix.Index;
                        var receiver = BindCall(ref op, token, template.Constraints[i], out var target);
                        if (op.Code == OpCodeREnum.Call || op.Code == OpCodeREnum.Callvirt ||
                            op.Code == OpCodeREnum.Callvirt_CLR || receiver != null)
                        {
                            int pushes = Math.Max(0, target.ParameterCount + (target.HasThis ? 1 : 0) - CallRegisterParamCount);
                            List<OpCodeR> prefix = null;
                            if (receiver != null)
                                ConvertArgument(code, i, ref op, pushes, 0, receiver, true, ref prefix, ref registerCount);
                            if (target is CLRMethod clr && !clr.IsConstructor && !clr.IsDelegateInvoke && clr.NullableBinding == null)
                            {
                                var call = (MethodReference)token;
                                for (int p = 0; p < clr.ParameterCount; p++)
                                {
                                    if (!(clr.Parameters[p] is CLRType) || clr.Parameters[p].TypeForCLR != typeof(ILTypeInstance)) continue;
                                    var argument = GetNeoGenericStruct(call, call.Parameters[p].ParameterType);
                                    if (argument != null)
                                        ConvertArgument(code, i, ref op, pushes, p + (clr.HasThis ? 1 : 0),
                                            argument, false, ref prefix, ref registerCount);
                                }
                                if (clr.ReturnType is CLRType && clr.ReturnType.TypeForCLR == typeof(ILTypeInstance) &&
                                    GetNeoGenericStruct(call, call.ReturnType) is ILType result)
                                {
                                    short destinationRegister = op.Register1;
                                    op.Register1 = checked(registerCount++);
                                    (after ??= new Dictionary<int, OpCodeR>()).Add(i, new OpCodeR {
                                        Code = OpCodeREnum.Unbox_Any, Register1 = destinationRegister,
                                        Register2 = op.Register1, Operand = result.GetHashCode() });
                                }
                            }
                            if (prefix != null) (before ??= new Dictionary<int, List<OpCodeR>>()).Add(i - pushes, prefix);
                        }
                        break;
                    case RelocationKind.Field:
                        if (token is FieldReference field && !field.DeclaringType.ContainsGenericParameter)
                            fileIndices[i] = fix.Index;
                        if (token is MethodReference)
                        {
                            short fieldReceiver = op.Register1, value = op.Register2;
                            bool store = op.Code == OpCodeREnum.Stfld || op.Code == OpCodeREnum.Stsfld;
                            op = new OpCodeR { Code = OpCodeREnum.Call,
                                Register1 = store ? (short)-1 : fieldReceiver,
                                Register2 = op.Code == OpCodeREnum.Ldsfld ? (short)-1 :
                                    op.Code == OpCodeREnum.Ldfld ? value : fieldReceiver,
                                Register3 = op.Code == OpCodeREnum.Stfld ? value : (short)-1, Register4 = -1 };
                            ResolveTemplateCall(ref op, token);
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
                    case RelocationKind.Type:
                        if (!((TypeReference)token).ContainsGenericParameter) fileIndices[i] = fix.Index;
                        if (op.Code == OpCodeREnum.Ldtoken && appdomain.ComputingPrecompiledLayout)
                        {
                            // Only the identity is consumed. Do not materialize a host generic type.
                            op.Operand = 1;
                            op.OperandLong = fix.Index;
                            break;
                        }
                        int type = method.GetTypeTokenHashCode(token);
                        switch (op.Code)
                        {
                            case OpCodeREnum.Ldtoken: op.Operand = 1; op.OperandLong = type; break;
                            case OpCodeREnum.Stelem_Any: case OpCodeREnum.Ldelem_Any: case OpCodeREnum.Ldelema:
                                op.Operand2 = type; break;
                            case OpCodeREnum.Sizeof:
                                op.Code = OpCodeREnum.Ldc_I4;
                                op.Operand = Measure(appdomain.GetType(type));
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
            if (before != null || after != null || omitted != null)
            {
                code = ExpandTemplate(code, before, after, omitted, frame.SwitchTargets, frame.NeoExceptionHandlers,
                    out var boundaries, ref fileIndices);
                method.SetSymbolAddresses(boundaries);
            }
            short locals = checked((short)(def.Parameters.Count + (def.HasThis ? 1 : 0)));
            short bottom = checked((short)(locals + def.Body.Variables.Count));
            var types = SpecializeRegisters(new List<OpCodeR>(code), locals, bottom, registerCount, ref frame);
            return BindFrame(ref frame, types, null, fileIndices);
        }

        // Leading arguments use Push, the final three live in the call instruction.
        static ref short ArgumentRegister(OpCodeR[] code, int index, ref OpCodeR call, int slot)
        {
            if (slot < 0) return ref code[index + slot].Register1;
            switch (slot)
            {
                case 0: return ref call.Register2;
                case 1: return ref call.Register3;
                case 2: return ref call.Register4;
                default: throw new InvalidProgramException();
            }
        }

        static void ConvertArgument(OpCodeR[] code, int index, ref OpCodeR call, int pushes, int argument,
            IType type, bool dereference, ref List<OpCodeR> prefix, ref short count)
        {
            ref short source = ref ArgumentRegister(code, index, ref call, argument - pushes);
            prefix ??= new List<OpCodeR>();
            if (dereference)
            {
                short value = checked(count++);
                prefix.Add(new OpCodeR { Code = OpCodeREnum.Ldobj, Register1 = value, Register2 = source, Operand = type.GetHashCode() });
                source = value;
            }
            if (type.IsValueType)
            {
                short box = checked(count++);
                prefix.Add(new OpCodeR { Code = OpCodeREnum.Box, Register1 = box, Register2 = source, Operand = type.GetHashCode() });
                source = box;
            }
        }

        IType BindCall(ref OpCodeR op, object token, TypeReference constraint, out IMethod target)
        {
            target = ResolveTemplateCall(ref op, token);
            if (constraint != null)
            {
                var receiver = appdomain.GetType(constraint, declaringType, method);
                op.Operand4 = 0;
                if (receiver.IsValueType)
                {
                    var implementation = receiver is ILType il
                        ? il.GetDelegateVirtualMethod(target) : receiver.GetVirtualMethod(target);
                    if (implementation?.DeclearingType == receiver && !receiver.IsEnum)
                    {
                        target = implementation;
                        appdomain.CacheMethod(target);
                        op.Code = OpCodeREnum.Call;
                        op.Operand2 = target.GetHashCode();
                        return null;
                    }
                    if (target.DeclearingType != appdomain.ObjectType &&
                        !(implementation?.DeclearingType is ILType { IsInterface: true }) &&
                        !(receiver.IsEnum && target.DeclearingType.TypeForCLR == typeof(Enum)))
                        throw new NotSupportedException($"Constrained call {receiver} -> {target}");
                }
                appdomain.CacheType(receiver);
                if (op.Code == OpCodeREnum.Callvirt) InitializeCallvirtDispatch(ref op, target);
                return receiver;
            }
            if (op.Code == OpCodeREnum.Ldtoken) op.Operand = 2;
            SetDispatch(ref op, target);
            return null;
        }

        void SetDispatch(ref OpCodeR op, IMethod target)
        {
            if (op.Code == OpCodeREnum.Callvirt && target is ILMethod il && !il.Definition.IsAbstract &&
                !il.Definition.IsVirtual && !il.DeclearingType.IsInterface)
                op.Code = OpCodeREnum.Call;
#if DEBUG
            if (offline == null)
            {
                if (op.Code == OpCodeREnum.Callvirt) InitializeCallvirtDispatch(ref op, target);
                return;
            }
#endif
            if (op.Code == OpCodeREnum.Callvirt && target is ILMethod fixedTarget && HasFixedVirtualTarget(fixedTarget))
                op.Code = OpCodeREnum.Call;
            if (op.Code == OpCodeREnum.Callvirt) InitializeCallvirtDispatch(ref op, target);
        }
    }
}
#endif
