using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using ILRuntime.Runtime.Debugger;

int port;
using (var listener = new TcpListener(IPAddress.Loopback, 0))
{
    listener.Start();
    port = ((IPEndPoint)listener.LocalEndpoint).Port;
}

var profile = Guid.NewGuid().ToString();
string cli = Path.Combine(AppContext.BaseDirectory, "cli", OperatingSystem.IsWindows() ? "ilruntime-cli.exe" : "ilruntime-cli");
string source = Path.GetFullPath("../../../Player.cs", AppContext.BaseDirectory);
int line = Array.FindIndex(File.ReadAllLines(source), l => l.Contains("HP = hp +")) + 1;
string endpoint = "127.0.0.1:" + port;
int main = Environment.CurrentManagedThreadId;
Process ManagerProcess()
{
    // Only the test publish directory's manager remains after the foreground CLI exits.
    return Process.GetProcessesByName("ilruntime-cli").Single(p => p.MainModule.FileName == cli);
}
void VerifyStopped(Process manager)
{
    if (!manager.WaitForExit(5000))
        throw new Exception("Manager still running after its last session closed.");
}
JsonElement Run(params string[] command) => Invoke(false, command);
JsonElement Reject(params string[] command) => Invoke(true, command);
JsonElement Invoke(bool reject, string[] command)
{
    string result = Capture(reject, command);
    Console.WriteLine(string.Join(" ", command) + " " + result);
    return JsonDocument.Parse(result).RootElement.GetProperty(reject ? "message" : "data");
}

string Capture(bool reject, params string[] command)
{
    var start = new ProcessStartInfo(cli) { RedirectStandardOutput = true, RedirectStandardError = true };
    start.Environment["ILRUNTIME_CLI_PROFILE"] = profile;
    start.Environment["PATH"] = "";
    foreach (string arg in command) start.ArgumentList.Add(arg);
    using var process = Process.Start(start);
    var stdout = process.StandardOutput.ReadToEndAsync();
    var stderr = process.StandardError.ReadToEndAsync();
    if (!process.WaitForExit(12000)) throw new TimeoutException(command[0]);
    string result = (process.ExitCode == 0 || command[0] is "eval" or "exec" ? stdout : stderr).WaitAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();
    if ((process.ExitCode != 0) != reject) throw new Exception(result);
    return result;
}

void Eval(string expr, string value)
{
    if (Run("eval", expr).GetProperty("value").GetString() != value) throw new Exception(expr);
}

JsonElement Evaluate(int exit, string command, params string[] args)
{
    var start = new ProcessStartInfo(cli) { RedirectStandardOutput = true, RedirectStandardError = true,
        RedirectStandardInput = true, StandardOutputEncoding = System.Text.Encoding.UTF8,
        StandardInputEncoding = new System.Text.UTF8Encoding(false) };
    start.Environment["ILRUNTIME_CLI_PROFILE"] = profile;
    start.ArgumentList.Add(command);
    foreach (var arg in args) start.ArgumentList.Add(arg);
    using var process = Process.Start(start);
    var stdout = process.StandardOutput.ReadToEndAsync();
    var stderr = process.StandardError.ReadToEndAsync();
    if (args.Contains("--stdin")) process.StandardInput.Write("Report.WriteLine(\"中文\");\r\nreturn 42;");
    process.StandardInput.Close();
    if (!process.WaitForExit(20000)) throw new TimeoutException(command);
    var text = stdout.GetAwaiter().GetResult();
    Console.WriteLine(text[..Math.Min(text.Length, 700)]);
    if (process.ExitCode != exit) throw new Exception($"Expected {exit}, got {process.ExitCode}. " + stderr.Result + text);
    var json = JsonDocument.Parse(text).RootElement;
    if (json.GetProperty("schemaVersion").GetInt32() != 1 || json.GetProperty("ok").GetBoolean() != (exit == 0)
        || json.GetProperty("command").GetString() != command || json.GetProperty("durationMs").GetInt64() < 0
        || json.GetProperty("diagnostics").ValueKind != JsonValueKind.Array || json.GetProperty("output").ValueKind != JsonValueKind.Array)
        throw new Exception(text);
    return json;
}

void Expect(JsonElement result, string key, string value)
{
    if (result.GetProperty(key).ToString() != value) throw new Exception(key + " expected " + value + " in " + result);
}

void Exec(string code, string value)
{
    if (Run("exec", code).GetProperty("value").GetString() != value) throw new Exception(code);
}

var overview = Capture(false, "--help");
if (overview != Capture(false) || overview != Capture(false, "-h") ||
    overview.Contains("ilruntime-cli discover") || !overview.Contains("Inspection"))
    throw new Exception("Unexpected command overview");
var evalHelp = Capture(false, "help", "eval");
if (evalHelp != Capture(false, "eval", "--help") || !evalHelp.Contains("Running:") ||
    !evalHelp.Contains("Paused:") || !evalHelp.Contains("--frame") || !evalHelp.Contains("Examples"))
    throw new Exception("Missing eval guidance");
if (!Capture(false, "break", "add", "-h").Contains("--condition") ||
    !Capture(false, "help", "skill", "install").Contains("SKILLS_ROOT"))
    throw new Exception("Missing action help");
Reject("help", "unknown");
Console.WriteLine("CLI help checks passed.");

var skillsRoot = Directory.CreateTempSubdirectory("cli skills ");
var skillDir = Path.Combine(skillsRoot.FullName, "ilruntime-cli");
var skillPath = Path.Combine(skillDir, "SKILL.md");
try
{
    JsonElement InstallSkill() => Run("skill", "install", skillsRoot.FullName);
    Expect(InstallSkill(), "action", "installed");
    string bundled = File.ReadAllText(skillPath);
    File.WriteAllText(skillPath, "previous version");
    Reject("skill", "uninstall", skillsRoot.FullName);
    Expect(InstallSkill(), "action", "updated");
    if (File.ReadAllText(skillPath) != bundled) throw new Exception("Skill update failed.");
    File.SetLastWriteTimeUtc(skillPath, DateTime.UnixEpoch);
    var timestamp = File.GetLastWriteTimeUtc(skillPath);
    Expect(InstallSkill(), "action", "unchanged");
    if (File.GetLastWriteTimeUtc(skillPath) != timestamp) throw new Exception("Identical skill was rewritten.");
    Run("skill", "uninstall", skillsRoot.FullName);
    if (File.Exists(skillPath)) throw new Exception("Skill still installed.");
}
finally
{
    File.Delete(skillPath);
    if (Directory.Exists(skillDir)) Directory.Delete(skillDir);
    skillsRoot.Delete();
}

var domain = new ILRuntime.Runtime.Enviorment.AppDomain();
if (args is ["--ilc", var inputPath])
{
    using (var input = File.OpenRead(inputPath)) domain.LoadAssembly(input, precompiledAsm: true);
    var failure = domain.DebugService.StartDebugService(port, false);
    if (failure != null) throw new Exception(failure);
    try
    {
        var verify = Task.Run(() =>
        {
            Run("attach", endpoint);
            try
            {
                var result = Evaluate(0, "eval", "Example.Child.Sum(3, 4)");
                Expect(result, "engine", "lightweight");
                Expect(result.GetProperty("data"), "value", "7");
                Eval("return Example.Child.Sum(4, 5);", "9");
                Exec("return Example.Child.Sum(5, 6);", "11");
            }
            finally { Run("detach", "--all"); }
        });
        while (!verify.IsCompleted)
        {
            domain.DebugService.ProcessCommands();
            Thread.Sleep(10);
        }
        verify.GetAwaiter().GetResult();
    }
    finally { domain.DebugService.StopDebugService(); domain.Dispose(); }
    return;
}
AppDomain.CurrentDomain.SetData("lists", new object[] { new FaultList(true), new FaultList(false), null });
var generated = System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(
    new System.Reflection.AssemblyName("CliNoImage"), System.Reflection.Emit.AssemblyBuilderAccess.Run);
generated.DefineDynamicModule("CliNoImage");
domain.DelegateManager.RegisterFunctionDelegate<int, int>();
using var assembly = File.OpenRead(typeof(Game.Player).Assembly.Location);
using var symbols = File.OpenRead(Path.ChangeExtension(assembly.Name, ".pdb"));
domain.LoadAssembly(assembly, symbols, new ILRuntime.Mono.Cecil.Pdb.PdbReaderProvider());
#if ENABLE_NEO_MODE
// Mirror the Unity repro. The inherited boxed field owns slot one, but its
// primitive tag still reads zero, which belongs to a different object.
var fixture = (ILRuntime.CLR.TypeSystem.ILType)domain.LoadedTypes["Game.FieldFixture"];
var instance = fixture.Instantiate(false);
fixture.GetField("Stamp", out int stamp);
instance[0] = "slot zero";
if ((DateTime)instance[stamp] != default) throw new Exception("Boxed default");
instance[stamp] = new DateTime(1234);
Array.Clear(instance.Primitives);
if ((DateTime)instance[stamp] != new DateTime(1234) ||
    (DateTime)fixture.ReflectionType.GetField("Stamp").GetValue(instance) != new DateTime(1234) ||
    (string)instance[0] != "slot zero") throw new Exception("Boxed field alias");
#endif
var error = domain.DebugService.StartDebugService(port, false);
if (error != null) throw new Exception(error);
LegacyClient.Verify(domain, port, line);
domain.DebugService.ProcessCommands();
var other = new ILRuntime.Runtime.Enviorment.AppDomain();
int otherPort;
using (var listener = new TcpListener(IPAddress.Loopback, 0))
{
    listener.Start();
    otherPort = ((IPEndPoint)listener.LocalEndpoint).Port;
}
var otherError = other.DebugService.StartDebugService(otherPort, false);
if (otherError != null) throw new Exception(otherError);
other.DebugService.ProcessCommands();
using var tick = new ManualResetEventSlim();
var task = Task.Run(() =>
{
    bool attached = false;
    try
    {
        var first = Run("attach", endpoint);
        using var originalManager = ManagerProcess();
        attached = true;
        Run("attach", "--pid", Environment.ProcessId.ToString());
        if (Run("attach", endpoint).GetProperty("session").GetInt32() != first.GetProperty("session").GetInt32())
            throw new Exception("Duplicate session");
        Eval("Game.Player.MainThread()", main.ToString());
        Expect(Evaluate(2, "eval", "--stdin", "x"), "code", "ARGUMENT");
        Expect(Evaluate(2, "eval", "Game.Player.Reset(); Game.Player.Reset();"), "code", "EVAL_SCOPE");
        Expect(Evaluate(2, "exec", "int i = ;"), "code", "SYNTAX_ERROR");
        var bad = Evaluate(1, "exec", "using System.Text;\nreturn Unknown;");
        Expect(bad, "code", "COMPILE_ERROR");
        Expect(bad.GetProperty("diagnostics")[0], "column", "8");
        var importError = Evaluate(1, "exec", "using MissingNamespace;\nreturn 1;");
        Expect(importError.GetProperty("diagnostics")[0], "column", "7");
        var typeError = Evaluate(1, "exec", "return 1;\nclass Helper { Missing field; }");
        Expect(typeError.GetProperty("diagnostics")[0], "line", "2");
        Expect(typeError.GetProperty("diagnostics")[0], "column", "16");
        Expect(Evaluate(0, "exec", "--check", "Game.Player.Calls++;"), "execution", "notStarted");
        foreach (var fixtureFile in new[] { "warning-a.cs", "warning-b.cs" })
        {
            var path = Path.Combine(Path.GetDirectoryName(source), "Fixtures", fixtureFile);
            var warning = Evaluate(0, "exec", "--check", "--file", path).GetProperty("diagnostics")[0];
            Expect(warning, "source", path);
            Expect(warning, "line", "2");
            Expect(warning, "column", "5");
        }
        Expect(Evaluate(0, "eval", "Game.Player.Calls"), "engine", "lightweight");
        if (domain.LoadedTypes.Keys.Any(k => k.StartsWith("ILRuntime_DebugEval_"))) throw new Exception("check loaded a snippet.");
        Eval("Game.Player.Calls", "0");
        var concurrent = Run("attach", "127.0.0.1:" + otherPort);
        var firstId = first.GetProperty("session").ToString();
        var otherId = concurrent.GetProperty("session").ToString();
        Parallel.ForEach(new[] { firstId, otherId }, id =>
        {
            var output = Evaluate(0, "exec", "--session", id, $"Report.WriteLine(\"{id}\");").GetProperty("output");
            if (output.GetArrayLength() != 1) throw new Exception(output.ToString());
            Expect(output[0], "text", id);
        });
        Run("detach", "--session", otherId);
        if (originalManager.HasExited) throw new Exception("Manager exited with a live session.");
        Run("use", firstId);
        Expect(Evaluate(0, "exec", "--stdin").GetProperty("output")[0], "text", "中文");
        var row = Evaluate(0, "exec", "Report.Row((\"event\", \"OnLogin\"), (\"callbacks\", 3), (\"flag\", true), (\"n\", null)); return 1;");
        Expect(row.GetProperty("output")[0].GetProperty("fields"), "callbacks", "3");
        Expect(Evaluate(1, "exec", "Report.Row((\"n\", 1), (\"n\", 2));"), "code", "RUNTIME_EXCEPTION");
        Expect(Evaluate(1, "exec", "Report.Row((\"n\", 1L));"), "code", "RUNTIME_EXCEPTION");
        var failure = Evaluate(1, "exec", "Report.WriteLine(\"start\"); return Game.Player.CountAndFail();");
        Expect(failure, "execution", "threw");
        Expect(failure.GetProperty("output")[0], "text", "start");
        Expect(failure.GetProperty("exception"), "type", "System.Exception");
        if (!failure.GetProperty("exception").GetProperty("ilStack").ToString().Contains("CountAndFail")) throw new Exception(failure.ToString());
        Eval("Game.Player.Calls", "1");
        Expect(Evaluate(0, "eval", "Game.Player.Reset()").GetProperty("data"), "kind", "void");
        int budget = 65536 - "[{\"kind\":\"text\",\"text\":\"\"}]".Length;
        var limited = Evaluate(1, "exec", $"Report.WriteLine(new string('x',{budget})); Report.WriteLine(\"\");");
        Expect(limited, "code", "OUTPUT_LIMIT");
        if (limited.GetProperty("output")[0].GetProperty("text").GetString().Length != budget) throw new Exception("Truncated report.");
        Expect(Evaluate(0, "exec", "return null;").GetProperty("data"), "kind", "null");
        Expect(Evaluate(0, "eval", "return \"\";").GetProperty("data"), "kind", "scalar");
        Expect(Evaluate(0, "eval", "return long.MaxValue;").GetProperty("data"), "value", long.MaxValue.ToString());
        var page = Evaluate(0, "eval", "Game.Broken.All", "--depth", "1", "--limit", "2");
        Expect(page, "partial", "False");
        Expect(page.GetProperty("data").GetProperty("children"), "total", "3");
        var tail = Run("children", page.GetProperty("data").GetProperty("ref").ToString(), "--offset", "2");
        Expect(tail.GetProperty("items")[0], "name", "[2]");
        var rootError = Evaluate(1, "eval", "return ((object[])System.AppDomain.CurrentDomain.GetData(\"lists\"))[0];", "--depth", "1");
        Expect(rootError, "code", "EXPAND_ERROR");
        Expect(rootError.GetProperty("data"), "kind", "ref");
        var partial = Evaluate(0, "eval", "Game.Broken.All", "--depth", "2");
        Expect(partial, "partial", "True");
        var children = partial.GetProperty("data").GetProperty("children").GetProperty("items");
        Expect(children[1].GetProperty("item").GetProperty("children").GetProperty("items")[0].GetProperty("error"), "code", "MEMBER_READ_ERROR");
        Expect(children[2].GetProperty("item").GetProperty("children").GetProperty("items")[1].GetProperty("item"), "value", "90");
        Expect(Evaluate(1, "eval", "Game.Broken.All[1].Weapon"), "execution", "threw");
        var lists = Evaluate(0, "eval", "System.AppDomain.CurrentDomain.GetData(\"lists\")", "--depth", "2");
        Expect(lists, "partial", "True");
        var listItems = lists.GetProperty("data").GetProperty("children").GetProperty("items");
        Expect(listItems[0].GetProperty("item").GetProperty("childrenError"), "code", "CHILDREN_ERROR");
        var elements = listItems[1].GetProperty("item").GetProperty("children").GetProperty("items");
        Expect(elements[1].GetProperty("error"), "code", "ELEMENT_READ_ERROR");
        Expect(elements[2].GetProperty("item"), "value", "2");
        Expect(listItems[2].GetProperty("item"), "kind", "null");
        var full = Evaluate(1, "exec", "var a = new object[1025]; for(int i=0;i<a.Length;i++) a[i]=new object(); return a;", "--depth", "1", "--limit", "1025");
        Expect(full, "code", "REFERENCE_LIMIT");
        Expect(full, "execution", "completed");
        Expect(full, "partial", "True");
        if (full.GetProperty("data").GetProperty("children").GetProperty("items").GetArrayLength() == 0)
            throw new Exception("Missing partial page.");
        Run("release", "--all");
        var cilText = Capture(false, new[] { "disasm", "Game.ColdType.Value", "--cil", "--limit", "1" });
        if (!cilText.StartsWith("[CIL]") || !cilText.Contains("0000: IL_0000:")) throw new Exception(cilText);
        Reject("disasm", "Game.ColdType.Value");
        Eval("Game.Player.Calls", "0");
        Reject("disasm", "Game.Player.Cold");
        Run("disasm", "Game.Player.Cold", "--cil", "--pretty");
        Reject("disasm", "Game.Player.Cold");
        Reject("disasm", "Game.Player.Overloaded", "--cil");
        Run("disasm", "Game.Player.Overloaded(System.Boolean)", "--cil", "--json");
        var cold = Run("disasm", "Game.Player.Cold", "--compile", "--limit", "1", "--json");
        if (cold.GetProperty("instructions").GetArrayLength() != 1) throw new Exception("Paging");
        var register = Run("disasm", "Game.Player.Register", "--compile", "--json");
        var dump = Capture(false, new[] { "disasm", "Game.Player.Register" });
        Console.WriteLine(dump);
        var neo = cold.GetProperty("mode").GetString() == "NEO";
        if (!dump.Contains(neo ? ": call [fp, #4], [fp, #0]," : ": call r") ||
            !dump.Contains("Abs(") || dump.Contains("Register1") || (neo && !dump.Contains("ret [fp, #4]")))
            throw new Exception(dump);
        var dumpPage = Capture(false, new[] { "disasm", "Game.Player.Cold", "--offset", "1", "--limit", "1" });
        if (!dumpPage.Contains("0001: ") || dumpPage.Contains("0002: ")) throw new Exception(dumpPage);
        if (!neo && (register.GetProperty("mode").GetString() != "RegisterVM" ||
            cold.GetProperty("mode").GetString() != "StackVM")) throw new Exception("Wrong VM");
        if (neo)
        {
            var bound = Capture(false, new[] { "disasm", "Game.Player.BoundCall", "--compile" });
            var four = Capture(false, new[] { "disasm", "Game.Player.FourArgs", "--compile" });
            Console.WriteLine(bound);
            Console.WriteLine(four);
            if (!bound.Contains("call.clr.bound [fp, #4], [fp, #0], System.Type::")) throw new Exception(bound);
            if (!four.Contains(", [fp, #12], [fp, #8], [fp, #4], [fp, #0], System.String::")) throw new Exception(four);
            Run("frame-layout", "Game.Player.Cold");
            Reject("call-map", "Game.Player.Cold", "--instruction", "0");
            var call = register.GetProperty("instructions").EnumerateArray()
                .First(x => x.GetProperty("opcode").GetString().StartsWith("Call"));
            var map = Run("call-map", "Game.Player.Register", "--instruction", call.GetProperty("index").ToString());
            if (map.GetProperty("arguments")[0].GetProperty("copiedBytes").GetInt32() != 4)
                throw new Exception("Call copy size");
            foreach (string name in new[] { "BoolCall", "EnumCall", "InterfaceCall" })
            {
                string method = "Game.Player." + name;
                var body = Run("disasm", method, "--compile", "--json");
                var site = body.GetProperty("instructions").EnumerateArray()
                    .First(x => x.GetProperty("opcode").GetString().StartsWith("Call"));
                var mapping = Run("call-map", method, "--instruction", site.GetProperty("index").ToString());
                if (mapping.GetProperty("arguments").GetArrayLength() == 0) throw new Exception(method);
                if (name == "BoolCall")
                {
                    var arg = mapping.GetProperty("arguments")[0];
                    if (arg.GetProperty("source").GetProperty("size").GetInt32() != 4 ||
                        arg.GetProperty("destination").GetProperty("size").GetInt32() != 1 ||
                        arg.GetProperty("copiedBytes").GetInt32() != 1)
                        throw new Exception("CLR Boolean argument layout");
                }
            }
        }
        else Reject("frame-layout", "Game.Player.Cold");
        Eval("new int[]{2}[0]", "2");
        var diagnostics = Evaluate(1, "eval", "return DoesNotExist.NoSuchType;");
        if (!diagnostics.GetProperty("unavailableAssemblies").ToString().Contains("CliNoImage"))
            throw new Exception(diagnostics.ToString());
        Expect(diagnostics.GetProperty("diagnostics")[0], "id", "CS0103");
        Expect(diagnostics.GetProperty("diagnostics")[0], "column", "8");
        Reject("eval", "Game.Player.Find(1); } invalid");
        Eval("Game.Player.Calls", "0");
        Eval("Game.Player.Items.Sum()", "30");
        Eval("nameof(Game.Player.HP)", "HP");
        var file = Path.Combine(Path.GetDirectoryName(source), "Inspect.csx");
        Reject("eval", "--file", file);
        if (Run("exec", "--file", Path.GetRelativePath(Environment.CurrentDirectory, file)).GetProperty("value").GetString() != "42") throw new Exception("File exec");
        Eval("return Game.Generic<int>.Echo(8);", "8");
        Run("disasm", "Game.Generic<System.Int32>.Echo", "--json");
        Eval("return new int[]{1,2}.Select(x => x+1).Sum();", "5");
        Eval("Game.FieldFixture.Initialize()", null);
        Eval("Game.FieldFixture.Current.Stamp.Ticks", "1234");
        Eval("Game.FieldFixture.StaticStamp.Ticks", "5678");
        var adapter = Run("eval", "Game.FieldFixture.Adapter", "--depth", "1");
        if (!adapter.GetProperty("type").GetString().EndsWith("DummyDelegateAdapter") ||
            adapter.GetProperty("children").GetProperty("total").GetInt32() != 5)
            throw new Exception("Adapter metadata missing");
        Reject("eval", "Game.FieldFixture.Adapter.Delegate");
        Run("release", "--all");
        foreach (var code in new[] { "Game.Player.Find(1); return 2;", "for(int i=0;i<1;i++) Game.Player.Find(i);",
            "while(false) {}", "{ return 1; }", "int Twice(int x) => x*2;", "class C {}",
            "return Game.Player.Items.Select(x => { return x; }).Sum();" })
            if (!Reject("eval", code).GetString().Contains("exec")) throw new Exception(code);
        Eval("Game.Player.Calls", "0");
        Exec("var a = new int[]{2}; return a[0];", "2");
        Exec("var n=0; for(int i=0;i<10;i++) n+=i; return n;", "45");
        Exec("using System.Text;\nreturn new Helper().Read();\nclass Helper { int n = 6; public int Read() => this.n + new StringBuilder().Length; }", "6");
        Exec("return new Helper().Read(); class Helper { public int Read() => 9; }", "9");
        Exec("int Twice(int x) { return x*2; } Twice(1);", null);
        Expect(bad.GetProperty("diagnostics")[0], "line", "2");
        Eval("return Game.Player.Cold(System.Math.Abs(-2));", "3");
        Eval("return Game.Player.Instance.secret;", "7");
        Exec("int Twice(int x) => x*2; return Twice(3);", "6");
        Exec("var nums = new List<int> { 2, 4 }; return nums[1];", "4");
        Eval("return System.Environment.CurrentManagedThreadId;", main.ToString());
        Reject("eval", "return Game.Player.CountAndFail();");
        Eval("Game.Player.Calls", "1");
        Eval("Game.Player.Reset();", null);
        var lots = Run("eval", "Game.Player.Lots()").GetProperty("ref").ToString();
        Run("children", lots, "--limit", "100");
        if (Run("release", "--all").GetProperty("released").GetInt32() != 101) throw new Exception("Reference count");
        if (Run("release", "--all").GetProperty("released").GetInt32() != 0) throw new Exception("Empty release");
        Reject("release", lots, "--all");
        var firstRef = Run("eval", "new int[]{2}").GetProperty("ref").GetInt32();
        Run("eval", "new int[]{2}");
        if (Run("release", "--all", "--session", first.GetProperty("session").ToString()).GetProperty("released").GetInt32() != 2)
            throw new Exception("Bulk release");
        Reject("children", firstRef.ToString());
        if (Run("eval", "new int[]{2}").GetProperty("ref").GetInt32() <= firstRef) throw new Exception("Reused ID");
        Run("release", "--all");
        Eval("Game.Player.Instance.HP", "41");
        Eval("Game.Player.Current.Health", "41");
        Eval("Game.Player.Echo(\"ok\", true)", "ok");
        Eval("Game.Player.Echo(null, false)", null);
        Eval("System.Math.Abs(-7)", "7");
        Reject("eval", "this.HP");
        Reject("eval", "Game.Player.Fail()");
        Eval("Game.Player.Items[1]", "20");
        Eval("Game.Player.Instance.Add(1, Game.Player.Instance.GetHP())", "42");
        string id = Run("eval", "Game.Player.Find(1)").GetProperty("ref").ToString();
        Run("children", id);
        Run("release", id);
        Reject("children", id);
        Eval("Game.Player.Calls", "1");
        Eval("Game.Player.Reset()", null);
        Eval("Game.Player.Calls", "0");
        Eval("false && Game.Player.Fail() == 1", "False");
        Eval("true || Game.Player.Fail() == 1", "True");
        Eval("Game.Player.Instance.HP + 2 * 3", "47");
        Eval("Game.Player.Echo(null, false)?.Length ?? 9", "9");
        Eval("Game.Player.Instance.HP % 2 == 1 ? 7 : 9", "7");
        Eval("(Game.Player.Instance.HP & 1) != 0", "True");
        Reject("eval", "Game.Player.Find(1) +");
        Eval("Game.Player.Calls", "0");
        Reject("break", "add", source + ":" + line, "--condition", "hp <");
        Run("break", "add", source + ":" + line, "--condition", "hp < 0", "--timeout", "5000");
        tick.Set();
        Reject("wait", "--timeout", "150");
        Run("break", "condition", "1", "hp == 41 && this.GetHP() > 0 && Player.Items[0] == 10");
        Run("wait", "--timeout", "3000");
        var token = Run("stack")[0].GetProperty("stopToken").GetString();
        Expect(Run("status").GetProperty("stop"), "stopToken", token);
        var mapped = Evaluate(1, "exec", "return this.Unknown;").GetProperty("diagnostics")[0];
        Expect(mapped, "column", "13");
        Expect(Evaluate(0, "eval", "this.HP", "--expect-stop", token).GetProperty("data"), "value", "41");
        Run("locals");
        Eval("hp", "41");
        Eval("return hp + this.secret;", "48");
        Exec("hp = 0; return hp;", "0");
        Exec("int Read() => this.secret; return hp + Read();", "48");
        Eval("hp", "41");
        Eval("this.GetHP()", "41");
        Run("step", "over");
        Expect(Evaluate(1, "exec", "Game.Player.Calls++;", "--expect-stop", token), "code", "STALE_CONTEXT");
        Eval("this.HP", "42");
        Run("continue", "--wait");
        Expect(Evaluate(1, "eval", "Game.Player.Find(1)", "--expect-stop", token), "execution", "notStarted");
        Run("break", "clear");
        Run("continue");
        domain.DebugService.StopDebugService();
        VerifyStopped(originalManager);
        Reject("status");
        var restart = domain.DebugService.StartDebugService(port, false);
        if (restart != null) throw new Exception(restart);
        var second = Run("attach", endpoint);
        if (Environment.GetEnvironmentVariable("ILRUNTIME_TEST_BASH") is string bash)
            BashPipeline.Verify(cli, profile, bash);
        if (second.GetProperty("session").GetInt32() == first.GetProperty("session").GetInt32())
            throw new Exception("Stale session reused");
        using var singleManager = ManagerProcess();
        Run("detach");
        VerifyStopped(singleManager);
        using (var relay = new DebugRelay(port) { Legacy = true })
        {
            Run("attach", relay.Endpoint);
            Expect(Evaluate(5, "exec", "Game.Player.Calls++;"), "code", "UNSUPPORTED");
            Run("detach");
        }
        using (var relay = new DebugRelay(port) { Pending = CliProtocol.Op.Metadata })
        {
            Run("attach", relay.Endpoint);
            var metadataTimeout = Evaluate(4, "exec", "Game.Player.Calls++;", "--timeout", "1000");
            Expect(metadataTimeout, "phase", "metadata");
            Expect(metadataTimeout, "execution", "notStarted");
            if (!relay.Triggered) throw new Exception("Metadata did not reach Host.");
            relay.Pending = CliProtocol.Op.Expand;
            var timeout = Evaluate(4, "eval", "Game.Player.Instance", "--depth", "1", "--timeout", "500");
            Expect(timeout, "phase", "expand");
            Expect(timeout, "execution", "completed");
            Expect(timeout, "partial", "True");
            Expect(timeout.GetProperty("data"), "kind", "ref");
            relay.Pending = CliProtocol.Op.Execute;
            var disconnected = Evaluate(3, "exec", "Game.Player.Calls++;");
            Expect(disconnected, "execution", "unknown");
        }
        using (var relay = new DebugRelay(port) { Pending = CliProtocol.Op.Expand, Corrupt = true })
        {
            Run("attach", relay.Endpoint);
            Eval("Game.Player.Calls", "1");
            var damaged = Evaluate(1, "eval", "Game.Player.Instance", "--depth", "1");
            Expect(damaged, "partial", "True");
            Expect(damaged, "execution", "completed");
            Expect(damaged.GetProperty("data"), "kind", "ref");
            Run("detach", "--all");
        }
        using (var old = new TcpListener(IPAddress.Loopback, 0))
        {
            old.Start();
            var legacyHost = Task.Run(() =>
            {
                using var socket = old.AcceptTcpClient();
                using var stream = socket.GetStream();
                stream.ReadExactly(new byte[12]);
                var writer = new BinaryWriter(stream);
                writer.Write(13);
                writer.Write((int)DebugMessageType.SCAttachResult);
                writer.Write((byte)0);
                writer.Write(4);
            });
            string message = Reject("attach", old.LocalEndpoint.ToString()).GetString();
            if (!message.Contains("Upgrade")) throw new Exception(message);
            legacyHost.GetAwaiter().GetResult();
        }
        if (Run("sessions").GetProperty("sessions").GetArrayLength() != 0)
            throw new Exception("Failed attach left a session.");
        domain.DebugService.StopDebugService();
        DebuggerServer.GetProjectNameFunction = () => "CliFixture";
        int discoveryPort;
        using (var udp = new UdpClient(0))
            discoveryPort = ((IPEndPoint)udp.Client.LocalEndPoint).Port;
        var broadcast = domain.DebugService.StartDebugService(discoveryPort, true);
        if (broadcast != null) throw new Exception(broadcast);
        var discovered = Run("discover", "--port", discoveryPort.ToString(), "--timeout", "1200");
        if (!discovered.EnumerateArray().Any(h => h.GetProperty("Project").GetString() == "CliFixture"))
            throw new Exception("UDP discovery failed");
        Run("attach", "--pid", Environment.ProcessId.ToString(), "--port", discoveryPort.ToString(), "--timeout", "1200");
        Run("attach", "--project", "CliFixture");
        Eval("Game.Player.Instance.HP", "41");
        using var finalManager = ManagerProcess();
        Run("detach", "--all");
        attached = false;
        VerifyStopped(finalManager);
    }
    finally
    {
        if (attached) Run("detach", "--all");
    }
});
try
{
    while (!task.IsCompleted)
    {
        domain.DebugService.ProcessCommands();
        other.DebugService.ProcessCommands();
        if (tick.IsSet) domain.Invoke("Game.Player", "Tick", null);
        Thread.Sleep(10);
    }
    task.GetAwaiter().GetResult();
}
finally
{
    other.DebugService.StopDebugService();
    domain.DebugService.StopDebugService();
}
