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
    protected string EvaluationSession;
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
                if (r.BaseStream.Position < buffer.Length && r.ReadInt32() == CliProtocol.EvaluationVersion)
                    EvaluationSession = r.ReadString();
                attached = true;
                return true;
            case DebugMessageType.SCCliResult:
                var message = receiver.Read(buffer);
                if (message != null && BitConverter.ToInt32(message) == sequence) reply = message;
                return true;
            default: return false;
        }
    }

    protected BinaryReader Request(CliProtocol.Op op, Action<BinaryWriter> payload, int timeout, EvaluationResult state = null)
    {
        if (!commandsEnabled) throw new InvalidOperationException("Call DebugService.ProcessCommands() in the Host main loop before attaching.");
        using var data = new MemoryStream();
        using var writer = new BinaryWriter(data);
        writer.Write(++sequence);
        writer.Write((byte)op);
        payload(writer);
        reply = null;
        bool execute = op is CliProtocol.Op.Eval or CliProtocol.Op.Execute;
        if (execute && state != null) state.execution = "unknown";
        CliProtocol.Send(socket, DebugMessageType.CSCliRequest, data);
        Until(() => reply != null, timeout, execute ? "Eval timed out. Execution outcome unknown. Do not retry automatically." : op + " timed out.");
        var reader = new BinaryReader(new MemoryStream(reply, 4, reply.Length - 4), new System.Text.UTF8Encoding(false, true));
        if (!reader.ReadBoolean()) throw new InvalidOperationException(reader.ReadString());
        if (state != null)
        {
            var execution = reader.ReadString();
            if (execute) state.execution = execution switch
            {
                "completed" or "threw" or "notStarted" or "unknown" => execution,
                _ => throw new InvalidDataException("Invalid execution state.")
            };
            if (!execute && execution != "notStarted") throw new InvalidDataException("Unexpected execution state.");
            if (op == CliProtocol.Op.Execute)
            {
                using var records = System.Text.Json.JsonDocument.Parse(reader.ReadString());
                if (records.RootElement.ValueKind != System.Text.Json.JsonValueKind.Array)
                    throw new InvalidDataException("Invalid report.");
                state.output = records.RootElement.Clone();
            }
            var code = reader.ReadString();
            if (code.Length != 0)
            {
                var message = reader.ReadString();
                var detail = CliProtocol.ReadDiagnostic(reader);
                if (code == "CHILDREN_ERROR" && op == CliProtocol.Op.Expand)
                    throw new EnumerationFailure(message, ValidateNodeError(detail, true));
                state.code = code;
                if (code == "STALE_CONTEXT") state.phase = "context";
                if (execute && execution == "completed" && code != "OUTPUT_LIMIT") state.phase = "result";
                if (execution == "threw") state.exception = detail;
                if (op != CliProtocol.Op.Expand || code != "REFERENCE_LIMIT") throw new InvalidOperationException(message);
                state.message = message;
            }
        }
        return reader;
    }

    protected static object ValidateNodeError(object detail, bool enumeration)
    {
        if (detail is not Dictionary<string, object> fields || fields["message"] is not string ||
            fields["type"] is not string || fields["code"] is not string code ||
            (enumeration ? code != "CHILDREN_ERROR" : code is not ("ELEMENT_READ_ERROR" or "MEMBER_READ_ERROR")))
            throw new InvalidDataException("Invalid node error.");
        return detail;
    }

    protected sealed class EnumerationFailure(string message, object detail) : Exception(message)
    {
        public object Detail => detail;
    }
}
