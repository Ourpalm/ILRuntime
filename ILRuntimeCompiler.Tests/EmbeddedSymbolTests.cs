using System.Net;
using System.Net.Sockets;
using ILRuntime.Runtime;
using ILRuntime.Runtime.Debugger;
using ILRuntime.Runtime.Debugger.Protocol;
using ILRuntime.Mono.Cecil.Pdb;
using ILRuntime;

static class EmbeddedSymbolTests
{
    public static void Run(string path, int mode)
    {
        var flags = new[] {
            ILRuntimeJITFlags.NoJIT, ILRuntimeJITFlags.JITImmediately, ILRuntimeJITFlags.JITNeo
        }[mode];
        using var input = File.OpenRead(path);
        using var pdb = path.EndsWith(".dll") ? File.OpenRead(Path.ChangeExtension(path, ".pdb")) : null;
        var domain = new ILRuntime.Runtime.Enviorment.AppDomain(flags);
        try
        {
            if (path.EndsWith(".dll"))
            {
                domain.LoadAssembly(input, pdb, new PdbReaderProvider());
                Verify(domain);
            }
            else
            {
                CheckCorruption(path);
                domain.LoadAssembly(input, precompiledAsm: true);
                // Bind and execute before attaching. Allow related methods to share
                // debug data, but a normal call must not expand the entire module.
                if ((int)domain.Invoke("Example.Child", "DebugCaller", null, 4) != 29)
                    throw new Exception("Unexpected result before debugger attachment");
                var caller = (ILRuntime.CLR.Method.ILMethod)domain.GetType("Example.Child").GetMethod("DebugCaller", 1);
                var methods = caller.Definition.Module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody);
                if (methods.All(m => m.Body.Instructions.Count != 0))
                    throw new Exception("Ordinary execution expanded all embedded symbols");
                CheckIsolation(path, flags, domain);
                // Verify expects one interpreter. Generic static constructors in
                // the sharing checks can rent a second one during nested calls.
                Verify(domain);
#if ENABLE_NEO_MODE && !ILRUNTIME_HARDENED
                OfflineTests.CheckSymbols(domain);
#endif
                if (methods.All(m => m.Body.Instructions.Count != 0))
                    throw new Exception("Debugging a few methods expanded all embedded symbols");
            }
        }
        finally { domain.Dispose(); }
    }

    static void CheckIsolation(string path, int flags, ILRuntime.Runtime.Enviorment.AppDomain first)
    {
        using var input = File.OpenRead(path);
        var second = new ILRuntime.Runtime.Enviorment.AppDomain(flags);
        try
        {
            second.LoadAssembly(input, precompiledAsm: true);
            var a = (ILRuntime.CLR.Method.ILMethod)first.GetType("Example.Child").GetMethod("DebugThrow", 1);
            var b = (ILRuntime.CLR.Method.ILMethod)second.GetType("Example.Child").GetMethod("DebugThrow", 1);
            int before = a.Definition.Body.Instructions.Count;
            CheckException(second);
            if (ReferenceEquals(a.Definition, b.Definition) || a.Definition.Body.Instructions.Count != before ||
                !b.Definition.DebugInformation.HasSequencePoints)
                throw new Exception("Symbol decoding crossed AppDomain boundaries");
        }
        finally { second.Dispose(); }
    }

    static void CheckCorruption(string path)
    {
        var bytes = File.ReadAllBytes(path);
        int offset = BitConverter.ToInt32(bytes, 16 + 8 * 20 + 4);
        Array.Fill(bytes, (byte)0xff, offset, 5);
        using var reader = new BinaryReader(new MemoryStream(bytes));
        try { PrecompiledAssembly.FromStream(reader); }
        catch (InvalidDataException) { return; }
        throw new Exception("Accepted invalid symbol string count");
    }

    static void Verify(ILRuntime.Runtime.Enviorment.AppDomain domain)
    {
        const string type = "Example.Child";
        int port;
        using (var listener = new TcpListener(IPAddress.Loopback, 0))
        {
            listener.Start();
            port = ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        var error = domain.DebugService.StartDebugService(port, false);
        if (error != null) throw new Exception(error);
        try
        {
            using var client = new TcpClient("127.0.0.1", port) { ReceiveTimeout = 5000 };
            using var stream = client.GetStream();
            using var reader = new BinaryReader(stream);
            using var writer = new BinaryWriter(stream);
            void Send(DebugMessageType message, Action<BinaryWriter> payload)
            {
                using var bytes = new MemoryStream();
                using var w = new BinaryWriter(bytes);
                payload(w);
                writer.Write(8 + (int)bytes.Length);
                writer.Write((int)message);
                writer.Write(bytes.ToArray());
            }
            BinaryReader Receive(DebugMessageType expected)
            {
                while (true)
                {
                    int size = reader.ReadInt32() - 8;
                    var message = (DebugMessageType)reader.ReadInt32();
                    var payload = reader.ReadBytes(size);
                    if (message == DebugMessageType.SCThreadStarted) continue;
                    if (message != expected) throw new Exception($"Expected {expected}, got {message}");
                    return new BinaryReader(new MemoryStream(payload));
                }
            }
            Send(DebugMessageType.CSAttach, _ => { });
            using var attach = Receive(DebugMessageType.SCAttachResult);
            Send(DebugMessageType.CSBindBreakpoint, w =>
            {
                w.Write(17); w.Write(false); w.Write("Example"); w.Write("Child"); w.Write("DebugLeaf");
                w.Write(701); w.Write(701); w.Write(true);
                w.Write((byte)BreakpointConditionStyle.WhenTrue); w.Write("number == 5"); w.Write(0);
            });
            using var binding = Receive(DebugMessageType.SCBindBreakpointResult);
            if (binding.ReadInt32() != 17 || binding.ReadByte() != (byte)BindBreakpointResults.OK)
                throw new Exception("Failed to bind DebugLeaf");
            var task = Task.Run(() => domain.Invoke(type, "DebugCaller", null, 4));
            int Stop(DebugMessageType message, int expectedLine)
            {
                using var r = Receive(message);
                if (message == DebugMessageType.SCBreakpointHit && r.ReadInt32() != 17) throw new Exception();
                int thread = r.ReadInt32();
                if (r.ReadInt32() != 1 || r.ReadInt32() != thread) throw new Exception("Unexpected thread");
                int frames = r.ReadInt32();
                if (frames != 2) throw new Exception($"Expected two frames, got {frames}");
                for (int i = 0; i < frames; i++)
                {
                    string method = r.ReadString(), file = r.ReadString();
                    int line = r.ReadInt32() + 1;
                    r.ReadInt32(); r.ReadInt32(); r.ReadInt32(); r.ReadInt32();
                    var vars = new Dictionary<string, string>();
                    for (int n = r.ReadInt32(); n > 0; n--)
                    {
                        r.ReadInt64(); r.ReadByte(); r.ReadInt32();
                        vars.Add(r.ReadString(), r.ReadString());
                        r.ReadByte(); r.ReadString(); r.ReadBoolean(); r.ReadBoolean(); r.ReadBoolean();
                    }
                    Console.WriteLine($"{method} {file}:{line} {string.Join(", ", vars)}");
                    if (!file.EndsWith("DebugFixture.cs") || line != (i == 0 ? expectedLine : 712))
                        throw new Exception("Incorrect source mapping");
                    if (i == 0 && (vars["number"] != "5" || vars["doubled"] != (expectedLine == 702 ? "10" : "15")))
                        throw new Exception("Incorrect variable values");
                    if (i == 1 && (vars["input"] != "4" || vars["first"] != "13"))
                        throw new Exception("Incorrect caller values");
                }
                return thread;
            }
            int thread = Stop(DebugMessageType.SCBreakpointHit, 702);
            Send(DebugMessageType.CSStep, w => { w.Write(thread); w.Write((byte)StepTypes.Over); });
            Stop(DebugMessageType.SCStepComplete, 703);
            Send(DebugMessageType.CSExecute, w => w.Write(thread));
            if (!task.Wait(5000) || (int)task.Result != 29) throw new Exception("Resume failed");
        }
        finally { domain.DebugService.StopDebugService(); }
        CheckException(domain);
        Console.WriteLine("Embedded symbol checks passed");
    }

    static void CheckException(ILRuntime.Runtime.Enviorment.AppDomain domain)
    {
        try { domain.Invoke("Example.Child", "DebugThrow", null, 42); throw new Exception("Expected exception"); }
        catch (ILRuntime.Runtime.Intepreter.ILRuntimeException e)
        {
            if (!e.ToString().Contains("DebugFixture.cs:721")) throw;
        }
    }
}
