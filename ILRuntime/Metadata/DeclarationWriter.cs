#if !ILRUNTIME_HARDENED || !ILRUNTIME_PRECOMPILED_ONLY
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ILRuntime.Mono.Cecil;

namespace ILRuntime.Metadata
{
    // Only facts not already carried by the shared type, field and method tables.
    internal sealed class DeclarationWriter
    {
        readonly BinaryWriter writer;
        readonly HashSet<MemberReference> members;
        readonly Dictionary<MethodDefinition,int> methods;

        DeclarationWriter(BinaryWriter writer, TypeDefinition[] types, HashSet<MemberReference> members)
        {
            this.writer = writer;
            this.members = members;
            methods = types.SelectMany(t => t.Methods).Select((m,i) => (m,i)).ToDictionary(p => p.m, p => p.i);
        }

        internal static byte[] Encode(ModuleDefinition module, TypeDefinition[] types, HashSet<MemberReference> members)
        {
            using var stream = new MemoryStream();
            using var w = new PooledMetadataWriter(stream, null);
            var encoder = new DeclarationWriter(w, types, members);
            w.Write(module.Name);
            w.Write(module.Mvid.ToByteArray());
            w.WriteNumber(module.AssemblyReferences.Count);
            foreach (var reference in module.AssemblyReferences) w.Write(reference.FullName);
            encoder.Attributes(module.Assembly);
            encoder.Attributes(module);
            foreach (var t in types) encoder.Type(t);
            return stream.ToArray();
        }

        void Signature(TypeReference type) => TypeReferenceMetadata.CreateRuntimeSignature(type).WriteToStream(writer);
        void Accessor(MethodDefinition method) => writer.WriteOptionalIndex(method == null ? -1 : methods[method]);

        void Type(TypeDefinition t)
        {
            writer.WriteOptionalIndex(t.PackingSize);
            writer.WriteOptionalIndex(t.ClassSize);
            Attributes(t);
            Generics(t);
            foreach (var item in t.Interfaces) Attributes(item);
            foreach (var field in t.Fields)
            {
                writer.WriteOptionalIndex(field.Offset);
                Constant(field);
                Attributes(field);
            }
            foreach (var m in t.Methods)
            {
                if (m.IsPInvokeImpl) throw new NotSupportedException(m.FullName);
                var result = m.MethodReturnType;
                writer.Write((byte)((m.ExplicitThis ? 1 : 0) | (m.HasBody && m.Body.InitLocals ? 2 : 0) |
                    (m.HasCustomAttributes ? 4 : 0) | (result.HasCustomAttributes ? 8 : 0) |
                    (result.HasConstant ? 16 : 0) | (result.Attributes != 0 ? 32 : 0) |
                    (m.ImplAttributes != 0 ? 64 : 0) | (m.CallingConvention != 0 ? 128 : 0)));
                if (m.ImplAttributes != 0) writer.Write((ushort)m.ImplAttributes);
                if (m.CallingConvention != 0) writer.Write((byte)m.CallingConvention);
                if (m.HasCustomAttributes) Attributes(m);
                Generics(m);
                if (result.Attributes != 0) writer.Write((ushort)result.Attributes);
                if (result.HasConstant) Value(result.Constant);
                if (result.HasCustomAttributes) Attributes(result);
                foreach (var p in m.Parameters)
                {
                    writer.Write(p.Name);
                    writer.Write((ushort)p.Attributes);
                    Constant(p);
                    Attributes(p);
                }
            }
            writer.WriteNumber(t.Properties.Count);
            foreach (var p in t.Properties)
            {
                writer.Write(p.Name);
                writer.Write((ushort)p.Attributes);
                Signature(p.PropertyType);
                Accessor(p.GetMethod);
                Accessor(p.SetMethod);
                Constant(p);
                Attributes(p);
            }
            writer.WriteNumber(t.Events.Count);
            foreach (var e in t.Events)
            {
                writer.Write(e.Name);
                writer.Write((ushort)e.Attributes);
                Signature(e.EventType);
                Accessor(e.AddMethod);
                Accessor(e.RemoveMethod);
                Accessor(e.InvokeMethod);
                Attributes(e);
            }
        }

        void Generics(IGenericParameterProvider owner)
        {
            foreach (var p in owner.GenericParameters)
            {
                writer.Write((ushort)p.Attributes);
                Attributes(p);
                writer.WriteNumber(p.Constraints.Count);
                foreach (var c in p.Constraints)
                {
                    Signature(c.ConstraintType);
                    Attributes(c);
                }
            }
        }

        void Attributes(ICustomAttributeProvider owner)
        {
            writer.WriteNumber(owner.CustomAttributes.Count);
            foreach (var a in owner.CustomAttributes)
            {
                MethodReferenceMetadata.Create(a.Constructor, members).WriteToStream(writer);
                writer.WriteNumber(a.ConstructorArguments.Count);
                foreach (var arg in a.ConstructorArguments) Argument(arg);
                writer.WriteNumber(a.Fields.Count);
                foreach (var f in a.Fields) { writer.Write(f.Name); Argument(f.Argument); }
                writer.WriteNumber(a.Properties.Count);
                foreach (var p in a.Properties) { writer.Write(p.Name); Argument(p.Argument); }
            }
        }

        void Argument(CustomAttributeArgument arg) { Signature(arg.Type); Value(arg.Value); }
        void Constant(IConstantProvider item)
        {
            writer.Write(item.HasConstant);
            if (item.HasConstant) Value(item.Constant);
        }

        void Value(object value)
        {
            switch (value)
            {
                case TypeReference t: writer.Write((byte)32); Signature(t); return;
                case CustomAttributeArgument a: writer.Write((byte)33); Argument(a); return;
                case CustomAttributeArgument[] items:
                    writer.Write((byte)34);
                    writer.WriteNumber(items.Length);
                    foreach (var item in items) Argument(item);
                    return;
            }
            writer.Write((byte)System.Type.GetTypeCode(value?.GetType()));
            switch (value)
            {
                case null: break;
                case bool v: writer.Write(v); break;
                case char v: writer.Write((ushort)v); break;
                case byte v: writer.Write(v); break;
                case sbyte v: writer.Write(v); break;
                case short v: writer.Write(v); break;
                case ushort v: writer.Write(v); break;
                case int v: writer.Write(v); break;
                case uint v: writer.Write(v); break;
                case long v: writer.Write(v); break;
                case ulong v: writer.Write(v); break;
                case float v: writer.Write(v); break;
                case double v: writer.Write(v); break;
                case string v: writer.Write(v); break;
                default: throw new NotSupportedException(value.GetType().FullName);
            }
        }
    }
}
#endif
