using System.Security.Cryptography;
using System.Text;
using ILRuntime;
using ILRuntime.Hybrid;

static class ProtectionTests
{
    static void Reject<T>(byte[] data, byte[] key) where T : Exception
    {
        using var reader = new BinaryReader(new MemoryStream(data));
        try { PrecompiledAssembly.FromStream(reader, key); }
        catch (T) { return; }
        throw new Exception("Expected " + typeof(T).Name);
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
        Reject<NotSupportedException>(old, key);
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
        Reject<CryptographicException>(data, wrong);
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
        Reject<NotSupportedException>(different, key);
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
