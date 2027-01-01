using System;
using ILRuntime.Metadata;
using System.Collections.Generic;
using System.Linq;
using ILRuntime.CLR.TypeSystem;
using ILRuntime.Hybrid;
using ILRuntime.Mono.Cecil;
using ILRuntime.Mono.Cecil.Cil;
using ILRuntime.Runtime.Intepreter.OpCodes;

namespace ILRuntime.Runtime.Intepreter.RegisterVM
{
    partial struct JITCompiler
    {
        // Index all definitions before compiling calls, including forward references.
        // The symbolic producer shares CompileCore with the executable JIT.
        internal sealed partial class TemplateSet
        {
            readonly Dictionary<MethodDefinition, (TypePatchInfo Owner, int Index)> methods =
                new Dictionary<MethodDefinition, (TypePatchInfo, int)>();
            readonly HashSet<MethodDefinition> active = new HashSet<MethodDefinition>();
            readonly Dictionary<MethodDefinition, SymbolicBody> compiled = new Dictionary<MethodDefinition, SymbolicBody>();
            readonly PrecompiledAssembly assembly;
            readonly List<int[]> switches;

            readonly Enviorment.AppDomain layoutDomain;

            internal TemplateSet(PrecompiledAssembly assembly, List<int[]> switches, Enviorment.AppDomain layoutDomain)
            {
                this.assembly = assembly;
                this.switches = switches;
                this.layoutDomain = layoutDomain;
            }

#if ENABLE_NEO_MODE
            // Portable files must not embed the producer's pointer width or CLR binding.
            static bool FixedLayout(TypeReference type)
            {
                if (type.IsPointer || type.IsByReference || type.ContainsGenericParameter ||
                    type.MetadataType == MetadataType.IntPtr || type.MetadataType == MetadataType.UIntPtr)
                    return false;
                if (type.IsPrimitive) return true;
                return type is TypeDefinition definition && definition.IsValueType &&
                    definition.Fields.All(f => f.IsStatic || FixedLayout(f.FieldType));
            }

            internal bool TryMeasure(TypeReference type, out int size)
            {
                size = 0;
                if (layoutDomain == null || !FixedLayout(type)) return false;
                var measured = layoutDomain.GetType(type, null, null);
                size = Measure(measured);
                return true;
            }

            internal IType ResolveTypeTest(CodeBasicBlock block, int index)
            {
                var type = (TypeReference)block.InstructionMapping[index].Instruction.Operand;
                if (layoutDomain == null || type.ContainsGenericParameter ||
                    !(type.IsPrimitive || type.MetadataType == MetadataType.Object ||
                      type.MetadataType == MetadataType.String || type is TypeDefinition))
                    return null;
                return layoutDomain.GetType(type, null, null);
            }
#endif

            internal void Add(TypePatchInfo owner, int index) =>
                methods.Add(owner.Methods[index].Definition, (owner, index));

            internal void CompileAll()
            {
                foreach (var definition in methods.Keys) Compile(definition);
            }

            SymbolicBody Compile(MethodDefinition definition)
            {
                if (compiled.TryGetValue(definition, out var body)) return body;
                var entry = methods[definition];
                active.Add(definition);
                body = new SymbolicBody { Set = this, Debug = assembly.DebugSymbols?.Begin(definition) };
                try { CompileTemplate(ref entry.Owner.Methods[entry.Index], switches, body); }
                catch (Exception error) { throw new InvalidProgramException("Cannot compile " + definition.FullName, error); }
                active.Remove(definition);
                compiled.Add(definition, body);
                return body;
            }

            static int InlineFlags(MethodDefinition method)
            {
                var attribute = method.CustomAttributes.Concat(method.DeclaringType.CustomAttributes)
                    .FirstOrDefault(a => a.AttributeType.FullName == typeof(ILRuntimeJITAttribute).FullName);
                return attribute != null && attribute.HasConstructorArguments
                    ? (int)attribute.ConstructorArguments[0].Value : ILRuntimeJITFlags.None;
            }

            internal int DebugSlots(MethodDefinition method) => assembly.DebugSymbols.SlotCount(method);

            internal bool TryInline(MethodDefinition caller, Instruction call, MethodReference reference, CodeBasicBlock block,
                short start, bool returns, ref Dictionary<int, int[]> tables, Dictionary<Instruction, NeoPatchOperand> references)
            {
                if (!(reference is MethodDefinition callee) || !methods.ContainsKey(callee) || active.Contains(callee))
                    return false;
#if ENABLE_NEO_MODE
                // An open template cannot substitute the caller's generic arguments here.
                if (callee.HasGenericParameters || callee.DeclaringType.HasGenericParameters ||
                    !CanInlineNeo(caller, callee, InlineFlags(callee), compiled.ContainsKey(callee)))
                    return false;
#else
                if (callee.IsVirtual || callee.IsConstructor || callee.IsAddOn || callee.IsRemoveOn ||
                    callee.NoInlining || callee.HasGenericParameters || callee.DeclaringType.HasGenericParameters ||
                    callee.Body.HasExceptionHandlers ||
                    callee.DeclaringType != caller.DeclaringType && callee.DeclaringType.Methods.Any(m => m.IsConstructor && m.IsStatic))
                    return false;
                int flags = InlineFlags(callee);
                if ((flags & ILRuntimeJITFlags.NoJIT) != 0 ||
                    (flags & ILRuntimeJITFlags.ForceInline) == 0 && !compiled.ContainsKey(callee) &&
                    callee.Body.Instructions.Count > Optimizer.MaximalInlineInstructionCount) return false;
#endif
                var body = Compile(callee);
                var entry = methods[callee];
                var code = entry.Owner.Methods[entry.Index].CodeBodyRegister;
#if ENABLE_NEO_MODE
                if (!FitsNeoInlineBudget(code)) return false;
#else
                if (code.Length > Optimizer.MaximalInlineInstructionCount / 2) return false;
                foreach (var op in code)
                    if (op.Code == OpCodeREnum.Switch || op.Code == OpCodeREnum.Ldloca || op.Code == OpCodeREnum.Ldloca_S ||
                        op.Code == OpCodeREnum.Ldarga || op.Code == OpCodeREnum.Ldarga_S || op.Code == OpCodeREnum.Initobj && op.Operand2 == 1)
                        return false;
#endif
                foreach (var source in body.Sources)
                    if (source != null) references[source] = body.References[source];
                var link = body.Debug == null ? null : new RegisterVMSymbolLink {
                    BaseRegisterIndex = start, Value = new RegisterVMSymbol { Instruction = call }
                };
                if (link != null)
                    assembly.DebugSymbols.ReserveInlineSlots(caller, callee, start);
                Optimizer.InlineMethod(block, null, link, ref tables, start, returns, code, body.Sources, body.Debug);
                return true;
            }
        }

        sealed class SymbolicBody
        {
            internal TemplateSet Set;
            internal List<RegisterVMSymbol> Debug;
            internal readonly List<Instruction> Sources = new List<Instruction>();
            internal readonly Dictionary<Instruction, NeoPatchOperand> References = new Dictionary<Instruction, NeoPatchOperand>();
            internal readonly List<NeoPatchOperand> Output = new List<NeoPatchOperand>();

            internal void Record(OpCodeR op, RegisterVMSymbol source)
            {
                Sources.Add(source.Instruction);
                Debug?.Add(source);
                if (op.Code == OpCodeREnum.EnterCatch)
                    Output.Add(new NeoPatchOperand { Kind = NeoRelocation.Catch, Index = op.Operand });
                else if (op.Code == OpCodeREnum.Initobj && op.Operand2 == 1)
                    Output.Add(new NeoPatchOperand { Kind = NeoRelocation.Local, Index = op.Operand });
                else if (source.Instruction != null && op.Code != OpCodeREnum.Ldnull && op.Code != OpCodeREnum.Nop)
                {
                    var fix = References[source.Instruction];
                    Output.Add(fix.Kind == NeoRelocation.Branch ? default : fix);
                }
                else Output.Add(default);
            }
        }

        static void CompileTemplate(ref MethodPatchInfo info, List<int[]> switches, SymbolicBody symbolic)
        {
            var definition = info.Definition;
            var compiler = new JITCompiler { def = definition, symbolic = symbolic,
                hasReturn = definition.ReturnType.MetadataType != MetadataType.Void };
            var body = definition.Body;
            for (int i = 0; i < body.Instructions.Count; i++)
                compiler.symbolic.References.Add(body.Instructions[i], info.Relocations[i]);
            var frame = new CompiledFrame();
            var addresses = new Dictionary<Instruction, int>();
            compiler.CompileCore(addresses, ref frame);
            var code = frame.CodeBody;
            info.Relocations = compiler.symbolic.Output.ToArray();
            for (int i = 0; i < code.Length; i++)
            {
                if (code[i].Code != OpCodeREnum.Switch) continue;
                int id = info.Relocations[i].Index;
                switches[id] = frame.SwitchTargets[code[i].Operand];
                code[i].Operand = id;
            }
            int Address(Instruction entry) => entry == null ? code.Length : addresses[entry];
            for (int i = 0; i < info.ExceptionHandlers.Length; i++)
            {
                var clause = body.ExceptionHandlers[i];
                ref var e = ref info.ExceptionHandlers[i];
                e.TryStart = Address(clause.TryStart);
                e.TryEnd = Address(clause.TryEnd);
                e.HandlerStart = Address(clause.HandlerStart);
                e.HandlerEnd = Address(clause.HandlerEnd);
                if (clause.FilterStart != null) e.FilterStart = Address(clause.FilterStart);
            }
            info.RegisterCount = checked((short)(definition.Parameters.Count + (definition.HasThis ? 1 : 0)
                + body.Variables.Count + frame.StackRegisterCount));
            info.CodeBodyRegister = code;
        }
    }
}
