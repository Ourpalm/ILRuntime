using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using ILRuntime.Runtime.CLRBinding;
using ILRuntimeTest.TestFramework;

var domain = new ILRuntime.Runtime.Enviorment.AppDomain(ILRuntime.Runtime.ILRuntimeJITFlags.JITNeo);
domain.RegisterCLRInterface(typeof(INeoCursor<int>));
if (args[0] == "slices" || args[0] == "arrays")
{
    domain.RegisterCrossBindingAdaptor(new TestClass3Adaptor());
    using var tests = File.OpenRead("../../../TestCases/bin/Release/netstandard2.1/TestCases.dll");
    domain.LoadAssembly(tests);
    if (args[0] == "arrays")
    {
        var arrayLoop = domain.LoadedTypes["TestCases.NeoRectangularArrayTest"].GetMethod("NeoRectLoop", 0);
        Measure("NeoRectLoop", () => domain.Invoke(arrayLoop, null, Array.Empty<object>()));
        return;
    }
    var slices = domain.LoadedTypes["TestCases.NeoStep18Test"];
    foreach (var name in new[] { "NeoStep18SpanLoop", "NeoStep18IndexLoop" })
    {
        var target = slices.GetMethod(name, 0);
        Measure(name, () => domain.Invoke(target, null, Array.Empty<object>()));
    }
    return;
}
if (args[0] == "values")
{
    using var tests = File.OpenRead("../../../TestCases/bin/Debug/netstandard2.1/TestCases.dll");
    domain.LoadAssembly(tests);
    var values = domain.LoadedTypes["TestCases.NeoStep182Test"];
    foreach (var name in new[] { "NeoStep182NaturalAlignment", "NeoStep182SharedValueCopy", "NeoStep182BoxedPayloadCopy" })
    {
        var target = values.GetMethod(name, 0);
        Measure(name, () => domain.Invoke(target, null, Array.Empty<object>()));
    }
    var arrays = domain.LoadedTypes["TestCases.NeoStep181Test"];
    foreach (var name in new[] { "NeoNullableArrayOnce", "NeoNullableArrayLoop" })
    {
        var target = arrays.GetMethod(name, 0);
        Measure(name, () => domain.Invoke(target, null, Array.Empty<object>()));
    }
    return;
}
using var stream = File.OpenRead("Fixture/bin/Release/netstandard2.1/Fixture.dll");
domain.LoadAssembly(stream);
if (args[0] == "generate")
{
    BindingCodeGenerator.GenerateBindingCode(domain, "Generated");
    return;
}
var initialize = Assembly.GetExecutingAssembly().GetType("ILRuntime.Runtime.Generated.CLRBindings", true)
    .GetMethod("Initialize");
initialize.Invoke(null, new object[] { domain });
CheckIsolation(domain, initialize);
var type = domain.LoadedTypes["TestCases.NeoStep20Test"];
var allocations = new System.Collections.Generic.Dictionary<string, long>();
foreach (var method in type.GetMethods())
{
    if (!method.Name.StartsWith("NeoStep20", StringComparison.Ordinal)) continue;
    domain.Invoke(method, null, Array.Empty<object>());
    Console.WriteLine("PASS " + method.Name);
    if (method.Name is "NeoStep20Sync" or "NeoStep20TaskSync" or "NeoStep20Counter" or
        "NeoStep20LongCounter" or "NeoStep20Constrained" or "NeoStep20ClrConstrained" or
        "NeoStep20OneSuspension" or "NeoStep20Resume" or "NeoStep20LocalAwaiter")
        allocations[method.Name] = Measure(method.Name, () => domain.Invoke(method, null, Array.Empty<object>()));
}
long native = Measure("NativeTask", () => NativeTask(41).GetAwaiter().GetResult());
Measure("NativeOneSuspension", () => RunNative(false));
Measure("NativeTwoSuspensions", () => RunNative(true));
if (allocations["NeoStep20Sync"] != 0 || allocations["NeoStep20Constrained"] != 0 ||
    allocations["NeoStep20Counter"] != allocations["NeoStep20LongCounter"] ||
    allocations["NeoStep20TaskSync"] != native)
    throw new Exception("Step 20 allocation regression");

static void CheckIsolation(ILRuntime.Runtime.Enviorment.AppDomain first, MethodInfo initialize)
{
    var second = new ILRuntime.Runtime.Enviorment.AppDomain(ILRuntime.Runtime.ILRuntimeJITFlags.JITNeo);
    using var assembly = File.OpenRead("Fixture/bin/Release/netstandard2.1/Fixture.dll");
    second.RegisterCLRInterface(typeof(INeoCursor<int>));
    second.LoadAssembly(assembly);
    initialize.Invoke(null, new object[] { second });
    CheckLayouts(first.LoadedTypes["TestCases.DomainProbe"], second.LoadedTypes["TestCases.DomainProbe"]);
    CheckLayouts(first.GetType(typeof(int)), second.GetType(typeof(int)));
    var a = new System.Threading.Tasks.TaskCompletionSource<int>();
    var b = new System.Threading.Tasks.TaskCompletionSource<int>();
    var left = (System.Threading.Tasks.Task<int>)first.Invoke("TestCases.DomainProbe", "ReadAfter", null, a.Task, 10);
    var right = (System.Threading.Tasks.Task<int>)second.Invoke("TestCases.DomainProbe", "ReadAfter", null, b.Task, 20);
    if (left.IsCompleted || right.IsCompleted) throw new Exception("Expected both domains to suspend");
    b.SetResult(2);
    if (right.GetAwaiter().GetResult() != 22 || left.IsCompleted) throw new Exception("Cross-domain resume");
    second.Dispose();
    a.SetResult(1);
    if (left.GetAwaiter().GetResult() != 11) throw new Exception("Lost first domain state");
    Console.WriteLine("PASS independent domains");
}

static void CheckLayouts(ILRuntime.CLR.TypeSystem.IType left, ILRuntime.CLR.TypeSystem.IType right)
{
    var layout = left.NeoValueLayout;
    if (layout == null || layout != left.NeoValueLayout || layout == right.NeoValueLayout)
        throw new Exception("Layout must belong to exactly one type instance");
}

static void RunNative(bool suspendTwice)
{
    var first = new TaskCompletionSource<int>();
    var second = new TaskCompletionSource<int>();
    if (!suspendTwice) second.SetResult(12);
    var task = Twice(first.Task, second.Task);
    first.SetResult(30);
    if (suspendTwice) second.SetResult(12);
    if (task.GetAwaiter().GetResult() != 42) throw new Exception("native resume");

    static async Task<int> Twice(Task<int> a, Task<int> b) => await a + await b;
}

static async System.Threading.Tasks.Task<int> NativeTask(int x)
{
    await System.Threading.Tasks.Task.CompletedTask;
    return x + 1;
}

static long Measure(string name, Action invoke)
{
    for (int i = 0; i < 1000; i++) invoke();
    var timer = System.Diagnostics.Stopwatch.StartNew();
    long bytes = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < 10000; i++) invoke();
    bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
    timer.Stop();
    Console.WriteLine($"{name} {bytes / 10000.0} B/invoke, {timer.Elapsed.TotalNanoseconds / 10000:F1} ns/invoke");
    return bytes;
}
