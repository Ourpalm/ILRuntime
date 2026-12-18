using System.Net;
using System.Net.Sockets;
using ILRuntime.Runtime.Debugger;

// Forward real debugger traffic. Faults are triggered by the matching Host reply,
// so the test knows the Host has processed the request even when the CLI cannot.
sealed class DebugRelay : IDisposable
{
    readonly TcpListener listener = new(IPAddress.Loopback, 0);
    readonly TcpClient host = new();
    readonly Task pump;
    public string Endpoint => listener.LocalEndpoint.ToString();
    public volatile CliProtocol.Op Pending = CliProtocol.Op.Inspect;
    public volatile bool Legacy;
    public volatile bool Corrupt;
    public volatile bool Triggered;

    public DebugRelay(int port)
    {
        listener.Start();
        host.Connect(IPAddress.Loopback, port);
        pump = Task.Run(() =>
        {
            using var client = listener.AcceptTcpClient();
            var upstream = host.GetStream();
            var downstream = client.GetStream();
            var requests = Task.Run(() => Forward(downstream, upstream, true));
            var replies = Task.Run(() => Forward(upstream, downstream, false));
            try { Task.WhenAny(requests, replies).GetAwaiter().GetResult().GetAwaiter().GetResult(); }
            finally { client.Close(); host.Close(); }
        });
    }

    volatile CliProtocol.Op current;
    void Forward(NetworkStream input, NetworkStream output, bool request)
    {
        // The pump owns both streams. Completing one direction must not close
        // the other direction before the pump observes the completed task.
        using var reader = new BinaryReader(input, System.Text.Encoding.UTF8, leaveOpen: true);
        using var writer = new BinaryWriter(output, System.Text.Encoding.UTF8, leaveOpen: true);
        bool first = true;
        while (true)
        {
            int size;
            try { size = reader.ReadInt32(); }
            catch (EndOfStreamException) { return; }
            catch (IOException ex) when (ex.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionReset }) { return; }
            var type = (DebugMessageType)reader.ReadInt32();
            var bytes = new byte[size - 8];
            input.ReadExactly(bytes);
            if (request && type == DebugMessageType.CSCliRequest)
            {
                if (first) current = (CliProtocol.Op)bytes[5];
                first = bytes[0] == 1;
            }
            if (Legacy && type == DebugMessageType.SCAttachResult)
                Array.Resize(ref bytes, bytes.Length - 37); // capability int + length-prefixed session GUID
            if (type == DebugMessageType.SCCliResult && Pending == current)
            {
                if (bytes[0] == 0) continue;
                Pending = CliProtocol.Op.Inspect;
                Triggered = true;
                if (current == CliProtocol.Op.Execute) return;
                if (!Corrupt) continue;
                bytes[0] = 2;
            }
            writer.Write(bytes.Length + 8);
            writer.Write((int)type);
            writer.Write(bytes);
        }
    }

    public void Dispose()
    {
        listener.Stop();
        pump.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        host.Dispose();
    }
}

sealed class FaultList(bool failCount) : System.Collections.ArrayList
{
    public override int Count => failCount ? throw new InvalidOperationException("count") : 3;
    public override object this[int index]
    {
        get => index == 1 ? throw new InvalidOperationException("index") : index;
        set => throw new NotSupportedException();
    }
}
