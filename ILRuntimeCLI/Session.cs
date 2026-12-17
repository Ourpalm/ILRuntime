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
        conditionError = null;
        var frame = ((DebugThread)thread).StackFrames[0];
        stop = new { reason = point == null ? "step" : "breakpoint", breakpoint = point, thread = stopped,
            file = frame.DocumentName, line = frame.StartLine + 1, method = frame.MethodName };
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
    static Value Read(BinaryReader r)
    {
        string type = r.ReadString();
        if (!r.ReadBoolean()) return new(type, null, null);
        int id = r.ReadInt32();
        return id == 0 ? new(type, r.ReadString(), null) : new(type, null, id);
    }

    Value Expand(Value value, int depth, Arguments a) =>
        depth > 0 && value.@ref is int id ? value with { children = Children(id, depth - 1, a) } : value;

    object Children(int id, int depth, Arguments a)
    {
        using var r = Request(CliProtocol.Op.Children, w =>
        {
            w.Write(id);
            w.Write(a.Number("offset", 0));
            w.Write(a.Number("limit", 20, 1));
        }, a.Timeout);
        int total = r.ReadInt32();
        var items = Enumerable.Range(0, r.ReadInt32()).Select(_ => new { name = r.ReadString(), item = Expand(Read(r), depth, a) }).ToArray();
        return new { total, items };
    }

    public object Run(Arguments a)
    {
        lock (Gate)
        {
            if (!Alive) throw new IOException("Session disconnected. Attach again.");
            var args = a.Items;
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
                case "stack": return Frames().Select((f,i) => new { frame = i, method = f.MethodName, file = f.DocumentName, line = f.StartLine + 1 }).ToArray();
                case "locals": return Frames()[frame].LocalVariables.Select(v => new { name = v.Name, type = v.TypeName, value = v.Value }).ToArray();
                case "eval":
                case "exec":
                    if (stopped.HasValue || a.Has("thread") || a.Has("frame")) _ = Frames()[frame];
                    int depth = a.Number("depth", 0);
                    return Expand(EvaluateCode(a, thread, frame), depth, a);
                case "children": return Children(int.Parse(args[0]), 0, a);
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
