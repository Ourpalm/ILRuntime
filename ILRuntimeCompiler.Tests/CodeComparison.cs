using System.Reflection;
using ILRuntime.CLR.Method;
using ILRuntime.Runtime;
using Domain = ILRuntime.Runtime.Enviorment.AppDomain;

static class CodeComparison
{
    const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;

    internal static void Run(string[] args)
    {
        bool checkInlining = args[0] == "--check-inlining";
        var selected = checkInlining
            ? new[] { "InstanceCall", "InstanceField", "InterfaceCall", "ComplexInstanceCall", "Loop" }
            : args[5..];
        foreach (string name in new[] { "LitJson", "HotfixAOT" })
            Assembly.LoadFrom(Path.Combine(args[1], name + ".dll"));
        var host = Assembly.LoadFrom(Path.Combine(args[1], "ILRuntimeTestBase.dll"));
#if ENABLE_NEO_MODE && !ILRUNTIME_HARDENED
        using var resolver = new ILRuntime.Mono.Cecil.DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[2])));
        resolver.AddSearchDirectory(Path.GetDirectoryName(typeof(object).Assembly.Location));
        using var module = checkInlining ? ILRuntime.Mono.Cecil.ModuleDefinition.ReadModule(args[2],
            new ILRuntime.Mono.Cecil.ReaderParameters { AssemblyResolver = resolver }) : null;
        var offline = module == null ? null : ILRuntime.AssemblyCompiler.Compile(module);
#endif
        var observer = typeof(Domain).Assembly.GetType("ILRuntime.Runtime.Intepreter.RegisterVM.JITCompiler")
            .GetField("ObserveRegisters", BindingFlags.Static | BindingFlags.NonPublic);
        Dictionary<string,string[]> Read(string path, bool compiled)
        {
            var result = new Dictionary<string,string[]>();
            using var stream = File.OpenRead(path);
            var domain = new Domain(ILRuntimeJITFlags.JITImmediately);
            var snapshots = new Dictionary<ILMethod,Array>();
            observer.SetValue(null, (Action<ILMethod,Array>)((m, code) => snapshots[m] = code));
            try
            {
                domain.LoadAssembly(stream, precompiledAsm: compiled);
                host.GetType("ILRuntimeTest.TestFramework.ILRuntimeHelper").GetMethod("Init").Invoke(null, new[] { domain });
                host.GetType("ILRuntime.Runtime.Generated.CLRBindings").GetMethod("Initialize").Invoke(null, new[] { domain });
                domain.InitializeBindings();
                foreach (var method in domain.GetType(args[4]).GetMethods().OfType<ILMethod>())
                {
                    if (selected.Length != 0 && !selected.Contains(method.Name)) continue;
                    var id = method.Definition.FullName;
                    if (!snapshots.ContainsKey(method))
                        typeof(ILMethod).GetMethod("InitCodeBody", Hidden).Invoke(method, new object[] { true });
                    var frame = typeof(ILMethod).GetField("compiledFrame", Hidden).GetValue(method);
                    object Field(string key) => frame.GetType().GetField(key).GetValue(frame);
                    var indices = typeof(ILMethod).GetProperty("ModuleIndices", Hidden)?.GetValue(method);
                    object Entry(string table, int index) =>
                        ((Array)indices.GetType().GetProperty(table, Hidden).GetValue(indices)).GetValue(index);
                    var lines = new List<string> { $"stack={Field("StackRegisterCount")} bytes={Field("TotalStructSize")} refs={Field("TotalRefSize")}" };
                    bool callsIncrement = false;
                    void Dump(string stage, Array body)
                    {
                        int pc = 0;
                        foreach (object op in body)
                        {
                            object Get(string key) => op.GetType().GetField(key).GetValue(op);
                            var name = Get("Code").ToString();
                            object operand = Get("Operand"), data = Get("OperandLong"), extra = Get("Operand4");
                            string TypeName(object token) => stage == "exec"
                                ? ((ILRuntime.CLR.TypeSystem.IType)Entry("Types", (int)token)).FullName
                                : domain.GetType((int)token).FullName;
                            if (frame.GetType().GetField("NeoExecuteBody") == null &&
                                name is "Ldfld" or "Ldflda" or "Stfld" or "Ldsfld" or "Ldsflda" or "Stsfld")
                                data = $"{domain.GetType((int)Get("Operand3")).FullName} {Get("Operand2")}";
                            if (name is "Box" or "Unbox" or "Unbox_Any" or "Unbox_NullableFrame" or "Newarr" or
                                "Initobj" or "Isinst" or "Castclass" or "Ldobj" or "Stobj" or "Cpobj")
                                operand = TypeName(operand);
                            if (indices != null && (name == "EnterCatch" || name == "Ldtoken" && (int)operand == 1))
                                data = $"{TypeName(Get("Operand2"))} {Get("Operand3")}";
                            if (indices != null && name == "Ldtoken" && (int)operand == 0)
                            {
                                if (stage == "exec") extra = TypeName(extra);
                                else data = $"{TypeName(Get("Operand3"))} {Get("Operand2")}";
                            }
                            if (indices != null && name == "Ldstr")
                                data = indices.GetType().GetMethod("GetString", Hidden).Invoke(indices, new[] { Get("Operand2") });
                            if (stage == "exec" && name is "Ldfld" or "Stfld" or "Ldflda" or "Ldsfld" or "Stsfld" or "Ldsflda")
                            {
                                // Use the debugger's decoding of direct offsets versus module field slots.
                                data = op.GetType().GetMethod("ToString", Hidden,
                                    new[] { typeof(ILMethod), frame.GetType().MakeByRefType() }).Invoke(op, new[] { method, frame });
                                if (name is "Ldflda" or "Ldsflda") operand = TypeName(operand);
                                if (name == "Ldflda") data += $" ref={Get("Operand3")}";
                            }
                            if (name is "Call" or "Callvirt" or "Callvirt_IL" or "Callvirt_CLR" or "Newobj" or
                                "Call_CLR_Bound" or "Callvirt_CLR_Bound" or "Call_Redirect" or "Ldftn" or "Ldvirtftn" or
                                "EventAdd" or "EventRemove" || indices != null && name == "Ldtoken" && (int)operand == 2)
                            {
                                var token = (int)Get("Operand2");
                                var target = stage == "reg"
                                    ? typeof(Domain).GetMethod("GetMethod", Hidden, new[] { typeof(int) }).Invoke(domain, new object[] { token })
                                    : ((Array)typeof(ILMethod).GetProperty("NeoMethods", Hidden).GetValue(method)).GetValue(token);
                                data = $"{target} {Get("Operand3")}";
                                if (stage == "exec" && target is ILMethod il && il.Name == "Increment")
                                    callsIncrement = true;
                            }
                            lines.Add($"{stage}[{pc++}] {name} {Get("Register1")} {Get("Register2")} {operand} {data} {extra}");
                        }
                    }
                    if (indices == null) Dump("reg", snapshots[method]);
                    if (frame.GetType().GetField("NeoExecuteBody") != null) Dump("exec", (Array)Field("NeoExecuteBody"));
#if ENABLE_NEO_MODE && !ILRUNTIME_HARDENED
                    if (checkInlining && !compiled)
                    {
                        var metadata = offline.Types.Single(t => t.Definition.FullName == args[4])
                            .Methods.Single(m => m.Definition.FullName == id);
                        var actual = method.DiagnosticFrame;
                        var final = metadata.Frame?.Value ?? throw new InvalidOperationException("Missing offline frame for " + id);
                        if (actual.TotalStructSize != final.TotalStructSize || actual.TotalRefSize != final.TotalRefSize ||
                            !actual.LocalInfos.SequenceEqual(final.LocalInfos) ||
                            !actual.NeoExecuteBody.Select(op => op.Code).SequenceEqual(final.NeoExecuteBody.Select(op => op.Code)))
                            throw new InvalidOperationException("Offline frame or instructions differ for " + id);
                    }
#endif
                    if (checkInlining && method.Name == "InstanceCall" &&
                        (callsIncrement || !lines.Any(line => line.StartsWith("exec[") && line.Contains(" Stfld_I4 "))))
                        throw new InvalidOperationException($"{path}: Counter.Increment was not inlined in {id}");
                    result.Add(id, lines.ToArray());
                }
                if (checkInlining && result.Count != selected.Length)
                    throw new InvalidOperationException($"{path}: incomplete inlining comparison");
                return result;
            }
            finally { observer.SetValue(null, null); domain.Dispose(); }
        }
        var jit = Read(args[2], false);
        var loaded = Read(args[3], true);
        int failed = 0;
        foreach (var id in jit.Keys.Union(loaded.Keys))
        {
            if (jit[id].SequenceEqual(loaded[id])) continue;
            failed++;
            Console.WriteLine(id);
            for (int i = 0; i < Math.Max(jit[id].Length, loaded[id].Length); i++)
                Console.WriteLine($"{jit[id].ElementAtOrDefault(i),-56} | {loaded[id].ElementAtOrDefault(i)}");
        }
        Console.WriteLine($"Compared {jit.Count}, different {failed}");
        if (failed != 0 || jit.Count == 0) Environment.ExitCode = 1;
    }
}
