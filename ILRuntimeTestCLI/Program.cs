using ILRuntimeTest.TestBase;
using System;
using System.Collections.Generic;
using System.IO;

namespace ILRuntimeTestCLI
{
    class Program
    {
        static int Main(string[] args)
        {
            TestSession session = new TestSession();
            try
            {
                return Run(args, session);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("=== UNHANDLED EXCEPTION ===");
                Console.Error.WriteLine(ex.ToString());
                var inner = ex.InnerException;
                while (inner != null)
                {
                    Console.Error.WriteLine("--- Inner ---");
                    Console.Error.WriteLine(inner.ToString());
                    inner = inner.InnerException;
                }
                return -2;
            }
            finally
            {
                session.Dispose();
            }
        }

        static int Benchmark(string path, TestSession session, bool noJit)
        {
#if ENABLE_NEO_MODE
            if (noJit)
                throw new ArgumentException("--no-jit requires a Legacy build.");
            const string mode = "Neo";
#else
            string mode = noJit ? "LegacyNoJIT" : "LegacyRegister";
#endif
            session.LoadTestAssembly(path, noJit ? ILRuntime.Runtime.ILRuntimeJITFlags.NoJIT : ILRuntime.Runtime.ILRuntimeJITFlags.JITImmediately);
            const string suite = "TestCases.HotfixPerformance";
            var app = session.Appdomain;
            var type = app.LoadedTypes[suite];
            var timer = new System.Diagnostics.Stopwatch();
            var samples = new double[5];
            foreach (var test in session.TestList)
            {
                if (!test.TestName.StartsWith(suite + ".", StringComparison.Ordinal))
                    continue;
                var name = test.TestName.Substring(suite.Length + 1);
                var method = type.GetMethod(name, 0);
                app.Invoke(method, null);
                for (int i = 0; i < samples.Length; i++)
                {
                    timer.Restart();
                    var iterations = (int)app.Invoke(method, null);
                    timer.Stop();
                    samples[i] = (timer.ElapsedTicks * 1e9 / System.Diagnostics.Stopwatch.Frequency) / iterations;
                }
                Array.Sort(samples);
                Console.WriteLine(FormattableString.Invariant($"BENCH {mode} {name} {samples[2]:F2} ns/op"));
            }
            return 0;
        }

        static int Run(string[] args, TestSession session)
        {
#if ENABLE_NEO_MODE
            if (args.Length == 2 && args[0] == "--neo-array-stress")
            {
                session.LoadTestAssembly(args[1], ILRuntime.Runtime.ILRuntimeJITFlags.JITImmediately);
                NeoArrayStress.Run(session.Appdomain);
                return 0;
            }
#endif
            if (args.Length > 0 && args[0] == "--benchmark")
            {
                if (args.Length != 2 && !(args.Length == 3 && args[2] == "--no-jit"))
                    throw new ArgumentException("Usage: ILRuntimeTestCLI --benchmark path [--no-jit]");
                return Benchmark(args[1], session, args.Length == 3);
            }
            if (args.Length == 2 && args[0] == "--generate-bindings")
            {
                var assembly = Path.GetFullPath(args[1]);
                Directory.SetCurrentDirectory(AppContext.BaseDirectory);
                TestSession.GenerateBindings(assembly);
                return 0;
            }
            if(args.Length <3)
            {
                Console.WriteLine("Usage: ILRuntimeTestCLI --generate-bindings path");
                Console.WriteLine("Usage: ILRuntimeTestCLI --benchmark path [--no-jit]");
                Console.WriteLine("Usage: ILRuntimeTestCLI assembly[.dll|.ilc] patchPath|- useRegister[true|false] [nameFilter]");
                return -1;
            }

            string path = args[0];
            string patchPath = args[1];
            bool useRegister = args[2].ToLower() == "true";
            string nameFilter = args.Length >= 4 ? args[3] : null;
            session.Load(path, patchPath, useRegister);
            int ignoreCnt = 0;
            int todoCnt = 0;
            List<TestResultInfo> failedTests = new List<TestResultInfo>();
            int ranCnt = 0;
            foreach(var i in session.TestList)
            {
                if (!string.IsNullOrEmpty(nameFilter) && !i.TestName.Contains(nameFilter))
                    continue;
                ranCnt++;
                try
                {
                    i.Run(true);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"=== Test {i.TestName} threw during Run ===");
                    Console.Error.WriteLine(ex.ToString());
                    var inner = ex.InnerException;
                    while (inner != null)
                    {
                        Console.Error.WriteLine("--- Inner ---");
                        Console.Error.WriteLine(inner.ToString());
                        inner = inner.InnerException;
                    }
                }
                var res = i.CheckResult();
                if (patchPath == "-")
                    Console.WriteLine($"{Environment.NewLine}OUTCOME {res.Result} {res.HasTodo} {i.TestName}");
                if (res.Result == ILRuntimeTest.Test.TestResults.Failed)
                {
                    if (res.HasTodo)
                        todoCnt++;
                    else
                        failedTests.Add(res);
                }
                else if (res.Result == ILRuntimeTest.Test.TestResults.Ignored)
                    ignoreCnt++;

                Console.WriteLine(res.Message);
                Console.WriteLine("===============================");
            }
            Console.WriteLine("===============================");
            Console.WriteLine($"{failedTests.Count} tests failed");
            foreach(var i in failedTests)
            {
                Console.WriteLine($"Test name:{i.TestName}, Message:{i.Message}");
                Console.WriteLine("===============================");
            }
            Console.WriteLine($"Ran {ranCnt} tests, {failedTests.Count} failded, {ignoreCnt} ignored, {todoCnt} todos");
            session.Dispose();
            return failedTests.Count <= 0 ? 0 : -1;
        }
    }
}
