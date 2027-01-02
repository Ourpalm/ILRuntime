#if ENABLE_NEO_MODE
using ILRuntime.Metadata;
using System;
using System.IO;
using System.Linq;
using ILRuntime.Mono.Cecil;
using ILRuntime.Runtime.Intepreter.OpCodes;
using Domain = ILRuntime.Runtime.Enviorment.AppDomain;

namespace ILRuntime.Hybrid
{
    public partial class AssemblyPatch
    {
        MethodBodyData BindNeoBody(TypeDefinition owner, MethodMetadata info, MethodDefinition method, Domain domain)
        {
            var bindings = new object[info.Relocations.Length];
            var constraints = new TypeReference[bindings.Length];
            for (int i = 0; i < bindings.Length; i++)
            {
                var fix = info.Relocations[i];
                int index = fix.Index;
                var code = info.CodeBodyRegister[i].Code;
                switch (fix.Kind)
                {
                    case RelocationKind.Registers: break;
                    case RelocationKind.Local: bindings[i] = method.Body.Variables[index].VariableType; break;
                    case RelocationKind.Catch: bindings[i] = info.ExceptionHandlers[index]; break;
                    case RelocationKind.Switch: bindings[i] = patchInfo.JumpTables[index]; break;
                    case RelocationKind.String: break; // Already indexed in the patch module.
                    case RelocationKind.Type: bindings[i] = ResolveType(patchInfo.TypeReferences[index], domain, owner); break;
                    case RelocationKind.Method:
                        if (code == OpCodeREnum.Callvirt && info.CodeBodyRegister[i].Operand4 != 0)
                            constraints[i] = ResolveType(patchInfo.TypeReferences[info.CodeBodyRegister[i].Operand4 - 1], domain, owner);
                        bindings[i] = ResolveMethod(patchInfo.MethodReferences[index], domain, owner);
                        break;
                    case RelocationKind.Field:
                        var field = patchInfo.FieldReferences[index];
                        var declaring = ResolveType(field.DeclaringType, domain, owner, field.IsInternal);
                        if (field.FieldIndex != 0 && (code == OpCodeREnum.Ldfld || code == OpCodeREnum.Stfld ||
                            code == OpCodeREnum.Ldsfld || code == OpCodeREnum.Stsfld) &&
                            (field.IsStatic || !declaring.IsValueType) && field.DeclaringType.IsInternal)
                        {
                            bool load = code == OpCodeREnum.Ldfld || code == OpCodeREnum.Ldsfld;
                            var name = AssemblyInjector.NeoAccessorName(load, field.FieldIndex);
                            var clr = domain.GetType(declaring.GetElementType(), null, null).TypeForCLR;
                            bindings[i] = GetCLRMethodReferences(clr, name).Single();
                        }
                        else bindings[i] = new FieldReference(field.Name, ResolveType(field.FieldType, domain, declaring), declaring);
                        break;
                    default:
#if DEBUG
                        throw new InvalidDataException($"Invalid relocation {fix.Kind}");
#else
                        throw new InvalidDataException();
#endif
                }
            }
            return new MethodBodyData {
                Info = info, Bindings = bindings, Constraints = constraints,
                CatchTypes = info.ExceptionHandlers.Select(e => e.CatchTypeIndex == -1 ? null :
                    ResolveType(patchInfo.TypeReferences[e.CatchTypeIndex], domain, owner)).ToArray()
            };
        }
    }
}
#endif
