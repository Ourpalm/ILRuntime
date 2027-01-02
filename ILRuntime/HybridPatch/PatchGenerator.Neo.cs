#if !ILRUNTIME_HARDENED || !ILRUNTIME_PRECOMPILED_ONLY
using ILRuntime.Metadata;
#if ENABLE_NEO_MODE
using System.Collections.Generic;
using ILRuntime.Mono.Cecil;

namespace ILRuntime.Hybrid
{
    internal partial class PatchGenerator
    {
        void BuildNeoMethods(List<TypeMetadata> owners, HashSet<MemberReference> internalRefs,
            Dictionary<FieldDefinition, int> fieldIndices)
        {
            using var methods = new ReferenceTable<MethodReferenceMetadata>(false, (w, x) => x.WriteToStream(w));
            AssemblyCompiler.BuildMethods(patchInfo, owners, internalRefs, fieldIndices, field =>
            {
                var bytes = TypeReferenceMetadata.Create(byteArrayType, internalRefs);
                privateImplementationFields[field.Name] = new FieldMetadata { Name = field.Name,
                    FieldType = bytes, IsStatic = true, InitialValues = field.Resolve().InitialValue };
                return new FieldReferenceMetadata { Name = field.Name, FieldType = bytes,
                    IsStatic = true, IsInternal = true, DeclaringType = new TypeReferenceMetadata {
                        Name = privateImplementationType.Namespace + "." + privateImplementationType.Name,
                        IsInternal = true } };
            }, methods);
            patchInfo.MethodReferences = methods.ToArray();
        }
    }
}
#endif
#endif
