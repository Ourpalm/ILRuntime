using System.Security.Cryptography;
using System.Text;
using System.Reflection;
using ILRuntime;
using ILRuntime.Hybrid;

static class ProtectionTests
{
    internal static void CheckPool(Type type, byte[] key, ILRuntime.Runtime.Enviorment.AppDomain domain)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var pool = type.GetMethod("Create", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { key });
        var bytes = Encoding.UTF8.GetBytes("shared record");
        var encrypt = type.GetMethod("Encrypt", flags).CreateDelegate<Func<byte[], int, int, byte[]>>(pool);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        void WriteRecord(byte[] cipher)
        {
            writer.Write7BitEncodedInt(cipher.Length / 8);
            writer.Write(cipher);
        }
        WriteRecord(encrypt(bytes, 0, bytes.Length));
        writer.Write7BitEncodedInt(1);
        var samples = Enumerable.Range(0, 65).Select(i => new string('x', i)).Append("名字😀").Append(new string('y', 8192)).ToArray();
        foreach (string sample in samples)
        {
            var plain = Encoding.UTF8.GetBytes(sample);
            WriteRecord(encrypt(plain, 0, plain.Length));
        }
        // Independently produce invalid PKCS7 tails to exercise the pooled decoder.
        using var aes = Aes.Create();
        aes.Key = HKDF.DeriveKey(HashAlgorithmName.SHA256, key, 32,
            Encoding.ASCII.GetBytes("ILRN-v2"), Encoding.ASCII.GetBytes("AES-256-CBC"));
        foreach (byte last in new byte[] { 0, 17, 2 })
        {
            var block = new byte[16];
            block[15] = last;
            aes.GenerateIV();
            WriteRecord(aes.IV.Concat(aes.EncryptCbc(block, aes.IV, PaddingMode.None)).ToArray());
        }
        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        var read = type.GetMethod("ReadRecord", flags).CreateDelegate<Func<BinaryReader, int>>(pool);
        if (read(reader) != 0 || read(reader) != 0) throw new Exception("Record deduplication");
        for (int i = 1; i <= samples.Length + 3; i++)
            if (read(reader) != i) throw new Exception("Record index");
        type.GetField("Literals", flags).SetValue(pool, new[] { 0 });
        Func<object, int, long> bind;
        Func<long, string> get;
        if (domain.IsNeoMode)
        {
            var table = type.Assembly.GetType("ILRuntime.CLR.TypeSystem.NeoModuleIndices", true);
            var indices = Activator.CreateInstance(table, flags, null, new object[] { null, pool, 0, 0, 0 }, null);
            var readString = table.GetMethod("GetString", flags).CreateDelegate<Func<int, string>>(indices);
            bind = (_, index) => index;
            get = index => readString(checked((int)index));
        }
        else
        {
            bind = domain.GetType().GetMethod("BindString", flags).CreateDelegate<Func<object, int, long>>(domain);
            get = domain.GetType().GetMethod("GetString", flags).CreateDelegate<Func<long, string>>(domain);
        }
        var blob = type.GetMethod("GetBlob", flags).CreateDelegate<Func<int, byte[]>>(pool);
        var text = type.GetMethod("GetString", flags).CreateDelegate<Func<int, string>>(pool);
        var tokens = new long[64];
        var texts = new string[64];
        var blobs = new byte[64][];
        Parallel.For(0, tokens.Length, i =>
        {
            tokens[i] = bind(pool, 0);
            texts[i] = get(tokens[i]);
            blobs[i] = blob(0);
        });
        if (texts[0] != "shared record" || !bytes.SequenceEqual(blobs[0]) ||
            tokens.Any(t => t != tokens[0]) || texts.Any(t => !ReferenceEquals(t, texts[0])) ||
            blobs.Any(b => !ReferenceEquals(b, blobs[0]))) throw new Exception("Concurrent record publication");
        // Parallel.For may have run the getter only on worker threads.
        // Warm up the measuring thread before checking steady-state allocations.
        for (int i = 0; i < 10000; i++) get(tokens[0]);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++)
            if (!ReferenceEquals(get(tokens[0]), texts[0])) throw new Exception("Uncached token");
        if (GC.GetAllocatedBytesForCurrentThread() != before) throw new Exception("Allocation on ldstr fast path");
        for (int i = samples.Length + 1; i <= samples.Length + 3; i++)
        {
            try { blob(i); throw new Exception("Invalid padding accepted"); }
            catch (CryptographicException) { }
        }
        Parallel.For(0, samples.Length, i =>
        {
            var expected = Encoding.UTF8.GetBytes(samples[i]);
            if ((i & 1) == 0 && !expected.SequenceEqual(blob(i + 1))) throw new Exception("Blob first");
            if (text(i + 1) != samples[i] || !expected.SequenceEqual(blob(i + 1)))
                throw new Exception("Shared decoder corrupted a record");
        });
        if (!bytes.SequenceEqual(blobs[0])) throw new Exception("Blob aliases scratch");
        if (((byte[])type.GetField("scratch", flags).GetValue(pool)).Any(b => b != 0))
            throw new Exception("Plaintext retained in scratch");
    }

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
        if (module.GetTypeReferences().Any(t => t.FullName == "System.Lazy`1"))
            throw new Exception("Runtime references System.Lazy");
#if ILRUNTIME_HARDENED && ILRUNTIME_PRECOMPILED_ONLY
        if (loader.Methods.Any(m => m.Name.StartsWith("Write") || m.Name.StartsWith("Validate") || m.Name == "BuildMetadata"))
            throw new Exception("Unexpected writer or validator in hardened AOT runtime");
#endif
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
        if (literals.Contains("Invalid token manifest in ")) throw new Exception("Legacy token manifest reader retained");
        foreach (var text in new[] { "Invalid ILRN section offset", "switch target" })
        {
#if DEBUG
#if ILRUNTIME_HARDENED && ILRUNTIME_PRECOMPILED_ONLY
            if (text == "switch target") continue;
#endif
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
#if ILRUNTIME_HARDENED
            if (data[11] != 0x40) throw new Exception("Expected opcode-only header");
            Reject<NotSupportedException>(Change(16), null);
            Reject<NotSupportedException>(Change(11), null);
            Reject<NotSupportedException>(data, new byte[32]);
#endif
            Reject<EndOfStreamException>(data[..^1], null);
            var protectedHeader = (byte[])data.Clone();
            protectedHeader[11] |= 128;
            Reject<NotSupportedException>(protectedHeader, null);
            return;
        }

        if (data[7] == 2) Reject<NotSupportedException>(data, null);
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
        using var source = File.OpenRead(path);
        var patch = AssemblyPatch.LoadFromStream(source, key);
        var info = (AssemblyPatchInfo)typeof(AssemblyPatch).GetField("patchInfo",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(patch);
        var property = typeof(AssemblyPatchInfo).GetProperty("BaseHash");
        var hash = Convert.FromBase64String(info.BaseHash);
        hash[0] ^= 1;
        property.SetValue(info, Convert.ToBase64String(hash));
        if (patch.CanApplyPatch(host)) throw new Exception("Wrong base accepted");
    }
}
