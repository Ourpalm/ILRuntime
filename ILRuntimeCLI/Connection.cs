using ILRuntime.Runtime.Debugger;
using ILRuntime.Runtime.Debugger.Protocol;

namespace ILRuntimeDebugEngine;

abstract partial class DebuggedProcess
{
    protected readonly object Gate = new();
    Exception failure;
    bool attached, commandsEnabled;
    protected int HostPid;
    protected string Project, Machine;
    int sequence;
    byte[] reply;
    readonly CliProtocol.Receiver receiver = new();
    public bool Alive => !closed && failure == null && !socket.Disconnected;

    protected void Open(int timeout)
    {
        OnDisconnected = () => { lock (Gate) Monitor.PulseAll(Gate); };
        if (!SpinWait.SpinUntil(() => Connected || ConnectFailed || closed, timeout))
            throw new TimeoutException("TCP connect timed out.");
        lock (Gate)
        {
            if (!Connected || closed) throw new IOException("Cannot connect to Host.");
            socket.Send(DebugMessageType.CSAttach, BitConverter.GetBytes(CliProtocol.Version), 4);
            Until(() => attached, timeout, "Attach timed out. Another debugger may own the Host.");
        }
    }

    void Fail(Exception ex) => failure = ex;

    protected void Until(Func<bool> done, int timeout, string message)
    {
        var end = Environment.TickCount64 + timeout;
        while (true)
        {
            if (failure != null) throw failure;
            if (!Alive) throw new IOException("Host disconnected. Attach again.");
            if (done()) return;
            long remaining = end - Environment.TickCount64;
            if (remaining <= 0) throw new TimeoutException(message);
            Monitor.Wait(Gate, (int)remaining);
        }
    }

    bool HandleCliMessage(DebugMessageType type, byte[] buffer)
    {
        using var r = new BinaryReader(new MemoryStream(buffer));
        switch (type)
        {
            case DebugMessageType.SCAttachResult:
                if ((AttachResults)r.ReadByte() != AttachResults.OK) throw new IOException("Attach rejected.");
                if (r.ReadInt32() != DebuggerServer.Version || buffer.Length < 11 || r.ReadInt32() != CliProtocol.Version)
                    throw new NotSupportedException("Upgrade the ILRuntime Host for CLI support.");
                commandsEnabled = r.ReadBoolean();
                HostPid = r.ReadInt32();
                Project = r.ReadString();
                Machine = r.ReadString();
                attached = true;
                return true;
            case DebugMessageType.SCCliResult:
                var message = receiver.Read(buffer);
                if (message != null && BitConverter.ToInt32(message) == sequence) reply = message;
                return true;
            default: return false;
        }
    }

    protected BinaryReader Request(CliProtocol.Op op, Action<BinaryWriter> payload, int timeout)
    {
        if (!commandsEnabled) throw new InvalidOperationException("Call DebugService.ProcessCommands() in the Host main loop before attaching.");
        using var data = new MemoryStream();
        using var writer = new BinaryWriter(data);
        writer.Write(++sequence);
        writer.Write((byte)op);
        payload(writer);
        reply = null;
        CliProtocol.Send(socket, DebugMessageType.CSCliRequest, data);
        Until(() => reply != null, timeout, "Eval timed out. Execution outcome unknown. Do not retry automatically.");
        var reader = new BinaryReader(new MemoryStream(reply, 4, reply.Length - 4));
        if (!reader.ReadBoolean()) throw new InvalidOperationException(reader.ReadString());
        return reader;
    }
}
