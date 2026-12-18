using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Text.Encodings.Web;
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
    static readonly string Name = "ilruntime-cli-session-" + CliProtocol.Version + "-" + Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) +
            Environment.GetEnvironmentVariable("ILRUNTIME_CLI_PROFILE"))))[..16];
    record Reply(int Exit, string Json);
    // Each of the Host's 1024 references can contribute a node, page, array and entry.
    static readonly JsonSerializerOptions Output = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, MaxDepth = 4104 };
    record CommandRequest(string[] Args, string Source, string Origin);

    static Reply Evaluate(CommandRequest request, Manager manager)
    {
        var state = new EvaluationResult(request.Args[0]);
        try
        {
            var a = new Arguments(request.Args) { Source = request.Source, Origin = request.Origin, Result = state };
            state.phase = "transport";
            manager.Run(a);
            state.phase = "complete";
            state.ok = true;
        }
        catch (Exception e) { state.Fail(e); }
        return new(state.Exit, JsonSerializer.Serialize(state, Output));
    }

    static string ErrorMessage(Exception error)
    {
        // Native socket messages follow the OS language even with an English UI culture.
        if (error.GetBaseException() is SocketException socket)
        {
            string reason = socket.SocketErrorCode switch
            {
                SocketError.AccessDenied => "Permission denied for the socket operation",
                SocketError.AddressAlreadyInUse => "Address already in use",
                SocketError.ConnectionRefused => "Connection refused",
                SocketError.TimedOut => "Socket operation timed out",
                _ => "Socket operation failed"
            };
            return $"{reason} ({socket.SocketErrorCode}, native error {socket.NativeErrorCode}).";
        }
        if (error is System.ComponentModel.Win32Exception native)
            return $"System operation failed (native error {native.NativeErrorCode}).";
        return error.Message;
    }

    static Reply Execute(Func<object> fn)
    {
        try { return new(0, JsonSerializer.Serialize(new { ok = true, data = fn() }, Output)); }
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
            return new(exit, JsonSerializer.Serialize(new { ok = false, code, message = ErrorMessage(e) }, Output));
        }
    }

    static void Serve()
    {
        using var daemon = new Mutex(false, Name + "-server", out bool owner);
        if (!owner) return;
        using var idle = new AutoResetEvent(false);
        using var startup = new Mutex(false, Name + "-startup");
        int active = 0;
        var manager = new Manager(() => idle.Set());

        void Handle(NamedPipeServerStream pipe)
        {
            try
            {
                using (pipe)
                {
                    pipe.WriteByte(1);
                    using var input = new BinaryReader(pipe, Encoding.UTF8, true);
                    using var output = new BinaryWriter(pipe, Encoding.UTF8, true);
                    var request = JsonSerializer.Deserialize<CommandRequest>(input.ReadString());
                    var args = request.Args;
                    var response = args[0] is "eval" or "exec" ? Evaluate(request, manager) : Execute(() =>
                        manager.Run(new Arguments(args) { Source = request.Source, Origin = request.Origin }));
                    output.Write(JsonSerializer.Serialize(response));
                }
            }
            catch (IOException e) { Console.Error.WriteLine(ErrorMessage(e)); }
            finally
            {
                if (Interlocked.Decrement(ref active) == 0) idle.Set();
            }
        }

        while (true)
        {
            var pipe = new NamedPipeServerStream(Name, PipeDirection.InOut, -1, PipeTransmissionMode.Byte,
                PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
            var accept = pipe.WaitForConnectionAsync();
            using var connected = ((IAsyncResult)accept).AsyncWaitHandle;
            while (WaitHandle.WaitAny([connected, idle]) == 1)
            {
                if (Volatile.Read(ref active) != 0 || manager.HasActiveSessions) continue;
                // A client owns startup until we acknowledge its connection. Accept
                // that client or retire the listener before another client starts.
                if (WaitHandle.WaitAny([connected, startup]) == 0) break;
                try
                {
                    pipe.Dispose();
                    daemon.Dispose();
                    return;
                }
                finally { startup.ReleaseMutex(); }
            }
            accept.GetAwaiter().GetResult();
            Interlocked.Increment(ref active);
            Task.Run(() => Handle(pipe));
        }
    }

    static Reply Remote(string[] args, Arguments a, EvaluationResult state)
    {
        string source = null, origin = null;
        if (a.Command is "eval" or "exec")
        {
            var utf8 = new UTF8Encoding(false, true);
            origin = a.Has("file") ? a["file"] : a.Has("stdin") ? "<stdin>" : "<inline>";
            if (a.Has("stdin"))
            {
                using var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(true, true), false);
                source = input.ReadToEnd();
            }
            else source = a.Has("file") ? File.ReadAllText(origin, utf8) : a.Items[0];
            if (state != null) state.phase = "transport";
        }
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
                    if (a.Command == "sessions") return Execute(() => new { current = 0, sessions = Array.Empty<object>() });
                    if (a.Command == "shutdown") return Execute(() => new { shutdown = true });
                    if (a.Command == "detach" && a.Has("all")) return Execute(() => new { detached = "all" });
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
                if (client.ReadByte() != 1) throw new IOException("Session manager did not accept the request.");
            }
            finally { startup.ReleaseMutex(); }
        }
        using var writer = new BinaryWriter(client, Encoding.UTF8, true);
        using var reader = new BinaryReader(client, Encoding.UTF8, true);
        var payload = JsonSerializer.Serialize(new CommandRequest(args, source, origin));
        if (state != null) state.execution = "unknown";
        writer.Write(payload);
        return JsonSerializer.Deserialize<Reply>(reader.ReadString());
    }

    static void PrintDisassembly(JsonElement data)
    {
        string mode = data.GetProperty("mode").GetString();
        int total = data.GetProperty("total").GetInt32();
        Console.WriteLine($"[{mode}] {data.GetProperty("method")} ({total} instructions)");
        foreach (var row in data.GetProperty("instructions").EnumerateArray())
        {
            int index = row.GetProperty("index").GetInt32();
            string opcode = row.GetProperty("opcode").GetString();
            string text;
            if (mode == "StackVM")
            {
                text = opcode.ToLowerInvariant().Replace('_', '.');
                if (row.GetProperty("cil").GetString() is string cil)
                {
                    int start = cil.IndexOf(": ", StringComparison.Ordinal) + 2;
                    int operand = cil.IndexOf(' ', start);
                    if (operand >= 0) text += cil[operand..];
                }
                else
                    text += $" token={row.GetProperty("TokenInteger")}, long={row.GetProperty("TokenLong")}";
            }
            else
            {
                text = row.GetProperty("text").GetString();
                // Older Neo hosts emit the enum name followed by the target.
                if (mode == "NEO" && text.StartsWith(opcode + " ", StringComparison.Ordinal))
                    text = opcode.ToLowerInvariant().Replace('_', '.') + text[opcode.Length..];
            }
            Console.WriteLine($"{index:D4}: {text.TrimEnd().Replace("\r", "\\r").Replace("\n", "\\n")}");
        }
    }

    static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("en-US");
        if (args is ["--serve"]) { Serve(); return 0; }
        if (args.Length == 0 || args[0] == "help" || args.Contains("--help") || args.Contains("-h"))
        {
            var help = Execute(() => { Help.Print(args); return null; });
            if (help.Exit != 0) Console.Error.WriteLine(help.Json);
            return help.Exit;
        }
        if (args[0] is "eval" or "exec")
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            var timer = Stopwatch.StartNew();
            var state = new EvaluationResult(args[0]);
            try
            {
                var reply = Remote(args, new Arguments(args), state);
                var json = System.Text.Json.Nodes.JsonNode.Parse(reply.Json, documentOptions: new() { MaxDepth = Output.MaxDepth });
                json["durationMs"] = timer.ElapsedMilliseconds;
                Console.WriteLine(json.ToJsonString(new JsonSerializerOptions(Output) { WriteIndented = args.Contains("--pretty") }));
                return reply.Exit;
            }
            catch (Exception e)
            {
                state.Fail(e);
                state.durationMs = timer.ElapsedMilliseconds;
                Console.WriteLine(JsonSerializer.Serialize(state, Output));
                return state.Exit;
            }
        }
        Reply response = null;
        var local = Execute(() =>
        {
            if (args[0] == "--version") return new { version = "2.0", protocol = CliProtocol.Version };
            var a = new Arguments(args);
            if (a.Command == "discover") return Host.Discover(a);
            if (a.Command is "install" or "uninstall" or "doctor" or "skill") return Installer.Run(a);
            response = Remote(args, a, null);
            return null;
        });
        var result = response ?? local;
        if (result.Exit == 0 && args[0] == "disasm" && !args.Contains("--json") && !args.Contains("--pretty"))
        {
            using var doc = JsonDocument.Parse(result.Json);
            PrintDisassembly(doc.RootElement.GetProperty("data"));
            return 0;
        }
        if (result.Exit == 0 && args[0] == "install" && !args.Contains("--json") && !args.Contains("--pretty"))
        {
            using var doc = JsonDocument.Parse(result.Json);
            var data = doc.RootElement.GetProperty("data");
            Console.WriteLine($"Installed {data.GetProperty("path").GetString()}");
            if (data.GetProperty("restartShell").GetBoolean())
                Console.WriteLine("Restart your terminal or AI client to reload PATH.");
            Console.WriteLine("\nCopy the following prompt into your AI tool to install the skill.\n");
            Console.WriteLine(Installer.Prompt);
            return 0;
        }
        (result.Exit == 0 ? Console.Out : Console.Error).WriteLine(args.Contains("--pretty")
            ? JsonSerializer.Serialize(JsonDocument.Parse(result.Json).RootElement, new JsonSerializerOptions(Output) { WriteIndented = true })
            : result.Json);
        return result.Exit;
    }
}
