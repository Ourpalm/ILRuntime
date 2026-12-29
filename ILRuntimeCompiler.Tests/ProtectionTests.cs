using System.Security.Cryptography;
using System.Text;
using ILRuntime;
using ILRuntime.Hybrid;

static class ProtectionTests
{
    internal static void CheckDiagnostic(Exception error, string detail)
    {
#if DEBUG
        if (!error.Message.Contains(detail, StringComparison.Ordinal))
            throw new Exception("Missing DEBUG diagnostic: " + detail, error);
#else
        if (error.Message.Contains(detail, StringComparison.Ordinal))
            throw new Exception("Unexpected release diagnostic: " + detail, error);
#endif
    }

    static void Reject<T>(byte[] data, byte[] key, string detail = null) where T : Exception
    {
        using var reader = new BinaryReader(new MemoryStream(data));
        try { PrecompiledAssembly.FromStream(reader, key); }
        catch (T error)
        {
            if (detail != null) CheckDiagnostic(error, detail);
            return;
        }
        throw new Exception("Expected " + typeof(T).Name);
    }

    public static void CheckAssembly(string path, byte[] key)
    {
        CheckFile(path, key);
#if ILRUNTIME_HARDENED
        var opcodes = typeof(PrecompiledAssembly).Assembly.GetType("ILRuntime.Runtime.Intepreter.OpCodes.OpCodeREnum", true);
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        var ids = opcodes.GetFields(flags).Where(f => f.IsLiteral && f.FieldType == typeof(int))
            .Select(f => (int)f.GetRawConstantValue()).OrderBy(i => i).ToArray();
        if (ids.Length == 0 || !ids.SequenceEqual(Enumerable.Range(0, ids.Length)))
            throw new Exception("Hardened opcode IDs must be a dense permutation starting at zero");
        var isDefined = opcodes.GetMethod("IsDefined", flags).CreateDelegate<Func<int, bool>>();
        if (isDefined(-1) || !isDefined(0) || !isDefined(ids.Length - 1) || isDefined(ids.Length))
            throw new Exception("Invalid opcode range check");
#endif
        // A generic exception message alone does not prove that the original
        // diagnostic strings and index labels were removed from the loader IL.
        using var module = ILRuntime.Mono.Cecil.ModuleDefinition.ReadModule(typeof(PrecompiledAssembly).Assembly.Location);
        var loader = module.GetType(typeof(PrecompiledAssembly).FullName);
#if !DEBUG
        foreach (var method in loader.NestedTypes.Prepend(loader).SelectMany(t => t.Methods).Where(m => m.HasBody))
        foreach (var instruction in method.Body.Instructions)
        {
            if (instruction.OpCode.Code == ILRuntime.Mono.Cecil.Cil.Code.Newobj &&
                instruction.Operand is ILRuntime.Mono.Cecil.MethodReference ctor &&
                (ctor.DeclaringType.FullName == typeof(InvalidDataException).FullName ||
                 ctor.DeclaringType.FullName == typeof(NotSupportedException).FullName) && ctor.HasParameters)
                throw new Exception("Expected a parameterless format exception in " + method.FullName);
        }
#endif
        var literals = loader.NestedTypes.Prepend(loader).SelectMany(t => t.Methods)
            .Where(m => m.HasBody)
            .SelectMany(m => m.Body.Instructions)
            .Where(i => i.OpCode.Code == ILRuntime.Mono.Cecil.Cil.Code.Ldstr)
            .Select(i => (string)i.Operand).ToHashSet();
        foreach (var text in new[] { "Invalid ILRN section offset", "switch target", "Invalid token manifest in " })
        {
#if DEBUG
            if (!literals.Contains(text)) throw new Exception("Missing DEBUG literal: " + text);
#else
            if (literals.Contains(text)) throw new Exception("Release loader contains: " + text);
#endif
        }
        using var input = new BinaryReader(File.OpenRead(path));
        try { AssemblyPatchInfo.FromStream(input, key); throw new Exception("Assembly accepted as patch"); }
        catch (InvalidDataException error) { CheckDiagnostic(error, "Expected an ILRN patch"); }
    }

    public static void CheckFile(string path, byte[] key)
    {
        byte[] data = File.ReadAllBytes(path);
        byte[] Change(int offset)
        {
            var copy = (byte[])data.Clone();
            copy[offset] ^= 1;
            return copy;
        }
        var old = (byte[])data.Clone();
        old[4] = 1;
        Reject<NotSupportedException>(old, key, key == null ? "Expected ILRN v2" : "Expected protected ILRN v2");
        if (key == null)
        {
            Reject<EndOfStreamException>(data[..^1], null);
            var protectedHeader = (byte[])data.Clone();
            protectedHeader[11] |= 128;
            Reject<NotSupportedException>(protectedHeader, null);
            return;
        }

        var wrong = (byte[])key.Clone();
        wrong[0] ^= 1;
        Reject<CryptographicException>(data, wrong, "ILRN authentication failed");
        Reject<CryptographicException>(data[..^1], key);
        var plainHeader = (byte[])data.Clone();
        plainHeader[11] = 0;
        Reject<NotSupportedException>(plainHeader, key);
        int Offset(int section) => BitConverter.ToInt32(data, 36 + 20 * section);
        foreach (int index in new[] { 6, 16, 32, Offset(0), Offset(4), Offset(6), Offset(7), data.Length - 1 })
            Reject<CryptographicException>(Change(index), key);

        // Independent .NET 8 HKDF and one-shot AES APIs verify the portable implementation.
        byte[] Derive(string purpose) => HKDF.DeriveKey(HashAlgorithmName.SHA256, key, 32,
            Encoding.ASCII.GetBytes("ILRN-v2"), Encoding.ASCII.GetBytes(purpose));
        var mac = Derive("HMAC-SHA256");
        byte[] Tag(byte[] bytes) => HMACSHA256.HashData(mac, bytes.AsSpan(0, bytes.Length - 32));
        if (!Tag(data).AsSpan().SequenceEqual(data.AsSpan(data.Length - 32))) throw new Exception("HMAC");
        using var aes = Aes.Create();
        aes.Key = Derive("AES-256-CBC");
        var identity = aes.DecryptCbc(data.AsSpan(Offset(0) + 16, Offset(1) - Offset(0) - 16), data.AsSpan(Offset(0), 16));
        if (identity.Length != BitConverter.ToInt32(data, 44)) throw new Exception("Decoded identity length");
        var different = Change(16);
        Tag(different).CopyTo(different, different.Length - 32);
        Reject<NotSupportedException>(different, key, "ILRN opcode table or target mismatch");
        if (data.AsSpan().IndexOf("uninvoked-literal-7ac8"u8) >= 0) throw new Exception("Plain literal");
    }

    public static void CheckBase(string path, byte[] key, System.Reflection.Assembly host)
    {
        using var reader = new BinaryReader(File.OpenRead(path));
        var info = AssemblyPatchInfo.FromStream(reader, key);
        var property = typeof(AssemblyPatchInfo).GetProperty("BaseHash");
        var hash = Convert.FromBase64String(info.BaseHash);
        hash[0] ^= 1;
        property.SetValue(info, Convert.ToBase64String(hash));
        using var stream = new MemoryStream();
        info.WriteToStream(new BinaryWriter(stream), key);
        stream.Position = 0;
        if (AssemblyPatch.LoadFromStream(stream, key).CanApplyPatch(host)) throw new Exception("Wrong base accepted");
    }
}
