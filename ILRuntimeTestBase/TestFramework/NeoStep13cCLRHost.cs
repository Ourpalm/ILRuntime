using System;
using System.Reflection;
using System.Collections.Generic;
using ILRuntime.Runtime.Stack;
using ILRuntime.Runtime.Enviorment;
using ILRuntime.Runtime.Intepreter;
using AppDomain = ILRuntime.Runtime.Enviorment.AppDomain;

namespace ILRuntimeTest.TestFramework
{
    // Step 13c CLR-side test host: exercises the three external entry points migrated to
    // InvocationFrame in Step 13c (InvocationContext.Invoke / MethodInfo.Invoke). IL-side
    // wrappers in TestCases.NeoStep13cTest grab AppDomain via TestSession.LastSession.Appdomain
    // and forward here so the real BeginInvoke / reflection calls happen on the CLR side
    // against IL targets — that is the only way to actually exercise the migrated code.
    //
    // Each method throws a descriptive Exception on failure (via AssertEqual helpers).
    // The IL-side wrapper does not need to inspect a return value.
    public static class NeoStep13cCLRHost
    {
        public struct Pair { public int Number; public string Text; }

        [ILRuntime.Runtime.CLRBinding.SkipCLRBindingGeneration]
        public static Pair ExchangePair(ref Pair target, Pair left, Pair right)
        {
#if ENABLE_NEO_MODE
            throw new InvalidOperationException("Expected the Neo redirection.");
#else
            var previous = target;
            target = new Pair { Number = left.Number, Text = right.Text };
            return previous;
#endif
        }

#if ENABLE_NEO_MODE
        internal unsafe sealed class PairBinder : ValueTypeBinder<Pair>, INeoValueTypeBinder<Pair>
        {
            public override void RegisterCLRRedirection(AppDomain appdomain)
            {
                appdomain.RegisterCLRMethodRedirectionNeo(typeof(NeoStep13cCLRHost).GetMethod(nameof(ExchangePair)),
                    (intp, frame, refs, method, isNewObj, result, resultBase) =>
                    {
                        int bytes = 8, roots = 0;
                        var previous = intp.ReadRef<Pair>(frame, refs);
                        var left = intp.ReadNeoBoundArgument<Pair>(method, 1, frame, refs, ref bytes, ref roots);
                        var right = intp.ReadNeoBoundArgument<Pair>(method, 2, frame, refs, ref bytes, ref roots);
                        intp.WriteRef(frame, refs, new Pair { Number = left.Number, Text = right.Text });
                        if (result != null) intp.WriteNeoStructResult(method, result, refs, resultBase, previous);
                    });
            }

            public Pair ReadValue(byte* bytes, IList<object> references, int referenceBase)
            {
                return new Pair { Number = *(int*)bytes, Text = (string)references[referenceBase] };
            }

            public void WriteValue(ref Pair value, byte* bytes, IList<object> references, int referenceBase)
            {
                *(int*)bytes = value.Number;
                references[referenceBase] = value.Text;
            }

            public override void CopyValueTypeToStack(ref Pair value, StackObject* ptr, IList<object> refs)
                => throw new NotSupportedException("Neo must not use Legacy stack slots.");
            public override void AssignFromStack(ref Pair value, StackObject* ptr, IList<object> refs)
                => throw new NotSupportedException("Neo must not use Legacy stack slots.");
        }
#endif

        [ILRuntime.Other.ILRuntimeBlittable]
        public struct Counter
        {
            public long Value;
            public void Increment() => Value++;
        }

        public static void TestInlineReadRef(AppDomain app)
        {
#if ENABLE_NEO_MODE
            var method = ResolveIL(app, "TestCases.NeoStep13cTargets", "UpdateInline", 3);
            using (var ctx = app.BeginInvoke(method))
            {
                var vector = ctx.PutRef(0, new TestVector3(1, 2, 3));
                var counter = ctx.PutRef(1, new Counter { Value = 1L << 34 });
                var delta = ctx.PutRef(2, 4);
                ctx.PushReference(vector);
                ctx.PushReference(counter);
                ctx.PushReference(delta);
                ctx.Invoke();
                var v = ctx.ReadRef(vector);
                if (v.X != 1 || v.Y != 6 || v.Z != 3 ||
                    ctx.ReadRef(counter).Value != (1L << 34) + 4 || ctx.ReadRef(delta) != 5)
                    throw new Exception("Incorrect inline reference writeback");
#if NET8_0_OR_GREATER
                long before = GC.GetAllocatedBytesForCurrentThread();
                long sum = 0;
                for (int i = 0; i < 128; i++)
                    sum += (long)ctx.ReadRef(vector).Y + ctx.ReadRef(counter).Value + ctx.ReadRef(delta);
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                AssertEqual("Repeated ReadRef", 128 * ((1L << 34) + 15), sum);
                AssertEqual("ReadRef allocated bytes", 0L, allocated);
#endif
            }
#endif
        }

        public static void TestInlineMarshalling(AppDomain app)
        {
#if ENABLE_NEO_MODE
            var method = ResolveIL(app, "TestCases.NeoStep13cTargets", "MarshalInline", 8);
            for (int i = 0; i < 32; i++)
            {
                using (var ctx = app.BeginInvoke(method))
                {
                    var input = new TestVector3(i, 2, 3);
                    var counter = new Counter { Value = 7 };
#if NET8_0_OR_GREATER
                    long start = GC.GetAllocatedBytesForCurrentThread();
#endif
                    var first = ctx.PutRef(0, input);
                    var second = ctx.PutRef(1, new TestVector3(8, 9, 10));
                    var delta = ctx.PutRef(2, i);
                    var pair = ctx.PutRef(3, new Pair { Number = i, Text = "before" });
                    ctx.PushReference(first);
                    ctx.PushReference(second);
                    ctx.PushReference(delta);
                    ctx.PushReference(pair);
                    ctx.PushParameter(input);
                    ctx.PushValueType(ref counter);
                    ctx.PushParameter(DayOfWeek.Tuesday);
                    ctx.PushParameter(new Pair { Number = 4, Text = "after" });
#if NET8_0_OR_GREATER
                    long written = GC.GetAllocatedBytesForCurrentThread() - start;
#endif
                    ctx.Invoke();
#if NET8_0_OR_GREATER
                    start = GC.GetAllocatedBytesForCurrentThread();
#endif
                    var result = ctx.ReadResult<TestVector3>();
                    var a = ctx.ReadRef(first);
                    var b = ctx.ReadRef(second);
                    var d = ctx.ReadRef(delta);
                    var p = ctx.ReadRef(pair);
                    var result2 = ctx.ReadValueType<TestVector3>();
#if NET8_0_OR_GREATER
                    long read = GC.GetAllocatedBytesForCurrentThread() - start;
                    if (i > 0)
                    {
                        AssertEqual("Argument allocations", 0L, written);
                        AssertEqual("Result allocations", 0L, read);
                    }
#endif
                    if (a.X != i + 7 || b.X != 10 || result.X != i || result2.Z != 3 || d != i + 1 ||
                        p.Number != i + 4 || p.Text != "after")
                        throw new Exception("Incorrect invocation arguments or result");
                }
            }
#endif
        }

        public static T Echo<T>(T value) => value;
        [ILRuntime.Runtime.CLRBinding.SkipCLRBindingGeneration]
        public static void Replace<T>(ref T value, T next, out T old)
        {
            old = value;
            value = next;
        }

        public static void CallMixed(TestClass2 obj)
        {
            float number = 1.5f;
            int count = 3;
            var day = DayOfWeek.Monday;
            var pair = new Pair { Number = 7, Text = "in" };
            int result = obj.Mixed(ref number, ref count, out string text, ref day, ref pair);
            if (number != 4.5f || count != 4 || text != "in" || day != DayOfWeek.Tuesday ||
                pair.Number != 8 || pair.Text != "out" || result != 12)
                throw new Exception($"Generated adapter ref/out writeback {number}, {count}, {text}, {day}, {pair.Number}, {pair.Text}, {result}");
        }

        public static void TestMixedRefs(AppDomain app)
        {
#if ENABLE_NEO_MODE
            var method = ResolveIL(app, "TestCases.NeoStep13cTargets", "Mixed", 6);
            using (var ctx = app.BeginInvoke(method))
            {
                var a = ctx.PutRef(0, (byte)2);
                var b = ctx.PutRef(1, 1L << 34);
                var c = ctx.PutRef(2, "before");
                var d = ctx.PutRef(3, 2.25);
                var e = ctx.PutRef(4, new TestVector3NoBinding { x = 7 });
                var f = ctx.PutRef(5, method.Parameters[5].ElementType is ILRuntime.CLR.TypeSystem.ILType il
                    ? il.Instantiate(false) : throw new Exception("Expected IL struct"));
                ctx.PushReference(a);
                ctx.PushReference(b);
                ctx.PushReference(c);
                ctx.PushReference(d);
                ctx.PushReference(e);
                ctx.PushReference(f);
                ctx.Invoke();
                if (ctx.ReadRef(a) != 3 || ctx.ReadRef(b) != (1L << 34) + 3 || ctx.ReadRef(c) != null ||
                    ctx.ReadRef(d) != 6.75 || ctx.ReadRef(e).x != 8 || (int)ctx.ReadRef(f)[0] != 9 ||
                    (string)ctx.ReadRef(f)[1] != "before")
                    throw new Exception("Mixed ref/out writeback");
            }
#endif
        }

        // BeginInvoke → PushInteger x2 → Invoke → ReadResult<int>
        public static void TestBeginInvokeAddInts(AppDomain app)
        {
            var m = ResolveIL(app, "TestCases.NeoStep13cTargets", "AddInts", 2);
            using (var ctx = app.BeginInvoke(m))
            {
                ctx.PushInteger(17);
                ctx.PushInteger(25);
                ctx.Invoke();
                int r = ctx.ReadResult<int>();
                AssertEqual("TestBeginInvokeAddInts result", 42, r);
            }
        }

        // BeginInvoke + PushLong / ReadResult<long>
        public static void TestBeginInvokeAddLongs(AppDomain app)
        {
            var m = ResolveIL(app, "TestCases.NeoStep13cTargets", "AddLongs", 2);
            using (var ctx = app.BeginInvoke(m))
            {
                ctx.PushInteger(0x100000000L);
                ctx.PushInteger(0x200000000L);
                ctx.Invoke();
                long r = ctx.ReadResult<long>();
                AssertEqual("TestBeginInvokeAddLongs result", 0x300000000L, r);
            }
        }

        // BeginInvoke + PushFloat / PushDouble mix
        public static void TestBeginInvokeMixedFloats(AppDomain app)
        {
            var m = ResolveIL(app, "TestCases.NeoStep13cTargets", "AddFloatDouble", 2);
            using (var ctx = app.BeginInvoke(m))
            {
                ctx.PushFloat(1.5f);
                ctx.PushDouble(2.25);
                ctx.Invoke();
                double r = ctx.ReadResult<double>();
                AssertEqual("TestBeginInvokeMixedFloats result", 3.75, r);
            }
        }

        // BeginInvoke + PushObject(string) → ReadResult<int> (StringLength)
        public static void TestBeginInvokeStringParam(AppDomain app)
        {
            var m = ResolveIL(app, "TestCases.NeoStep13cTargets", "StringLength", 1);
            using (var ctx = app.BeginInvoke(m))
            {
                ctx.PushObject("Hello, world!");
                ctx.Invoke();
                int r = ctx.ReadResult<int>();
                AssertEqual("TestBeginInvokeStringParam result", 13, r);
            }
        }

        // BeginInvoke against a void method: verify Invoke + Dispose don't throw and the
        // side-effect (IL static counter) is observable across multiple invocations.
        public static void TestBeginInvokeVoid(AppDomain app)
        {
            var reset = ResolveIL(app, "TestCases.NeoStep13cTargets", "ResetCounter", 0);
            var inc = ResolveIL(app, "TestCases.NeoStep13cTargets", "IncrementCounter", 0);
            var read = ResolveIL(app, "TestCases.NeoStep13cTargets", "ReadCounter", 0);

            using (var ctx = app.BeginInvoke(reset)) { ctx.Invoke(); }
            using (var ctx = app.BeginInvoke(inc)) { ctx.Invoke(); }
            using (var ctx = app.BeginInvoke(inc)) { ctx.Invoke(); }
            using (var ctx = app.BeginInvoke(read))
            {
                ctx.Invoke();
                AssertEqual("TestBeginInvokeVoid counter after 2 increments", 2, ctx.ReadResult<int>());
            }
        }

        // Ref argument: exercise Step 12b Ref Slot marshalling through the InvocationContext.
        // IL callee: `static void Increment(ref int x) { x = x + 1; }`. The caller first
        // allocates a ref-arg cell holding the initial value with PutRefInt32 (which returns
        // an offset handle relative to stack.StackBase), then PushReference(handle) emits the
        // accompanying 8-byte Ref Slot `(-1, handle)` into param slot 0. The callee's Stind_I4
        // writes back through the ref, which the caller observes via ReadRefInt32(handle).
        //
        // The ref-arg API is Neo-only (Legacy passes managed pointers directly on its eval
        // stack). Under Legacy this test is a no-op — the code path it validates doesn't exist.
        public static void TestPushReferenceIncrement(AppDomain app)
        {
#if ENABLE_NEO_MODE
            var m = ResolveIL(app, "TestCases.NeoStep13cTargets", "Increment", 1);
            using (var ctx = app.BeginInvoke(m))
            {
                int handle = ctx.PutRefInt32(parameterIndex: 0, value: 41);
                ctx.PushReference(handle);
                ctx.Invoke();
                int updated = ctx.ReadRefInt32(handle);
                AssertEqual("TestPushReferenceIncrement writeback", 42, updated);
            }
#endif
        }

        public static void TestReferenceIndices(AppDomain app)
        {
#if ENABLE_NEO_MODE
            var method = ResolveIL(app, "TestCases.NeoStep13cInstanceTarget", "Update", 4);
            var instance = ((ILRuntime.CLR.TypeSystem.ILType)method.DeclearingType).Instantiate();
            using (var ctx = app.BeginInvoke(method))
            {
                try { ctx.PutRef(-1, 1); throw new Exception("Accepted negative index"); }
                catch (ArgumentOutOfRangeException) { }
                try { ctx.PutRefInt64(4, 1); throw new Exception("Accepted index past last parameter"); }
                catch (ArgumentOutOfRangeException) { }
                try { ctx.PutRefInt32(0, 1); throw new Exception("Accepted by-value parameter"); }
                catch (ArgumentException) { }
                try { ctx.PutRefInt32(2, 1); throw new Exception("Accepted Int32 for Int64"); }
                catch (ArgumentException) { }
                try { ctx.PutRefInt64(1, 1); throw new Exception("Accepted Int64 for Int32"); }
                catch (ArgumentException) { }
                try { ctx.PutRef(1, 1L); throw new Exception("Accepted generic Int64 for Int32"); }
                catch (ArgumentException) { }

                int x = ctx.PutRefInt32(parameterIndex: 1, value: 10);
                int total = ctx.PutRefInt64(parameterIndex: 2, value: 1L << 34);
                ctx.PushObject(instance);
                ctx.PushInteger(3);
                ctx.PushReference(x);
                ctx.PushReference(total);
                ctx.PushReference(x);
                ctx.Invoke();
                AssertEqual("Shared Int32", 26, ctx.ReadRefInt32(x));
                AssertEqual("Int64", (1L << 34) + 13, ctx.ReadRefInt64(total));
            }
#endif
        }

        // IL enum return via ReadResult<TEnum>. Legacy semantics: an IL enum is boxed as
        // its underlying primitive type; CheckCLRTypes then casts it into the declared
        // CLR enum type when the caller reads it back.
        public static void TestEnumReadResult(AppDomain app)
        {
            var m = ResolveIL(app, "TestCases.NeoStep13cTargets", "GetGreen", 0);
            using (var ctx = app.BeginInvoke(m))
            {
                ctx.Invoke();
                var raw = ctx.ReadObject(typeof(NeoStep13cColor));
                AssertNotNull("TestEnumReadResult raw", raw);
                AssertTrue("TestEnumReadResult raw is NeoStep13cColor",
                    raw is NeoStep13cColor, raw != null ? raw.GetType().FullName : "<null>");
                AssertEqual("TestEnumReadResult value",
                    (int)NeoStep13cColor.Green, (int)(NeoStep13cColor)raw);
            }
        }

        // MethodInfo.Invoke → CLRRedirections.MethodInfoInvoke Neo path (static IL target).
        public static void TestReflectionInvokeStatic(AppDomain app)
        {
            var t = app.LoadedTypes["TestCases.NeoStep13cTargets"].ReflectionType;
            var mi = t.GetMethod("AddInts");
            AssertNotNull("TestReflectionInvokeStatic MethodInfo", mi);
            var result = mi.Invoke(null, new object[] { 7, 35 });
            AssertTrue("TestReflectionInvokeStatic result is int",
                result is int, result != null ? result.GetType().FullName : "<null>");
            AssertEqual("TestReflectionInvokeStatic value", 42, (int)result);
        }

        // MethodInfo.Invoke → CLRRedirections.MethodInfoInvoke Neo path (instance IL target).
        public static void TestReflectionInvokeInstance(AppDomain app)
        {
            var t = app.LoadedTypes["TestCases.NeoStep13cInstanceTarget"];
            var instance = ((ILRuntime.CLR.TypeSystem.ILType)t).Instantiate();
            AssertNotNull("TestReflectionInvokeInstance instance", instance);

            var setBase = t.ReflectionType.GetMethod("SetBase");
            AssertNotNull("TestReflectionInvokeInstance SetBase MethodInfo", setBase);
            setBase.Invoke(instance, new object[] { 100 });

            var add = t.ReflectionType.GetMethod("Add");
            AssertNotNull("TestReflectionInvokeInstance Add MethodInfo", add);
            var result = add.Invoke(instance, new object[] { 42 });
            AssertTrue("TestReflectionInvokeInstance result is int",
                result is int, result != null ? result.GetType().FullName : "<null>");
            AssertEqual("TestReflectionInvokeInstance value", 142, (int)result);
        }

        // ---------------------------------------------------------------
        // Helpers
        // ---------------------------------------------------------------
        static ILRuntime.CLR.Method.ILMethod ResolveIL(AppDomain app, string typeName, string methodName, int paramCount)
        {
            var type = app.LoadedTypes[typeName];
            AssertNotNull("ResolveIL " + typeName, type);
            var m = type.GetMethod(methodName, paramCount) as ILRuntime.CLR.Method.ILMethod;
            if (m == null)
                throw new Exception("ResolveIL failed: " + typeName + "." + methodName + "/" + paramCount + " not found");
            return m;
        }

        static void AssertEqual(string label, int expected, int actual)
        {
            if (expected != actual)
                throw new Exception(label + " failed: expected=" + expected + " actual=" + actual);
        }
        static void AssertEqual(string label, long expected, long actual)
        {
            if (expected != actual)
                throw new Exception(label + " failed: expected=" + expected + " actual=" + actual);
        }
        static void AssertEqual(string label, double expected, double actual)
        {
            if (expected != actual)
                throw new Exception(label + " failed: expected=" + expected + " actual=" + actual);
        }
        static void AssertNotNull(string label, object obj)
        {
            if (obj == null)
                throw new Exception(label + " failed: expected non-null");
        }
        static void AssertTrue(string label, bool condition, string diagnostic)
        {
            if (!condition)
                throw new Exception(label + " failed: " + diagnostic);
        }
    }

    public enum NeoStep13cColor
    {
        Red = 1,
        Green = 2,
        Blue = 4,
    }
}
