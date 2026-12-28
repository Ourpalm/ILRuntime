using System;
using System.Diagnostics;
using System.IO;

namespace ILRuntimeTest.TestFramework
{
    internal static class NeoFixture
    {
        internal static void Load(ILRuntime.Runtime.Enviorment.AppDomain domain, MemoryStream bytes)
        {
#if ILRUNTIME_PRECOMPILED_ONLY
            // The AOT client cannot translate the CIL emitted by the test host.
            // Use the same standalone producer and key as the main test assembly.
            string compiler = Environment.GetEnvironmentVariable("ILRUNTIME_TEST_COMPILER")
                ?? throw new InvalidOperationException("Set ILRUNTIME_TEST_COMPILER to ilrtc-neo.");
            string key = Environment.GetEnvironmentVariable("ILRUNTIME_TEST_METADATA_KEY");
            string dll = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".dll");
            string ilc = Path.ChangeExtension(dll, ".ilc");
            try
            {
                File.WriteAllBytes(dll, bytes.ToArray());
                var start = new ProcessStartInfo(compiler) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
                start.ArgumentList.Add(dll);
                start.ArgumentList.Add("-r");
                start.ArgumentList.Add(AppContext.BaseDirectory);
                if (key != null)
                {
                    start.ArgumentList.Add("--metadata-key");
                    start.ArgumentList.Add(key);
                }
                using var process = Process.Start(start);
                string error = process.StandardError.ReadToEnd();
                process.WaitForExit();
                if (process.ExitCode != 0) throw new InvalidOperationException($"Neo fixture compilation failed ({process.ExitCode}) {error}");
                using var stream = File.OpenRead(ilc);
                domain.LoadILC(stream, key == null ? null : File.ReadAllBytes(key));
            }
            finally
            {
                File.Delete(dll);
                File.Delete(ilc);
            }
#else
            domain.LoadAssembly(bytes);
#endif
        }
    }
}
