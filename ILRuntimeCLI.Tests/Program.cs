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
using var assembly = File.OpenRead(typeof(Game.Player).Assembly.Location);
using var symbols = File.OpenRead(Path.ChangeExtension(assembly.Name, ".pdb"));
domain.LoadAssembly(assembly, symbols, new ILRuntime.Mono.Cecil.Pdb.PdbReaderProvider());
var error = domain.DebugService.StartDebugService(port, false);
if (error != null) throw new Exception(error);
LegacyClient.Verify(domain, port, line);
domain.DebugService.Pump();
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
        domain.DebugService.Pump();
        if (tick.IsSet) domain.Invoke("Game.Player", "Tick", null);
        Thread.Sleep(10);
    }
    task.GetAwaiter().GetResult();
}
finally { domain.DebugService.StopDebugService(); }
