#if ENABLE_NEO_MODE
using System;
using System.IO;
using System.Linq;
using ILRuntime.Mono.Cecil;
using ILRuntime.Mono.Cecil.Cil;
using Domain = ILRuntime.Runtime.Enviorment.AppDomain;

namespace ILRuntime.Hybrid
{
    public partial class AssemblyPatch
    {
        static readonly System.Collections.Generic.Dictionary<Code, OpCode> sourceCodes =
            typeof(OpCodes).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                .Where(f => f.FieldType == typeof(OpCode)).Select(f => (OpCode)f.GetValue(null)).ToDictionary(op => op.Code);

        void BindNeoBody(TypeDefinition owner, MethodPatchInfo info, MethodDefinition method, Domain domain)
        {
            var body = method.Body;
            var instructions = body.Instructions;
            for (int i = 0; i < info.Relocations.Length; i++)
            {
                var ins = Instruction.Create(OpCodes.Nop);
                ins.OpCode = sourceCodes[info.Relocations[i].Source];
                ins.Offset = i;
                instructions.Add(ins);
            }
            for (int i = 0; i < instructions.Count; i++)
            {
                var ins = instructions[i];
                var fix = info.Relocations[i];
                int index = fix.Index;
                switch (fix.Kind)
                {
                    case NeoRelocation.Registers: break;
                    case NeoRelocation.Constructor:
                        ins.OpCode = OpCodes.Nop;
                        break;
                    case NeoRelocation.Branch: ins.Operand = instructions[index]; break;
                    case NeoRelocation.Switch: ins.Operand = patchInfo.JumpTables[index].Select(n => instructions[n]).ToArray(); break;
                    case NeoRelocation.String: ins.Operand = patchInfo.StringReferences[index]; break;
                    case NeoRelocation.Type: ins.Operand = ResolveType(patchInfo.TypeReferences[index], domain, owner); break;
                    case NeoRelocation.Method:
                        ins.Operand = ResolveMethod(patchInfo.MethodReferences[index], domain, owner);
                        break;
                    case NeoRelocation.Field:
                        var field = patchInfo.FieldReferences[index];
                        var declaring = ResolveType(field.DeclaringType, domain, owner, field.IsInternal);
                        if (field.FieldIndex != 0 && (fix.Source == Code.Ldfld || fix.Source == Code.Stfld ||
                            fix.Source == Code.Ldsfld || fix.Source == Code.Stsfld) &&
                            (field.IsStatic || !declaring.IsValueType) && field.DeclaringType.IsInternal)
                        {
                            bool load = fix.Source == Code.Ldfld || fix.Source == Code.Ldsfld;
                            var name = AssemblyInjector.NeoAccessorName(load, field.FieldIndex);
                            var clr = domain.GetType(declaring.GetElementType(), null, null).TypeForCLR;
                            var accessor = GetCLRMethodReferences(clr, name).Single();
                            accessor.DeclaringType = declaring;
                            ins.OpCode = OpCodes.Call;
                            ins.Operand = accessor;
                        }
                        else
                            ins.Operand = new FieldReference(field.Name, ResolveType(field.FieldType, domain, declaring), declaring);
                        break;
                    default: throw new InvalidDataException($"Invalid relocation {fix.Kind}");
                }
            }
            Instruction End(int index) => index == instructions.Count ? null : instructions[index];
            foreach (var eh in info.ExceptionHandlers)
            {
                body.ExceptionHandlers.Add(new ExceptionHandler((ExceptionHandlerType)eh.HandlerType) {
                    CatchType = eh.CatchTypeIndex < 0 ? null : ResolveType(patchInfo.TypeReferences[eh.CatchTypeIndex], domain, owner),
                    TryStart = instructions[eh.TryStart], TryEnd = End(eh.TryEnd),
                    FilterStart = (ExceptionHandlerType)eh.HandlerType == ExceptionHandlerType.Filter
                        ? instructions[eh.FilterStart] : null,
                    HandlerStart = instructions[eh.HandlerStart], HandlerEnd = End(eh.HandlerEnd)
                });
            }
            NeoPatchBody.Bodies.Add(method, new NeoPatchBody { Info = info });
        }
    }
}
#endif
