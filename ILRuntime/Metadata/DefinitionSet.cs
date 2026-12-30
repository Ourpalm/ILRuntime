using System.Collections.Generic;
using System.IO;
using ILRuntime.Mono.Cecil;

namespace ILRuntime.Metadata
{
    // One-based IDs in declaration order, independently numbered per member kind.
    internal sealed class DefinitionSet : HashSet<MemberReference>
    {
        readonly Dictionary<MemberReference,int> ids = new Dictionary<MemberReference,int>();
        int types, methods, fields;
        internal new void Add(MemberReference member)
        {
            base.Add(member);
            ids.Add(member, member switch {
                TypeDefinition _ => ++types, MethodDefinition _ => ++methods, FieldDefinition _ => ++fields,
                _ => throw new InvalidDataException()
            });
        }

        internal int Id(MemberReference member) => ids.TryGetValue(member,out int id) ? id : 0;

        // Restore the public reference views only after the definition table is available.
        internal static void Link(PrecompiledAssembly assembly)
        {
            var types = new List<TypeReferencePatchInfo>();
            var methods = new List<(TypeReferencePatchInfo owner, MethodPatchInfo info)>();
            var fields = new List<(TypeReferencePatchInfo owner, FieldPatchInfo info)>();
            foreach (var t in assembly.Types)
            {
                var owner = new TypeReferencePatchInfo {
                    DefinitionId = types.Count + 1, AssemblyIdentity = assembly.Name, IsInternal = true,
                    Name = t.Namespace.Length == 0 ? t.Name : t.Namespace + "." + t.Name,
                    Arity = t.IsGenericDefinition ? t.GenericParameters.Length : 0,
                    ValueType = t.BaseType?.Name == "System.ValueType" || t.BaseType?.Name == "System.Enum"
                };
                types.Add(owner);
                foreach (var m in t.Methods) methods.Add((owner,m));
                foreach (var f in t.Fields) fields.Add((owner,f));
            }
            for (int i=0; i<assembly.TypeReferences.Length; i++)
            {
                int id = assembly.TypeReferences[i].DefinitionId;
                if (id != 0) assembly.TypeReferences[i] = At(types,id);
            }
            foreach (var m in assembly.MethodReferences)
            {
                if (m.DefinitionId == 0) continue;
                var (owner,info) = At(methods,m.DefinitionId);
                m.IsInternal = true;
                m.DeclaringType = owner;
                m.Name = info.Name;
                m.IsStatic = info.IsStatic;
                m.GenericArity = info.GenericParameters.Length;
                m.ReturnType = info.ReturnType;
                m.Parameters = info.Parameters;
            }
            for (int i=0; i<assembly.FieldReferences.Length; i++)
            {
                ref var f = ref assembly.FieldReferences[i];
                if (f.DefinitionId == 0) continue;
                var (owner,info) = At(fields,f.DefinitionId);
                f.IsInternal = true;
                f.DeclaringType = owner;
                f.FieldIndex = f.DefinitionId;
                f.Name = info.Name;
                f.IsStatic = info.IsStatic;
                f.FieldType = info.FieldType;
            }
        }

        static T At<T>(List<T> items, int id)
        {
            if (id <= 0 || id > items.Count) throw new InvalidDataException();
            return items[id-1];
        }
    }
}
