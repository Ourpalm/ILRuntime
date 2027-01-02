using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ILRuntime.Mono.Cecil;
using ILRuntime.Mono.Cecil.Cil;

namespace ILRuntime.Metadata
{
    // Allocate owners before resolving any signatures. A signature can reference a
    // later definition or a generic parameter on the method currently being built.
    internal sealed class ModuleBuilder
    {
        readonly ModuleDefinition module;
        readonly Dictionary<string, TypeDefinition> local = new Dictionary<string, TypeDefinition>();
        readonly Dictionary<(string,string), TypeReference> external = new Dictionary<(string,string), TypeReference>();
        readonly List<MethodDefinition> methods = new List<MethodDefinition>();
        readonly List<FieldDefinition> fields = new List<FieldDefinition>();
        BinaryReader reader;
        readonly PrecompiledAssembly assembly;
        internal PrecompiledAssembly Assembly => assembly;
        internal readonly TypeDefinition[] Types;

        internal ModuleBuilder(PrecompiledAssembly assembly, BinaryReader reader, IAssemblyResolver resolver)
        {
            this.assembly = assembly;
            this.reader = reader;
            module = ModuleDefinition.CreateModule(reader.ReadString(), new ModuleParameters {
                Kind = ModuleKind.Dll, AssemblyResolver = resolver
            });
            var identity = AssemblyNameReference.Parse(assembly.Name);
            module.Assembly.Name = new AssemblyNameDefinition(identity.Name, identity.Version) {
                Culture = identity.Culture, PublicKeyToken = identity.PublicKeyToken
            };
            module.Mvid = new Guid(reader.ReadBytes(16));
            for (int n = Count(); n > 0; n--)
                module.AssemblyReferences.Add(AssemblyNameReference.Parse(reader.ReadString()));
            Types = new TypeDefinition[assembly.Types.Length];
            for (int i = 0; i < Types.Length; i++)
            {
                var info = assembly.Types[i];
                string key = info.Namespace.Length == 0 ? info.Name : info.Namespace + "." + info.Name;
                int split = key.LastIndexOf('+');
                var t = new TypeDefinition(split < 0 ? info.Namespace : "", split < 0 ? info.Name : key.Substring(split+1), info.Attributes);
                if (split >= 0) local[key.Substring(0,split)].NestedTypes.Add(t);
                else if (key == "<Module>") module.Types[0] = t;
                else module.Types.Add(t);
                t.MetadataToken = new MetadataToken(TokenType.TypeDef, i + (assembly.Types[0].Name == "<Module>" ? 1 : 2));
                local.Add(key, t);
                Types[i] = t;
                if (info.IsGenericDefinition)
                    foreach (var name in info.GenericParameters) t.GenericParameters.Add(new GenericParameter(name, t));
                foreach (var m in info.Methods)
                {
                    var method = new MethodDefinition(m.Name, m.Attributes, module.TypeSystem.Void) {
                        MetadataToken = new MetadataToken(TokenType.Method, methods.Count + 1)
                    };
                    t.Methods.Add(method);
                    methods.Add(method);
                    foreach (var g in m.GenericParameters) method.GenericParameters.Add(new GenericParameter(g.Name, method));
                }
            }
        }

        internal ModuleDefinition Build()
        {
            Attributes(module.Assembly);
            Attributes(module);
            int fieldId = 0;
            for (int i = 0; i < Types.Length; i++)
            {
                var t = Types[i];
                var info = assembly.Types[i];
                if (info.BaseType != null) t.BaseType = Type(info.BaseType, t);
                t.PackingSize = checked((short)reader.ReadOptionalIndex());
                t.ClassSize = reader.ReadOptionalIndex();
                Attributes(t);
                Generics(t, null);
                foreach (var signature in info.Interfaces)
                {
                    var item = new InterfaceImplementation(Type(signature, t));
                    t.Interfaces.Add(item);
                    Attributes(item);
                }
                foreach (var f in info.Fields)
                {
                    var field = new FieldDefinition(f.Name, f.Attributes, Type(f.FieldType,t)) {
                        MetadataToken = new MetadataToken(TokenType.Field, ++fieldId)
                    };
                    t.Fields.Add(field);
                    fields.Add(field);
                    if (f.InitialValues != null) field.InitialValue = f.InitialValues;
                    int offset = reader.ReadOptionalIndex();
                    if (offset >= 0) field.Offset = offset;
                    Constant(field);
                    Attributes(field);
                }
                for (int j = 0; j < info.Methods.Length; j++)
                    Populate(t.Methods[j], info.Methods[j]);
                for (int n = Count(); n > 0; n--)
                {
                    var p = new PropertyDefinition(reader.ReadString(), (PropertyAttributes)reader.ReadUInt16(), Signature(t));
                    t.Properties.Add(p);
                    p.GetMethod = Accessor(t, MethodSemanticsAttributes.Getter);
                    p.SetMethod = Accessor(t, MethodSemanticsAttributes.Setter);
                    Constant(p);
                    Attributes(p);
                }
                for (int n = Count(); n > 0; n--)
                {
                    var e = new EventDefinition(reader.ReadString(), (EventAttributes)reader.ReadUInt16(), Signature(t));
                    t.Events.Add(e);
                    e.AddMethod = Accessor(t, MethodSemanticsAttributes.AddOn);
                    e.RemoveMethod = Accessor(t, MethodSemanticsAttributes.RemoveOn);
                    e.InvokeMethod = Accessor(t, MethodSemanticsAttributes.Fire);
                    Attributes(e);
                }
            }
            if (reader.BaseStream.Position != reader.BaseStream.Length) throw new InvalidDataException();
            reader = null;
            if (assembly.DebugSymbols != null) assembly.DebugSymbols.Definitions = methods;
            return module;
        }

        MethodDefinition Accessor(TypeDefinition owner, MethodSemanticsAttributes semantics)
        {
            int index = reader.ReadOptionalIndex();
            if (index == -1) return null;
            var method = methods[index];
            if (method.DeclaringType != owner) throw new InvalidDataException();
            method.SemanticsAttributes = semantics;
            return method;
        }

        void Populate(MethodDefinition m, MethodMetadata info)
        {
            var t = m.DeclaringType;
            byte flags = reader.ReadByte();
            m.ExplicitThis = (flags & 1) != 0;
            bool init = (flags & 2) != 0;
            m.ImplAttributes = (flags & 64) != 0 ? (MethodImplAttributes)reader.ReadUInt16() : 0;
            m.CallingConvention = (flags & 128) != 0 ? (MethodCallingConvention)reader.ReadByte() : 0;
            m.ReturnType = Type(info.ReturnType, t, m);
            if ((flags & 4) != 0) Attributes(m);
            Generics(t, m);
            if ((flags & 32) != 0) m.MethodReturnType.Attributes = (ParameterAttributes)reader.ReadUInt16();
            if ((flags & 16) != 0) m.MethodReturnType.Constant = Value();
            if ((flags & 8) != 0) Attributes(m.MethodReturnType);
            foreach (var sig in info.Parameters)
            {
                var p = new ParameterDefinition(reader.ReadString(), (ParameterAttributes)reader.ReadUInt16(), Type(sig,t,m));
                m.Parameters.Add(p);
                Constant(p);
                Attributes(p);
            }
            foreach (int index in info.Overrides) m.Overrides.Add(Method(assembly.MethodReferences[index], t, m));
            if (!m.HasBody || info.LocalVariables == null) return;
            m.Body.InitLocals = init;
            foreach (var sig in info.LocalVariables) m.Body.Variables.Add(new VariableDefinition(Type(sig,t,m)));
        }

        void Generics(TypeDefinition t, MethodDefinition m)
        {
            foreach (var p in (m == null ? t.GenericParameters : m.GenericParameters))
            {
                p.Attributes = (GenericParameterAttributes)reader.ReadUInt16();
                Attributes(p);
                for (int n = Count(); n > 0; n--)
                {
                    var c = new GenericParameterConstraint(Signature(t,m));
                    p.Constraints.Add(c);
                    Attributes(c);
                }
            }
        }

        internal TypeReference Type(TypeReferenceMetadata s, TypeReference owner, MethodReference method = null)
        {
            if (s.DefinitionId != 0 && s.Wrapper == 0) return Types[s.DefinitionId - 1];
            TypeReference result;
            if (s.IsGenericParameter)
            {
                IGenericParameterProvider context = s.MethodParameter ? (IGenericParameterProvider)method : owner;
                if (context == null || (uint)s.GenericPosition >= context.GenericParameters.Count)
                    throw new InvalidDataException($"Generic parameter {s.Name} ({s.MethodParameter}, {s.GenericPosition}) on {owner} in {method}");
                result = context.GenericParameters[s.GenericPosition];
            }
            else if (s.ElementType != null)
            {
                var element = Type(s.ElementType,owner,method);
                if (s.IsGenericInstance)
                {
                    var instance = new GenericInstanceType(element);
                    foreach (var arg in s.GenericArguments) instance.GenericArguments.Add(Type(arg.Value,owner,method));
                    result = instance;
                }
                else if (s.IsArray) result = new ArrayType(element,s.ArrayRank);
                else if (s.IsPointer) result = new PointerType(element);
                else if (s.IsByReference) result = new ByReferenceType(element);
                else throw new InvalidDataException();
            }
            else if (s.AssemblyIdentity == assembly.Name) result = local[s.Name];
            else result = External(s);
            switch (s.Wrapper)
            {
                case 0: return result;
                case 1: return new RequiredModifierType(Type(s.Modifier,owner,method),result);
                case 2: return new OptionalModifierType(Type(s.Modifier,owner,method),result);
                case 3: return new PinnedType(result);
                case 4: return new SentinelType(result);
                default: throw new InvalidDataException();
            }
        }

        TypeReference External(TypeReferenceMetadata s)
        {
            var key = (s.AssemblyIdentity,s.Name);
            if (external.TryGetValue(key,out var found)) return found;
            var scope = module.AssemblyReferences.Single(a => a.FullName == s.AssemblyIdentity);
            var parts = s.Name.Split('+');
            int dot = parts[0].LastIndexOf('.');
            string ns = dot < 0 ? "" : parts[0].Substring(0,dot);
            var name = parts[0].Substring(dot+1);
            var ts = module.TypeSystem;
            TypeReference type = s.Name switch {
                "System.Void" => ts.Void, "System.Object" => ts.Object, "System.String" => ts.String,
                "System.Int32" => ts.Int32, "System.UInt32" => ts.UInt32, "System.Int16" => ts.Int16,
                "System.UInt16" => ts.UInt16, "System.Boolean" => ts.Boolean, "System.Char" => ts.Char,
                "System.Byte" => ts.Byte, "System.SByte" => ts.SByte, "System.Single" => ts.Single,
                "System.Double" => ts.Double, "System.Int64" => ts.Int64, "System.UInt64" => ts.UInt64,
                "System.IntPtr" => ts.IntPtr, "System.UIntPtr" => ts.UIntPtr, "System.TypedReference" => ts.TypedReference,
                _ => new TypeReference(ns,name,module,scope,parts.Length == 1 && s.ValueType)
            };
            for (int i=1; i<parts.Length; i++)
                type = new TypeReference("",parts[i],module,scope,i == parts.Length-1 && s.ValueType) { DeclaringType = type };
            for (int i=0; i<s.Arity; i++) type.GenericParameters.Add(new GenericParameter(type));
            external.Add(key,type);
            return type;
        }

#if ENABLE_NEO_MODE
        // EnsureBound holds the builder lock. The runtime caches synthesized array
        // and async methods by Cecil token, so a fixed file slot needs one token.
        MethodReference[] closedMethods;

        internal MethodReference MethodAt(int index, MethodDefinition caller)
        {
            closedMethods ??= new MethodReference[assembly.MethodReferences.Length];
            if (closedMethods[index] != null) return closedMethods[index];
            var reference = Method(assembly.MethodReferences[index], caller.DeclaringType, caller);
            if (!DependsOnInstance(reference)) closedMethods[index] = reference;
            return reference;
        }

        // A closed generic method's formal signature may still mention !!0.
        // Only the owner and actual arguments depend on the calling instance.
        internal static bool DependsOnInstance(MethodReference reference)
        {
            if (reference.DeclaringType.ContainsGenericParameter) return true;
            if (reference is GenericInstanceMethod instance)
                foreach (var argument in instance.GenericArguments)
                    if (argument.ContainsGenericParameter) return true;
            return false;
        }
#endif

        internal MethodReference Method(MethodReferenceMetadata s, TypeReference owner, MethodReference caller)
        {
            if (s.DefinitionId != 0) return methods[s.DefinitionId - 1];
            if (s.IsGenericInstance)
            {
                var instance = new GenericInstanceMethod(Method(s.GenericDefinition,owner,caller));
                foreach (var arg in s.GenericArguments) instance.GenericArguments.Add(Type(arg.Value,owner,caller));
                return instance;
            }
            var declaring = Type(s.DeclaringType,owner,caller);
            var target = new MethodReference(s.Name,module.TypeSystem.Void,declaring) { HasThis = !s.IsStatic };
            for (int i=0; i<s.GenericArity; i++) target.GenericParameters.Add(new GenericParameter(target));
            if (s.GenericArity > 0) target.CallingConvention = MethodCallingConvention.Generic;
            // Array pseudo-methods (Get/Set/Address) refer to the caller's generic slots.
            var context = declaring.IsArray ? owner : declaring.GetElementType();
            var methodContext = declaring.IsArray ? caller : target;
            target.ReturnType = Type(s.ReturnType,context,methodContext);
            foreach (var p in s.Parameters) target.Parameters.Add(new ParameterDefinition(Type(p,context,methodContext)));
            return target;
        }

        internal FieldReference Field(FieldReferenceMetadata s, MethodDefinition caller)
        {
            if (s.DefinitionId != 0) return fields[s.DefinitionId - 1];
            var declaring = Type(s.DeclaringType,caller.DeclaringType,caller);
            return new FieldReference(s.Name,Type(s.FieldType,declaring.GetElementType()),declaring);
        }

        int Count() => PrecompiledAssembly.Count(reader);
        TypeReference Signature(TypeReference t = null, MethodReference m = null) => Type(TypeReferenceMetadata.FromStream(reader),t,m);

        void Attributes(ICustomAttributeProvider owner)
        {
            for (int n = Count(); n > 0; n--)
            {
                var a = new CustomAttribute(Method(MethodReferenceMetadata.FromStream(reader),null,null));
                owner.CustomAttributes.Add(a);
                for (int j=Count(); j>0; j--) a.ConstructorArguments.Add(Argument());
                for (int j=Count(); j>0; j--) a.Fields.Add(new CustomAttributeNamedArgument(reader.ReadString(),Argument()));
                for (int j=Count(); j>0; j--) a.Properties.Add(new CustomAttributeNamedArgument(reader.ReadString(),Argument()));
            }
        }

        CustomAttributeArgument Argument() => new CustomAttributeArgument(Signature(),Value());
        void Constant(IConstantProvider item)
        {
            if (reader.ReadBoolean()) item.Constant = Value();
        }

        object Value()
        {
            byte kind = reader.ReadByte();
            if (kind == 32) return Signature();
            if (kind == 33) return Argument();
            if (kind == 34)
            {
                var items = new CustomAttributeArgument[Count()];
                for (int i=0; i<items.Length; i++) items[i] = Argument();
                return items;
            }
            return (TypeCode)kind switch {
                TypeCode.Empty => null, TypeCode.Boolean => reader.ReadBoolean(), TypeCode.Char => (char)reader.ReadUInt16(),
                TypeCode.Byte => reader.ReadByte(), TypeCode.SByte => reader.ReadSByte(), TypeCode.Int16 => reader.ReadInt16(),
                TypeCode.UInt16 => reader.ReadUInt16(), TypeCode.Int32 => reader.ReadInt32(), TypeCode.UInt32 => reader.ReadUInt32(),
                TypeCode.Int64 => reader.ReadInt64(), TypeCode.UInt64 => reader.ReadUInt64(), TypeCode.Single => reader.ReadSingle(),
                TypeCode.Double => reader.ReadDouble(), TypeCode.String => reader.ReadString(), _ => throw new InvalidDataException()
            };
        }
    }
}
