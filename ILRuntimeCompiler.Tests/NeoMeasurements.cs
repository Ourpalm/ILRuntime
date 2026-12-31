using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using ILRuntime.Runtime;
using ILRuntime.Runtime.Enviorment;
using Domain = ILRuntime.Runtime.Enviorment.AppDomain;

static class NeoMeasurements
{
    const string Owner = "TestCases.HotfixPerformance";
    const string Entry = "InstanceCall";
    const int Repetitions = 10;

    record Window(double Milliseconds, long ThreadAllocatedBytes);

    static Window Measure(Action action)
    {
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        action();
        var elapsed = Stopwatch.GetElapsedTime(start);
        return new Window(elapsed.TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - allocated);
    }

    public static void Run(string[] args)
    {
        if (args.Length != 4 || args[3] is not ("cold" or "prewarm"))
            throw new ArgumentException("--measure <host directory> <TestCases.dll|TestCases.ilc> <cold|prewarm>");
        bool ilc = Path.GetExtension(args[2]).ToLowerInvariant() switch
        {
            ".dll" => false,
            ".ilc" => true,
            _ => throw new ArgumentException(args[2])
        };
        foreach (string name in new[] { "LitJson", "HotfixAOT" })
            Assembly.LoadFrom(Path.Combine(args[1], name + ".dll"));
        var host = Assembly.LoadFrom(Path.Combine(args[1], "ILRuntimeTestBase.dll"));
        using var input = File.OpenRead(args[2]);
        var runtime = new Domain(ILRuntimeJITFlags.JITImmediately);
        try
        {
            // Both inputs are measured without symbols or protection.
            Action load = () => runtime.LoadAssembly(input, precompiledAsm: ilc);
            long before = GC.GetTotalMemory(true);
            var loading = Measure(load);
            long retained = GC.GetTotalMemory(true) - before;
            host.GetType("ILRuntimeTest.TestFramework.ILRuntimeHelper", true).GetMethod("Init").Invoke(null, new[] { runtime });
            host.GetType("ILRuntime.Runtime.Generated.CLRBindings", true).GetMethod("Initialize").Invoke(null, new[] { runtime });
            runtime.InitializeBindings();

            void Invoke()
            {
                if ((int)runtime.Invoke(Owner, Entry, null) != 500000)
                    throw new InvalidOperationException("Unexpected InstanceCall operation count");
            }

            var targets = new[] { new PrewarmInfo { TypeName = Owner, MethodNames = new[] { Entry } } };
            bool prewarm = args[3] == "prewarm";
            var first = prewarm ? Measure(() => runtime.Prewarm(targets, recursive: false)) : Measure(Invoke);
            for (int i = 0; i < Repetitions; i++) Invoke();
            var steady = Measure(() =>
            {
                for (int i = 0; i < Repetitions; i++) Invoke();
            });
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                Input = Path.GetFileName(args[2]), Bytes = input.Length, Symbols = false,
                Method = Owner + "." + Entry, Phase = args[3], Recursive = false,
                Load = loading, RetainedManagedBytes = retained, First = first,
                WarmupCalls = Repetitions, Calls = Repetitions, Steady = steady,
                CallsPerSecond = Repetitions * 1000 / steady.Milliseconds
            }));
        }
        finally { runtime.Dispose(); }
    }
}
