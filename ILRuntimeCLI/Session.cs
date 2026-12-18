using ILRuntime.Runtime.Debugger;
using ILRuntime.Runtime.Debugger.Protocol;

namespace ILRuntimeDebugEngine;

sealed partial class Session : DebuggedProcess
{
    sealed class DebugThread(int id) : IThread
    {
        public int ThreadID => id;
        public StackFrameInfo[] StackFrames { get; set; }
    }

    sealed class Point : IBreakPoint
    {
        readonly Session owner;
        public readonly int Id;
        public bool Enabled = true;
        public string Condition;
        public BindBreakpointResults? Result;
        public override bool IsBound => Result == BindBreakpointResults.OK;
        public override string ConditionExpression => Condition;
        public override int GetHashCode() => Id;
        public override void Bound(BindBreakpointResults res) => Result = res;
        public Point(Session owner, int id, string location, string condition)
        {
            this.owner = owner;
            Id = id;
            int colon = location.LastIndexOf(':');
            DocumentName = location[..colon];
            StartLine = EndLine = int.Parse(location[(colon + 1)..]) - 1;
            Condition = condition;
        }

        public override bool TryBind()
        {
            var msg = CreateBindRequest(Enabled, Condition == null ? BreakpointConditionStyle.None : BreakpointConditionStyle.WhenTrue, Condition);
            Result = null;
            owner.AddPendingBreakpoint(this);
            owner.SendBindBreakpoint(msg);
            return true;
        }

        public object Info => new { id = Id, file = DocumentName, line = StartLine + 1, enabled = Enabled,
            condition = Condition, binding = Result?.ToString() ?? "Pending" };
    }

    public readonly int Id;
    public readonly Host Host;
    readonly Dictionary<int, Point> points = new();
    readonly Queue<object> events = new();
    int nextPoint;
    int? stopped;
    int generation;
    string Token(int thread, int frame) => CliProtocol.StopToken(EvaluationSession, generation, thread, frame);
    object stop;
    string conditionError;
    public Session(int id, Host host, int timeout) : base(host.Ip, host.Port)
    {
        Id = id;
        try
        {
            Open(timeout);
            if (host.Pid.HasValue && (host.Pid != HostPid || host.Project != Project))
                throw new IOException("Host identity changed after discovery.");
            Host = host with { Pid = HostPid, Project = Project, Machine = Machine };
        }
        catch { Close(); throw; }
    }

    public object Info
    {
        get
        {
            lock (Gate) return new { session = Id, host = Host, state = !Alive ? "disconnected" : stopped.HasValue ? "paused" : "running", stop };
        }
    }

    protected override IThread HandleTheadStarted(int id)
    {
        events.Enqueue(new { started = id });
        return new DebugThread(id);
    }
    protected override void HandleThreadEnded(IThread thread) => events.Enqueue(new { ended = thread.ThreadID });
    protected override IProperty CreateProperty(IStackFrame frame, VariableInfo info) => throw new NotSupportedException();
    protected override void HandleModuleLoaded(string module)
    {
        events.Enqueue(new { module });
        foreach (var point in points.Values.Where(p => p.Result == BindBreakpointResults.TypeNotFound)) point.TryBind();
    }
    protected override void HandleShowErrorMessageBox(string message)
    {
        conditionError = message;
        events.Enqueue(new { error = message });
    }
    protected override void HandleBreakpointHit(IBreakPoint bp, IThread thread) => Stop(thread, ((Point)bp).Id);
    protected override void HandleStepCompelte(IThread thread) => Stop(thread, null);
    void Stop(IThread thread, int? point)
    {
        stopped = thread.ThreadID;
        generation++;
        conditionError = null;
        var frame = ((DebugThread)thread).StackFrames[0];
        var info = new Dictionary<string, object> {
            ["reason"] = point == null ? "step" : "breakpoint", ["breakpoint"] = point, ["thread"] = stopped,
            ["file"] = frame.DocumentName, ["line"] = frame.StartLine + 1, ["method"] = frame.MethodName };
        if (EvaluationSession != null) info.Add("stopToken", Token(thread.ThreadID, 0));
        stop = info;
        events.Enqueue(stop);
    }

    object Break(Arguments a)
    {
        var items = a.Items;
        switch (items[0])
        {
            case "list": return points.Values.Select(p => p.Info).ToArray();
            case "add":
                if (a.Has("condition")) DebugService.ValidateBreakpointCondition(a["condition"]);
                var bp = new Point(this, ++nextPoint, items[1], a["condition"]);
                bp.TryBind();
                points.Add(bp.Id, bp);
                Until(() => bp.Result.HasValue, a.Timeout, "Binding timed out. Check break list.");
                if (bp.Result == BindBreakpointResults.CodeNotFound) throw new InvalidOperationException("Code not found. Breakpoint " + bp.Id);
                return bp.Info;
            case "clear":
                foreach (int id in points.Keys) SendDeleteBreakpoint(id);
                points.Clear();
                return new { cleared = true };
        }
        var p = points[int.Parse(items[1])];
        switch (items[0])
        {
            case "remove": SendDeleteBreakpoint(p.Id); points.Remove(p.Id); return new { removed = p.Id };
            case "enable": case "disable":
                SendSetBreakpointEnabled(p.Id, p.Enabled = items[0] == "enable");
                break;
            case "condition":
                DebugService.ValidateBreakpointCondition(items[2]);
                SendSetBreakpointCondition(p.Id, BreakpointConditionStyle.WhenTrue, items[2]);
                p.Condition = items[2];
                break;
            default: throw new ArgumentException(items[0]);
        }
        return p.Info;
    }

    sealed record Value(string type, string value, int? @ref, object children = null);
    sealed class Node(Value valueInfo)
    {
        public string type => valueInfo.type;
        public string value => valueInfo.value;
        public int? @ref => valueInfo.@ref;
        public string kind => @ref != null ? "ref" : value != null ? "scalar" : type == "System.Void" ? "void" : "null";
        public object children { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public object childrenError { get; set; }
    }

    void ExpandNode(Node node, int depth, Arguments a, bool root)
    {
        if (depth == 0 || node.@ref == null) return;
        var state = a.Result;
        state.phase = "expand";
        int limit = a.Number("limit", 20, 1);
        var next = new List<Node>();
        try
        {
            using var reader = Request(CliProtocol.Op.Expand, w =>
            {
                w.Write(node.@ref.Value);
                w.Write(0);
                w.Write(limit);
            }, a.Timeout, state);
            int total = reader.ReadInt32(), count = reader.ReadInt32();
            if (count < 0 || count > Math.Min(limit, total) ||
                (state.code == null && count != Math.Min(limit, total))) throw new InvalidDataException("Invalid page size.");
            var items = new List<object>();
            node.children = new { total, items };
            for (int i = 0; i < count; i++)
            {
                var name = reader.ReadString();
                if (ReadFlag(reader))
                {
                    var item = new Node(Read(reader));
                    items.Add(new { name, item });
                    next.Add(item);
                }
                else
                {
                    var error = ValidateNodeError(CliProtocol.ReadDiagnostic(reader), false);
                    items.Add(new { name, error });
                    state.partial = true;
                }
            }
            if (state.code != null) throw new InvalidOperationException(state.message);
            if (reader.BaseStream.Position != reader.BaseStream.Length) throw new InvalidDataException("Trailing page data.");
        }
        catch (EnumerationFailure e) when (!root)
        {
            state.partial = true;
            node.childrenError = e.Detail;
            return;
        }
        foreach (var child in next) ExpandNode(child, depth - 1, a, false);
    }
    static bool ReadFlag(BinaryReader reader) => reader.ReadByte() switch
    {
        0 => false, 1 => true, _ => throw new InvalidDataException("Invalid flag.")
    };

    static Value ReadResult(BinaryReader reader, EvaluationResult state)
    {
        if (state.execution != "completed") throw new InvalidDataException("Unconfirmed result.");
        state.phase = "result";
        var result = Read(reader);
        if (reader.BaseStream.Position != reader.BaseStream.Length) throw new InvalidDataException("Trailing result data.");
        return result;
    }

    static Value Read(BinaryReader r)
    {
        string type = r.ReadString();
        if (!ReadFlag(r)) return new(type, null, null);
        int id = r.ReadInt32();
        if (id < 0) throw new InvalidDataException("Invalid reference.");
        return id == 0 ? new(type, r.ReadString(), null) : new(type, null, id);
    }

    object Children(int id, Arguments a)
    {
        using var r = Request(CliProtocol.Op.Children, w =>
        {
            w.Write(id);
            w.Write(a.Number("offset", 0));
            w.Write(a.Number("limit", 20, 1));
        }, a.Timeout);
        int total = r.ReadInt32();
        var items = Enumerable.Range(0, r.ReadInt32()).Select(_ => new { name = r.ReadString(), item = Read(r) }).ToArray();
        return new { total, items };
    }

    public object Run(Arguments a)
    {
        lock (Gate)
        {
            if (!Alive) throw new IOException("Session disconnected. Attach again.");
            var args = a.Items;
            if (a.Result != null) a.Result.phase = "input";
            int thread = a.Has("thread") ? int.Parse(a["thread"]) : stopped.GetValueOrDefault();
            int frame = a.Number("frame", 0);
            StackFrameInfo[] Frames() => stopped.HasValue ? ((DebugThread)Threads[thread]).StackFrames[..^1]
                : throw new InvalidOperationException("Target is running.");
            object Wait()
            {
                Until(() => stopped.HasValue, a.Timeout, "No stop before timeout.");
                if (conditionError != null) throw new InvalidOperationException(conditionError);
                return stop;
            }
            switch (a.Command)
            {
                case "status": return Info;
                case "disasm": case "frame-layout": case "call-map":
                    using (var response = Request(CliProtocol.Op.Inspect, w =>
                    {
                        w.Write(a.Command);
                        w.Write(args[0]);
                        w.Write(a.Has("cil"));
                        w.Write(a.Has("compile"));
                        w.Write(a.Number("offset", 0));
                        w.Write(a.Number("limit", 100, 1));
                        w.Write(a.Number("instruction", 0));
                    }, a.Timeout)) return CliProtocol.ReadDiagnostic(response);
                case "break": return Break(a);
                case "wait": return Wait();
                case "threads": return Threads.Keys.ToArray();
                case "events":
                    var result = events.ToArray();
                    events.Clear();
                    return result;
                case "stack": return Frames().Select((f,i) =>
                {
                    var entry = new Dictionary<string, object> { ["frame"] = i, ["method"] = f.MethodName,
                        ["file"] = f.DocumentName, ["line"] = f.StartLine + 1 };
                    if (EvaluationSession != null) entry.Add("stopToken", Token(thread, i));
                    return entry;
                }).ToArray();
                case "locals": return Frames()[frame].LocalVariables.Select(v => new { name = v.Name, type = v.TypeName, value = v.Value }).ToArray();
                case "eval":
                case "exec":
                    int depth = a.Number("depth", 0);
                    _ = a.Number("limit", 20, 1);
                    _ = a.Timeout;
                    var state = a.Result;
                    state.phase = "context";
                    if (EvaluationSession == null)
                        throw new NotSupportedException("Upgrade the Host to support structured evaluation.");
                    if (!stopped.HasValue && (a.Has("thread") || a.Has("frame") || a.Has("expect-stop")))
                    {
                        state.code = "STALE_CONTEXT";
                        throw new InvalidOperationException("Target is running.");
                    }
                    if (stopped.HasValue || a.Has("thread") || a.Has("frame") || a.Has("expect-stop")) _ = Frames()[frame];
                    var value = EvaluateCode(a, thread, frame);
                    if (!a.Has("check"))
                    {
                        var node = new Node(value);
                        state.data = node;
                        ExpandNode(node, depth, a, true);
                    }
                    return state.data;
                case "children": return Children(int.Parse(args[0]), a);
                case "release":
                    if (a.Has("all"))
                    {
                        using var released = Request(CliProtocol.Op.ReleaseAll, _ => { }, a.Timeout);
                        return new { released = released.ReadInt32() };
                    }
                    using (Request(CliProtocol.Op.Release, w => w.Write(int.Parse(args[0])), a.Timeout))
                        return new { released = args[0] };
                case "continue": case "step":
                    _ = Frames()[0];
                    if (a.Command == "step")
                        SendStep(thread, args[0] switch { "into" => StepTypes.Into, "over" => StepTypes.Over,
                            "out" => StepTypes.Out, _ => throw new ArgumentException(args[0]) });
                    else SendExecute(thread);
                    stopped = null;
                    stop = null;
                    return a.Command == "step" || a.Has("wait") ? Wait() : Info;
                default: throw new ArgumentException(a.Command);
            }
        }
    }
}
