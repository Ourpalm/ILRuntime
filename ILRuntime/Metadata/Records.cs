#if ILRUNTIME_HARDENED
using RegisterCode = System.Int32;
#else
using RegisterCode = ILRuntime.Runtime.Intepreter.OpCodes.OpCodeREnum;
#endif
using ILRuntime.CLR.Method;
using ILRuntime.CLR.TypeSystem;
using ILRuntime.Mono.Cecil;
using ILRuntime.Runtime;
using ILRuntime.Runtime.Intepreter.OpCodes;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace ILRuntime.Metadata
{
    internal class TypeMetadata
    {
        internal TypeDefinition Definition { get; set; }

        public string Name { get; internal set; }
        public string Namespace { get; internal set; }

        public int Index { get; internal set; }

        public bool IsNew { get; internal set; }
        public bool IsGenericDefinition { get; internal set; }

        public FieldMetadata[] Fields { get; internal set; }

        public MethodMetadata[] Methods { get; internal set; }

        public string[] GenericParameters { get; internal set; }

        public TypeReferenceMetadata BaseType { get; internal set; }
        public PrecompiledTypeLayout Layout { get; internal set; }
        public TypeAttributes Attributes { get; internal set; }
        public TypeReferenceMetadata[] Interfaces { get; internal set; }
        public bool RequiresVirtualBinding { get; internal set; }
        public (string Name, int Slot)[] InterfaceOffsets { get; internal set; }
        public int StaticPrimitiveBytes { get; internal set; }
        public int StaticReferenceCount { get; internal set; }

        // Complete assemblies carry declaration metadata after the shared definitions.
        internal void WriteMetadata(BinaryWriter writer)
        {
            writer.Write((uint)Attributes);
            writer.Write(RequiresVirtualBinding);
            writer.WriteNumber(Interfaces.Length);
            foreach (var item in Interfaces) item.WriteToStream(writer);
            foreach (var method in Methods)
            {
                writer.Write((ushort)method.Attributes);
                writer.WriteNumber(method.Overrides.Length);
                foreach (var index in method.Overrides) writer.WriteNumber(index);
            }
            foreach (var field in Fields) writer.Write((ushort)field.Attributes);
            if (Layout == null) return;
            writer.WriteNumber(StaticPrimitiveBytes);
            writer.WriteNumber(StaticReferenceCount);
            foreach (var field in Fields)
            {
                writer.WriteNumber(field.PrimitiveOffset);
                writer.WriteNumber(field.ReferenceOffset);
            }
            writer.WriteNumber(InterfaceOffsets.Length);
            foreach (var item in InterfaceOffsets)
            {
                writer.Write(item.Name);
                writer.WriteNumber(item.Slot);
            }
        }

        internal void ReadMetadata(BinaryReader reader)
        {
            Attributes = (TypeAttributes)reader.ReadUInt32();
            RequiresVirtualBinding = reader.ReadBoolean();
            Interfaces = new TypeReferenceMetadata[PrecompiledAssembly.Count(reader)];
            for (int i = 0; i < Interfaces.Length; i++) Interfaces[i] = TypeReferenceMetadata.FromStream(reader);
            for (int i = 0; i < Methods.Length; i++)
            {
                Methods[i].Attributes = (MethodAttributes)reader.ReadUInt16();
                var overrides = new int[PrecompiledAssembly.Count(reader)];
                for (int j = 0; j < overrides.Length; j++) overrides[j] = reader.ReadNumber();
                Methods[i].Overrides = overrides;
            }
            for (int i = 0; i < Fields.Length; i++) Fields[i].Attributes = (FieldAttributes)reader.ReadUInt16();
            if (Layout == null) return;
            StaticPrimitiveBytes = reader.ReadNumber();
            StaticReferenceCount = reader.ReadNumber();
            for (int i = 0; i < Fields.Length; i++)
            {
                Fields[i].PrimitiveOffset = reader.ReadNumber();
                Fields[i].ReferenceOffset = reader.ReadNumber();
            }
            InterfaceOffsets = new (string, int)[PrecompiledAssembly.Count(reader)];
            for (int i = 0; i < InterfaceOffsets.Length; i++)
                InterfaceOffsets[i] = (reader.ReadString(), reader.ReadNumber());
        }

        public TypeMetadata() { }

        public TypeMetadata(string ns, string name, FieldMetadata[] fields, MethodMetadata[] methods,
            PrecompiledTypeLayout layout)
        {
            Namespace = ns;
            Name = name;
            Fields = fields;
            Methods = methods;
            Layout = layout;
        }

        internal void WriteToStream(BinaryWriter bw, BinaryWriter bodies)
        {
            bw.Write(Name);
            bw.Write(Namespace);
            bw.Write((byte)((Layout != null ? 1 : 0) | (IsGenericDefinition ? 2 : 0) | (BaseType != null ? 4 : 0)));
            Layout?.Write(bw);
            bw.WriteNumber(Fields.Length);
            for (int i = 0; i < Fields.Length; i++)
            {
                Fields[i].WriteToStream(bw);
            }
            bw.WriteNumber(Methods.Length);
            for (int i = 0; i < Methods.Length; i++)
            {
                Methods[i].WriteToStream(bw, bodies);
            }
            if (IsGenericDefinition)
            {
                bw.WriteNumber(GenericParameters.Length);
                for (int i = 0; i < GenericParameters.Length; i++)
                {
                    bw.Write(GenericParameters[i]);
                }
            }
            if (BaseType != null)
            {
                BaseType.WriteToStream(bw);
            }
        }

        public static TypeMetadata FromStream(BinaryReader br, BinaryReader bodies)
        {
            TypeMetadata info = new TypeMetadata();
            info.Name = br.ReadString();
            info.Namespace = br.ReadString();
            int flags = br.ReadFlags(7);
            if ((flags & 1) != 0) info.Layout = PrecompiledTypeLayout.Read(br);
            info.IsGenericDefinition = (flags & 2) != 0;
            int cnt = PrecompiledAssembly.Count(br);
            info.Fields = new FieldMetadata[cnt];
            for (int i = 0; i < cnt; i++)
            {
                info.Fields[i] = FieldMetadata.FromStream(br);
            }
            cnt = PrecompiledAssembly.Count(br);
            info.Methods = new MethodMetadata[cnt];
            for (int i = 0; i < cnt; i++)
            {
                info.Methods[i] = MethodMetadata.FromStream(br, bodies);
            }
            if (info.IsGenericDefinition)
            {
                cnt = PrecompiledAssembly.Count(br);
                info.GenericParameters = new string[cnt];
                for(int  i = 0; i < cnt;i++)
                {
                    info.GenericParameters[i] = br.ReadString();
                }
            }
            if ((flags & 4) != 0)
            {
                info.BaseType = TypeReferenceMetadata.FromStream(br);
            }
            return info;
        }
    }
    internal struct FieldMetadata
    {
        internal FieldDefinition Definition { get; set; }
        public FieldAttributes Attributes { get; internal set; }
        public int PrimitiveOffset { get; internal set; }
        public int ReferenceOffset { get; internal set; }
        public string Name { get; internal set; }
        public bool IsStatic {  get; internal set; }
        public TypeReferenceMetadata FieldType { get; internal set; }

        public byte[] InitialValues { get; internal set; }

        public void WriteToStream(BinaryWriter bw)
        {
            bw.Write(Name);
            bw.Write((byte)((IsStatic ? 1 : 0) | (InitialValues?.Length > 0 ? 2 : 0)));
            FieldType.WriteToStream(bw);
            if (InitialValues?.Length > 0)
            {
                bw.WriteNumber(InitialValues.Length);
                bw.Write(InitialValues);
            }
        }

        public static FieldMetadata FromStream(BinaryReader br)
        {
            FieldMetadata info = new FieldMetadata();
            info.Name = br.ReadString();
            int flags = br.ReadFlags(3);
            info.IsStatic = (flags & 1) != 0;
            info.FieldType = TypeReferenceMetadata.FromStream(br);
            if ((flags & 2) != 0)
            {
                int count = PrecompiledAssembly.Count(br);
                if (count == 0) throw new InvalidDataException();
                info.InitialValues = br.ReadBytes(count);
            }
            return info;
        }
    }

    internal struct FieldReferenceMetadata
    {
        internal int DefinitionId;
        public TypeReferenceMetadata DeclaringType { get; internal set; }
        public TypeReferenceMetadata FieldType { get; internal set; }
        MetadataName name;
        public string Name { get => name.Value; internal set => name = new MetadataName(value); }
        public bool IsStatic { get; internal set; }
        public bool IsInternal { get; internal set; }
        public int FieldIndex { get; internal set; }

        public static FieldReferenceMetadata Create(FieldReference fr, HashSet<MemberReference> internalRefs, Dictionary<FieldDefinition, int> fieldIdxMapping)
        {
            FieldReferenceMetadata result = new FieldReferenceMetadata();
            if (fr is FieldDefinition && internalRefs is DefinitionSet defs) result.DefinitionId = defs.Id(fr);
            result.Name = fr.Name;
            result.IsStatic = fr.Resolve().IsStatic;
            result.DeclaringType = TypeReferenceMetadata.Create(fr.DeclaringType, internalRefs);
            result.FieldType = TypeReferenceMetadata.Create(fr.FieldType, internalRefs);
            result.IsInternal = internalRefs.Contains(fr) || internalRefs.Contains(fr.Resolve());
            if (fieldIdxMapping.TryGetValue(fr.Resolve(), out var index))
                result.FieldIndex = index;
            return result;
        }
        public void WriteToStream(BinaryWriter bw)
        {
            bw.Write(Name);
            bw.Write((byte)((IsStatic ? 1 : 0) | (IsInternal ? 2 : 0)));
            bw.WriteNumber(FieldIndex);
            FieldType.WriteToStream(bw);
            DeclaringType.WriteToStream(bw);
        }

        public static FieldReferenceMetadata FromStream(BinaryReader br)
        {
            FieldReferenceMetadata info = new FieldReferenceMetadata();
            info.name = MetadataName.Read(br);
            int flags = br.ReadFlags(3);
            info.IsStatic = (flags & 1) != 0;
            info.IsInternal = (flags & 2) != 0;
            info.FieldIndex = br.ReadNumber();
            info.FieldType = TypeReferenceMetadata.FromStream(br);
            info.DeclaringType = TypeReferenceMetadata.FromStream(br);
            return info;
        }
    }

    internal class MethodReferenceMetadata
    {
        internal int DefinitionId;
        public TypeReferenceMetadata ReturnType { get; internal set; }
        public int GenericArity { get; internal set; }
        MetadataName name;
        public string Name { get => name.Value; internal set => name = new MetadataName(value); }
        public TypeReferenceMetadata[] Parameters { get; internal set; }
        public MethodReferenceMetadata GenericDefinition { get; internal set; }
        public TypeReferenceMetadata DeclaringType { get; internal set; }

        public KeyValuePair<string, TypeReferenceMetadata>[] GenericArguments { get; internal set; }
        public bool IsGenericInstance { get; internal set; }
        public bool IsInternal { get; internal set; }

        public bool IsStatic { get; internal set; }

        public static MethodReferenceMetadata Create(IMethod method, ModuleDefinition module, HashSet<MemberReference> internalRefs)
        {
            if(method is ILMethod ilMethod)
            {
                return Create(ilMethod.MethodReference, internalRefs);
            }
            else
            {
                CLRMethod clr = (CLRMethod)method;
                if (clr.DeclearingType.IsGenericInstance)
                {
                    var dtr = clr.DeclearingType.ToTypeReference(module);
                    var returnType = clr.IsConstructor ? module.TypeSystem.Void : clr.ReturnType.ToTypeReference(module);
                    var mr = new MethodReference(clr.Name, returnType, dtr) { HasThis = !clr.IsStatic };
                    for(int i = 0; i < clr.ParameterCount; i++)
                    {
                        mr.Parameters.Add(new ParameterDefinition(clr.Parameters[i].ToTypeReference(module)));
                    }
                    var res = Create(mr, internalRefs);
                    res.IsStatic = clr.IsStatic;
                    return res;
                }
                else
                {
                    if (clr.IsConstructor)
                        return Create(module.ImportReference(clr.ConstructorInfo), internalRefs);
                    else
                        return Create(module.ImportReference(clr.MethodInfo), internalRefs);
                }
            }
        }

        public static MethodReferenceMetadata Create(MethodReference mr, HashSet<MemberReference> internalRefs)
        {
            MethodReferenceMetadata result = new MethodReferenceMetadata();
            if (mr.IsGenericInstance)
            {
                GenericInstanceMethod gim = mr as GenericInstanceMethod;

                result.IsGenericInstance = true;
                result.GenericDefinition = Create(gim.ElementMethod, internalRefs);
                result.GenericArguments = new KeyValuePair<string, TypeReferenceMetadata>[gim.GenericArguments.Count];
                for (int i = 0; i < gim.GenericArguments.Count; i++)
                {
                    result.GenericArguments[i] = new KeyValuePair<string, TypeReferenceMetadata>(gim.ElementMethod.GenericParameters[i].Name, TypeReferenceMetadata.Create(gim.GenericArguments[i], internalRefs));
                }
            }
            else
            {
                if (mr is MethodDefinition && internalRefs is DefinitionSet defs) result.DefinitionId = defs.Id(mr);
                var mdef = mr.Resolve();
                result.DeclaringType = TypeReferenceMetadata.Create(mr.DeclaringType, internalRefs);
                result.Name = mr.Name;
                result.ReturnType = TypeReferenceMetadata.Create(mr.ReturnType, internalRefs);
                result.GenericArity = mr.GenericParameters.Count;
                result.Parameters = new TypeReferenceMetadata[mr.Parameters.Count];
                result.IsInternal = internalRefs.Contains(mr) || (mdef != null && internalRefs.Contains(mdef));
                result.IsStatic = !mr.HasThis;
                for (int i = 0; i < mr.Parameters.Count; i++)
                {
                    result.Parameters[i] = TypeReferenceMetadata.Create(mr.Parameters[i].ParameterType, internalRefs);
                }
            }

            return result;
        }

        public void WriteToStream(BinaryWriter bw)
        {
            bw.Write((byte)((IsGenericInstance ? 1 : 0) | (IsInternal ? 2 : 0) | (IsStatic ? 4 : 0)));
            if (IsGenericInstance)
            {
                GenericDefinition.WriteToStream(bw);
                bw.WriteNumber(GenericArguments.Length);
                for (int i = 0; i < GenericArguments.Length; i++)
                {
                    var arg = GenericArguments[i];
                    bw.Write(arg.Key);
                    arg.Value.WriteToStream(bw);
                }
            }
            else
            {
                DeclaringType.WriteToStream(bw);
                ReturnType.WriteToStream(bw);
                bw.WriteNumber(GenericArity);
                bw.Write(Name);
                bw.WriteNumber(Parameters.Length);
                for (int i = 0; i < Parameters.Length; i++)
                {
                    Parameters[i].WriteToStream(bw);
                }
            }
        }

        public static MethodReferenceMetadata FromStream(BinaryReader br)
        {
            MethodReferenceMetadata info = new MethodReferenceMetadata();
            int flags = br.ReadFlags(7);
            info.IsGenericInstance = (flags & 1) != 0;
            info.IsInternal = (flags & 2) != 0;
            info.IsStatic = (flags & 4) != 0;
            if (info.IsGenericInstance)
            {
                info.GenericDefinition = FromStream(br);
                int cnt = PrecompiledAssembly.Count(br);
                if (info.GenericDefinition.IsGenericInstance || cnt == 0 || cnt != info.GenericDefinition.GenericArity)
#if DEBUG
                    throw new InvalidDataException("Generic method arity mismatch");
#else
                    throw new InvalidDataException();
#endif
                info.GenericArguments = new KeyValuePair<string, TypeReferenceMetadata>[cnt];
                for (int i = 0; i < cnt; i++)
                {
                    info.GenericArguments[i] = new KeyValuePair<string, TypeReferenceMetadata>(br.ReadString(), TypeReferenceMetadata.FromStream(br));
                }
            }
            else
            {
                info.DeclaringType = TypeReferenceMetadata.FromStream(br);
                info.ReturnType = TypeReferenceMetadata.FromStream(br);
                info.GenericArity = br.ReadNumber();
                if ((uint)info.GenericArity > ushort.MaxValue)
#if DEBUG
                    throw new InvalidDataException("Invalid generic arity");
#else
                    throw new InvalidDataException();
#endif
                info.name = MetadataName.Read(br);
                int cnt = PrecompiledAssembly.Count(br);
                info.Parameters = new TypeReferenceMetadata[cnt];
                for (int i = 0; i < cnt; i++)
                {
                    info.Parameters[i] = TypeReferenceMetadata.FromStream(br);
                }
            }

            return info;
        }
    }

    internal struct ExceptionHandlerMetadata
    {
        public byte HandlerType { get; internal set; }
        public int TryStart { get; internal set; }
        public int TryEnd { get; internal set; }
        public int HandlerStart { get; internal set; }
        public int HandlerEnd { get; internal set; }
        public int CatchTypeIndex { get; internal set; }
        public int FilterStart { get; internal set; }

        public void WriteToStream(BinaryWriter bw)
        {
            bw.Write(HandlerType);
            bw.WriteNumber(TryStart);
            bw.WriteNumber(TryEnd);
            bw.WriteNumber(HandlerStart);
            bw.WriteNumber(HandlerEnd);
            bw.WriteOptionalIndex(CatchTypeIndex);
#if ENABLE_NEO_MODE
            if (HandlerType == (byte)Mono.Cecil.Cil.ExceptionHandlerType.Filter)
                bw.WriteNumber(FilterStart);
#endif
        }

        public static ExceptionHandlerMetadata FromStream(BinaryReader br)
        {
            var handler = new ExceptionHandlerMetadata
            {
                HandlerType = br.ReadByte(),
                TryStart = br.ReadNumber(),
                TryEnd = br.ReadNumber(),
                HandlerStart = br.ReadNumber(),
                HandlerEnd = br.ReadNumber(),
                CatchTypeIndex = br.ReadOptionalIndex(),
            };
#if ENABLE_NEO_MODE
            if (handler.HandlerType == (byte)Mono.Cecil.Cil.ExceptionHandlerType.Filter)
                handler.FilterStart = br.ReadNumber();
            else handler.FilterStart = -1;
#endif
            return handler;
        }
    }

    internal struct MethodMetadata
    {
        internal MethodDefinition Definition { get; set; }
        public MethodAttributes Attributes { get; internal set; }
        public int[] Overrides { get; internal set; }
        public string Name { get; set; }
        public TypeReferenceMetadata[] Parameters { get; internal set; }

        public TypeReferenceMetadata[] GenericParameters { get; internal set; }
        public TypeReferenceMetadata ReturnType { get; internal set; }

        public bool IsNew { get; internal set; }
        public bool IsStatic { get; internal set; }
        public int Index { get; internal set; }

        public bool IsRegisterVM { get; internal set; }

        public TypeReferenceMetadata[] LocalVariables { get; internal set; }
        public ExceptionHandlerMetadata[] ExceptionHandlers { get; internal set; }
        internal OpCode[] CodeBody { get; set; }

        internal OpCodeR[] CodeBodyRegister { get; set; }
        internal short RegisterCount { get; set; }
        internal Relocation[] Relocations { get; set; }
#if ENABLE_NEO_MODE
        internal bool RequiresBinding;
        // The frame is a large value type. Cold directory entries need only a
        // reference, populated by the compiler or a shared generic definition.
        internal System.Runtime.CompilerServices.StrongBox<Runtime.Intepreter.RegisterVM.CompiledFrame> Frame;
        internal byte[] FrameData;
        internal int BodyOffset, BodyLength, InstructionCount, SymbolLength;

        // Records are contiguous. The loader reconstructs offsets from lengths.
        const byte TemplateBody = 1, FixedBody = 2, SeparateSymbolLength = 4;

        void WriteBody(PooledMetadataWriter directory, BinaryWriter bodies)
        {
            bool copying = directory.Bodies != null;
            if (copying ? BodyLength == 0 : !Definition.HasBody)
            {
                directory.Write((byte)0);
                return;
            }
            var code = copying ? null : RequiresBinding ? CodeBodyRegister : Frame.Value.NeoExecuteBody;
            int count = copying ? InstructionCount : code.Length;
            byte kind = RequiresBinding ? TemplateBody : FixedBody;
            if (count != SymbolLength) kind |= SeparateSymbolLength;
            directory.Write(kind);
            directory.WriteNumber(RegisterCount);
            directory.WriteNumber(count);
            if (count != SymbolLength) directory.WriteNumber(SymbolLength);
            if (copying)
            {
                directory.WriteNumber(BodyLength);
                bodies.Write(directory.Bodies, BodyOffset, BodyLength);
                return;
            }
            int start = checked((int)bodies.BaseStream.Position);
            foreach (var op in code) CompactInstructions.Write(bodies, op, directory.OpcodeIds);
            if (RequiresBinding)
            {
                bodies.WriteNumber(Relocations.Count(r => r.Kind != RelocationKind.Registers));
                for (int i = 0; i < Relocations.Length; i++)
                {
                    if (Relocations[i].Kind == RelocationKind.Registers) continue;
                    bodies.WriteNumber(i);
                    Relocations[i].Write(bodies);
                }
                bodies.WriteNumber(ExceptionHandlers.Length);
                foreach (var handler in ExceptionHandlers) handler.WriteToStream(bodies);
            }
            else bodies.Write(FrameData);
            directory.WriteNumber(checked((int)bodies.BaseStream.Position - start));
        }

        internal OpCodeR[] ReadInstructions(BinaryReader reader)
        {
            var code = new OpCodeR[InstructionCount];
            for (int i = 0; i < code.Length; i++)
            {
                code[i] = CompactInstructions.ReadRegister(reader);
                if (!RegisterOpcodes.IsDefined(code[i].Code)) throw new InvalidDataException();
            }
            return code;
        }

        internal void DecodeTemplate(BinaryReader reader)
        {
            CodeBodyRegister = ReadInstructions(reader);
            ReadRelocations(reader, InstructionCount);
            ReadHandlers(reader);
            if (reader.BaseStream.Position != reader.BaseStream.Length) throw new InvalidDataException();
        }
#endif
        public void WriteToStream(BinaryWriter bw, BinaryWriter bodies)
        {
            bw.Write(Name);
            bool locals = bodies != null && LocalVariables.Length != 0;
            bw.Write((byte)((IsStatic ? 1 : 0) | (IsRegisterVM ? 2 : 0) |
                (GenericParameters.Length != 0 ? 4 : 0) | (Parameters.Length != 0 ? 8 : 0) | (locals ? 16 : 0)));
            ReturnType.WriteToStream(bw);
            if (GenericParameters.Length != 0) bw.WriteNumber(GenericParameters.Length);
            for (int i = 0; i < GenericParameters.Length; i++)
            {
                if (bw is PooledMetadataWriter) bw.Write(GenericParameters[i].Name);
                else GenericParameters[i].WriteToStream(bw);
            }
            if (Parameters.Length != 0) bw.WriteNumber(Parameters.Length);
            for (int i = 0; i < Parameters.Length; i++)
            {
                Parameters[i].WriteToStream(bw);
            }
            if (bodies == null) return;
            if (locals) bw.WriteNumber(LocalVariables.Length);
            for (int i = 0; i < LocalVariables.Length; i++)
            {
                LocalVariables[i].WriteToStream(bw);
            }
#if ENABLE_NEO_MODE
            if (bw is PooledMetadataWriter directory)
            {
                WriteBody(directory, bodies);
                return;
            }
#endif
            if (IsRegisterVM)
            {
                bodies.WriteNumber(RegisterCount);
                bodies.WriteNumber(CodeBodyRegister.Length);
                for (int i = 0; i < CodeBodyRegister.Length; i++)
                {
                    var op = CodeBodyRegister[i];
                    if (bw is PooledMetadataWriter pooled)
                    {
                        CompactInstructions.Write(bodies, op, pooled.OpcodeIds);
                        continue;
                    }
                    bodies.Write((ushort)op.Code);
                    bodies.Write(op.Register1);
                    bodies.Write(op.Register2);
                    bodies.Write(op.Operand);
                    bodies.Write(op.OperandLong);
                    bodies.Write(op.Operand4);
                }
                // Keep binding records separate from the instruction encoding.
                int fixCount = 0;
                foreach (var fix in Relocations)
                    if (fix.Kind != RelocationKind.Registers) fixCount++;
                bw.WriteNumber(fixCount);
                for (int i = 0; i < Relocations.Length; i++)
                {
                    if (Relocations[i].Kind == RelocationKind.Registers) continue;
                    bw.WriteNumber(i);
                    Relocations[i].Write(bw);
                }
            }
            else
            {
                bodies.WriteNumber(CodeBody.Length);
                for (int i = 0; i < CodeBody.Length; i++)
                {
                    var opcode = CodeBody[i];
                    if (bw is PooledMetadataWriter)
                    {
                        CompactInstructions.Write(bodies, opcode);
                        continue;
                    }
                    bodies.Write((short)opcode.Code);
                    bodies.Write(opcode.TokenInteger);
                    bodies.Write(opcode.TokenLong);
                }
            }
            bw.WriteNumber(ExceptionHandlers != null ? ExceptionHandlers.Length : 0);
            if (ExceptionHandlers != null)
            {
                for (int i = 0; i < ExceptionHandlers.Length; i++)
                {
                    ExceptionHandlers[i].WriteToStream(bw);
                }
            }
        }

        public static MethodMetadata FromStream(BinaryReader br, BinaryReader bodies)
        {
            MethodMetadata info = new MethodMetadata();
            info.Name = br.ReadString();
            int flags = br.ReadFlags(bodies == null ? 15 : 31);
            info.IsStatic = (flags & 1) != 0;
            info.IsRegisterVM = (flags & 2) != 0;
            info.ReturnType = TypeReferenceMetadata.FromStream(br);
            int cnt = (flags & 4) != 0 ? PrecompiledAssembly.Count(br) : 0;
            info.GenericParameters = new TypeReferenceMetadata[cnt];
            for (int i = 0; i < cnt; i++)
            {
                info.GenericParameters[i] = br is PooledMetadataReader
                    ? new TypeReferenceMetadata { IsGenericParameter = true, MethodParameter = true, GenericPosition = i, Name = br.ReadString() }
                    : TypeReferenceMetadata.FromStream(br);
            }
            cnt = (flags & 8) != 0 ? PrecompiledAssembly.Count(br) : 0;
            info.Parameters = new TypeReferenceMetadata[cnt];
            for (int i = 0; i < cnt; i++)
            {
                info.Parameters[i] = TypeReferenceMetadata.FromStream(br);
            }
            if (bodies == null) return info;
            cnt = (flags & 16) != 0 ? PrecompiledAssembly.Count(br) : 0;
            info.LocalVariables = new TypeReferenceMetadata[cnt];
            for (int i = 0; i < cnt; i++)
            {
                info.LocalVariables[i] = TypeReferenceMetadata.FromStream(br);
            }
#if ENABLE_NEO_MODE
            if (br is PooledMetadataReader)
            {
                byte kind = br.ReadByte();
                if (kind == 0) return info;
                if (kind != TemplateBody && kind != FixedBody && kind != (FixedBody | SeparateSymbolLength))
                    throw new InvalidDataException();
                info.RequiresBinding = kind == TemplateBody;
                int registers = br.ReadNumber();
                if (registers > short.MaxValue) throw new InvalidDataException();
                info.RegisterCount = (short)registers;
                info.InstructionCount = br.ReadNumber();
                info.SymbolLength = (kind & SeparateSymbolLength) != 0 ? br.ReadNumber() : info.InstructionCount;
                info.BodyLength = br.ReadNumber();
                if (info.RegisterCount < info.Parameters.Length + cnt + (info.IsStatic ? 0 : 1) ||
                    info.SymbolLength <= 0 || info.InstructionCount <= 0 || info.InstructionCount > info.BodyLength / 2 ||
                    info.RequiresBinding && info.SymbolLength != info.InstructionCount)
                    throw new InvalidDataException();
                return info;
            }
#endif
            if (info.IsRegisterVM) info.RegisterCount = checked((short)bodies.ReadNumber());
            cnt = PrecompiledAssembly.Count(bodies);
            if (info.IsRegisterVM)
            {
                info.CodeBodyRegister = new OpCodeR[cnt];
                for (int i = 0; i < cnt; i++)
                {
                    info.CodeBodyRegister[i] = br is PooledMetadataReader ? CompactInstructions.ReadRegister(bodies) : new OpCodeR
                    {
                        Code = (RegisterCode)bodies.ReadUInt16(),
                        Register1 = bodies.ReadInt16(), Register2 = bodies.ReadInt16(),
                        Operand = bodies.ReadInt32(), OperandLong = bodies.ReadInt64(), Operand4 = bodies.ReadInt32()
                    };
                }
                info.ReadRelocations(br, cnt);
            }
            else
            {
                info.CodeBody = new OpCode[cnt];
                for (int i = 0; i < cnt; i++)
                {
                    OpCode opcode = br is PooledMetadataReader ? CompactInstructions.ReadStack(bodies) : new OpCode()
                    {
                        Code = (OpCodeEnum)bodies.ReadInt16(),
                        TokenInteger = bodies.ReadInt32(),
                        TokenLong = bodies.ReadInt64(),
                    };
                    info.CodeBody[i] = opcode;
                }
            }
            info.ReadHandlers(br);
            return info;
        }

        void ReadRelocations(BinaryReader br, int cnt)
        {
            Relocations = new Relocation[cnt];
            int fixCount = PrecompiledAssembly.Count(br);
            int previous = -1;
            for (int i = 0; i < fixCount; i++)
            {
                int pc = br.ReadNumber();
                if (pc <= previous || pc >= cnt)
#if DEBUG
                    throw new InvalidDataException("Invalid template fixup index");
#else
                    throw new InvalidDataException();
#endif
                var fix = new Relocation(br);
                if (fix.Kind == RelocationKind.Registers)
#if DEBUG
                    throw new InvalidDataException("Empty fixup");
#else
                    throw new InvalidDataException();
#endif
                Relocations[pc] = fix;
                previous = pc;
            }
        }

        void ReadHandlers(BinaryReader br)
        {
            int cnt = PrecompiledAssembly.Count(br);
            ExceptionHandlers = new ExceptionHandlerMetadata[cnt];
            for (int i = 0; i < cnt; i++)
                ExceptionHandlers[i] = ExceptionHandlerMetadata.FromStream(br);
        }
    }

    internal class TypeReferenceMetadata
    {
        internal int DefinitionId;
        internal bool ValueType;
        internal int Arity;
        internal TypeReferenceMetadata Modifier;
        internal byte Wrapper;
        public string AssemblyIdentity { get; internal set; }
        public bool MethodParameter { get; internal set; }
        public int GenericPosition { get; internal set; }
        MetadataName name;
        public string Name { get => name.Value; internal set => name = new MetadataName(value); }
        public TypeReferenceMetadata ElementType { get; internal set; }
        public KeyValuePair<string, TypeReferenceMetadata>[] GenericArguments { get; internal set; }
        public bool IsArray => ArrayRank != 0;
        public byte ArrayRank { get; internal set; }
        public bool IsPointer { get; internal set; }
        public bool IsByReference { get; internal set; }
        public bool IsGenericParameter { get; internal set; }
        public bool IsGenericInstance { get; internal set; }
        public bool IsInternal { get; internal set; }

        public static TypeReferenceMetadata Create(IType type, ModuleDefinition module, HashSet<MemberReference> internalRefs)
        {
#if ENABLE_NEO_MODE
            if (type is CLRType { IsNeoNullable: true } nullable)
            {
                if (nullable.IsByRef)
                    return new TypeReferenceMetadata { IsByReference = true, ElementType = Create(nullable.ElementType, module, internalRefs) };
                return new TypeReferenceMetadata {
                    IsGenericInstance = true,
                    ElementType = Create(module.ImportReference(typeof(Nullable<>)), internalRefs),
                    GenericArguments = new[] { new KeyValuePair<string, TypeReferenceMetadata>("T",
                        Create(nullable.NeoNullableUnderlyingType, module, internalRefs)) }
                };
            }
#endif
            if(type is ILType iltype)
            {
                return Create(iltype.TypeReference, internalRefs);
            }
            else if(type is ILGenericParameterType gpt)
            {
                return Create(gpt.TypeReference, internalRefs);
            }
            else
            {
                if (type.IsGenericInstance)
                {
                    TypeReferenceMetadata res = new TypeReferenceMetadata();
                    res.IsGenericInstance = true;
                    var gd = ((CLRType)type).TypeForCLR.GetGenericTypeDefinition();
                    res.ElementType = Create(module.ImportReference(gd), internalRefs);
                    res.GenericArguments = new KeyValuePair<string, TypeReferenceMetadata>[type.GenericArguments.Length];
                    for (int i = 0; i < type.GenericArguments.Length; i++)
                    {
                        res.GenericArguments[i] = new KeyValuePair<string, TypeReferenceMetadata>(type.GenericArguments[i].Key, Create(type.GenericArguments[i].Value, module, internalRefs));
                    }
                    return res;
                }
                else
                    return Create(module.ImportReference(((CLRType)type).TypeForCLR), internalRefs);
            }
        }

        public static TypeReferenceMetadata Create(TypeReference def, HashSet<MemberReference> internalRefs)
        {
            return Create(def, internalRefs, resolveNames: true);
        }

        internal static TypeReferenceMetadata CreateRuntimeSignature(TypeReference def)
        {
            return Create(def, null, resolveNames: false);
        }

        static TypeReferenceMetadata Create(TypeReference def, HashSet<MemberReference> internalRefs, bool resolveNames)
        {
            TypeReferenceMetadata result = new TypeReferenceMetadata();
            if (def is IModifierType modifier || def is PinnedType || def is SentinelType)
            {
                result = Create(((TypeSpecification)def).ElementType, internalRefs, resolveNames);
                if (result.Wrapper != 0) throw new NotSupportedException(def.FullName);
                result.Wrapper = (byte)(def is RequiredModifierType ? 1 : def is OptionalModifierType ? 2 : def is PinnedType ? 3 : 4);
                if (def is IModifierType mod) result.Modifier = Create(mod.ModifierType, internalRefs, resolveNames);
                return result;
            }
            if (def.IsByReference || def.IsPointer)
            {
                result.IsByReference = def.IsByReference;
                result.IsPointer = def.IsPointer;
                result.ElementType = Create(((TypeSpecification)def).ElementType, internalRefs, resolveNames);
            }
            else if (def.IsArray)
            {
                var array = (ArrayType)def;
                result.ArrayRank = checked((byte)array.Rank);
                result.ElementType = Create(array.ElementType, internalRefs, resolveNames);
            }
            else if (def.IsGenericParameter)
            {
                result.IsGenericParameter = true;
                var gp = (GenericParameter)def;
                result.MethodParameter = gp.Type == GenericParameterType.Method;
                result.GenericPosition = gp.Position;
#if ENABLE_NEO_MODE
                result.Name = resolveNames && gp.Position >= 0 && gp.Owner is TypeReference owner
                    ? owner.Resolve().GenericParameters[gp.Position].Name : def.Name;
#else
                result.Name = def.Name;
#endif
            }
            else if (def.IsGenericInstance)
            {
                GenericInstanceType git = def as GenericInstanceType;
                result.IsGenericInstance = true;
                result.ElementType = Create(git.ElementType, internalRefs, resolveNames);
                result.GenericArguments = new KeyValuePair<string, TypeReferenceMetadata>[git.GenericArguments.Count];
                for (int i = 0; i < git.GenericArguments.Count; i++)
                {
                    result.GenericArguments[i] = new KeyValuePair<string, TypeReferenceMetadata>(git.ElementType.GenericParameters[i].Name, Create(git.GenericArguments[i], internalRefs, resolveNames));
                }
            }
            else
            {
                if (def.FullName == typeof(ILGenericParameterType).FullName)
                {
                    result.IsGenericParameter = true;
                    result.Name = "T";
                }
                else
                {
                    if (def is TypeDefinition && internalRefs is DefinitionSet defs) result.DefinitionId = defs.Id(def);
                    result.ValueType = def.IsValueType;
                    result.Arity = def.GenericParameters.Count;
                    result.AssemblyIdentity = def.Scope is AssemblyNameReference assembly
                        ? assembly.FullName : (def.Scope as ModuleDefinition)?.Assembly.Name.FullName;
                    result.Name = resolveNames ? (def.Resolve() ?? throw new TypeLoadException(def.FullName)).FullName.Replace('/', '+') : def.FullName.Replace('/', '+');
                    result.IsInternal = internalRefs != null && (internalRefs.Contains(def) || internalRefs.Contains(def.Resolve()));
                }
            }
            return result;
        }
        public void WriteToStream(BinaryWriter bw)
        {
            if (bw is PooledMetadataWriter pool && !pool.BeginSignature(this)) return;
            bw.Write(Wrapper);
            if (Wrapper == 1 || Wrapper == 2) Modifier.WriteToStream(bw);
            bw.Write((byte)((IsPointer ? 2 : IsByReference ? 1 : 0) | (AssemblyIdentity != null ? 4 : 0) |
                (IsGenericParameter ? 8 : 0) | (IsGenericInstance ? 16 : 0) | (IsInternal ? 32 : 0) |
                (IsArray ? 64 : 0)));
            if (AssemblyIdentity != null) bw.Write(AssemblyIdentity);
            if (IsArray) bw.Write(ArrayRank);
            if (IsByReference || IsPointer || IsArray)
            {
                ElementType.WriteToStream(bw);
            }
            else if (IsGenericParameter)
            {
                bw.Write(MethodParameter);
                bw.WriteNumber(GenericPosition);
                if (!(bw is ReferenceKeyWriter)) bw.Write(Name);
            }
            else if (IsGenericInstance)
            {
                ElementType.WriteToStream(bw);
                bw.WriteNumber(GenericArguments.Length);
                for(int i = 0;i< GenericArguments.Length;i++)
                {
                    var arg = GenericArguments[i];
                    bw.Write(arg.Key);
                    arg.Value.WriteToStream(bw);
                }
            }
            else
            {
                bw.Write(ValueType);
                bw.WriteNumber(Arity);
                bw.Write(Name);
            }
        }

        public static TypeReferenceMetadata FromStream(BinaryReader br)
            => br is PooledMetadataReader pool ? pool.ReadSignature() : ReadRecord(br);

        internal static TypeReferenceMetadata ReadRecord(BinaryReader br)
        {
            TypeReferenceMetadata info = new TypeReferenceMetadata();
            info.Wrapper = br.ReadByte();
            if (info.Wrapper > 4) throw new InvalidDataException();
            if (info.Wrapper == 1 || info.Wrapper == 2) info.Modifier = FromStream(br);
            int flags = br.ReadFlags(127);
            int indirection = flags & 3;
            info.IsByReference = indirection == 1;
            info.IsPointer = indirection == 2;
            if ((flags & 4) != 0) info.AssemblyIdentity = br.ReadString();
            if ((flags & 64) != 0) info.ArrayRank = br.ReadByte();
            if (indirection > 2 || (indirection != 0 && info.IsArray))
#if DEBUG
                throw new InvalidDataException("Invalid ILRN type indirection");
#else
                throw new InvalidDataException();
#endif
            info.IsGenericParameter = (flags & 8) != 0;
            info.IsGenericInstance = (flags & 16) != 0;
            info.IsInternal = (flags & 32) != 0;
            if (info.IsByReference || info.IsPointer || info.IsArray)
            {
                info.ElementType = FromStream(br);
            }
            else if (info.IsGenericParameter)
            {
                info.MethodParameter = br.ReadBoolean();
                info.GenericPosition = br.ReadNumber();
                if ((uint)info.GenericPosition > ushort.MaxValue)
#if DEBUG
                    throw new InvalidDataException("Invalid generic position");
#else
                    throw new InvalidDataException();
#endif
                info.name = MetadataName.Read(br);
            }
            else if (info.IsGenericInstance)
            {
                info.ElementType = FromStream(br);
                int cnt = PrecompiledAssembly.Count(br);
                info.GenericArguments = new KeyValuePair<string, TypeReferenceMetadata>[cnt];
                for (int i = 0; i < info.GenericArguments.Length; i++)
                {
                    info.GenericArguments[i] = new KeyValuePair<string, TypeReferenceMetadata>(br.ReadString(), FromStream(br));
                }
            }
            else
            {
                info.ValueType = br.ReadBoolean();
                info.Arity = br.ReadNumber();
                if ((uint)info.Arity > ushort.MaxValue) throw new InvalidDataException();
                info.name = MetadataName.Read(br);
            }
            return info;
        }
    }
}
