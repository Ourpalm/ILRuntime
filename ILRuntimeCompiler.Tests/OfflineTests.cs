#if ENABLE_NEO_MODE && !ILRUNTIME_HARDENED
using ILRuntime;
using ILRuntime.CLR.Method;
using ILRuntime.CLR.TypeSystem;
using ILRuntime.Mono.Cecil;
using ILRuntime.Runtime.Enviorment;
using ILRuntime.Runtime.Stack;
using ILRuntime.Runtime.Intepreter.OpCodes;
using ILRuntime.Runtime.Intepreter.RegisterVM;

static class OfflineTests
{
    sealed unsafe class DurationBinder : ValueTypeBinder<TimeSpan>, INeoValueTypeBinder<TimeSpan>
    {
        public TimeSpan ReadValue(byte* bytes, IList<object> refs, int start) => new TimeSpan(*(long*)bytes);
        public void WriteValue(ref TimeSpan value, byte* bytes, IList<object> refs, int start) => *(long*)bytes = value.Ticks;
        public override void CopyValueTypeToStack(ref TimeSpan value, StackObject* slot, IList<object> refs)
            => throw new NotSupportedException();
        public override void AssignFromStack(ref TimeSpan value, StackObject* slot, IList<object> refs)
            => throw new NotSupportedException();
    }

    static void Check(bool condition, string reason)
    {
        if (!condition) throw new Exception(reason);
    }

    internal static void Run(string path)
    {
        using var module = ModuleDefinition.ReadModule(path);
        var assembly = AssemblyCompiler.Compile(module);
        MethodPlan Plan(string owner, string name) => assembly.Types.Single(t => t.Name == owner)
            .Methods.Single(m => m.Name == name).Plan;
        var caller = Plan("Data", "Caller").Frame.Value;
        Check(caller.NeoCallParams.Single().PrimitiveSize.SequenceEqual(new ushort[] { 4 }) &&
            caller.NeoExecuteBody.Single(op => op.Code == OpCodeREnum.Call).Operand2 ==
                Array.FindIndex(assembly.MethodReferences, m => m.Name == "Duration"), "Caller file slot or mapping");
        Check(Plan("Data", "Duration").Dependencies.Any(d => d.Kind == MethodPlan.Use.Local),
            "CLR value local was not recorded");
        Check(Plan("Data", "First").Frame.HasValue && !Plan("Data", "Copy").Frame.HasValue &&
            Plan("Data", "Last").Dependencies.Single().Kind == MethodPlan.Use.FieldOffset,
            "Field prefix, field suffix and by-value dependencies");
        Check(Plan("Counter`1", "Add").Frame.HasValue &&
            Plan("Counter`1", "Next").Dependencies.Any(d => d.Kind == MethodPlan.Use.StaticOwner) &&
            !Plan("Child", "Identity").Frame.HasValue, "Generic sharing");
        var absolute = Plan("Data", "Absolute");
        Check(absolute.Frame.Value.NeoExecuteBody[absolute.Redirections.Single()].Code == OpCodeREnum.Call,
            "Offline CLR call must remain unbound");
        var select = Plan("Child", "Select").Frame.Value;
        Check(select.SwitchTargets.Count == 1 && select.NeoExceptionHandlers.Single().TryEnd <
            select.NeoExceptionHandlers.Single().HandlerStart, "Offline exception or switch data");
        using var output = new MemoryStream();
        using (var writer = new BinaryWriter(output, System.Text.Encoding.UTF8, true)) assembly.WriteToStream(writer);
        var duration = Plan("Data", "Duration");
        var measured = Plan("Data", "Measured");
        var combine = measured.Registers.Calls.Values.Single(c => c.Sources?.Length == 4);
        Check(measured.Redirections.Length != 0 && combine.Parameters.Length == 4,
            "Fixed call inside a variable frame");
        Check(Plan("Data", "Virtual").Dispatch.Count == 1, "Fixed virtual dispatch");
        var mix = Plan("Child", "Mix").Open;
        Check(mix.Layout.Calls.Count != 0 && mix.NeedsRename, "Generic branch and fixed call signature");
        Check(duration.Registers.Slots.Any(s => (s.Changes & RegisterPlan.Axis.Shape) != 0),
            "TimeSpan layout must remain dynamic");
        for (int n = 0; n < 2; n++)
        {
            var domain = new ILRuntime.Runtime.Enviorment.AppDomain();
            try
            {
                if (n == 1) domain.RegisterValueTypeBinder(typeof(TimeSpan), new DurationBinder());
                output.Position = 0;
                domain.LoadAssembly(output, precompiledAsm: true);
                // Stage 3 verifies in-memory plans without changing the wire format.
                foreach (var owner in assembly.Types)
                {
                    var loaded = (ILType)domain.GetType(owner.Definition.FullName);
                    for (int i = 0; i < owner.Methods.Length; i++)
                    {
                        var plan = owner.Methods[i].Plan;
                        if (plan != null && !plan.Frame.HasValue) loaded.PrecompiledBodies[i].Info.Plan = plan;
                    }
                }
                var data = domain.GetType("Example.Data");
                var target = (ILMethod)data.GetMethod("Duration", 1);
                Check((int)domain.Invoke("Example.Data", "Caller", null, 42) == 42, "Register plan execution");
                Check((int)domain.Invoke("Example.Data", "Measured", null, -12) == 5, "Shifted call arguments");
                var bound = ((ILMethod)data.GetMethod("Measured", 1)).DiagnosticFrame;
                var map = bound.NeoCallParams.Single(m => m.PrimitiveSize?.Length == 4);
                var saved = combine.Bind(bound.LocalInfos);
                Check(ReferenceEquals(map.PrimitiveDst, saved.PrimitiveDst) &&
                    ReferenceEquals(map.RefDst, saved.RefDst) &&
                    map.PrimitiveSrc.Select((offset, i) => offset == bound.LocalInfos[combine.Sources[i]].Offset).All(x => x) &&
                    map.RefSrc.Single() == bound.LocalInfos[combine.Sources[1]].RefOffset, "Reused copy destinations");
                Check((int)domain.Invoke("Example.Data", "InvokeVirtual", null) == 10, "Template dispatch slot");
                var time = target.DiagnosticFrame.LocalInfos[1];
                Check((time.Size, time.RefCount) == (n == 0 ? (4, 1) : (8, 0)),
                    "TimeSpan should be boxed in the first domain and inline in the second");
                Check((int)domain.Invoke("Example.Data", "Counts", null) == 1111 &&
                    (int)domain.Invoke("Example.Data", "Counts", null) == 1212, "Generic static isolation");
                foreach (object item in new object[] { 42, "test", 3.75 })
                {
                    var types = new[] { domain.GetType(item.GetType()) };
                    Check((int)domain.InvokeGenericMethod("Example.Child", "Mix", types, null, item, -2) == 5 &&
                        (int)domain.InvokeGenericMethod("Example.Child", "Mix", types, null, item, 2) == 9,
                        "Generic reassignment across a join");
                    Check(Equals(domain.InvokeGenericMethod("Example.Child", "Identity", types, null, item), item),
                        "Shared definition mutated by closed method");
                }
                Check(target.DiagnosticFrame.LocalTypes.All(t => t == null || t.AppDomain == domain),
                    "Compiler types escaped into the execution domain");
            }
            finally { domain.Dispose(); }
        }
        CheckExpansion();
        Console.WriteLine("Offline method plans and instruction boundaries passed");
    }

    internal static void CheckSymbols(ILRuntime.Runtime.Enviorment.AppDomain domain)
    {
        var method = (ILMethod)domain.GetType("Example.Child").GetMethod("Select", 1);
        method.Prewarm(false);
        var frame = method.DiagnosticFrame;
        var code = frame.NeoExecuteBody;
        int first = frame.NeoExceptionHandlers.Single().TryStart;
        int marker = Array.FindIndex(code, op => op.Code == OpCodeREnum.Call &&
            method.NeoMethods[op.Operand2].Name == "Marker");
        int target = frame.SwitchTargets.Single().Value[2];
        Check(first < target && target < marker && code.Length == method.Template.Info.CodeBodyRegister.Length,
            "Fixture must place the switch arm between insertion and removal");
        // Move an empty, non-inlined call to the front of the protected region.
        var prefix = new Dictionary<int, List<OpCodeR>> { [first] = new() { code[marker] } };
        var files = new int?[code.Length];
        var expanded = JITCompiler.ExpandTemplate(code, prefix, null, new HashSet<int> { marker },
            frame.SwitchTargets, frame.NeoExceptionHandlers, out var boundaries, ref files);
        expanded.CopyTo(code, 0);
        method.SetSymbolAddresses(boundaries);
        int Invoke(int i) => (int)domain.Invoke(method, null, new object[] { i });
        Check(Invoke(2) == 7 && Invoke(3) == 10 && Invoke(-1) == -1, "Expanded switch and exception handler");
        var symbol = method.RegisterVMSymbols[target + 1];
        var point = symbol.Method.Definition.DebugInformation.GetSequencePoint(symbol.Instruction);
        Check(point.StartLine == 741, "Shifted switch arm lost its source line");
    }

    static void CheckExpansion()
    {
        var code = new[] {
            new OpCodeR { Code = OpCodeREnum.Brtrue, Operand = 3 },
            new OpCodeR { Code = OpCodeREnum.Call },
            new OpCodeR { Code = OpCodeREnum.Switch, Operand = 7 },
            new OpCodeR { Code = OpCodeREnum.Ldc_I4, Operand = 42 },
            new OpCodeR { Code = OpCodeREnum.Readonly },
            new OpCodeR { Code = OpCodeREnum.Leave, Operand = 3 },
            new OpCodeR { Code = OpCodeREnum.Ret }
        };
        var prefix = new Dictionary<int, List<OpCodeR>> { [1] = new() { new OpCodeR { Code = OpCodeREnum.Ldobj } } };
        var targets = new Dictionary<int, int[]> { [7] = new[] { 1, 3, 6 } };
        var clause = new ExceptionHandler {
            TryStart = 1, TryEnd = 4, FilterStart = 5, HandlerStart = 6, HandlerEnd = 6
        };
        int?[] files = { null, 15, null, null, null, null, null };
        var result = JITCompiler.ExpandTemplate(code, prefix, null, new HashSet<int> { 4 }, targets,
            new[] { clause }, out var boundaries, ref files);
        Check(result.Length == code.Length && result[0].Operand == 4 && result[5].Operand == 4 &&
            result[4].Operand == 42 && files[1] == null && files[2] == 15 &&
            targets[7].SequenceEqual(new[] { 1, 4, 6 }) && code[0].Operand == 3, "Balanced expansion targets");
        Check(boundaries.SequenceEqual(new[] { 0, 1, 3, 4, 5, 5, 6, 7 }) &&
            clause.TryStart == 1 && clause.TryEnd == 4 && clause.FilterStart == 5 &&
            clause.HandlerStart == 6 && clause.HandlerEnd == 6, "Protected ranges and symbol boundaries");
    }
}
#endif
