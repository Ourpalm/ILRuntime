using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
#if UNITY_2022_3_OR_NEWER
using UnityEngine;
#endif
using ILRuntime.Hybrid;

public static class SmokeRunner
{
#if UNITY_2022_3_OR_NEWER
    [RuntimeInitializeOnLoadMethod]
    static void Run()
    {
        try
        {
            Verify(Application.streamingAssetsPath);
            Debug.Log("ILRN PLAYER PASSED");
            Application.Quit(0);
        }
        catch (Exception failure)
        {
            Debug.LogException(failure);
            Application.Quit(1);
        }
    }
#else
    public static void Main(string[] args)
    {
        Verify(args[0]);
        Console.WriteLine("ILRN MONO PASSED");
    }
#endif

    static string CachedSecret(ILRuntime.Runtime.Enviorment.AppDomain domain)
    {
        // Read the pool from an executed method without forcing Secret to bind.
        var method = (ILRuntime.CLR.Method.ILMethod)domain.GetType("Example.Child").GetMethod("NameOfField", 0);
        var poolType = typeof(AssemblyPatch).Assembly.GetType("ILRuntime.IlcProtection", true);
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        object pool;
        if (domain.IsNeoMode)
        {
            var indices = method.GetType().GetProperty("ModuleIndices", flags).GetValue(method);
            pool = indices.GetType().GetField("literalPool", flags).GetValue(indices);
        }
        else
        {
            var template = method.GetType().GetProperty("Template", flags).GetValue(method);
            var bindings = (object[])template.GetType().GetField("Bindings", flags).GetValue(template);
            pool = Array.Find(bindings, poolType.IsInstanceOfType);
        }
        if (pool == null) throw new Exception("Missing encrypted literal");
        var records = (Array)poolType.GetField("records", flags).GetValue(pool);
        var text = records.GetType().GetElementType().GetField("Text", flags);
        foreach (var record in records)
            if (text.GetValue(record) is string value && value == "uninvoked-literal-7ac8") return value;
        return null;
    }

    static void Verify(string root)
    {
        var path = Path.Combine(root, "fixture.ilc");
        using var input = File.OpenRead(path);
        var domain = new ILRuntime.Runtime.Enviorment.AppDomain();
        try
        {
            byte[] key = File.ReadAllBytes(Path.Combine(root, "test.bytes"));
            var wrong = (byte[])key.Clone();
            wrong[0] ^= 1;
            using var rejected = File.OpenRead(path);
            var invalid = new ILRuntime.Runtime.Enviorment.AppDomain();
            try
            {
                invalid.SetAssemblyMetadataKey(wrong);
                invalid.LoadAssembly(rejected, precompiledAsm: true);
                throw new Exception("Wrong key accepted");
            }
            catch (CryptographicException)
            {
                Console.WriteLine("Rejected invalid metadata key");
            }
            finally { invalid.Dispose(); }
            domain.SetAssemblyMetadataKey(key);
            domain.LoadAssembly(input, precompiledAsm: true);
            object Call(string method, params object[] args) => domain.Invoke("Example.Data", method, null, args);
            if ((int)Call("Read", 2) != 29 || (int)Call("Read", 3) != 34) throw new Exception("FieldRVA");
            var reflected = domain.GetType("Example.Data").ReflectionType;
            var attr = (ObsoleteAttribute)reflected.GetCustomAttributes(typeof(ObsoleteAttribute), false)[0];
            if (attr.Message != "fixture attribute") throw new Exception("Metadata");
            if ((string)domain.Invoke("Example.Child", "NameOfField", null) != "Number") throw new Exception("NameOfField");
            if (CachedSecret(domain) != null) throw new Exception("Premature literal decryption");
            if ((string)Call("Secret") != "uninvoked-literal-7ac8" ||
                !ReferenceEquals(CachedSecret(domain), Call("Secret")))
                throw new Exception("Literal");
            if (Probe.Add(2, 3) != 5) throw new Exception("Original host");
            AssemblyPatch patch;
            using (var stream = File.OpenRead(Path.Combine(root, "host.patch")))
                patch = AssemblyPatch.LoadFromStream(stream, key);
            patch.PatchAssembly(typeof(Probe).Assembly, domain);
            if (Probe.Add(2, 3) != 6 || (int)Call("Counts") != 1111) throw new Exception("Mixed execution");
        }
        finally { domain.Dispose(); }
    }
}
