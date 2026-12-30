using System;
using ILRuntime.Metadata;
using System.IO;
using System.Linq;
using HotfixAOT;
using ILRuntime;
using ILRuntime.Hybrid;

namespace ILRuntimeTest.TestBase
{
    internal sealed class PrecompiledAssemblyTests : ITestCase
    {
        readonly string path;
        public string Name => nameof(PrecompiledAssemblyTests);

        public PrecompiledAssemblyTests(string path) => this.path = path;

        // This type is available only in the consumer, never in PatchTool's input.
        struct ConsumerValue
        {
            public IntPtr Pointer;
            public string Text;
        }

#if !ILRUNTIME_HARDENED || !ILRUNTIME_PRECOMPILED_ONLY
        static byte[] Write(PrecompiledAssembly assembly)
        {
            using var data = new MemoryStream();
            using var writer = new BinaryWriter(data);
            assembly.WriteToStream(writer);
            return data.ToArray();
        }

        static PrecompiledAssembly Read(byte[] bytes)
        {
            using var reader = new BinaryReader(new MemoryStream(bytes));
            return PrecompiledAssembly.FromStream(reader);
        }
#endif

        static void Reject<T>(byte[] bytes, int offset) where T : Exception
        {
            var corrupted = (byte[])bytes.Clone();
            corrupted[offset] ^= 1;
            using var stream = new MemoryStream(corrupted);
            try { AssemblyPatch.LoadFromStream(stream); }
            catch (T) { return; }
            throw new Exception("Accepted corrupt ILRN data at offset " + offset);
        }

        public bool RunTest(bool patched)
        {
            var bytes = File.ReadAllBytes(path);
#if !ILRUNTIME_HARDENED || !ILRUNTIME_PRECOMPILED_ONLY
            var patch = (AssemblyPatchInfo)Read(bytes);
            if (!bytes.SequenceEqual(Write(patch))) throw new Exception("Patch roundtrip");
#endif
            Reject<NotSupportedException>(bytes, 0);
            Reject<NotSupportedException>(bytes, 4);
            Reject<NotSupportedException>(bytes, 6);
            Reject<NotSupportedException>(bytes, 8);
            Reject<InvalidDataException>(bytes, 20);
            Reject<NotSupportedException>(bytes, 32);

#if !ILRUNTIME_HARDENED || !ILRUNTIME_PRECOMPILED_ONLY
            var sample = new TypePatchInfo("Sample", "Example", Array.Empty<FieldPatchInfo>(),
                Array.Empty<MethodPatchInfo>(), new PrecompiledTypeLayout(8, 1, new[] { 0 }));
            var complete = new PrecompiledAssembly("Sample", patch.Types.Append(sample).ToArray(),
                patch.TypeReferences, patch.MethodReferences, patch.FieldReferences, patch.StringReferences, patch.JumpTables);
            var file = Write(complete);
            var loaded = Read(file);
            if (loaded is AssemblyPatchInfo || loaded.Types.Last().Layout.PrimitiveBytes != 8 ||
                loaded.Types.Last().Layout.ReferenceCount != 1 || loaded.Types.Last().Layout.VirtualMethods.Single() != 0 ||
                !file.SequenceEqual(Write(loaded))) throw new Exception("Assembly roundtrip");
            sample.Layout.VirtualMethods[0] = complete.MethodReferences.Length;
            try { Write(complete); throw new Exception("Invalid vtable accepted"); }
            catch (InvalidDataException) { }
#endif

            var wrongBase = (byte[])bytes.Clone();
            int sectionCount = BitConverter.ToInt32(bytes, 12);
            int patchOffset = BitConverter.ToInt32(bytes, 16 + (sectionCount - 1) * 20 + 4);
            wrongBase[patchOffset] ^= 1;
            using (var stream = new MemoryStream(wrongBase))
            {
                var mismatch = AssemblyPatch.LoadFromStream(stream);
                if (mismatch.CanApplyPatch(typeof(HotfixClass).Assembly))
                    throw new InvalidDataException("Mismatched patch accepted");
            }
            var text = new PartialGenericPatch<string>("test");
            var number = new PartialGenericPatch<int>(42);
            var target = new HotfixTestGenericMethods();
            for (int i = 0; i < 2; i++)
            {
                if (text.Describe<int>() != 21 || text.Describe<string>() != 22 ||
                    number.Describe<int>() != 11 || number.Describe<string>() != 12)
                    throw new Exception("Generic method cache");
                var value = new ConsumerValue { Pointer = new IntPtr(11), Text = "before" };
                var replacement = new ConsumerValue { Pointer = new IntPtr(22), Text = "after" };
                target.Replace(ref value, out var old, replacement);
                var empty = target.GenericMethod(value);
                if (value.Text != "after" || value.Pointer != new IntPtr(22) || old.Text != "before" ||
                    old.Pointer != new IntPtr(11) || empty.Text != null || empty.Pointer != IntPtr.Zero)
                    throw new Exception("Consumer generic layout");
            }
            Console.WriteLine($"ILRN passed, pointer size = {IntPtr.Size}");
            return true;
        }
    }
}
