#if ENABLE_NEO_MODE
using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using ILRuntime.CLR.Method;
using Domain = ILRuntime.Runtime.Enviorment.AppDomain;

namespace ILRuntimeTestCLI
{
    internal static class NeoArrayStress
    {
        // Observe a reference field in the array without retaining the array
        // through the probe. Keep the VM alive for the entire collection check.
        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference[] Batch(Domain app, IMethod method, int length, int frequency, Array[] retained)
        {
            var probes = new WeakReference[10000];
            long before = GC.GetAllocatedBytesForCurrentThread();
            var timer = Stopwatch.StartNew();
            for (int i = 0; i < probes.Length; i++)
            {
                object marker = new object();
                probes[i] = new WeakReference(marker);
                bool publish = frequency > 0 && (i + 1) % frequency == 0;
                var result = (Array)app.Invoke(method, null, length, marker, publish);
                if (publish != (result != null)) throw new Exception("Unexpected publication");
                if (retained != null) retained[i] = result;
            }
            timer.Stop();
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Console.Write($"length={length} publishEvery={frequency} retain={retained != null} {bytes / probes.Length} B/op {timer.Elapsed.TotalMilliseconds:F2} ms ");
            return probes;
        }

        static void Check(WeakReference[] probes, int expected)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            int alive = 0;
            foreach (var probe in probes) if (probe.IsAlive) alive++;
            Console.WriteLine($"alive={alive}/{probes.Length}");
            if (alive != expected) throw new Exception($"Expected {expected} live markers");
        }

        internal static void Run(Domain app)
        {
            var method = app.GetType("TestCases.NeoUnsafeTest").GetMethod("StressArray", 3);
            app.Invoke(method, null, 1, new object(), false);
            int[] lengths = { 1, 32 };
            foreach (int frequency in new[] { 0, 2, 1 })
                foreach (int length in lengths)
                    Check(Batch(app, method, length, frequency, null), 0);
            foreach (int length in lengths)
            {
                var kept = new Array[10000];
                var probes = Batch(app, method, length, 1, kept);
                Check(probes, kept.Length);
                Array.Clear(kept, 0, kept.Length);
                Check(probes, 0);
            }
            GC.KeepAlive(app);
        }
    }
}
#endif
