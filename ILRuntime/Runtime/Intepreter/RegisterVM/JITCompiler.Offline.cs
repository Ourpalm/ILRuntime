#if ENABLE_NEO_MODE
using System;
using System.Collections.Generic;
using System.Linq;
using ILRuntime.CLR.Method;
using ILRuntime.CLR.TypeSystem;
using ILRuntime.Metadata;
using ILRuntime.Mono.Cecil;
using ILRuntime.Mono.Cecil.Cil;
using ILRuntime.Runtime.Intepreter.OpCodes;
#if ILRUNTIME_HARDENED
using RegisterCode = System.Int32;
#else
using RegisterCode = ILRuntime.Runtime.Intepreter.OpCodes.OpCodeREnum;
#endif

namespace ILRuntime.Runtime.Intepreter.RegisterVM
{
    // Compiler-side products. The existing wire format still consumes the symbolic body.
    internal sealed class MethodPlan
    {
        internal enum Use { Definition, Parameter, Local, Return, Operation, FieldOffset, Call, Catch, StaticOwner }
        internal readonly List<(Use Kind, int Index, TypeReference Type)> Dependencies =
            new List<(Use, int, TypeReference)>();
        internal CompiledFrame? Frame;
        internal int[] Redirections;
        internal int[] VirtualCalls;
        internal Dictionary<int, (RegisterCode Code, int Slot)> Dispatch;
        internal RegisterPlan Registers;
        internal TemplateRegisters Open;
        internal int[] Bindings;
    }

    partial struct JITCompiler
    {
        internal sealed partial class TemplateSet
        {
            internal void LowerMethods()
            {
                var indices = assembly.CreateModuleIndices();
                var owners = new Dictionary<TypeDefinition, ILType>();
                var virtualOwners = new HashSet<TypeDefinition>();
                foreach (var entry in assembly.Types)
                {
                    var owner = (ILType)layoutDomain.GetType(entry.Definition.GetHashCode());
                    owner.ModuleIndices = indices;
                    owners.Add(entry.Definition, owner);
                    if (entry.RequiresVirtualBinding) virtualOwners.Add(entry.Definition);
                }
                var targets = new MethodReference[assembly.MethodReferences.Length];
                foreach (var pair in compiled)
                {
                    var definition = pair.Key;
                    var entry = methods[definition];
                    ref var info = ref entry.Owner.Methods[entry.Index];
                    try
                    {
                        var template = CreateTemplate(info, pair.Value, targets);
                        var plan = info.Plan = Analyze(template);
                        template.Info.Plan = plan;

                        var owner = owners[definition.DeclaringType];
                        var method = definition.IsConstructor && definition.IsStatic
                            ? (ILMethod)owner.GetStaticConstroctor() : (ILMethod)owner.GetMethod(definition);
                        var compiler = new JITCompiler(layoutDomain, owner, method);
                        if (plan.Dependencies.Count != 0)
                        {
                            bool open = definition.HasGenericParameters || plan.Dependencies.Any(d => d.Type.ContainsGenericParameter ||
                                d.Kind == MethodPlan.Use.StaticOwner ||
                                d.Kind == MethodPlan.Use.Operation && template.Info.CodeBodyRegister[d.Index].Code == OpCodeREnum.Newarr);
                            if (open) plan.Open = new TemplateRegisters(template, layoutDomain);
                            PlanDispatch(template, virtualOwners, compiler);
                            if (open) continue;
                            compiler.PrepareTemplate(template, out var partial, out var instructions, out _, out var count, out _);
                            plan.Registers = compiler.PlanRegisters(instructions, count, ref partial);
                            continue;
                        }
                        plan.Redirections = compiler.LowerTemplate(template, out var frame);
                        frame.CodeBody = null;
                        plan.Frame = frame;
                        var calls = new List<int>();
                        for (int pc = 0; pc < frame.NeoExecuteBody.Length; pc++)
                        {
                            ref var op = ref frame.NeoExecuteBody[pc];
                            if (op.Code != OpCodeREnum.Callvirt && op.Code != OpCodeREnum.Callvirt_IL &&
                                op.Code != OpCodeREnum.Callvirt_CLR) continue;
                            if (indices.Methods[op.Operand2].DeclearingType is ILType type &&
                                virtualOwners.Contains(type.TypeDefinition))
                                calls.Add(pc);
                        }
                        plan.VirtualCalls = calls.ToArray();
                    }
                    catch (Exception error)
                    {
                        throw new InvalidProgramException("Cannot lower " + definition.FullName, error);
                    }
                }
            }

            // Template PCs precede argument conversions and Push removal. Only
            // dispatch bits are shared, never the target's process-local token.
            void PlanDispatch(NeoPatchBody template, HashSet<TypeDefinition> virtualOwners, JITCompiler compiler)
            {
                var plan = template.Info.Plan;
                var deferred = new List<int>();
                var candidates = new List<int>();
                plan.Dispatch = new Dictionary<int, (RegisterCode, int)>();
                foreach (int pc in plan.Bindings)
                {
                    var op = template.Info.CodeBodyRegister[pc];
                    if (template.Bindings[pc] is not MethodReference call ||
                        op.Code is not (OpCodeREnum.Call or OpCodeREnum.Callvirt)) continue;
                    if (template.Constraints[pc] != null || ModuleBuilder.DependsOnInstance(call))
                    {
                        if (op.Code == OpCodeREnum.Callvirt) deferred.Add(pc);
                        candidates.Add(pc);
                        continue;
                    }
                    var target = compiler.ResolveCallTarget(op, call, out _);
                    if (target != null) plan.Open?.Layout.PlanParameters(pc, target, layoutDomain);
                    if (op.Code == OpCodeREnum.Callvirt)
                    {
                        if (target.DeclearingType is ILType owner && virtualOwners.Contains(owner.TypeDefinition))
                        {
                            deferred.Add(pc);
                            continue;
                        }
                        SetDispatch(ref op, target);
                        plan.Dispatch.Add(pc, (op.Code, op.Operand4));
                    }
                    if (target is CLRMethod { IsDelegateInvoke: false } &&
                        op.Code is OpCodeREnum.Call or OpCodeREnum.Callvirt_CLR)
                        candidates.Add(pc);
                }
                plan.Redirections = candidates.ToArray();
                plan.VirtualCalls = deferred.ToArray();
            }

            NeoPatchBody CreateTemplate(MethodPatchInfo info, SymbolicBody body, MethodReference[] targets)
            {
                var definition = info.Definition;
                var tokens = new object[info.Relocations.Length];
                var constraints = new TypeReference[tokens.Length];
                for (int pc = 0; pc < tokens.Length; pc++)
                {
                    var fix = info.Relocations[pc];
                    var source = body.Sources[pc];
                    switch (fix.Kind)
                    {
                        case NeoRelocation.Local: tokens[pc] = definition.Body.Variables[fix.Index].VariableType; break;
                        case NeoRelocation.Switch: tokens[pc] = switches[fix.Index]; break;
                        case NeoRelocation.Method:
                            var call = (MethodReference)source.Operand;
                            tokens[pc] = ModuleBuilder.DependsOnInstance(call) ? call : targets[fix.Index] ??= call;
                            if (source.Previous?.OpCode.Code == Code.Constrained)
                                constraints[pc] = (TypeReference)source.Previous.Operand;
                            break;
                        case NeoRelocation.Field:
                        case NeoRelocation.Type: tokens[pc] = source.Operand; break;
                        case NeoRelocation.Registers:
                        case NeoRelocation.Catch:
                        case NeoRelocation.String: break;
                        default: throw new InvalidProgramException(fix.Kind.ToString());
                    }
                }
                return new NeoPatchBody {
                    Info = info, Bindings = tokens, Constraints = constraints,
                    CatchTypes = definition.Body.ExceptionHandlers.Select(e => e.CatchType).ToArray()
                };
            }

            // Pointers and references have a fixed representation independent of the payload.
            internal static bool NeedsLayout(TypeReference type)
            {
                if (type.IsByReference || type.IsPointer || type.IsArray) return false;
                if (type.IsGenericParameter) return true;
                if (type.IsPrimitive || !type.IsValueType || type.MetadataType == MetadataType.Void) return false;
                if (type is TypeDefinition local)
                    return !local.IsEnum && local.Fields.Any(f => !f.IsStatic && NeedsLayout(f.FieldType));
                return true;
            }

            static MethodPlan Analyze(NeoPatchBody template)
            {
                var plan = new MethodPlan();
                var info = template.Info;
                var def = info.Definition;
                plan.Bindings = Enumerable.Range(0, info.Relocations.Length).Where(i =>
                    info.Relocations[i].Kind != NeoRelocation.Registers ||
                    info.CodeBodyRegister[i].Code == OpCodeREnum.Readonly).ToArray();
                void Value(MethodPlan.Use use, int index, TypeReference type)
                {
                    if (NeedsLayout(type) || type.ContainsGenericParameter)
                        plan.Dependencies.Add((use, index, type));
                }
                if (def.HasGenericParameters)
                    foreach (var parameter in def.GenericParameters)
                        plan.Dependencies.Add((MethodPlan.Use.Definition, parameter.Position, parameter));
                Value(MethodPlan.Use.Return, 0, def.ReturnType);
                int slot = def.HasThis ? 1 : 0;
                foreach (var p in def.Parameters) Value(MethodPlan.Use.Parameter, slot++, p.ParameterType);
                foreach (var local in def.Body.Variables) Value(MethodPlan.Use.Local, slot++, local.VariableType);
                for (int i = 0; i < template.CatchTypes.Length; i++)
                    if (template.CatchTypes[i]?.ContainsGenericParameter == true)
                        plan.Dependencies.Add((MethodPlan.Use.Catch, i, template.CatchTypes[i]));
                for (int pc = 0; pc < template.Bindings.Length; pc++)
                {
                    var op = info.CodeBodyRegister[pc];
                    if (template.Constraints[pc] is TypeReference constraint)
                        Value(MethodPlan.Use.Call, pc, constraint);
                    switch (template.Bindings[pc])
                    {
                        case TypeReference type:
                            if (op.Code == OpCodeREnum.Sizeof || type.ContainsGenericParameter ||
                                op.Code != OpCodeREnum.Ldtoken && NeedsLayout(type))
                                plan.Dependencies.Add((MethodPlan.Use.Operation, pc, type));
                            break;
                        case FieldReference field:
                            var owner = field.DeclaringType;
                            bool statics = op.Code == OpCodeREnum.Ldsfld || op.Code == OpCodeREnum.Stsfld ||
                                op.Code == OpCodeREnum.Ldsflda || op.Code == OpCodeREnum.Ldtoken;
                            if (owner.ContainsGenericParameter)
                                plan.Dependencies.Add((statics ? MethodPlan.Use.StaticOwner : MethodPlan.Use.FieldOffset, pc, owner));
                            else if (field is FieldDefinition local)
                            {
                                foreach (var previous in local.DeclaringType.Fields)
                                {
                                    if (previous == local) break;
                                    if (previous.IsStatic == statics && NeedsLayout(previous.FieldType))
                                        plan.Dependencies.Add((MethodPlan.Use.FieldOffset, pc, previous.FieldType));
                                }
                            }
                            else if (!statics && NeedsLayout(owner))
                                plan.Dependencies.Add((MethodPlan.Use.FieldOffset, pc, owner));
                            if (op.Code != OpCodeREnum.Ldflda && op.Code != OpCodeREnum.Ldsflda &&
                                op.Code != OpCodeREnum.Ldtoken)
                                Value(MethodPlan.Use.Operation, pc, field.FieldType);
                            break;
                        case MethodReference call:
                            if (call.DeclaringType.ContainsGenericParameter)
                                plan.Dependencies.Add((MethodPlan.Use.Call, pc, call.DeclaringType));
                            if (call is GenericInstanceMethod instance)
                                foreach (var argument in instance.GenericArguments)
                                    if (argument.ContainsGenericParameter)
                                        plan.Dependencies.Add((MethodPlan.Use.Call, pc, argument));
                            if (op.Code == OpCodeREnum.Ldftn || op.Code == OpCodeREnum.Ldvirtftn ||
                                op.Code == OpCodeREnum.Ldtoken) break;
                            if (op.Code == OpCodeREnum.Newobj) Value(MethodPlan.Use.Call, pc, call.DeclaringType);
                            TypeReference Argument(TypeReference t) => t is GenericParameter p
                                ? p.Type == GenericParameterType.Method && call is GenericInstanceMethod m
                                    ? m.GenericArguments[p.Position]
                                    : p.Type == GenericParameterType.Type && call.DeclaringType is GenericInstanceType g
                                        ? g.GenericArguments[p.Position] : t
                                : t;
                            Value(MethodPlan.Use.Call, pc, Argument(call.ReturnType));
                            foreach (var p in call.Parameters) Value(MethodPlan.Use.Call, pc, Argument(p.ParameterType));
                            break;
                    }
                }
                return plan;
            }
        }
    }
}
#endif
