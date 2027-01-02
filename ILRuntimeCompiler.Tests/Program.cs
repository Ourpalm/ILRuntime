using System.Reflection;
using ILRuntime.Metadata;
using ILRuntime;
using ILRuntime.Hybrid;
using ILRuntime.Runtime;

foreach (var type in typeof(AssemblyPatch).Assembly.GetExportedTypes())
{
    Check(type.Namespace != "ILRuntime.Metadata" &&
          type.FullName != "ILRuntime.CLR.TypeSystem.NeoValueLayout" &&
          type != typeof(PrecompiledAssembly) && type != typeof(PrecompiledTypeLayout) &&
          type != typeof(AssemblyPatchInfo) &&
          !(type.Namespace == "ILRuntime.Hybrid" && type.Name.EndsWith("HashInfo", StringComparison.Ordinal)),
          $"Runtime exposes metadata type {type.FullName}");
}

if (args[0] == "--launcher")
{
    using var startup = File.OpenRead(args[1]);
    using var application = File.OpenRead(args[2]);
    var launcher = new ILRuntime.Runtime.Enviorment.AppDomain();
    try
    {
        launcher.LoadAssembly(startup, precompiledAsm: true);
        var result = launcher.Invoke("Bootstrap", "Run", null, application, File.ReadAllBytes(args[3]));
        Check((int)result == 42, "Launcher failed to run encrypted application");
        Console.WriteLine("Two-domain launcher passed");
    }
    finally { launcher.Dispose(); }
    return;
}

if (args[0] == "--symbols")
{
    EmbeddedSymbolTests.Run(args[1], int.Parse(args[2]));
    return;
}

if (args[0] is "--code" or "--check-inlining")
{
    CodeComparison.Run(args);
    return;
}

if (args[0] == "--cross")
{
    using var library = File.OpenRead(args[1]);
    using var caller = File.OpenRead(args[2]);
    var runtime = new ILRuntime.Runtime.Enviorment.AppDomain();
    try
    {
        byte[] key = args[3] == "-" ? null : File.ReadAllBytes(args[3]);
        if (key != null)
        {
            runtime.SetAssemblyMetadataKey(key);
            try { runtime.SetAssemblyMetadataKey(key); throw new Exception("Duplicate key accepted"); }
            catch (InvalidOperationException) { }
            Array.Clear(key);
        }
        runtime.LoadAssembly(library, precompiledAsm: args[1].EndsWith(".ilc", StringComparison.OrdinalIgnoreCase));
        runtime.LoadAssembly(caller, precompiledAsm: args[2].EndsWith(".ilc", StringComparison.OrdinalIgnoreCase));
        Check(library.CanRead && caller.CanRead, "Caller owns streams");
        Check((int)runtime.Invoke("Example.Call", "Cross", null) == 42, "Cross assembly call");
        var cross = runtime.GetType("Example.Call").GetMethod("Cross", 0);
        var sum = runtime.GetType("Example.Child").GetMethod("Sum", 2);
        var methods = typeof(ILRuntime.CLR.Method.ILMethod).GetProperty("NeoMethods",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Array Table(object method) => (Array)methods.GetValue(method);
        const BindingFlags internalInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        object Frame(object m) => m.GetType().GetProperty("DiagnosticFrame", internalInstance).GetValue(m);
        int FileSlot(object m, string kind, int occurrence = 0)
        {
            var frame = Frame(m);
            var code = (Array)frame.GetType().GetField("NeoExecuteBody").GetValue(frame);
            string name = kind switch { "Method" => "Call", "Type" => "Castclass", "Field" => "Ldflda",
                _ => throw new ArgumentException(kind) };
            var opcode = typeof(PrecompiledAssembly).Assembly.GetType("ILRuntime.Runtime.Intepreter.OpCodes.OpCodeREnum")
                .GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            var op = code.Cast<object>().Where(o => o.GetType().GetField("Code").GetValue(o).Equals(opcode)).ElementAt(occurrence);
            return (int)op.GetType().GetField(kind == "Type" ? "Operand" : "Operand2").GetValue(op);
        }
        int CallSlot(object m, string path) => path.EndsWith(".ilc", StringComparison.OrdinalIgnoreCase)
            ? FileSlot(m, "Method") : 1;
        int sumSlot = CallSlot(cross, args[2]);
        var snapshot = Table(cross);
        Check(ReferenceEquals(snapshot.GetValue(sumSlot), sum), "Caller slot must target Child.Sum");
        Check(ReferenceEquals(Table(sum).GetValue(CallSlot(sum, args[1])), runtime.GetType("Example.Child").GetMethod("Add", 2)),
            "Library slot must target Child.Add");
        for (int i = 0; i < 2; i++)
            Check((int)runtime.Invoke("Example.Call", "AcrossGrowth", null) == 42, "Nested method table growth");
        var grown = Table(cross);
        Check(grown.Length > snapshot.Length && ReferenceEquals(snapshot.GetValue(sumSlot), sum) &&
            ReferenceEquals(grown.GetValue(sumSlot), sum) && grown.Cast<object>().Count(m => ReferenceEquals(m, sum)) == 1 &&
            grown.OfType<ILRuntime.CLR.Method.ILMethod>().Count(m => m.Name == "Unit" && m.IsGenericInstance) == 8,
            "Growth must preserve the old snapshot and reuse the method index");
        foreach (var (owner, path, expected) in new[] {
            ("Example.Call", args[2], "caller-literal-351a"),
            ("Example.Child", args[1], "library-literal-351a") })
        {
            runtime.Prewarm(new[] { new ILRuntime.Runtime.Enviorment.PrewarmInfo {
                TypeName = owner, MethodNames = new[] { "Text" } } }, false);
            var method = runtime.GetType(owner).GetMethod("Text", 0);
            const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Instance;
            var indices = method.GetType().GetProperty("ModuleIndices", hidden).GetValue(method);
            if (key != null && path.EndsWith(".ilc", StringComparison.OrdinalIgnoreCase))
            {
                var pool = indices.GetType().GetField("literalPool", hidden).GetValue(indices);
                var records = (Array)pool.GetType().GetField("records", hidden).GetValue(pool);
                var ids = (int[])pool.GetType().GetField("Literals", hidden).GetValue(pool);
                var record = records.GetValue(ids[0]);
                Check(record.GetType().GetField("Text", hidden).GetValue(record) == null,
                    "Prewarm decrypted the module literal");
            }
            var value = runtime.Invoke(owner, "Text", null);
            Check((string)value == expected && ReferenceEquals(value,
                indices.GetType().GetMethod("GetString", hidden).Invoke(indices, new object[] { 0 })),
                "Incorrect module literal at index zero");
        }
        for (int i = 0; i < 2; i++)
            Check((string)runtime.Invoke("Example.Call", "AcrossStrings", null) ==
                "caller-literal-351alibrary-literal-351aeightcaller-literal-351a", "Nested string table growth");
        Check((int)runtime.Invoke("Example.Call", "AcrossTypes", null) == 42, "Module types and CLR field address");
        Check((int)runtime.Invoke("Example.Call", "AcrossGenericFields", null) == 42,
            "Closed CLR instance fields and IL static fields must not alias");
        Check((int)runtime.Invoke("Example.Call", "CatchAcrossModules", null) == 42, "Cross-module catch type");
        var call = runtime.GetType("Example.Call");
        var inlineRoot = (ILRuntime.CLR.Method.ILMethod)call.GetMethod("InlineRoot", 1);
        var increment = (ILRuntime.CLR.Method.ILMethod)call.GetMethod("Increment", 1);
        inlineRoot.Prewarm(false);
        Check(!increment.IsRegisterBodyReady && (int)runtime.Invoke("Example.Call", "InlineRoot", null, 41) == 42,
            "Preparing an inline candidate must not publish its frame");
        if (args[2].EndsWith(".ilc", StringComparison.OrdinalIgnoreCase))
        {
            var across = call.GetMethod("AcrossTypes", 0);
            var module = across.GetType().GetProperty("ModuleIndices", internalInstance).GetValue(across);
            object Fixed(string kind) =>
                ((Array)module.GetType().GetProperty(kind + "s", internalInstance).GetValue(module)).GetValue(FileSlot(across, kind));
            Check(((ILRuntime.CLR.TypeSystem.IType)Fixed("Type")).TypeForCLR == typeof(int[]), "ILC type slot");
            var field = Fixed("Field");
            var owner = (ILRuntime.CLR.TypeSystem.CLRType)field.GetType().GetField("Owner", internalInstance).GetValue(field);
            var id = (int)field.GetType().GetField("Id", internalInstance).GetValue(field);
            Check(owner.TypeForCLR == typeof(System.Runtime.CompilerServices.StrongBox<int>) &&
                owner.GetField(id).Name == "Value", "ILC field slot");
        }
        var layoutCaller = (ILRuntime.CLR.Method.ILMethod)call.GetMethod("LayoutCaller", 1);
        var layoutTarget = (ILRuntime.CLR.Method.ILMethod)call.GetMethod("LayoutTarget", 4);
        layoutCaller.Prewarm(false);
        Check(!layoutTarget.IsRegisterBodyReady, "Parameter mapping initialized the target's TimeSpan local");
        object Field(object value, string name) => value.GetType().GetField(name).GetValue(value);
        var map = ((Array)Field(Frame(layoutCaller), "NeoCallParams")).Cast<object>().Single();
        Check(((Array)Field(map, "ValueArguments")).Length == 1 &&
            ((ushort[])Field(map, "RefDst")).SequenceEqual(new ushort[] { 1 }) &&
            ((ushort[])Field(map, "PrimitiveSize")).TakeLast(2).SequenceEqual(new ushort[] { 8, 8 }),
            "Expected a rooted struct, an object, a long and a managed pointer");
        Check((int)runtime.Invoke("Example.Call", "LayoutCaller", null, 39) == 42,
            "Byref return must alias the caller's argument");
        var targetFrame = Frame(layoutTarget);
        var slots = ((Array)Field(targetFrame, "ParamInfos")).Cast<object>().ToArray();
        var byteSlots = slots.Where(slot => (int)Field(slot, "Size") > 0).ToArray();
        Check((bool)Field(targetFrame, "ReturnsByRef") && (bool)Field(slots[3], "IsRef") &&
            ((ushort[])Field(map, "PrimitiveDst")).Select(x => (int)x)
                .SequenceEqual(byteSlots.Select(slot => (int)Field(slot, "Offset"))) &&
            ((ushort[])Field(map, "PrimitiveSize")).Select(x => (int)x)
                .SequenceEqual(byteSlots.Select(slot => (int)Field(slot, "Size"))),
            "Caller copy ranges must match the target's parameter slots");
        var root = (ILRuntime.CLR.Method.ILMethod)call.GetMethod("WarmRoot", 1);
        var left = (ILRuntime.CLR.Method.ILMethod)call.GetMethod("WarmLeft", 1);
        var right = (ILRuntime.CLR.Method.ILMethod)call.GetMethod("WarmRight", 1);
        root.Prewarm(false);
        var rootFrame = Frame(root);
        Check(rootFrame.GetType().GetField("CodeBody").GetValue(rootFrame) == null,
            "WarmRoot must exercise prewarm after the register copy was released");
        Check(root.IsRegisterBodyReady && !left.IsRegisterBodyReady && !right.IsRegisterBodyReady,
            "Nonrecursive prewarm reached a callee");
        root.Prewarm(true);
        Check(left.IsRegisterBodyReady && right.IsRegisterBodyReady &&
            (int)runtime.Invoke("Example.Call", "WarmRoot", null, 3) == 16, "Recursive prewarm of initialized root");
        runtime.DelegateManager.RegisterFunctionDelegate<int, int>();
        var pointers = (ILRuntime.CLR.Method.ILMethod)call.GetMethod("WarmPointers", 0);
        void WarmPointers(bool recursive) => runtime.Prewarm(new[] {
            new ILRuntime.Runtime.Enviorment.PrewarmInfo {
                TypeName = "Example.Call", MethodNames = new[] { "WarmPointers" }
            } }, recursive);
        WarmPointers(false);
        var targets = Table(pointers).OfType<ILRuntime.CLR.Method.ILMethod>().ToArray();
        var closed = targets.Single(m => m.Name == "Identity" && m.IsGenericInstance);
        var declared = targets.Single(m => m.Name == "Apply");
        var ctor = targets.Single(m => m.IsConstructor && m.DeclearingType.Name == "OverrideReceiver");
        var implementation = (ILRuntime.CLR.Method.ILMethod)ctor.DeclearingType.GetMethod("Apply", 1);
        Check(pointers.IsRegisterBodyReady && !closed.IsRegisterBodyReady && !declared.IsRegisterBodyReady &&
            !ctor.IsRegisterBodyReady && !implementation.IsRegisterBodyReady, "Pointer targets initialized early");
        WarmPointers(true);
        Check(closed.IsRegisterBodyReady && declared.IsRegisterBodyReady && ctor.IsRegisterBodyReady &&
            !implementation.IsRegisterBodyReady && !closed.GenericDefinition.IsRegisterBodyReady,
            "Prewarm must visit only the closed pointer, declared virtual method and constructor");
        Check((int)runtime.Invoke("Example.Call", "WarmPointers", null) == 42 && implementation.IsRegisterBodyReady,
            "Virtual delegate did not dispatch to the actual receiver");
        Console.WriteLine("Cross assembly passed");
    }
    finally { runtime.Dispose(); }
    return;
}

if (args[0] == "--measure")
{
    NeoMeasurements.Run(args);
    return;
}

if (args[0] == "--compare")
{
    using var file = File.OpenRead(args[2]);
    using var symbols = args[2].EndsWith(".dll") ? File.OpenRead(Path.ChangeExtension(args[2], ".pdb")) : null;
    foreach (string dependency in new[] { "LitJson", "HotfixAOT" })
        Assembly.LoadFrom(Path.Combine(args[1], dependency + ".dll"));
    var host = Assembly.LoadFrom(Path.Combine(args[1], "ILRuntimeTestBase.dll"));
    var runtime = new ILRuntime.Runtime.Enviorment.AppDomain(ILRuntimeJITFlags.JITImmediately);
    try
    {
        if (symbols != null) runtime.LoadAssembly(file, symbols, new ILRuntime.Mono.Cecil.Pdb.PdbReaderProvider());
        else
        {
            if (args.Length == 4) runtime.SetAssemblyMetadataKey(File.ReadAllBytes(args[3]));
            bool measure = Environment.GetEnvironmentVariable("ILR_MEASURE_LOAD") == "1";
            long retained = measure ? GC.GetTotalMemory(true) : 0;
            long start = GC.GetAllocatedBytesForCurrentThread();
            var loadTimer = System.Diagnostics.Stopwatch.StartNew();
            runtime.LoadAssembly(file, precompiledAsm: true);
            loadTimer.Stop();
            if (measure)
                Console.WriteLine($"Load {loadTimer.Elapsed.TotalMilliseconds:F2} ms, allocated {GC.GetAllocatedBytesForCurrentThread() - start}, retained {GC.GetTotalMemory(true) - retained}");
            if (args.Length == 3)
            {
                using var reader = new BinaryReader(File.OpenRead(args[2]));
                var image = PrecompiledAssembly.FromStream(reader);
                var methods = image.Types.Single(t => t.Name == "NeoUnsafeTest").Methods;
                bool HasSizeof(string name)
                {
                    var body = Instructions(image, methods.Single(m => m.Name == name));
                    return body.Cast<object>().Any(op => op.GetType().GetField("Code").GetValue(op).ToString() == "Sizeof");
                }
                Check(!HasSizeof("NeoUnsafeGenericSize") && !HasSizeof("NeoUnsafeNested"), "Fixed sizeof was not folded");
                Check(HasSizeof("SizeOfValue"), "Open generic sizeof must retain its type reference");
            }
        }
        host.GetType("ILRuntimeTest.TestFramework.ILRuntimeHelper").GetMethod("Init").Invoke(null, new[] { runtime });
        host.GetType("ILRuntime.Runtime.Generated.CLRBindings").GetMethod("Initialize").Invoke(null, new[] { runtime });
        runtime.InitializeBindings();
        var sessionType = host.GetType("ILRuntimeTest.TestBase.TestSession");
        var session = Activator.CreateInstance(sessionType);
        sessionType.GetField("_app", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(session, runtime);
        sessionType.GetField("lastSession", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, session);
        foreach (string filter in new[] { "NeoFilterOrder", "NeoFilterBeforeUnwind", "NeoFilterRethrow",
            "NeoFilterRejectAcrossFrames", "NeoFilterFinallyReplacesException" })
            runtime.Invoke("TestCases.NeoFilterTest", filter, null);
        foreach (string test in new[] { "DefaultPropertyAndDelegate", "DefaultStructCopy",
            "DefaultMostSpecific", "DefaultClosedInterface" })
            runtime.Invoke("TestCases.NeoDefaultInterfaceTest", test, null);
        var cases = Enumerable.Range(1, 25).Select(i => $"ReflectionTest{i:D2}")
            .Concat(new[] { "TestPropertyIndexParametersInfo", "TestMethodParametersInfo" })
            .Concat(Enumerable.Range(1, 45).Select(i => $"DelegateTest{i:D2}"));
        foreach (string name in cases)
        {
            string owner = name.StartsWith("Delegate") ? "DelegateTest" : "ReflectionTest";
            Console.WriteLine("Running " + name);
            if (name == "DelegateTest17")
            {
                // The only output is the runtime identity hash of a new delegate.
                var output = Console.Out;
                using var capture = new StringWriter();
                Console.SetOut(capture);
                try { runtime.Invoke("TestCases." + owner, name, null); }
                finally { Console.SetOut(output); }
                Check(int.TryParse(capture.ToString(), out _), "Delegate hash");
                continue;
            }
            try { Console.WriteLine(runtime.Invoke("TestCases." + owner, name, null)); }
            catch (Exception failure) when (name == "DelegateTest26" || name == "DelegateTest27")
            {
                var cause = failure.GetBaseException();
                Console.WriteLine($"Threw {cause.GetType().FullName} {cause.Message.Split('\n')[0]}");
            }
        }
    }
    finally { runtime.Dispose(); }
    return;
}

if (args[0] == "--execute")
{
    using var ilc = File.OpenRead(args[1]);
    var runtime = new ILRuntime.Runtime.Enviorment.AppDomain();
    try
    {
        byte[] key = args.Length > 2 && args[2] != "--minimal" && args[2] != "-" ? File.ReadAllBytes(args[2]) : null;
        var timer = System.Diagnostics.Stopwatch.StartNew();
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        if (key != null) runtime.SetAssemblyMetadataKey(key);
        runtime.LoadAssembly(ilc, precompiledAsm: true);
        var loadTime = timer.Elapsed.TotalMilliseconds;
        long loadBytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        timer.Restart();
        object Invoke(string name, params object[] values) => runtime.Invoke("Example.Child", name, null, values);
        Check((int)Invoke("Sum", 17, 25) == 42, "Sum");
        double first = timer.Elapsed.TotalMilliseconds;
        timer.Restart();
        for (int i = 0; i < 1000; i++) Check((int)Invoke("Sum", i, 1) == i + 1, "Warm sum");
        Console.WriteLine($"Sum passed, {new FileInfo(args[1]).Length} bytes, load {loadTime:F2} ms, allocated {loadBytes} B, first {first:F2} ms, warm {timer.Elapsed.TotalMilliseconds:F2} us/call");
        ProtectionTests.CheckAssembly(args[1], key);
        Array Handlers(string name, int count)
        {
            var method = runtime.GetType("Example.Child").GetMethod(name, count);
            return (Array)method.GetType().GetProperty(((ILRuntime.CLR.Method.ILMethod)method).ShouldUseRegisterVM
                ? "ExceptionHandlerRegister" : "ExceptionHandler",
                BindingFlags.Instance | BindingFlags.NonPublic).GetValue(method);
        }
        Check(Handlers("Sum", 2) == null, "Method without handlers must not allocate a handler table");
        if (args.Length == 3 && args[2] == "--minimal") return;
        Check((string)Invoke("NameOfField") == "Number", "String");
        foreach (var pair in new[] { (0, 5), (1, 4), (2, 7), (3, 10), (4, -1) })
            Check((int)Invoke("Select", pair.Item1) == pair.Item2, "Select " + pair.Item1);
        Check(Handlers("Select", 1).Length == 1, "Expected one catch handler");
        object Data(string name, params object[] values) => runtime.Invoke("Example.Data", name, null, values);
        Check((int)Data("Read", 2) == 29 && (int)Data("Read", 3) == 34, "FieldRVA / cctor");
        Check((int)Data("Dispatch") == 9, "Virtual dispatch");
        Check((int)Data("Counts") == 1111 && (int)Data("Counts") == 1212, "Closed generic initialization");
        Check((int)Data("EnumValue", 17) == 17, "Enum argument");
        try
        {
            runtime.Invoke("Example.Failing", "Read", null);
            throw new Exception("Missing initializer failure");
        }
        catch (ILRuntime.Runtime.Intepreter.ILRuntimeException error)
        {
            Exception cause = error;
            while (cause is ILRuntime.Runtime.Intepreter.ILRuntimeException wrapper) cause = wrapper.GetInnerException();
            Check(cause is InvalidOperationException && cause.Message == "fixture initializer", error.ToString());
        }
        var reflected = runtime.GetType("Example.Data").ReflectionType;
        var property = reflected.GetProperty("Property");
        property.SetValue(null, 37);
        Check((int)property.GetValue(null) == 37, "Property");
        Check(((ObsoleteAttribute)reflected.GetCustomAttributes(typeof(ObsoleteAttribute), false).Single()).Message ==
            "fixture attribute", "Attribute");
        var secret = (ILRuntime.CLR.Method.ILMethod)runtime.GetType("Example.Data").GetMethod("Secret", 0);
        var template = secret.GetType().GetProperty("Template", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(secret);
        Check(template != null, "Missing template");
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        var bindings = template.GetType().GetField("Bindings", hidden);
        Check(bindings.GetValue(template) == null, "Unused method already bound");
        // Inspect the shared pool through NameOfField, which has already executed.
        var used = runtime.GetType("Example.Child").GetMethod("NameOfField", 0);
        var poolType = typeof(PrecompiledAssembly).Assembly.GetType("ILRuntime.IlcProtection", true);
        object pool = null;
        if (key != null)
        {
            if (runtime.IsNeoMode)
            {
                var indices = used.GetType().GetProperty("ModuleIndices", hidden).GetValue(used);
                pool = indices.GetType().GetField("literalPool", hidden).GetValue(indices);
            }
            else
            {
                var usedTemplate = used.GetType().GetProperty("Template", hidden).GetValue(used);
                pool = ((object[])bindings.GetValue(usedTemplate)).Single(poolType.IsInstanceOfType);
            }
            Check(poolType.IsInstanceOfType(pool), "Missing encrypted literal pool");
        }
        string CachedSecret()
        {
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            var records = (Array)poolType.GetField("records", flags).GetValue(pool);
            var text = records.GetType().GetElementType().GetField("Text", flags);
            return records.Cast<object>().Select(r => text.GetValue(r) as string).SingleOrDefault(s => s == "uninvoked-literal-7ac8");
        }
        Check(pool == null || CachedSecret() == null, "Premature literal decryption");
        Check((string)Data("Secret") == "uninvoked-literal-7ac8", "Lazy string");
        var bound = (object[])bindings.GetValue(template);
        Check(runtime.IsNeoMode ? bound == null : bound != null && (pool == null || bound.Contains(pool)), "Literal binding ownership");
        Check(pool == null || ReferenceEquals(CachedSecret(), Data("Secret")), "Uncached literal");
        Check(ReferenceEquals(bound, bindings.GetValue(template)), "Bindings replaced");
        if (pool != null) ProtectionTests.CheckPool(poolType, key, runtime);
        if (args.Length == 4)
        {
            var host = Assembly.LoadFrom(args[3] + ".dll");
            var type = host.GetType("HotfixAOT.PartialGenericPatch`1").MakeGenericType(typeof(int));
            var receiver = Activator.CreateInstance(type, 7);
            var describe = type.GetMethod("Describe").MakeGenericMethod(typeof(int));
            Check((int)describe.Invoke(receiver, null) == 1, "Unpatched result");
            ProtectionTests.CheckFile(args[3] + ".patch", key);
            ProtectionTests.CheckBase(args[3] + ".patch", key, host);
            AssemblyPatch patch;
            using (var source = File.OpenRead(args[3] + ".patch")) patch = AssemblyPatch.LoadFromStream(source, key);
            patch.PatchAssembly(host, runtime);
            Check((int)describe.Invoke(receiver, null) == 11, "Patched result");
            Check((int)Invoke("Sum", 4, 5) == 9, "ILC after patch");
            Console.WriteLine("Patch passed");
        }
        Console.WriteLine("Execution passed");
    }
    finally { runtime.Dispose(); }
    return;
}

Array Instructions(PrecompiledAssembly image, MethodMetadata method)
{
    if (image.Mode != 2) return method.IsRegisterVM ? method.CodeBodyRegister : method.CodeBody;
    const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    using var body = (Stream)typeof(PrecompiledAssembly).GetMethod("OpenBody", hidden).Invoke(image, new object[] { method });
    using var reader = new BinaryReader(body);
    return (Array)typeof(MethodMetadata).GetMethod("ReadInstructions", hidden).CreateDelegate<Func<BinaryReader, Array>>(method)(reader);
}

void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

#if ILRUNTIME_HARDENED && ILRUNTIME_PRECOMPILED_ONLY
throw new NotSupportedException("Round-trip tests require an assembly writer");
#else
var bytes = File.ReadAllBytes(args[1]);
int mode = int.Parse(args[2]);
PrecompiledAssembly Read(byte[] data) => PrecompiledAssembly.FromStream(new BinaryReader(new MemoryStream(data)));
var assembly = Read(bytes);
Check(assembly.Mode == mode && assembly is not AssemblyPatchInfo, "Wrong output mode");
using var stream = new MemoryStream();
assembly.WriteToStream(new BinaryWriter(stream));
Check(stream.ToArray().SequenceEqual(bytes), "Round trip changed the file");
foreach (var invalid in new byte[] { 1, 255 })
{
    var corrupt = (byte[])bytes.Clone();
    corrupt[6] = invalid;
    corrupt[8] = 4;
    try { Read(corrupt); throw new Exception("Invalid mode accepted"); }
    catch (NotSupportedException) { }
}
Check(assembly.Types.SelectMany(t => t.Methods).All(m => m.IsRegisterVM == (mode != 0)), "Mixed VM modes");
if (args.Length == 4 && args[3] == "--roundtrip")
{
    Console.WriteLine($"Mode {mode}: {assembly.Types.Length} types, {assembly.Types.Sum(t => t.Methods.Length)} methods roundtripped");
    return;
}
var child = assembly.Types.Single(t => t.Name == "Child");
#if ENABLE_NEO_MODE && !ILRUNTIME_HARDENED
OfflineTests.Run(args[0]);
#endif
Check(bytes[7] == 2 && (bytes[8] & 4) != 0, "Expected compact ILRN");
var oldFormat = (byte[])bytes.Clone();
oldFormat[8] &= 0xfb;
try { Read(oldFormat); throw new Exception("Old metadata layout accepted"); }
catch (NotSupportedException) { }
int Section(int index) => BitConverter.ToInt32(bytes, 20 + index * 20);
void Reject(int offset, byte value)
{
    var corrupt = (byte[])bytes.Clone();
    corrupt[offset] = value;
    try { Read(corrupt); throw new Exception("Invalid data accepted at " + offset); }
    catch (InvalidDataException) { }
}
Reject(Section(0), 1); // string pool is still empty
using var encoded = new BinaryReader(new MemoryStream(bytes));
int AfterNumbers(int offset, int count)
{
    encoded.BaseStream.Position = offset;
    for (int i = 0; i < count; i++) encoded.Read7BitEncodedInt();
    return checked((int)encoded.BaseStream.Position);
}
Reject(AfterNumbers(Section(1), 1), 0x7f); // definition ID outside this file
foreach (var badCount in new byte[][] { new byte[] { 0x80, 0 }, new byte[] { 255, 255, 255, 255, 8 } })
{
    var damaged = (byte[])bytes.Clone();
    badCount.CopyTo(damaged, Section(1));
    try { Read(damaged); throw new Exception("Invalid metadata count accepted"); }
    catch (InvalidDataException) { }
}
Check(bytes.AsSpan(Section(6), Section(7) - Section(6)).IndexOf("This program cannot be run in DOS mode."u8) < 0, "Embedded DOS stub");
var invalidOperand = (byte[])bytes.Clone();
int firstOp = AfterNumbers(Section(7), mode == 0 ? 1 : mode == 1 ? 2 : 0);
invalidOperand[firstOp + 1] |= 4;
invalidOperand[firstOp + 2] = 0; // a present operand cannot encode zero
try
{
    var invalid = Read(invalidOperand);
    if (mode == 2) Instructions(invalid, invalid.Types.SelectMany(t => t.Methods).First(m =>
        (int)typeof(MethodMetadata).GetField("BodyLength", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(m) > 0));
    throw new Exception("Noncanonical operand accepted");
}
catch (InvalidDataException) { }

var number = child.Fields.Single(f => f.Name == "Number");
Check(assembly.FieldReferences.Count(f => f.Name == "Number") == 1, "Repeated field");
Check(assembly.TypeReferences.Count(t => t.Name == "Example.Child") == 1, "Repeated type");
Check(ReferenceEquals(assembly.StringReferences.Single(s => s == "Number"), number.Name), "String pool");
Check(ReferenceEquals(child.Methods.Single(m => m.Name == "Sum").ReturnType, number.FieldType), "Signature pool");
object Constant(string name, bool wide)
{
    var method = child.Methods.Single(m => m.Name == name);
    var code = Instructions(assembly, method);
    var op = code.GetValue(0);
    string field = mode == 0 ? (wide ? "TokenLong" : "TokenInteger") : (wide ? "OperandLong" : "Operand");
    return op.GetType().GetField(field).GetValue(op);
}
Check((long)Constant("Min", true) == long.MinValue && (long)Constant("Max", true) == long.MaxValue,
    "64-bit signed endpoints");
Check((int)Constant("Single", false) == BitConverter.SingleToInt32Bits(-1234.125f), "Single bits");
Check((long)Constant("NegativeZero", true) == BitConverter.DoubleToInt64Bits(-0.0), "Signed zero bits");
var invalidSwitch = (byte[])bytes.Clone();
// Directory entry 5 points at the jump table count, length, then target PCs.
int firstTarget = AfterNumbers(Section(5), 2);
Check(bytes[firstTarget] < 128, "Expected a short switch target");
invalidSwitch[firstTarget] = 127;
try { Read(invalidSwitch); throw new Exception("Invalid switch target accepted"); }
catch (InvalidDataException error) { ProtectionTests.CheckDiagnostic(error, "switch target"); }
// Corrupt an independent in-memory copy to exercise the writer after read validation.
var malformed = Read(bytes);
malformed.JumpTables[0][0] = int.MaxValue;
using (var sink = new BinaryWriter(Stream.Null))
{
    try { malformed.WriteToStream(sink); throw new Exception("Invalid switch target written"); }
    catch (InvalidDataException error) { ProtectionTests.CheckDiagnostic(error, "switch target"); }
}
Check(child.Interfaces.Single().Name == "Example.IValue", "Missing interface");
Check(assembly.Types.Single(t => t.Name == "Child+Nested`1").Fields.Single().FieldType.IsGenericParameter, "Nested generic");
Check(child.Methods.Single(m => m.Name == "Identity").GenericParameters.Length == 1, "Generic method");
var matrix = child.Methods.Single(m => m.Name == "Matrix");
Check(matrix.Parameters.Single().IsByReference && matrix.Parameters.Single().ElementType.ArrayRank == 2 &&
    matrix.ReturnType.ArrayRank == 2, "By-ref rectangular array signature");
var typeOf = child.Methods.Single(m => m.Name == "TypeOfChild");
if (mode != 0)
{
    var instructions = Instructions(assembly, typeOf);
    Check(instructions.Cast<object>().Any(op => op.GetType().GetField("Code").GetValue(op).ToString() == "Call") == (mode == 1),
        "Only Neo may fold Type.GetTypeFromHandle");
}
if (mode != 2) Check(child.Methods.Single(m => m.Name == "Select").ExceptionHandlers.Length == 1, "Missing catch");
Check(assembly.JumpTables.Select(t => t.Length).OrderBy(n => n)
    .SequenceEqual(mode == 2 ? new[] { 5 } : new[] { 4, 5 }), "Module switch ownership");
Check(assembly.MethodReferences.Count(m => m.IsGenericInstance && m.GenericDefinition.Name == "Identity") == 2, "Generic calls");

var domain = new ILRuntime.Runtime.Enviorment.AppDomain(mode switch {
    0 => ILRuntimeJITFlags.NoJIT, 1 => ILRuntimeJITFlags.JITImmediately, 2 => ILRuntimeJITFlags.JITNeo,
    _ => throw new ArgumentOutOfRangeException(nameof(mode))
});
using var input = File.OpenRead(args[0]);
Action<Stream> load = domain.LoadAssembly;
var api = domain.GetType();
Check(api.GetMethod("LoadILC") == null && api.GetMethod("LoadAssembly", new[] { typeof(Stream) }) == load.Method,
    "Single-stream binary signature");
var format = api.GetMethod("LoadAssembly", new[] { typeof(Stream), typeof(bool) }).GetParameters()[1];
Check(format.Name == "precompiledAsm" && Equals(format.DefaultValue, false), "Explicit format selection");
Check(!api.GetMethods().Any(m => m.Name == "LoadAssembly" && m.GetParameters().Any(p => p.ParameterType == typeof(byte[]))),
    "Loading must not take a key");
try { domain.SetAssemblyMetadataKey(new byte[32]); throw new Exception("Plain build accepted key"); }
catch (NotSupportedException) { }
using (var wrong = new MemoryStream(bytes))
{
    try { load(wrong); throw new Exception("Precompiled input accepted as DLL"); }
    catch (BadImageFormatException) { }
    Check(wrong.CanRead, "DLL reader closed caller stream");
}
try { domain.LoadAssembly(input, precompiledAsm: true); throw new Exception("DLL accepted as precompiled input"); }
catch (NotSupportedException) { }
Check(input.CanRead && !domain.LoadedTypes.ContainsKey("Example.Child"), "Failed load mutated the domain");
input.Position = 0;
domain.LoadAssembly(input, precompiledAsm: false);
if (mode == 2)
{
    var external = assembly.Types.Single(t => t.Name == "ExternalBase");
    var derived = assembly.Types.Single(t => t.Name == "Derived");
    Check(external.RequiresVirtualBinding && derived.RequiresVirtualBinding && !child.RequiresVirtualBinding,
        "Adaptor-dependent binding must follow inheritance");
    Check(external.Layout.PrimitiveBytes >= 4 && external.Layout.VirtualMethods.Length == 0, "External base layout");
    Check(assembly.MethodReferences[external.Methods.Single(m => m.Name == "System.IDisposable.Dispose").Overrides.Single()].Name == "Dispose",
        "Explicit interface implementation");
    Check(assembly.MethodReferences.Any(m => m.Name == "ToString" && m.DeclaringType.Name == "System.Object"),
        "Virtual call must retain its declared target");
    Check(child.Layout.VirtualMethods.Length >= 2 && child.InterfaceOffsets.Single().Name == "Example.IValue", "Dispatch slots");
    Check(child.Layout.ReferenceCount == 1 && child.StaticPrimitiveBytes == 8, "Instance/static layout");
    Check(child.Fields.Single(f => f.Name == "Label").PrimitiveOffset > 0, "Field offset");
}
object Evaluate(string name, params object[] arguments)
{
    // Small independent evaluator for the two straight-line test methods.
    var method = child.Methods.Single(m => m.Name == name);
    var body = Instructions(assembly, method);
    var stack = new Stack<object>();
    var registers = Enumerable.Range(0, arguments.Length).ToDictionary(i => mode == 2 && name == "Sum" ? i * 4 : i, i => arguments[i]);
    foreach (object op in body)
    {
        int Reg(int i) => (short)op.GetType().GetField("Register" + i).GetValue(op);
        string code = op.GetType().GetField("Code").GetValue(op).ToString();
        switch (code)
        {
            case "Ldarg_0": stack.Push(arguments[0]); break;
            case "Ldarg_1": stack.Push(arguments[1]); break;
            case "Move": registers[Reg(1)] = registers[Reg(2)]; break;
            case "Add" when mode == 0: stack.Push((int)stack.Pop() + (int)stack.Pop()); break;
            case "Add": registers[Reg(1)] = (int)registers[Reg(2)] + (int)registers[Reg(3)]; break;
            case "Ret": return mode == 0 ? stack.Pop() : registers[Reg(1)];
            default: throw new Exception(code);
        }
    }
    throw new Exception("Missing return");
}
foreach (var (a,b) in new[] { (3,7), (-4,11), (int.MaxValue,1) })
    Check(Equals(Evaluate("Sum", a, b), domain.Invoke("Example.Child", "Sum", null, a, b)), "Arithmetic differs from runtime");
foreach (object value in new object[] { 42, "hello" })
{
    var types = new[] { domain.GetType(value.GetType()) };
    var expected = domain.InvokeGenericMethod("Example.Child", "Identity", types, null, value);
    Check(Equals(Evaluate("Identity", value), expected), "Generic result differs from runtime");
}
domain.Dispose();
Console.WriteLine($"Mode {mode} passed");
#endif
