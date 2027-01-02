#if ENABLE_NEO_MODE && !ILRUNTIME_HARDENED
using ILRuntime;
using ILRuntime.Metadata;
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
        for (int n = 0; n < 2; n++)
        {
            using var module = ModuleDefinition.ReadModule(path);
            var assembly = AssemblyCompiler.Compile(module, false, n == 0 ? Type.EmptyTypes : new[] { typeof(TimeSpan) });
            MethodMetadata Method(string owner, string name) => assembly.Types.Single(t => t.Name == owner)
                .Methods.Single(m => m.Name == name);
            var caller = Method("Data", "Caller").Frame.Value;
            Check(caller.NeoCallParams.Single().PrimitiveSize.SequenceEqual(new ushort[] { 4 }) &&
                caller.NeoExecuteBody.Single(op => op.Code == OpCodeREnum.Call).Operand2 ==
                    Array.FindIndex(assembly.MethodReferences, m => m.Name == "Duration"), "Caller file slot or mapping");
            foreach (var name in new[] { "First", "Last", "Copy", "Duration", "Measured", "Virtual", "Independent" })
                Check(Method("Data", name).Frame != null && !Method("Data", name).RequiresBinding, name);
            Check(Method("Counter`1", "Add").Frame != null && Method("Counter`1", "Next").RequiresBinding &&
                Method("Child", "Identity").RequiresBinding && Method("Child", "Mix").RequiresBinding, "Generic sharing");
            var absolute = Method("Data", "Absolute").Frame.Value;
            Check(absolute.NeoExecuteBody[absolute.Redirections.Single()].Code == OpCodeREnum.Call,
                "Offline CLR call must remain unbound");
            var select = Method("Child", "Select").Frame.Value;
            Check(select.SwitchTargets.Count == 1 && select.NeoExceptionHandlers.Single().TryEnd <
                select.NeoExceptionHandlers.Single().HandlerStart, "Offline exception or switch data");
            var selectInfo = Method("Child", "Select");
            var dynamicSelect = Method("Child", "SelectGeneric");
            Check(selectInfo.CodeBodyRegister == null && selectInfo.Relocations == null &&
                selectInfo.ExceptionHandlers == null && assembly.JumpTables.Single().Length == 5 &&
                dynamicSelect.Relocations.Single(r => r.Kind == RelocationKind.Switch).Index == 0 &&
                dynamicSelect.CodeBodyRegister.Single(op => op.Code == OpCodeREnum.Switch).Operand == 0,
                "Only a dynamic switch should need the module table");
            var duration = Method("Data", "Duration").Frame.Value;
            var measured = Method("Data", "Measured").Frame.Value;
            var saved = measured.NeoCallParams.Single(m => m.PrimitiveSize?.Length == 4);
            Check(measured.Redirections.Length != 0, "Fixed CLR call");
            using var output = new MemoryStream();
            using (var writer = new BinaryWriter(output, System.Text.Encoding.UTF8, true)) assembly.WriteToStream(writer);
            if (n == 0) CheckImage(output.ToArray());
            var domain = new ILRuntime.Runtime.Enviorment.AppDomain();
            try
            {
                if (n == 1) domain.RegisterValueTypeBinder(typeof(TimeSpan), new DurationBinder());
                output.Position = 0;
                domain.LoadAssembly(output, precompiledAsm: true);
                Check((int)domain.Invoke("Example.Child", "Select", null, 2) == 7, "Restored switch");
                var restored = ((ILMethod)domain.GetType("Example.Child").GetMethod("Select", 1)).DiagnosticFrame;
                Check(restored.NeoExceptionHandlers.Single().HandlerStart == select.NeoExceptionHandlers.Single().HandlerStart &&
                    restored.SwitchTargets.Single().Value.SequenceEqual(select.SwitchTargets.Single().Value), "Restored exception or switch");
                foreach (object value in new object[] { 42, "value" })
                {
                    var arguments = new[] { domain.GetType(value.GetType()) };
                    int Select(int index) => (int)domain.InvokeGenericMethod("Example.Child", "SelectGeneric",
                        arguments, null, value, index);
                    Check(Select(0) == 1 && Select(4) == 44 && Select(6) == -1, "Template switch targets");
                }
                var data = domain.GetType("Example.Data");
                var target = (ILMethod)data.GetMethod("Duration", 1);
                Check((int)domain.Invoke("Example.Data", "Caller", null, 42) == 42, "Fixed layout execution");
                Check((int)domain.Invoke("Example.Data", "Measured", null, -12) == 5, "Shifted call arguments");
                var bound = ((ILMethod)data.GetMethod("Measured", 1)).DiagnosticFrame;
                var map = bound.NeoCallParams.Single(m => m.PrimitiveSize?.Length == 4);
                Check(map.PrimitiveDst.SequenceEqual(saved.PrimitiveDst) && map.RefDst.SequenceEqual(saved.RefDst) &&
                    map.PrimitiveSrc.SequenceEqual(saved.PrimitiveSrc) && map.RefSrc.SequenceEqual(saved.RefSrc) &&
                    map.PrimitiveSize.SequenceEqual(saved.PrimitiveSize), "Offline call map differs from runtime");
                Check((int)domain.Invoke("Example.Data", "InvokeVirtual", null) == 10, "Template dispatch slot");
                var time = target.DiagnosticFrame.LocalInfos[1];
                Check(duration.LocalInfos.SequenceEqual(target.DiagnosticFrame.LocalInfos), "Offline TimeSpan frame");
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
        Console.WriteLine("Offline frames and instruction boundaries passed");
    }

    static unsafe void CheckImage(byte[] image)
    {
        using var stream = new MemoryStream(image, writable: false);
        using var input = new BinaryReader(stream, System.Text.Encoding.UTF8, true);
        var file = PrecompiledAssembly.FromStream(input);
        var methods = file.Types.SelectMany(t => t.Methods).ToArray();
        Check(methods.All(m => m.CodeBodyRegister == null && m.Relocations == null && m.Frame == null),
            "Loading expanded a cold method");
        Check(methods.Any(m => m.BodyLength == 0) && methods.Any(m => m.RequiresBinding) &&
            methods.Any(m => m.BodyLength > 0 && !m.RequiresBinding), "Missing directory kind");
        int end = 0;
        foreach (var m in methods.Where(m => m.BodyLength != 0))
        {
            Check(m.BodyOffset == end, "Overlapping method records");
            end += m.BodyLength;
        }
        Check(file.Bodies.Length == end && end < image.Length, "Unexpected retained image");
        var abs = typeof(Math).GetMethod(nameof(Math.Abs), new[] { typeof(int) });
        var first = new ILRuntime.Runtime.Enviorment.AppDomain();
        var second = new ILRuntime.Runtime.Enviorment.AppDomain();
        try
        {
            stream.Position = 0;
            first.LoadAssembly(stream, precompiledAsm: true);
            stream.Position = 0;
            second.LoadAssembly(stream, precompiledAsm: true);
            Array.Clear(image);
            var left = CheckSharing(first);
            var right = CheckSharing(second);
            Check(!ReferenceEquals(left.NeoExecuteBody, right.NeoExecuteBody) &&
                !ReferenceEquals(left.LocalTypes, right.LocalTypes), "Shared frames escaped their domain");
            var a = (ILMethod)first.GetType("Example.Data").GetMethod("Absolute", 1);
            var b = (ILMethod)second.GetType("Example.Data").GetMethod("Absolute", 1);
            Check(!a.IsRegisterBodyReady && !b.IsRegisterBodyReady, "Frame published during load");
            int calls = 0;
            CLRRedirectionDelegateNeo redirect = (_, args, _, _, _, result, _) => {
                calls++;
                *(int*)result = Math.Abs(*(int*)args);
            };
            second.RegisterCLRMethodRedirectionNeo(abs, redirect);
            a.Prewarm(false);
            first.RegisterCLRMethodRedirectionNeo(abs, redirect);
            b.Prewarm(true);
            var plain = a.DiagnosticFrame;
            var bound = b.DiagnosticFrame;
            int pc = Array.FindIndex(plain.NeoExecuteBody, op => op.Code == OpCodeREnum.Call);
            Check(plain.Redirections == null && bound.Redirections == null, "Retained specialization records");
            Check(plain.NeoExecuteBody[pc].Code == OpCodeREnum.Call &&
                bound.NeoExecuteBody[pc].Code == OpCodeREnum.Call_CLR_Bound &&
                plain.NeoExecuteBody.Length == bound.NeoExecuteBody.Length &&
                plain.LocalInfos.SequenceEqual(bound.LocalInfos) && plain.TotalStructSize == bound.TotalStructSize &&
                plain.TotalRefSize == bound.TotalRefSize &&
                plain.NeoCallParams.Single().PrimitiveSrc.SequenceEqual(bound.NeoCallParams.Single().PrimitiveSrc) &&
                plain.NeoCallParams.Single().PrimitiveDst.SequenceEqual(bound.NeoCallParams.Single().PrimitiveDst),
                "Redirection changed the frame or the wrong executable copy");
            // A normal Call can still observe a late registration via InvokeNeoClrMethod.
            // Only the opcode specialization is fixed at prewarm.
            Check((int)first.Invoke(a, null, new object[] { -7 }) == 7 && calls == 1 &&
                a.DiagnosticFrame.NeoExecuteBody[pc].Code == OpCodeREnum.Call &&
                (int)second.Invoke(b, null, new object[] { -7 }) == 7 && calls == 2 &&
                b.DiagnosticFrame.NeoExecuteBody[pc].Code == OpCodeREnum.Call_CLR_Bound, "Binding registration timing");
        }
        finally { second.Dispose(); first.Dispose(); }
    }

    static CompiledFrame CheckSharing(ILRuntime.Runtime.Enviorment.AppDomain domain)
    {
        var counter = domain.GetType("Example.Counter`1");
        var data = domain.GetType("Example.Data");
        var independent = data.GetMethod("IndependentCall", 1);
        var child = domain.GetType("Example.Child");
        var identity = child.GetMethod("Identity", 1);
        (ILMethod Add, ILMethod Next, ILMethod Call, ILMethod Identity) Close(Type argument)
        {
            var type = domain.GetType(argument);
            var owner = counter.MakeGenericInstance(new[] { new KeyValuePair<string, IType>("T", type) });
            return ((ILMethod)owner.GetMethod("Add", 2), (ILMethod)owner.GetMethod("Next", 0),
                (ILMethod)independent.MakeGenericMethod(new[] { type }),
                (ILMethod)identity.MakeGenericMethod(new[] { type }));
        }
        var a = Close(typeof(int));
        var b = Close(typeof(float));
        a.Add.Prewarm(false);
        Check(!b.Add.IsRegisterBodyReady, "Sharing eagerly initialized another method");
        b.Add.Prewarm(true);
        Check(!ReferenceEquals(a.Add, b.Add) && !ReferenceEquals(a.Add.DeclearingType, b.Add.DeclearingType) &&
            ReferenceEquals(a.Add.DiagnosticFrame.NeoExecuteBody, b.Add.DiagnosticFrame.NeoExecuteBody) &&
            ReferenceEquals(a.Add.DiagnosticFrame.LocalInfos, b.Add.DiagnosticFrame.LocalInfos) &&
            (int)domain.Invoke(b.Add, null, new object[] { 20, 22 }) == 42, "Generic owner sharing");
        Check((int)domain.Invoke(a.Next, null, Array.Empty<object>()) == 11 &&
            (int)domain.Invoke(a.Next, null, Array.Empty<object>()) == 12 &&
            (int)domain.Invoke(b.Next, null, Array.Empty<object>()) == 11 &&
            !ReferenceEquals(a.Next.DiagnosticFrame.NeoExecuteBody, b.Next.DiagnosticFrame.NeoExecuteBody),
            "Shared generic static storage");
        Check((int)domain.Invoke(a.Call, null, new object[] { -6 }) == 6 &&
            (int)domain.Invoke(b.Call, null, new object[] { -7 }) == 7 &&
            !ReferenceEquals(a.Call, b.Call) &&
            ReferenceEquals(a.Call.DiagnosticFrame.NeoExecuteBody, b.Call.DiagnosticFrame.NeoExecuteBody) &&
            a.Call.DiagnosticFrame.NeoCallParams.Length == 1 &&
            ReferenceEquals(a.Call.DiagnosticFrame.NeoCallParams, b.Call.DiagnosticFrame.NeoCallParams),
            "Generic method sharing");
        Check((int)domain.Invoke(a.Identity, null, new object[] { 7 }) == 7 &&
            (float)domain.Invoke(b.Identity, null, new object[] { 1.5f }) == 1.5f &&
            !ReferenceEquals(a.Identity.DiagnosticFrame.NeoExecuteBody, b.Identity.DiagnosticFrame.NeoExecuteBody),
            "Context-dependent methods shared a frame");
        if (a.Add.DebugSymbols != null)
        {
            foreach (var instance in new[] { a.Add, b.Add, a.Call, b.Call })
                Check(instance.RegisterVMSymbols.Values.Any(symbol => ReferenceEquals(symbol.Method, instance)),
                    "Shared execution data lost the closed method's debug identity");
        }
        return a.Call.DiagnosticFrame;
    }

    internal static void CheckSymbols(ILRuntime.Runtime.Enviorment.AppDomain domain)
    {
        CheckSharing(domain);
        var method = (ILMethod)domain.GetType("Example.Child").GetMethod("Select", 1);
        method.Prewarm(false);
        var frame = method.DiagnosticFrame;
        var code = frame.NeoExecuteBody;
        int first = frame.NeoExceptionHandlers.Single().TryStart;
        int marker = Array.FindIndex(code, op => op.Code == OpCodeREnum.Call &&
            method.NeoMethods[op.Operand2].Name == "Marker");
        int target = frame.SwitchTargets.Single().Value[2];
        Check(first < target && target < marker && code.Length == method.Template.Info.SymbolLength,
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
