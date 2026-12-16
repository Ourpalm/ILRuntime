using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Runtime.InteropServices;
using ILRuntime.Runtime.Debugger;

namespace ILRuntimeDebugEngine;

static class Program
{
    [DllImport("kernel32.dll")]
    static extern IntPtr GetStdHandle(int id);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetHandleInformation(IntPtr handle, uint mask, uint flags);

    // Windows can pass inherited copies of the caller's capture pipes even with redirected stdio.
    static void IsolateHandles()
    {
        if (!OperatingSystem.IsWindows()) return;
        foreach (int id in new[] { -10, -11, -12 })
        {
            var handle = GetStdHandle(id);
            if (handle != IntPtr.Zero && handle != -1 && !SetHandleInformation(handle, 1, 0))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }
    }
    static readonly string Name = "ilruntime-cli-" + Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) +
            Environment.GetEnvironmentVariable("ILRUNTIME_CLI_PROFILE"))))[..16];
    record Reply(int Exit, string Json);

    static Reply Execute(Func<object> fn)
    {
        try { return new(0, JsonSerializer.Serialize(new { ok = true, data = fn() })); }
        catch (Exception e)
        {
            var (exit, code) = e switch
            {
                TimeoutException => (4, "TIMEOUT"),
                IOException or System.Net.Sockets.SocketException => (3, "CONNECTION"),
                ArgumentException or FormatException or IndexOutOfRangeException => (2, "ARGUMENT"),
                NotSupportedException => (5, "UNSUPPORTED"),
                _ => (1, "DEBUG_ERROR")
            };
            return new(exit, JsonSerializer.Serialize(new { ok = false, code, message = e.Message }));
        }
    }

    static void Serve()
    {
        using var daemon = new Mutex(true, Name + "-server", out bool owner);
        if (!owner) return;
        var manager = new Manager();
        while (true)
        {
            var pipe = new NamedPipeServerStream(Name, PipeDirection.InOut, -1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
            pipe.WaitForConnection();
            Task.Run(() =>
            {
                using (pipe)
                {
                    try
                    {
                        using var input = new BinaryReader(pipe, Encoding.UTF8, true);
                        using var output = new BinaryWriter(pipe, Encoding.UTF8, true);
                        var args = JsonSerializer.Deserialize<string[]>(input.ReadString());
                        var response = Execute(() => manager.Run(new Arguments(args)));
                        output.Write(JsonSerializer.Serialize(response));
                        if (args is ["shutdown"] && response.Exit == 0)
                        {
                            output.Flush();
                            Environment.Exit(0);
                        }
                    }
                    catch (IOException e) { Console.Error.WriteLine(e.Message); }
                }
            });
        }
    }

    static Reply Remote(string[] args)
    {
        if (args[0] == "break" && args[1] == "add")
        {
            int colon = args[2].LastIndexOf(':');
            if (colon < 1 || !int.TryParse(args[2][(colon + 1)..], out int line) || line < 1)
                throw new ArgumentException("Expected FILE:LINE with one-based line number.");
            args[2] = Path.GetFullPath(args[2][..colon]) + args[2][colon..];
        }
        using var client = new NamedPipeClientStream(".", Name, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
        using (var startup = new Mutex(false, Name + "-startup"))
        {
            if (!startup.WaitOne(10000)) throw new TimeoutException("Session manager startup timed out.");
            try
            {
                if (!Mutex.TryOpenExisting(Name + "-server", out var daemon))
                {
                    if (args[0] != "attach") throw new IOException("No session. Run attach.");
                    var start = new ProcessStartInfo(Environment.ProcessPath)
                    {
                        UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                        RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = AppContext.BaseDirectory
                    };
                    start.ArgumentList.Add("--serve");
                    IsolateHandles();
                    Process.Start(start).Dispose();
                }
                else daemon.Dispose();
                client.Connect(5000);
            }
            finally { startup.ReleaseMutex(); }
        }
        using var writer = new BinaryWriter(client, Encoding.UTF8, true);
        using var reader = new BinaryReader(client, Encoding.UTF8, true);
        writer.Write(JsonSerializer.Serialize(args));
        return JsonSerializer.Deserialize<Reply>(reader.ReadString());
    }

    static int Main(string[] args)
    {
        if (args is ["--serve"]) { Serve(); return 0; }
        if (args.Length == 0 || args.Contains("--help"))
        {
            foreach (var item in Arguments.Usage.Where(x => args.Length == 0 || args[0] == "--help" || args[0] == x.Key))
                Console.WriteLine($"ilruntime-cli {item.Key} {item.Value}");
            Console.WriteLine("Options: --session ID --timeout MS --pretty. Source lines start at 1, frames at 0.");
            return 0;
        }
        Reply response = null;
        var local = Execute(() =>
        {
            if (args[0] == "--version") return new { version = "1.0", protocol = CliProtocol.Version };
            var a = new Arguments(args);
            if (a.Command == "discover") return Host.Discover(a);
            if (a.Command is "install" or "uninstall" or "doctor" or "skill") return Installer.Run(a);
            response = Remote(args);
            return null;
        });
        var result = response ?? local;
        if (result.Exit == 0 && args[0] == "install" && !args.Contains("--json") && !args.Contains("--pretty"))
        {
            using var doc = JsonDocument.Parse(result.Json);
            var data = doc.RootElement.GetProperty("data");
            Console.WriteLine($"已安装 {data.GetProperty("path").GetString()}");
            if (data.GetProperty("restartShell").GetBoolean())
                Console.WriteLine("请重新打开终端或 AI 客户端以加载新的 PATH。");
            Console.WriteLine("\n复制以下提示给 AI 工具安装 Skill\n");
            Console.WriteLine(Installer.Prompt);
            return 0;
        }
        (result.Exit == 0 ? Console.Out : Console.Error).WriteLine(args.Contains("--pretty")
            ? JsonSerializer.Serialize(JsonDocument.Parse(result.Json).RootElement, new JsonSerializerOptions { WriteIndented = true })
            : result.Json);
        return result.Exit;
    }
}
