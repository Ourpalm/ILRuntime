using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HotfixAOT;
using ILRuntime.CLR.TypeSystem;
using ILRuntime.Hybrid;
using ILRuntimeTest.Test;
using ILRuntimeTest.TestFramework;

namespace ILRuntimeTest.TestBase
{
    public class TestSession 
    {
        ILRuntime.Runtime.Enviorment.AppDomain _app;
        private List<ITestable> _testUnitList = new List<ITestable>();
        FileStream fs, fs2;

        public List<ITestable> TestList => _testUnitList;

        static TestSession lastSession;

        public static TestSession LastSession => lastSession;

        public ILRuntime.Runtime.Enviorment.AppDomain Appdomain => _app;

        public static void GenerateBindings(string assemblyPath)
        {
            var domain = new ILRuntime.Runtime.Enviorment.AppDomain();
            using (var stream = File.OpenRead(assemblyPath))
            {
                domain.LoadAssembly(stream);
                ILRuntimeHelper.Init(domain);
#if ENABLE_NEO_MODE
                // The generator needs both state machine types to emit the Legacy branch.
                domain.RegisterCrossBindingAdaptor(new IAsyncStateMachineClassInheritanceAdaptor());
#endif
                var output = Path.Combine("..", "..", "..", "..", "ILRuntimeTestBase", "AutoGenerate");
                ILRuntime.Runtime.CLRBinding.BindingCodeGenerator.GenerateBindingCode(domain, output);
            }
        }

        public void LoadTestAssembly(string assemblyPath, int legacyJitFlags)
        {
            fs = new FileStream(assemblyPath, FileMode.Open, FileAccess.Read);
            {
                var path = Path.GetDirectoryName(assemblyPath);
                var name = Path.GetFileNameWithoutExtension(assemblyPath);
                var pdbPath = Path.Combine(path, name) + ".pdb";
                if (!File.Exists(pdbPath))
                {
                    name = Path.GetFileName(assemblyPath);
                    pdbPath = Path.Combine(path, name) + ".mdb";
                }

#if ENABLE_NEO_MODE
                _app = new ILRuntime.Runtime.Enviorment.AppDomain(ILRuntime.Runtime.ILRuntimeJITFlags.JITNeo);
#else
                _app = new ILRuntime.Runtime.Enviorment.AppDomain(legacyJitFlags);
#endif
                try
                {
                    ILRuntime.Runtime.Debugger.DebuggerServer.GetProjectNameFunction = () => "ILRuntimeTest";
                    _app.DebugService.StartDebugService(56000);
                }
                catch { }
                if (assemblyPath.EndsWith(".ilc", StringComparison.OrdinalIgnoreCase))
                {
                    _app.AddReferenceAssembly(System.Reflection.Assembly.Load("LitJson"));
                    _app.AddReferenceAssembly(typeof(HotfixClass).Assembly);
                    var key = Environment.GetEnvironmentVariable("ILRUNTIME_TEST_METADATA_KEY");
                    using (fs)
                    {
                        if (key != null) _app.SetAssemblyMetadataKey(File.ReadAllBytes(key));
                        _app.LoadAssembly(fs, precompiledAsm: true);
                    }
                }
                else
                {
                    fs2 = new System.IO.FileStream(pdbPath, FileMode.Open);
                    ILRuntime.Mono.Cecil.Cil.ISymbolReaderProvider symbolReaderProvider = null;
                    if (pdbPath.EndsWith(".pdb"))
                    {
                        symbolReaderProvider = new ILRuntime.Mono.Cecil.Pdb.PdbReaderProvider();
                    }/* else if (pdbPath.EndsWith (".mdb")) {
                            symbolReaderProvider = new Mono.Cecil.Mdb.MdbReaderProvider ();
                        }*/

                    _app.LoadAssembly(fs, fs2, symbolReaderProvider);
                }

                ILRuntimeHelper.Init(_app);
                ILRuntime.Runtime.Generated.CLRBindings.Initialize(_app);
#if !ENABLE_NEO_MODE
                ILRuntime.Runtime.Generated.System_Nullable_1_Int32_Binding.Register(_app);
#endif
                _app.InitializeBindings(true);
                LoadTest();
            }
        }

        public void Load(string assemblyPath, string patchPath, bool useRegister)
        {
            LoadTestAssembly(assemblyPath, useRegister ? ILRuntime.Runtime.ILRuntimeJITFlags.JITImmediately : ILRuntime.Runtime.ILRuntimeJITFlags.JITOnDemand);
            if (patchPath == "-")
            {
                lastSession = this;
                return;
            }
            using (fs = new FileStream(patchPath, FileMode.Open))
            {
                var patch = AssemblyPatch.LoadFromStream(fs);
                patch.PatchAssembly(typeof(HotfixClass).Assembly, _app);
                _testUnitList.Add(new HotfixTestUnit(new PrecompiledAssemblyTests(patchPath), true));
                foreach (var i in HotfixAOT.AllTestCases.GetAllTestCases())
                {
                    _testUnitList.Add(new HotfixTestUnit(i, true));
                }
            }

            lastSession = this;
        }

        void LoadTest()
        {
            var types = _app.LoadedTypes.Values.ToList();
            foreach (var type in types)
            {
                var ilType = type as ILType;
                if (ilType == null)
                    continue;
#if !ENABLE_NEO_MODE
                // TestCases can be shared by both runners. Neo fixtures require ExecuteNeo.
                if (ilType.FullName.StartsWith("TestCases.Neo", StringComparison.Ordinal))
                    continue;
#endif
                var methods = ilType.GetMethods();
                foreach (var methodInfo in methods)
                {
                    string fullName = ilType.FullName;
                    //Console.WriteLine("call the method:{0},return type {1},params count{2}", fullName + "." + methodInfo.Name, methodInfo.ReturnType, methodInfo.GetParameters().Length);
                    //目前只支持无参数，无返回值测试
                    if (methodInfo.ParameterCount == 0 && methodInfo.IsStatic && ((ILRuntime.CLR.Method.ILMethod)methodInfo).Definition.IsPublic)
                    {
                        var testUnit = new StaticTestUnit();
                        testUnit.Init(_app, fullName, methodInfo.Name);
                        _testUnitList.Add(testUnit);
                    }
                }
            }
        }

        public void Dispose()
        {
            fs?.Close();
            fs2?.Close();
            _app?.Dispose();
            _app = null;
            _testUnitList.Clear();
        }
    }
}
