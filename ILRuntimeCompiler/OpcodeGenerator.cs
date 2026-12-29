#if !ILRUNTIME_HARDENED
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using ILRuntime.Mono.Cecil.Cil;

namespace ILRuntime
{
    public static class OpcodeGenerator
    {
        public static void Generate(string runtimeDirectory, byte[] psk)
        {
            if (psk.Length != 32) throw new ArgumentException("Expected a 32-byte opcode PSK");
            var type = typeof(PrecompiledAssembly).Assembly.GetType("ILRuntime.Runtime.Intepreter.OpCodes.OpCodeREnum", true);
            var names = Enum.GetNames(type);
            if (names.Length > 1024) throw new InvalidOperationException("Opcode space exhausted");
            using var mac = new HMACSHA256(psk);
            // Keep Legacy's dispatch dense too. The typed Neo extensions follow
            // Call_Redirect, except for EnterCatch which both interpreters use.
            int legacyEnd = (int)Enum.Parse(type, "Call_Redirect");
            int enterCatch = (int)Enum.Parse(type, "EnterCatch");
            var order = Enumerable.Range(0, names.Length)
                .OrderBy(i => i > legacyEnd && i != enterCatch)
                .ThenBy(i => Convert.ToBase64String(mac.ComputeHash(
                    Encoding.ASCII.GetBytes("ILRN2/opcodes/v1/" + i.ToString("X4")))), StringComparer.Ordinal);
            var ids = new int[names.Length];
            int next = 0;
            foreach (var index in order) ids[index] = next++;
            var text = new StringBuilder();
            for (int i = 0; i < names.Length; i++)
                text.Append("        internal const int ").Append(names[i]).Append(" = ").Append(ids[i]).Append(";\n");
            using var sha = SHA256.Create();
            var hash = sha.ComputeHash(Encoding.ASCII.GetBytes(text.ToString()));
            text.Insert(0, "#if ILRUNTIME_HARDENED\nusing ILRuntime.Mono.Cecil.Cil;\nnamespace ILRuntime.Runtime.Intepreter.OpCodes\n{\n    internal static class OpCodeREnum\n    {\n");
            text.Append("        internal static readonly byte[] TableId = { ").Append(string.Join(", ", hash.Take(16))).Append(" };\n");
            text.Append("        internal static bool IsDefined(int value) => (uint)value < ").Append(names.Length).Append(";\n");
            text.Append("#if !ILRUNTIME_PRECOMPILED_ONLY\n        internal static int FromCecil(Code code)\n        {\n            switch (code)\n            {\n");
            foreach (Code code in Enum.GetValues(typeof(Code)))
                text.Append("                case Code.").Append(code).Append(": return ").Append(names[(int)code]).Append(";\n");
            text.Append("                default: throw new System.NotSupportedException(code.ToString());\n            }\n        }\n#endif\n    }\n}\n#endif\n");
            string path = Path.Combine(runtimeDirectory, "Runtime/Intepreter/OpCodes");
            if (!Directory.Exists(path)) throw new DirectoryNotFoundException(path);
            File.WriteAllText(Path.Combine(path, "OpCodeREnum.Generated.cs"), text.ToString(), new UTF8Encoding(false));
        }
    }
}
#endif
