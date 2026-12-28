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

namespace ILRuntime.Hybrid
{
    public sealed class AssemblyPatchInfo : PrecompiledAssembly
    {
        public string BaseHash { get; internal set; }

        public new static AssemblyPatchInfo FromStream(BinaryReader reader) => FromStream(reader, null);

        public new static AssemblyPatchInfo FromStream(BinaryReader reader, byte[] metadataKey)
        {
            return PrecompiledAssembly.FromStream(reader, metadataKey) as AssemblyPatchInfo
#if DEBUG
                ?? throw new InvalidDataException("Expected an ILRN patch");
#else
                ?? throw new InvalidDataException();
#endif
        }
    }

    public class TypePatchInfo
    {
        internal TypeDefinition Definition { get; set; }

        public string Name { get; internal set; }
        public string Namespace { get; internal set; }

        public int Index { get; internal set; }

        public bool IsNew { get; internal set; }
        public bool IsGenericDefinition { get; internal set; }

        public FieldPatchInfo[] Fields { get; internal set; }

        public MethodPatchInfo[] Methods { get; internal set; }

        public string[] GenericParameters { get; internal set; }

        public TypeReferencePatchInfo BaseType { get; internal set; }
        public PrecompiledTypeLayout Layout { get; internal set; }
        public TypeAttributes Attributes { get; internal set; }
        public TypeReferencePatchInfo[] Interfaces { get; internal set; }
        public bool RequiresVirtualBinding { get; internal set; }
        public (string Name, int Slot)[] InterfaceOffsets { get; internal set; }
        public int StaticPrimitiveBytes { get; internal set; }
        public int StaticReferenceCount { get; internal set; }

        // Complete assemblies carry declaration metadata after the shared definitions.
        internal void WriteMetadata(BinaryWriter writer)
        {
            writer.Write((uint)Attributes);
            writer.Write(RequiresVirtualBinding);
            writer.Write(Interfaces.Length);
            foreach (var item in Interfaces) item.WriteToStream(writer);
            foreach (var method in Methods)
            {
                writer.Write((ushort)method.Attributes);
                writer.Write(method.Overrides.Length);
                foreach (var index in method.Overrides) writer.Write(index);
            }
            foreach (var field in Fields) writer.Write((ushort)field.Attributes);
            if (Layout == null) return;
            writer.Write(StaticPrimitiveBytes);
            writer.Write(StaticReferenceCount);
            foreach (var field in Fields)
            {
                writer.Write(field.PrimitiveOffset);
                writer.Write(field.ReferenceOffset);
            }
            writer.Write(InterfaceOffsets.Length);
            foreach (var item in InterfaceOffsets)
            {
                writer.Write(item.Name);
                writer.Write(item.Slot);
            }
        }

        internal void ReadMetadata(BinaryReader reader)
        {
            Attributes = (TypeAttributes)reader.ReadUInt32();
            RequiresVirtualBinding = reader.ReadBoolean();
            Interfaces = new TypeReferencePatchInfo[PrecompiledAssembly.Count(reader)];
            for (int i = 0; i < Interfaces.Length; i++) Interfaces[i] = TypeReferencePatchInfo.FromStream(reader);
            for (int i = 0; i < Methods.Length; i++)
            {
                Methods[i].Attributes = (MethodAttributes)reader.ReadUInt16();
                var overrides = new int[PrecompiledAssembly.Count(reader)];
                for (int j = 0; j < overrides.Length; j++) overrides[j] = reader.ReadInt32();
                Methods[i].Overrides = overrides;
            }
            for (int i = 0; i < Fields.Length; i++) Fields[i].Attributes = (FieldAttributes)reader.ReadUInt16();
            if (Layout == null) return;
            StaticPrimitiveBytes = reader.ReadInt32();
            StaticReferenceCount = reader.ReadInt32();
            for (int i = 0; i < Fields.Length; i++)
            {
                Fields[i].PrimitiveOffset = reader.ReadInt32();
                Fields[i].ReferenceOffset = reader.ReadInt32();
            }
            InterfaceOffsets = new (string, int)[PrecompiledAssembly.Count(reader)];
            for (int i = 0; i < InterfaceOffsets.Length; i++)
                InterfaceOffsets[i] = (reader.ReadString(), reader.ReadInt32());
        }

        public TypePatchInfo() { }

        public TypePatchInfo(string ns, string name, FieldPatchInfo[] fields, MethodPatchInfo[] methods,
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
            bw.Write(Layout != null);
            Layout?.Write(bw);
            bw.Write(IsGenericDefinition);
            bw.Write(Fields.Length);
            for (int i = 0; i < Fields.Length; i++)
            {
                Fields[i].WriteToStream(bw);
            }
            bw.Write(Methods.Length);
            for (int i = 0; i < Methods.Length; i++)
            {
                Methods[i].WriteToStream(bw, bodies);
            }
            if (IsGenericDefinition)
            {
                bw.Write(GenericParameters.Length);
                for (int i = 0; i < GenericParameters.Length; i++)
                {
                    bw.Write(GenericParameters[i]);
                }
            }
            bw.Write(BaseType != null);
            if (BaseType != null)
            {
                BaseType.WriteToStream(bw);
            }
        }

        public static TypePatchInfo FromStream(BinaryReader br, BinaryReader bodies)
        {
            TypePatchInfo info = new TypePatchInfo();
            info.Name = br.ReadString();
            info.Namespace = br.ReadString();
            if (br.ReadBoolean()) info.Layout = PrecompiledTypeLayout.Read(br);
            info.IsGenericDefinition = br.ReadBoolean();
            int cnt = PrecompiledAssembly.Count(br);
            info.Fields = new FieldPatchInfo[cnt];
            for (int i = 0; i < cnt; i++)
            {
                info.Fields[i] = FieldPatchInfo.FromStream(br);
            }
            cnt = PrecompiledAssembly.Count(br);
            info.Methods = new MethodPatchInfo[cnt];
            for (int i = 0; i < cnt; i++)
            {
                info.Methods[i] = MethodPatchInfo.FromStream(br, bodies);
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
            if(br.ReadBoolean())
            {
                info.BaseType = TypeReferencePatchInfo.FromStream(br);
            }
            return info;
        }
    }
    public struct FieldPatchInfo
    {
        internal FieldDefinition Definition { get; set; }
        public FieldAttributes Attributes { get; internal set; }
        public int PrimitiveOffset { get; internal set; }
        public int ReferenceOffset { get; internal set; }
        public string Name { get; internal set; }
        public bool IsStatic {  get; internal set; }
        public TypeReferencePatchInfo FieldType { get; internal set; }

        public byte[] InitialValues { get; internal set; }

        public void WriteToStream(BinaryWriter bw)
        {
            bw.Write(Name);
            bw.Write(IsStatic);
            FieldType.WriteToStream(bw);
            bw.Write(InitialValues != null ? InitialValues.Length : 0);
            if (InitialValues != null)
            {
                bw.Write(InitialValues);
            }
        }

        public static FieldPatchInfo FromStream(BinaryReader br)
        {
            FieldPatchInfo info = new FieldPatchInfo();
            info.Name = br.ReadString();
            info.IsStatic= br.ReadBoolean();
            info.FieldType = TypeReferencePatchInfo.FromStream(br);
            int cnt = PrecompiledAssembly.Count(br);
            if(cnt >0)
            {
                info.InitialValues = br.ReadBytes(cnt);
            }
            return info;
        }
    }

    public struct FieldReferencePatchInfo
    {
        public TypeReferencePatchInfo DeclaringType { get; internal set; }
        public TypeReferencePatchInfo FieldType { get; internal set; }
        MetadataName name;
        public string Name { get => name.Value; internal set => name = new MetadataName(value); }
        public bool IsStatic { get; internal set; }
        public bool IsInternal { get; internal set; }
        public int FieldIndex { get; internal set; }

        public static FieldReferencePatchInfo Create(FieldReference fr, HashSet<MemberReference> internalRefs, Dictionary<FieldDefinition, int> fieldIdxMapping)
        {
            FieldReferencePatchInfo result = new FieldReferencePatchInfo();
            result.Name = fr.Name;
            result.IsStatic = fr.Resolve().IsStatic;
            result.DeclaringType = TypeReferencePatchInfo.Create(fr.DeclaringType, internalRefs);
            result.FieldType = TypeReferencePatchInfo.Create(fr.FieldType, internalRefs);
            result.IsInternal = internalRefs.Contains(fr) || internalRefs.Contains(fr.Resolve());
            if (fieldIdxMapping.TryGetValue(fr.Resolve(), out var index))
                result.FieldIndex = index;
            return result;
        }
        public void WriteToStream(BinaryWriter bw)
        {
            bw.Write(Name);
            bw.Write(IsStatic);
            bw.Write(IsInternal);
            bw.Write(FieldIndex);
            FieldType.WriteToStream(bw);
            DeclaringType.WriteToStream(bw);
        }

        public static FieldReferencePatchInfo FromStream(BinaryReader br)
        {
            FieldReferencePatchInfo info = new FieldReferencePatchInfo();
            info.name = MetadataName.Read(br);
            info.IsStatic = br.ReadBoolean();
            info.IsInternal = br.ReadBoolean();
            info.FieldIndex = br.ReadInt32();
            info.FieldType = TypeReferencePatchInfo.FromStream(br);
            info.DeclaringType = TypeReferencePatchInfo.FromStream(br);
            return info;
        }
    }

    public class MethodReferencePatchInfo
    {
        public TypeReferencePatchInfo ReturnType { get; internal set; }
        public int GenericArity { get; internal set; }
        MetadataName name;
        public string Name { get => name.Value; internal set => name = new MetadataName(value); }
        public TypeReferencePatchInfo[] Parameters { get; internal set; }
        public MethodReferencePatchInfo GenericDefinition { get; internal set; }
        public TypeReferencePatchInfo DeclaringType { get; internal set; }

        public KeyValuePair<string, TypeReferencePatchInfo>[] GenericArguments { get; internal set; }
        public bool IsGenericInstance { get; internal set; }
        public bool IsInternal { get; internal set; }

        public bool IsStatic { get; internal set; }

        public static MethodReferencePatchInfo Create(IMethod method, ModuleDefinition module, HashSet<MemberReference> internalRefs)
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

        public static MethodReferencePatchInfo Create(MethodReference mr, HashSet<MemberReference> internalRefs)
        {
            MethodReferencePatchInfo result = new MethodReferencePatchInfo();
            if (mr.IsGenericInstance)
            {
                GenericInstanceMethod gim = mr as GenericInstanceMethod;

                result.IsGenericInstance = true;
                result.GenericDefinition = Create(gim.ElementMethod, internalRefs);
                result.GenericArguments = new KeyValuePair<string, TypeReferencePatchInfo>[gim.GenericArguments.Count];
                for (int i = 0; i < gim.GenericArguments.Count; i++)
                {
                    result.GenericArguments[i] = new KeyValuePair<string, TypeReferencePatchInfo>(gim.ElementMethod.GenericParameters[i].Name, TypeReferencePatchInfo.Create(gim.GenericArguments[i], internalRefs));
                }
            }
            else
            {
                var mdef = mr.Resolve();
                result.DeclaringType = TypeReferencePatchInfo.Create(mr.DeclaringType, internalRefs);
                result.Name = mr.Name;
                result.ReturnType = TypeReferencePatchInfo.Create(mr.ReturnType, internalRefs);
                result.GenericArity = mr.GenericParameters.Count;
                result.Parameters = new TypeReferencePatchInfo[mr.Parameters.Count];
                result.IsInternal = internalRefs.Contains(mr) || (mdef != null && internalRefs.Contains(mdef));
                result.IsStatic = !mr.HasThis;
                for (int i = 0; i < mr.Parameters.Count; i++)
                {
                    result.Parameters[i] = TypeReferencePatchInfo.Create(mr.Parameters[i].ParameterType, internalRefs);
                }
            }

            return result;
        }

        public void WriteToStream(BinaryWriter bw)
        {
            bw.Write(IsGenericInstance);
            bw.Write(IsInternal);
            bw.Write(IsStatic);
            if (IsGenericInstance)
            {
                GenericDefinition.WriteToStream(bw);
                bw.Write(GenericArguments.Length);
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
                bw.Write(GenericArity);
                bw.Write(Name);
                bw.Write(Parameters.Length);
                for (int i = 0; i < Parameters.Length; i++)
                {
                    Parameters[i].WriteToStream(bw);
                }
            }
        }

        public static MethodReferencePatchInfo FromStream(BinaryReader br)
        {
            MethodReferencePatchInfo info = new MethodReferencePatchInfo();
            info.IsGenericInstance = br.ReadBoolean();
            info.IsInternal = br.ReadBoolean();
            info.IsStatic = br.ReadBoolean();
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
                info.GenericArguments = new KeyValuePair<string, TypeReferencePatchInfo>[cnt];
                for (int i = 0; i < cnt; i++)
                {
                    info.GenericArguments[i] = new KeyValuePair<string, TypeReferencePatchInfo>(br.ReadString(), TypeReferencePatchInfo.FromStream(br));
                }
            }
            else
            {
                info.DeclaringType = TypeReferencePatchInfo.FromStream(br);
                info.ReturnType = TypeReferencePatchInfo.FromStream(br);
                info.GenericArity = br.ReadInt32();
                if ((uint)info.GenericArity > ushort.MaxValue)
#if DEBUG
                    throw new InvalidDataException("Invalid generic arity");
#else
                    throw new InvalidDataException();
#endif
                info.name = MetadataName.Read(br);
                int cnt = PrecompiledAssembly.Count(br);
                info.Parameters = new TypeReferencePatchInfo[cnt];
                for (int i = 0; i < cnt; i++)
                {
                    info.Parameters[i] = TypeReferencePatchInfo.FromStream(br);
                }
            }
            
            return info;
        }
    }

    public struct ExceptionHandlerPatchInfo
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
            bw.Write(TryStart);
            bw.Write(TryEnd);
            bw.Write(HandlerStart);
            bw.Write(HandlerEnd);
            bw.Write(CatchTypeIndex);
#if ENABLE_NEO_MODE
            if (HandlerType == (byte)Mono.Cecil.Cil.ExceptionHandlerType.Filter)
                bw.Write(FilterStart);
#endif
        }

        public static ExceptionHandlerPatchInfo FromStream(BinaryReader br)
        {
            var handler = new ExceptionHandlerPatchInfo
            {
                HandlerType = br.ReadByte(),
                TryStart = br.ReadInt32(),
                TryEnd = br.ReadInt32(),
                HandlerStart = br.ReadInt32(),
                HandlerEnd = br.ReadInt32(),
                CatchTypeIndex = br.ReadInt32(),
            };
#if ENABLE_NEO_MODE
            if (handler.HandlerType == (byte)Mono.Cecil.Cil.ExceptionHandlerType.Filter)
                handler.FilterStart = br.ReadInt32();
            else handler.FilterStart = -1;
#endif
            return handler;
        }
    }

    public struct MethodPatchInfo
    {
        internal MethodDefinition Definition { get; set; }
        public MethodAttributes Attributes { get; internal set; }
        public int[] Overrides { get; internal set; }
        public string Name { get; set; }
        public TypeReferencePatchInfo[] Parameters { get; internal set; }

        public TypeReferencePatchInfo[] GenericParameters { get; internal set; }
        public TypeReferencePatchInfo ReturnType { get; internal set; }

        public bool IsNew { get; internal set; }
        public bool IsStatic { get; internal set; }
        public int Index { get; internal set; }

        public bool IsRegisterVM { get; internal set; }

        public TypeReferencePatchInfo[] LocalVariables { get; internal set; }
        public ExceptionHandlerPatchInfo[] ExceptionHandlers { get; internal set; }
        internal OpCode[] CodeBody { get; set; }

        internal OpCodeR[] CodeBodyRegister { get; set; }
        internal short RegisterCount { get; set; }
        internal NeoPatchOperand[] Relocations { get; set; }
        public void WriteToStream(BinaryWriter bw, BinaryWriter bodies)
        {
            bw.Write(Name);
            bw.Write(IsStatic);
            bw.Write(IsRegisterVM);
            ReturnType.WriteToStream(bw);
            bw.Write(GenericParameters.Length);
            for (int i = 0; i < GenericParameters.Length; i++)
            {
                GenericParameters[i].WriteToStream(bw);
            }
            bw.Write(Parameters.Length);
            for (int i = 0; i < Parameters.Length; i++)
            {
                Parameters[i].WriteToStream(bw);
            }
            bw.Write(LocalVariables.Length);
            for (int i = 0; i < LocalVariables.Length; i++)
            {
                LocalVariables[i].WriteToStream(bw);
            }
            if (IsRegisterVM)
            {
                bodies.Write(RegisterCount);
                bodies.Write(CodeBodyRegister.Length);
                for (int i = 0; i < CodeBodyRegister.Length; i++)
                {
                    var op = CodeBodyRegister[i];
                    if (bw is PooledMetadataWriter)
                    {
                        CompactInstructions.Write(bodies, op);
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
                    if (fix.Kind != NeoRelocation.Registers) fixCount++;
                bw.Write(fixCount);
                for (int i = 0; i < Relocations.Length; i++)
                {
                    if (Relocations[i].Kind == NeoRelocation.Registers) continue;
                    bw.Write(i);
                    Relocations[i].Write(bw);
                }
            }
            else
            {
                bodies.Write(CodeBody.Length);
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
            bw.Write(ExceptionHandlers != null ? ExceptionHandlers.Length : 0);
            if (ExceptionHandlers != null)
            {
                for (int i = 0; i < ExceptionHandlers.Length; i++)
                {
                    ExceptionHandlers[i].WriteToStream(bw);
                }
            }
        }

        public static MethodPatchInfo FromStream(BinaryReader br, BinaryReader bodies)
        {
            MethodPatchInfo info = new MethodPatchInfo();
            info.Name = br.ReadString();
            info.IsStatic = br.ReadBoolean();
            info.IsRegisterVM = br.ReadBoolean();
            info.ReturnType = TypeReferencePatchInfo.FromStream(br);
            int cnt = PrecompiledAssembly.Count(br);
            info.GenericParameters = new TypeReferencePatchInfo[cnt];
            for (int i = 0; i < cnt; i++)
            {
                info.GenericParameters[i] = TypeReferencePatchInfo.FromStream(br);
            }
            cnt = PrecompiledAssembly.Count(br);
            info.Parameters = new TypeReferencePatchInfo[cnt];
            for (int i = 0; i < cnt; i++)
            {
                info.Parameters[i] = TypeReferencePatchInfo.FromStream(br);
            }
            cnt = PrecompiledAssembly.Count(br);
            info.LocalVariables = new TypeReferencePatchInfo[cnt];
            for (int i = 0; i < cnt; i++)
            {
                info.LocalVariables[i] = TypeReferencePatchInfo.FromStream(br);
            }
            if (info.IsRegisterVM) info.RegisterCount = bodies.ReadInt16();
            cnt = PrecompiledAssembly.Count(bodies);
            if (info.IsRegisterVM)
            {
                info.CodeBodyRegister = new OpCodeR[cnt];
                info.Relocations = new NeoPatchOperand[cnt];
                for (int i = 0; i < cnt; i++)
                {
                    info.CodeBodyRegister[i] = br is PooledMetadataReader ? CompactInstructions.ReadRegister(bodies) : new OpCodeR
                    {
                        Code = (RegisterCode)bodies.ReadUInt16(),
                        Register1 = bodies.ReadInt16(), Register2 = bodies.ReadInt16(),
                        Operand = bodies.ReadInt32(), OperandLong = bodies.ReadInt64(), Operand4 = bodies.ReadInt32()
                    };
                }
                int fixCount = PrecompiledAssembly.Count(br);
                int previous = -1;
                for (int i = 0; i < fixCount; i++)
                {
                    int pc = br.ReadInt32();
                    if (pc <= previous || pc >= cnt)
#if DEBUG
                        throw new InvalidDataException("Invalid template fixup index");
#else
                        throw new InvalidDataException();
#endif
                    var fix = new NeoPatchOperand(br);
                    if (fix.Kind == NeoRelocation.Registers)
#if DEBUG
                        throw new InvalidDataException("Empty fixup");
#else
                        throw new InvalidDataException();
#endif
                    info.Relocations[pc] = fix;
                    previous = pc;
                }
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
            cnt = PrecompiledAssembly.Count(br);
            info.ExceptionHandlers = new ExceptionHandlerPatchInfo[cnt];
            for (int i = 0; i < cnt; i++)
            {
                info.ExceptionHandlers[i] = ExceptionHandlerPatchInfo.FromStream(br);
            }
            return info;
        }
    }

    public class TypeReferencePatchInfo
    {
        public string AssemblyIdentity { get; internal set; }
        public bool MethodParameter { get; internal set; }
        public int GenericPosition { get; internal set; }
        MetadataName name;
        public string Name { get => name.Value; internal set => name = new MetadataName(value); }
        public TypeReferencePatchInfo ElementType { get; internal set; }
        public KeyValuePair<string, TypeReferencePatchInfo>[] GenericArguments { get; internal set; }
        public bool IsArray => ArrayRank != 0;
        public byte ArrayRank { get; internal set; }
        public bool IsPointer { get; internal set; }
        public bool IsByReference { get; internal set; }
        public bool IsGenericParameter { get; internal set; }
        public bool IsGenericInstance { get; internal set; }
        public bool IsInternal { get; internal set; }

        public static TypeReferencePatchInfo Create(IType type, ModuleDefinition module, HashSet<MemberReference> internalRefs)
        {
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
                    TypeReferencePatchInfo res = new TypeReferencePatchInfo();
                    res.IsGenericInstance = true;
                    var gd = ((CLRType)type).TypeForCLR.GetGenericTypeDefinition();
                    res.ElementType = Create(module.ImportReference(gd), internalRefs);
                    res.GenericArguments = new KeyValuePair<string, TypeReferencePatchInfo>[type.GenericArguments.Length];
                    for (int i = 0; i < type.GenericArguments.Length; i++)
                    {
                        res.GenericArguments[i] = new KeyValuePair<string, TypeReferencePatchInfo>(type.GenericArguments[i].Key, Create(type.GenericArguments[i].Value, module, internalRefs));
                    }
                    return res;
                }
                else
                    return Create(module.ImportReference(((CLRType)type).TypeForCLR), internalRefs);
            }
        }

        public static TypeReferencePatchInfo Create(TypeReference def, HashSet<MemberReference> internalRefs)
        {
            return Create(def, internalRefs, resolveNames: true);
        }

        internal static TypeReferencePatchInfo CreateRuntimeSignature(TypeReference def)
        {
            return Create(def, null, resolveNames: false);
        }

        static TypeReferencePatchInfo Create(TypeReference def, HashSet<MemberReference> internalRefs, bool resolveNames)
        {
            TypeReferencePatchInfo result = new TypeReferencePatchInfo();
            // The runtime binds modreq signatures through their unmodified element type.
            // The metadata image retains the modifier for reflection.
            if (def is RequiredModifierType required)
                return Create(required.ElementType, internalRefs, resolveNames);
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
                result.GenericArguments = new KeyValuePair<string, TypeReferencePatchInfo>[git.GenericArguments.Count];
                for (int i = 0; i < git.GenericArguments.Count; i++)
                {
                    result.GenericArguments[i] = new KeyValuePair<string, TypeReferencePatchInfo>(git.ElementType.GenericParameters[i].Name, Create(git.GenericArguments[i], internalRefs, resolveNames));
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
                    result.AssemblyIdentity = def.Scope is AssemblyNameReference assembly
                        ? assembly.FullName : (def.Scope as ModuleDefinition)?.Assembly.Name.FullName;
                    result.Name = resolveNames ? def.GetSafeFullNames() : def.FullName.Replace('/', '+');
                    result.IsInternal = internalRefs != null && (internalRefs.Contains(def) || internalRefs.Contains(def.Resolve()));
                }
            }
            return result;
        }
        public void WriteToStream(BinaryWriter bw)
        {
            if (bw is PooledMetadataWriter pool && !pool.BeginSignature(this)) return;
            // Preserve the original 0/1 bytes for ordinary, by-ref and vector types.
            bw.Write((byte)(IsPointer ? 2 : IsByReference ? 1 : 0));
            bw.Write(AssemblyIdentity != null);
            if (AssemblyIdentity != null) bw.Write(AssemblyIdentity);
            bw.Write(ArrayRank);
            bw.Write(IsGenericParameter);
            bw.Write(IsGenericInstance);
            bw.Write(IsInternal);
            if (IsByReference || IsPointer || IsArray)
            {
                ElementType.WriteToStream(bw);
            }
            else if (IsGenericParameter)
            {
                bw.Write(MethodParameter);
                bw.Write(GenericPosition);
                bw.Write(Name);
            }
            else if (IsGenericInstance)
            {
                ElementType.WriteToStream(bw);
                bw.Write(GenericArguments.Length);
                for(int i = 0;i< GenericArguments.Length;i++)
                {
                    var arg = GenericArguments[i];
                    bw.Write(arg.Key);
                    arg.Value.WriteToStream(bw);
                }
            }
            else
            {
                bw.Write(Name);
            }
        }

        public static TypeReferencePatchInfo FromStream(BinaryReader br)
            => br is PooledMetadataReader pool ? pool.ReadSignature() : ReadRecord(br);

        internal static TypeReferencePatchInfo ReadRecord(BinaryReader br)
        {
            TypeReferencePatchInfo info = new TypeReferencePatchInfo();
            byte indirection = br.ReadByte();
            info.IsByReference = indirection == 1;
            info.IsPointer = indirection == 2;
            if (br.ReadBoolean()) info.AssemblyIdentity = br.ReadString();
            info.ArrayRank = br.ReadByte();
            if (indirection > 2 || (indirection != 0 && info.IsArray))
#if DEBUG
                throw new InvalidDataException("Invalid ILRN type indirection");
#else
                throw new InvalidDataException();
#endif
            info.IsGenericParameter = br.ReadBoolean();
            info.IsGenericInstance = br.ReadBoolean();
            info.IsInternal = br.ReadBoolean();
            if (info.IsByReference || info.IsPointer || info.IsArray)
            {
                info.ElementType = FromStream(br);
            }
            else if (info.IsGenericParameter)
            {
                info.MethodParameter = br.ReadBoolean();
                info.GenericPosition = br.ReadInt32();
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
                info.GenericArguments = new KeyValuePair<string, TypeReferencePatchInfo>[cnt];
                for (int i = 0; i < info.GenericArguments.Length; i++)
                {
                    info.GenericArguments[i] = new KeyValuePair<string, TypeReferencePatchInfo>(br.ReadString(), FromStream(br));
                }
            }
            else
            {
                info.name = MetadataName.Read(br);
            }
            return info;
        }
    }
    public class AssemblyHashInfo
    {
#if ENABLE_NEO_MODE
        const int AssemblyHashMagic = 0x4e484131;
#else
        const int AssemblyHashMagic = 0x58883553;
#endif
        const short Version = 1;
        public string Name { get; set; }
        public string Hash { get; set; }
        public TypeHashInfo[] Types { get; set; }

        public int Index { get; set; }

        public int TypeCount { get; set; }
        public int MethodCount { get; set; }

        public AssemblyDefinition Assembly { get; private set; }

        public static AssemblyHashInfo BuildHashInfo(AssemblyDefinition asm, IPatchSettings settings)
        {
            AssemblyHashInfo info = new AssemblyHashInfo();
            info.Name = asm.FullName;
            info.Assembly = asm;
            int typeIdx = 0, methodIdx = 0, fieldIdx = 1;//Field Starts with 1 to distinguish fields without index

            var mainModule = asm.MainModule;
            mainModule.FixClosureNameConsistency(settings);
            if (mainModule.HasTypes)
            {
                List<TypeHashInfo> types = new List<TypeHashInfo>();
                foreach (var i in mainModule.Types)
                {
                    AddTypeInfo(i, types, ref typeIdx, ref fieldIdx, ref methodIdx, false, settings);
                }
                info.Types = types.ToArray();
            }

            info.TypeCount = typeIdx;
            info.MethodCount = methodIdx;
            MD5 md5 = MD5.Create();
            MemoryStream ms = new MemoryStream();
            BinaryWriter bw = new BinaryWriter(ms);
#if ENABLE_NEO_MODE
            // Bind the injected assembly to this format without changing its public type name.
            bw.Write(AssemblyHashMagic);
            bw.Write(Version);
#endif
            foreach (var i in info.Types)
            {
                bw.Write(i.Index);
                bw.Write(i.Hash);
                foreach (var j in i.Methods)
                {
                    bw.Write(j.Index);
                    bw.Write(j.FullHash);
                }
            }
            info.Hash = Convert.ToBase64String(md5.ComputeHash(ms.GetBuffer(), 0, (int)ms.Position));
            md5.Dispose();
            return info;
        }

        static void AddTypeInfo(TypeDefinition type, List<TypeHashInfo> types, ref int typeIdx, ref int fieldIdx, ref int methodIdx, bool forceInclude, IPatchSettings settings)
        {
            bool shouldIncludeBySetting = settings !=null? settings.ShouldTypeIncludeInPatch(type) : false;
            bool isIgnore = false;
            bool shoudInclude = type.ShouldIncludeInPatch(out isIgnore) || forceInclude || shouldIncludeBySetting;
            shoudInclude &= !type.IsDelegate() && !type.IsInterface && !type.IsEnum && !isIgnore;
            if (shoudInclude)
                types.Add(TypeHashInfo.BuildHashInfo(type, ref typeIdx, ref fieldIdx, ref methodIdx, settings));
            if (!isIgnore)
            {
                foreach (var t in type.NestedTypes)
                {
                    AddTypeInfo(t, types, ref typeIdx, ref fieldIdx, ref methodIdx, shoudInclude, settings);
                }
            }
        }

        public void WriteToStream(Stream stream)
        {
            BinaryWriter bw = new BinaryWriter(stream);

            bw.Write(AssemblyHashMagic);
            bw.Write(Version);
            bw.Write(Name);
            bw.Write(Convert.FromBase64String(Hash));
            bw.Write(Index);
            bw.Write(TypeCount);
            bw.Write(MethodCount);
            bw.Write(Types.Length);
            foreach (var i in Types)
            {
                i.WriteToStream(bw);
            }
        }

        public static AssemblyHashInfo FromStream(Stream stream)
        {
            BinaryReader br = new BinaryReader(stream);
            if (br.ReadInt32() != AssemblyHashMagic)
                throw new NotSupportedException("Wrong Hash File Magic");
            if (br.ReadInt16() != Version)
                throw new NotSupportedException("Incorrect Hash File Version");
            AssemblyHashInfo info = new AssemblyHashInfo();
            info.Name = br.ReadString();
            info.Hash = Convert.ToBase64String(br.ReadBytes(16));
            info.Index = br.ReadInt32();
            info.TypeCount = br.ReadInt32();
            info.MethodCount = br.ReadInt32();
            int cnt = br.ReadInt32();
            info.Types = new TypeHashInfo[cnt];
            for (int i = 0; i < cnt; i++)
            {
                info.Types[i] = TypeHashInfo.FromStream(br);
            }
            return info;
        }
    }

    public struct TypeHashInfo
    {
        public TypeDefinition Definition { get; set; }
        public string Hash { get; set; }

        public int Index { get; set; }
        public string Name { get; set; }
        public string Namespace { get; set; }

        public string AliasName { get; set; }
        public FieldHashInfo[] Fields { get; set; }

        public MethodHashInfo[] Methods { get; set; }

        static void GetBaseTypeFields(TypeDefinition type, ref List<FieldReference> fields, IPatchSettings settings, Dictionary<TypeReference, TypeReference> genericArguments = null)
        {
            if (type.BaseType == null)
                return;
            var baseType = type.BaseType.Resolve();
            bool isGenericInstance = false;
            if (type.BaseType.IsGenericInstance)
            {
                isGenericInstance = true;
                if (genericArguments == null)
                {
                    genericArguments = new Dictionary<TypeReference, TypeReference>();
                }
                var gi = type.BaseType as GenericInstanceType;
                var gp = gi.Resolve().GenericParameters;
                var ga = gi.GenericArguments;
                for (int i = 0; i < gp.Count; i++)
                {
                    genericArguments[gp[i]] = ga[i];
                }
            }
            if (baseType == null || (baseType.ShouldIncludeInPatch(out var isIgnore) && !isIgnore))
                return;
            if (settings != null && settings.ShouldTypeIncludeInPatch(baseType))
                return;
            if (type.IsDelegate() && type.IsInterface && !type.IsEnum)
                return;
            if (baseType.Fields.Count > 0)
            {
                if(fields == null)
                    fields = new List<FieldReference>();
                foreach (var i in baseType.Fields)
                {
                    if (i.IsPublic || i.IsFamily || i.IsAssembly || i.IsFamilyOrAssembly || i.IsFamilyAndAssembly)
                    {
                        if (isGenericInstance)
                        {
                            fields.Add(new FieldReference(i.Name, i.FieldType, type.BaseType));
                        }
                        else
                            fields.Add(i);
                    }
                }
            }
            GetBaseTypeFields(baseType, ref fields, settings, genericArguments);
        }
        

        public static TypeHashInfo BuildHashInfo(TypeDefinition type, ref int typeIdx, ref int fieldIdx, ref int methodIdx, IPatchSettings settings)
        {
            MD5 md5 = MD5.Create();
            MemoryStream ms = new MemoryStream();
            BinaryWriter bw = new BinaryWriter(ms);
            TypeHashInfo info = new TypeHashInfo();
            info.Definition = type;

            type.GetTypeNames(out var namesp, out var name);
            info.Name = name;
            info.Namespace = namesp;
            info.Index = typeIdx++;
            List<FieldReference> baseFields = null;
            GetBaseTypeFields(type, ref baseFields, settings);
            int baseFieldCnt = baseFields != null ? baseFields.Count : 0;
            info.Fields = new FieldHashInfo[type.Fields.Count + baseFieldCnt];
            for (int i = 0; i < type.Fields.Count; i++)
            {
                var f = type.Fields[i];
                info.Fields[i] = new FieldHashInfo()
                {
                    Definition = f,
                    Name = f.Name,
                    Hash = f.ComputeFieldHash(bw, md5),
                    Index = fieldIdx++,
                };
            }
            for (int i = 0; i < baseFieldCnt; i++)
            {
                var f = baseFields[i];
                info.Fields[i + type.Fields.Count] = new FieldHashInfo()
                {
                    Definition = f,
                    Name = f.Name,
                    IsForeign = true,
                    Hash = f.ComputeFieldHash(bw, md5),
                    Index = fieldIdx++,
                };
            }
            info.Hash = type.ComputeFieldsHash(bw, md5);
            List<MethodHashInfo> methods = new List<MethodHashInfo>();
            for (int i = 0; i < type.Methods.Count; i++)
            {
                var m = type.Methods[i];
                if (m.ShouldIncludeInPatch())
                {
                    methods.Add(new MethodHashInfo()
                    {
                        Definition = m,
                        DeclaringType = m.DeclaringType.FullName,
                        Name = m.Name,
                        Hash = m.ComputeHash(bw, md5, false),
                        FullHash = m.ComputeHash(bw, md5, true),
                        Index = methodIdx++,
                    });
                }
            }
            info.Methods = methods.ToArray();
            md5.Dispose();
            return info;
        }

        public FieldHashInfo FindField(string fieldName)
        {
            return Fields.Where((f) => f.Name == fieldName).FirstOrDefault();
        }

        public MethodHashInfo FindMethod(string methodHash)
        {
            return Methods.Where((m) => m.Hash == methodHash).FirstOrDefault();
        }

        public void WriteToStream(BinaryWriter bw)
        {
            bw.Write(Name);
            bw.Write(Namespace);
            bool hasAliasName = !string.IsNullOrEmpty(AliasName);
            bw.Write(hasAliasName);
            if (hasAliasName)
            {
                bw.Write(AliasName);
            }
            bw.Write(Index);
            bw.Write(Convert.FromBase64String(Hash));
            bw.Write(Fields.Length);
            foreach (var i in Fields)
            {
                i.WriteToStream(bw);
            }
            bw.Write(Methods.Length);
            foreach (var m in Methods)
            {
                m.WriteToStream(bw);
            }
        }

        public static TypeHashInfo FromStream(BinaryReader br)
        {
            var info = new TypeHashInfo();
            info.Name = br.ReadString();
            info.Namespace = br.ReadString();
            if (br.ReadBoolean())
                info.AliasName = br.ReadString();
            info.Index = br.ReadInt32();
            info.Hash = Convert.ToBase64String(br.ReadBytes(16));
            int cnt = br.ReadInt32();
            info.Fields = new FieldHashInfo[cnt];
            for (int i = 0; i < cnt; i++)
            {
                info.Fields[i] = FieldHashInfo.FromStream(br);
            }
            cnt = br.ReadInt32();
            info.Methods = new MethodHashInfo[cnt];
            for (int i = 0; i < cnt; i++)
            {
                info.Methods[i] = MethodHashInfo.FromStream(br);
            }
            return info;
        }
    }

    public struct FieldHashInfo
    {
        public FieldReference Definition { get; set; }
        public string Hash { get; set; }
        public string Name { get; set; }
        public int Index { get; set; }
        public bool IsForeign { get; set; }

        public void WriteToStream(BinaryWriter bw)
        {
            bw.Write(Name);
            bw.Write(Convert.FromBase64String(Hash));
            bw.Write(Index);
            bw.Write(IsForeign);
        }

        public static FieldHashInfo FromStream(BinaryReader br)
        {
            var info = new FieldHashInfo();
            info.Name = br.ReadString();
            info.Hash = Convert.ToBase64String(br.ReadBytes(16));
            info.Index = br.ReadInt32();
            info.IsForeign = br.ReadBoolean();
            return info;
        }
    }

    public struct MethodHashInfo
    {
        public int Index { get; set; }
        public MethodDefinition Definition { get; set; }
        public string DeclaringType { get; set; }

        public string Name { get; set; }
        public string Hash { get; set; }
        public string FullHash { get; set; }

        public void WriteToStream(BinaryWriter bw)
        {
            bw.Write(Name);
            bw.Write(Index);
            bw.Write(DeclaringType);
            bw.Write(Convert.FromBase64String(Hash));
            bw.Write(Convert.FromBase64String(FullHash));
        }
        public static MethodHashInfo FromStream(BinaryReader br)
        {
            var info = new MethodHashInfo();
            info.Name = br.ReadString();
            info.Index = br.ReadInt32();
            info.DeclaringType = br.ReadString();
            info.Hash = Convert.ToBase64String(br.ReadBytes(16));
            info.FullHash = Convert.ToBase64String(br.ReadBytes(16));
            return info;
        }
    }
}
