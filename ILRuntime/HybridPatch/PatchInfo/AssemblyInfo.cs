using ILRuntime.Metadata;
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
    internal sealed class AssemblyPatchInfo : PrecompiledAssembly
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

    internal class AssemblyHashInfo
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

    internal struct TypeHashInfo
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

    internal struct FieldHashInfo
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

    internal struct MethodHashInfo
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
