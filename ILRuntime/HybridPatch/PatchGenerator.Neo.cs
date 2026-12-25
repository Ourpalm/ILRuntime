#if ENABLE_NEO_MODE
using System;
using System.Collections.Generic;
using System.Linq;
using ILRuntime.Mono.Cecil;
using ILRuntime.Mono.Cecil.Cil;
using ILRuntime.Runtime.Intepreter.OpCodes;
using ILRuntime.Runtime.Intepreter.RegisterVM;

namespace ILRuntime.Hybrid
{
    public partial class PatchGenerator
    {
        void BuildNeoMethods(List<TypePatchInfo> owners, HashSet<MemberReference> internalRefs,
            Dictionary<FieldDefinition, int> fieldIndices)
        {
            var types = new List<TypeReferencePatchInfo>();
            var methods = new List<MethodReferencePatchInfo>();
            var fields = new List<FieldReferencePatchInfo>();
            var strings = new List<string>();
            var tables = new List<int[]>();
            int TypeIndex(TypeReference type)
            {
                types.Add(TypeReferencePatchInfo.Create(type, internalRefs));
                return types.Count - 1;
            }
            foreach (var owner in owners)
            for (int m = 0; m < owner.Methods.Length; m++)
            {
                ref var info = ref owner.Methods[m];
                var definition = info.Definition;
                var body = definition.Body;
                var instructions = body.Instructions;
                var indices = instructions.Select((ins, index) => (ins, index)).ToDictionary(x => x.ins, x => x.index);
                int Address(Instruction ins) => ins == null ? instructions.Count : indices[ins];
                info.IsRegisterVM = true;
                info.CodeBodyRegister = new OpCodeR[instructions.Count];
                info.Relocations = new NeoPatchOperand[instructions.Count];
                for (int i = 0; i < instructions.Count; i++)
                {
                    var ins = instructions[i];
                    ref var op = ref info.CodeBodyRegister[i];
                    ref var fix = ref info.Relocations[i];
                    fix.Source = ins.OpCode.Code;
                    op.Code = (OpCodeREnum)fix.Source;
                    switch (ins.Operand)
                    {
                        case MethodReference target:
                            if (!owner.IsNew && definition.IsConstructor && fix.Source == Code.Call &&
                                target.Name == ".ctor" && (target.DeclaringType.GetElementType().FullName == owner.Definition.FullName ||
                                target.DeclaringType.FullName == owner.Definition.BaseType?.FullName))
                            {
                                fix.Kind = NeoRelocation.Constructor;
                                fix.Index = target.Parameters.Count + 1;
                                break;
                            }
                            fix.Kind = NeoRelocation.Method;
                            fix.Index = methods.Count;
                            methods.Add(MethodReferencePatchInfo.Create(target, internalRefs));
                            break;
                        case FieldReference field:
                            fix.Kind = NeoRelocation.Field;
                            fix.Index = fields.Count;
                            if (field.DeclaringType.Name.Contains("<PrivateImplementationDetails>"))
                            {
                                var bytes = TypeReferencePatchInfo.Create(byteArrayType, internalRefs);
                                privateImplementationFields[field.Name] = new FieldPatchInfo { Name = field.Name,
                                    FieldType = bytes, IsStatic = true, InitialValues = field.Resolve().InitialValue };
                                fields.Add(new FieldReferencePatchInfo { Name = field.Name, FieldType = bytes,
                                    IsStatic = true, IsInternal = true, DeclaringType = new TypeReferencePatchInfo {
                                        Name = privateImplementationType.Namespace + "." + privateImplementationType.Name,
                                        IsInternal = true } });
                            }
                            else fields.Add(FieldReferencePatchInfo.Create(field, internalRefs, fieldIndices));
                            break;
                        case TypeReference type:
                            fix.Kind = NeoRelocation.Type;
                            fix.Index = TypeIndex(type);
                            break;
                        case string value:
                            fix.Kind = NeoRelocation.String;
                            fix.Index = strings.Count;
                            strings.Add(value);
                            break;
                        case Instruction branch:
                            fix.Kind = NeoRelocation.Branch;
                            fix.Index = Address(branch);
                            break;
                        case Instruction[] targets:
                            fix.Kind = NeoRelocation.Switch;
                            fix.Index = tables.Count;
                            tables.Add(targets.Select(Address).ToArray());
                            break;
                        default:
                            fix.Kind = NeoRelocation.Registers;
                            op = JITCompiler.CompilePatchOp(definition, ins, ref fix);
                            break;
                    }
                }
                info.ExceptionHandlers = body.ExceptionHandlers.Select(e => new ExceptionHandlerPatchInfo {
                    HandlerType = (byte)e.HandlerType, CatchTypeIndex = e.CatchType == null ? -1 : TypeIndex(e.CatchType),
                    TryStart = Address(e.TryStart), TryEnd = Address(e.TryEnd),
                    FilterStart = e.FilterStart == null ? -1 : Address(e.FilterStart),
                    HandlerStart = Address(e.HandlerStart), HandlerEnd = Address(e.HandlerEnd)
                }).ToArray();
            }
            patchInfo.TypeReferences = types.ToArray();
            patchInfo.MethodReferences = methods.ToArray();
            patchInfo.FieldReferences = fields.ToArray();
            patchInfo.StringReferences = strings.ToArray();
            patchInfo.JumpTables = tables.ToArray();
        }
    }
}
#endif
