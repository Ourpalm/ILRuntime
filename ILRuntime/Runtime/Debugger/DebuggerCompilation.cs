using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ILRuntime.CLR.Method;
using ILRuntime.Runtime.Debugger.Protocol;

namespace ILRuntime.Runtime.Debugger
{
    sealed partial class DebuggerEvaluation
    {
        internal UsingInfo[] FrameImports;
        string compilationId;
        readonly Dictionary<Guid, Func<byte[]>> metadata = new Dictionary<Guid, Func<byte[]>>();
        const string SnippetPrefix = "ILRuntime_DebugEval_";

        // Transfer only the ECMA-335 metadata root. Do not send method bodies or resources.
        static byte[] ReadMetadata(Stream image)
        {
            lock (image)
            {
                long saved = image.Position;
                try
                {
                    using (var reader = new BinaryReader(image, Encoding.UTF8, true))
                    {
                        image.Position = 0x3c;
                        image.Position = reader.ReadUInt32();
                        if (reader.ReadUInt32() != 0x4550) throw new InvalidDataException("Invalid PE signature.");
                        reader.ReadUInt16();
                        int count = reader.ReadUInt16();
                        image.Position += 12;
                        int optionalSize = reader.ReadUInt16();
                        reader.ReadUInt16();
                        long optional = image.Position;
                        int magic = reader.ReadUInt16();
                        if (magic != 0x10b && magic != 0x20b) throw new InvalidDataException("Invalid optional header.");
                        long FileOffset(uint rva)
                        {
                            for (int n = 0; n < count; n++)
                            {
                                image.Position = optional + optionalSize + n * 40 + 12;
                                uint start = reader.ReadUInt32(), size = reader.ReadUInt32();
                                if (rva >= start && rva - start < size) return (long)reader.ReadUInt32() + (rva - start);
                            }
                            throw new InvalidDataException("Metadata RVA outside PE sections.");
                        }
                        image.Position = optional + (magic == 0x10b ? 96 : 112) + 14 * 8;
                        image.Position = FileOffset(reader.ReadUInt32()) + 8;
                        uint address = reader.ReadUInt32();
                        int length = reader.ReadInt32();
                        image.Position = FileOffset(address);
                        var bytes = reader.ReadBytes(length);
                        if (bytes.Length != length) throw new EndOfStreamException();
                        return bytes;
                    }
                }
                finally { image.Position = saved; }
            }
        }

        void SendContext(BinaryWriter w)
        {
            compilationId = Guid.NewGuid().ToString("N");
            w.Write(compilationId);
            var variables = context?.LocalVariables ?? Array.Empty<VariableInfo>();
            w.Write(variables.Length);
            foreach (var variable in variables)
            {
                w.Write(variable.Name);
                w.Write(Canonical(variable.ValueObjType.FullName));
            }
            var usings = FrameImports ?? service.UsingInfosContext ?? Array.Empty<UsingInfo>();
            w.Write(usings.Length);
            foreach (var item in usings)
            {
                w.Write(item.Alias ?? "");
                w.Write(item.Name);
            }
            var domain = service.AppDomain;
            metadata.Clear();
            var identities = new Dictionary<Guid, string>();
            foreach (var module in domain.LoadedModules)
            {
                if (module.Assembly.Name.Name.StartsWith(SnippetPrefix, StringComparison.Ordinal)) continue;
                identities.Add(module.Mvid, module.Assembly.Name.FullName);
                metadata.Add(module.Mvid, () =>
                {
                    if (domain.DebugDeclarations.TryGetValue(module.Mvid, out var export)) return export();
                    if (!domain.DebugModuleStreams.TryGetValue(module.Mvid, out var stream) || !stream.CanRead || !stream.CanSeek)
                        return null;
                    return ReadMetadata(stream);
                });
            }
            foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies())
            {
                var id = asm.ManifestModule.ModuleVersionId;
                if (identities.ContainsKey(id)) continue;
                identities.Add(id, asm.FullName);
                metadata.Add(id, () =>
                {
                    if (asm.IsDynamic || string.IsNullOrEmpty(asm.Location) || !File.Exists(asm.Location)) return null;
                    using (var stream = File.OpenRead(asm.Location)) return ReadMetadata(stream);
                });
            }
            w.Write(identities.Count);
            foreach (var item in identities.OrderBy(x => x.Key))
            {
                w.Write(item.Key.ToString("N"));
                w.Write(item.Value);
            }
        }

        void ValidateCompilation(BinaryReader r)
        {
            if (r.ReadString() != compilationId) throw new StaleContext();
        }

        void SendMetadata(BinaryReader r, BinaryWriter w)
        {
            ValidateCompilation(r);
            for (int n = r.ReadInt32(); n > 0; n--)
            {
                var bytes = metadata[Guid.ParseExact(r.ReadString(), "N")]();
                if (bytes == null) { w.Write(-1); continue; }
                w.Write(bytes.Length);
                w.Write(bytes);
            }
        }

        void RunSnippet(BinaryReader r, BinaryWriter w)
        {
            ValidateCompilation(r);
            compilationId = null;
            var domain = service.AppDomain;
            string key = r.ReadString();
            int count = r.ReadInt32();
            bool report = r.ReadBoolean();
            var args = new object[count + (report ? 1 : 0)];
            if (report) args[count] = invocation.Report = new CliReport();
            for (int i = 0; i < count; i++)
            {
                string name = r.ReadString();
                var local = context.LocalVariables.Single(v => v.Name == name);
                var info = service.ResolveVariable(thread, frame, new VariableReference {
                    Type = VariableTypes.Normal, Name = name, Address = local.Address, ValueType = local.ValueObjType
                }, out args[i]);
                if (info.Type != VariableTypes.Normal) throw new InvalidOperationException(info.Value);
            }
            if (!domain.DebugSnippets.TryGetValue(key, out var method))
            {
                var image = r.ReadBytes(r.ReadInt32());
                domain.LoadAssembly(new MemoryStream(image, false));
                var type = domain.LoadedTypes[SnippetPrefix + key + ".Snippet"];
                method = (ILMethod)type.GetMethod("Run", args.Length);
                domain.DebugSnippets.Add(key, method);
            }
            object result;
            try { result = Invoke(() => domain.Invoke(method, null, args)); }
            finally { if (report) invocation.Report.Closed = true; }
            Write(w, new Target(result, method.ReturnType.ReflectionType));
        }
    }
}
