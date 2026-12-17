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
    string result = (process.ExitCode == 0 ? stdout : stderr).WaitAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();
    if ((process.ExitCode != 0) != reject) throw new Exception(result);
    return result;
}

void Eval(string expr, string value)
{
    if (Run("eval", expr).GetProperty("value").GetString() != value) throw new Exception(expr);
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

var domain = new ILRuntime.Runtime.Enviorment.AppDomain();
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
using var tick = new ManualResetEventSlim();
var task = Task.Run(() =>
{
    bool attached = false;
    try
    {
        var first = Run("attach", endpoint);
        attached = true;
        Run("attach", "--pid", Environment.ProcessId.ToString());
        if (Run("attach", endpoint).GetProperty("session").GetInt32() != first.GetProperty("session").GetInt32())
            throw new Exception("Duplicate session");
        Eval("Game.Player.MainThread()", main.ToString());
        Run("disasm", "Game.ColdType.Value", "--cil");
        Reject("disasm", "Game.ColdType.Value");
        Eval("Game.Player.Calls", "0");
        Reject("disasm", "Game.Player.Cold");
        Run("disasm", "Game.Player.Cold", "--cil");
        Reject("disasm", "Game.Player.Cold");
        Reject("disasm", "Game.Player.Overloaded", "--cil");
        Run("disasm", "Game.Player.Overloaded(System.Boolean)", "--cil");
        var cold = Run("disasm", "Game.Player.Cold", "--compile", "--limit", "1");
        if (cold.GetProperty("instructions").GetArrayLength() != 1) throw new Exception("Paging");
        var register = Run("disasm", "Game.Player.Register", "--compile");
        var neo = cold.GetProperty("mode").GetString() == "NEO";
        if (!neo && (register.GetProperty("mode").GetString() != "RegisterVM" ||
            cold.GetProperty("mode").GetString() != "StackVM")) throw new Exception("Wrong VM");
        if (neo)
        {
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
                var body = Run("disasm", method, "--compile");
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
        string diagnostics = Reject("eval", "return DoesNotExist.NoSuchType;").GetString();
        if (!diagnostics.Contains("CliNoImage") || !diagnostics.Contains("eval(1,8)") || !diagnostics.Contains("CS0103"))
            throw new Exception(diagnostics);
        Reject("eval", "Game.Player.Find(1); } invalid");
        Eval("Game.Player.Calls", "0");
        Eval("Game.Player.Items.Sum()", "30");
        Eval("nameof(Game.Player.HP)", "HP");
        var file = Path.Combine(Path.GetDirectoryName(source), "Inspect.csx");
        Reject("eval", "--file", file);
        if (Run("exec", "--file", Path.GetRelativePath(Environment.CurrentDirectory, file)).GetProperty("value").GetString() != "42") throw new Exception("File exec");
        Eval("return Game.Generic<int>.Echo(8);", "8");
        Run("disasm", "Game.Generic<System.Int32>.Echo");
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
        if (!Reject("exec", "using System.Text;\nreturn Unknown;").GetString().Contains("exec(2,8)"))
            throw new Exception("Incorrect exec diagnostic location");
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
        Run("stack");
        Run("locals");
        Eval("hp", "41");
        Eval("return hp + this.secret;", "48");
        Exec("hp = 0; return hp;", "0");
        Exec("int Read() => this.secret; return hp + Read();", "48");
        Eval("hp", "41");
        Eval("this.GetHP()", "41");
        Run("step", "over");
        Eval("this.HP", "42");
        Run("break", "clear");
        Run("continue");
        domain.DebugService.StopDebugService();
        Reject("status");
        var restart = domain.DebugService.StartDebugService(port, false);
        if (restart != null) throw new Exception(restart);
        var second = Run("attach", endpoint);
        if (second.GetProperty("session").GetInt32() == first.GetProperty("session").GetInt32())
            throw new Exception("Stale session reused");
        Run("detach");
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
        Run("sessions");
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
    }
    finally
    {
        if (attached)
        {
            Run("detach", "--all");
            Run("shutdown");
        }
    }
});
try
{
    while (!task.IsCompleted)
    {
        domain.DebugService.ProcessCommands();
        if (tick.IsSet) domain.Invoke("Game.Player", "Tick", null);
        Thread.Sleep(10);
    }
    task.GetAwaiter().GetResult();
}
finally { domain.DebugService.StopDebugService(); }
