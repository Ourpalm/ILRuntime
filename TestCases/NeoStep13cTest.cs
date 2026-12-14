using System;
using ILRuntimeTest.TestBase;
using ILRuntimeTest.TestFramework;

namespace TestCases
{
    // Step 13c tests. Every test method here is a thin IL-side wrapper that grabs the
    // AppDomain through TestSession.LastSession.Appdomain and hands control to a CLR-side
    // host in `NeoStep13cCLRHost` that actually exercises the three migrated entry points:
    //   * app.BeginInvoke → InvocationContext.Invoke  → InvocationFrame primitive/enum/ref
    //   * MethodInfo.Invoke → CLRRedirections.MethodInfoInvoke Neo branch
    //
    // The IL wrapper does not carry the test payload itself — the CLR-side host performs
    // the actual assertions and throws a descriptive Exception on failure. Test framework
    // reports the Exception message as the failure reason.

    public class NeoStep13cTest
    {
        public static void NeoStep13cBeginInvokeAddInts()
            => NeoStep13cCLRHost.TestBeginInvokeAddInts(TestSession.LastSession.Appdomain);

        public static void NeoStep13cBeginInvokeAddLongs()
            => NeoStep13cCLRHost.TestBeginInvokeAddLongs(TestSession.LastSession.Appdomain);

        public static void NeoStep13cBeginInvokeMixedFloats()
            => NeoStep13cCLRHost.TestBeginInvokeMixedFloats(TestSession.LastSession.Appdomain);

        public static void NeoStep13cBeginInvokeStringParam()
            => NeoStep13cCLRHost.TestBeginInvokeStringParam(TestSession.LastSession.Appdomain);

        public static void NeoStep13cBeginInvokeVoid()
            => NeoStep13cCLRHost.TestBeginInvokeVoid(TestSession.LastSession.Appdomain);

        public static void MixedReferences() => NeoStep13cCLRHost.TestMixedRefs(TestSession.LastSession.Appdomain);
        public static void ReferenceIndices() => NeoStep13cCLRHost.TestReferenceIndices(TestSession.LastSession.Appdomain);
        public static void InlineReadRef() => NeoStep13cCLRHost.TestInlineReadRef(TestSession.LastSession.Appdomain);
        public static void InlineMarshalling() => NeoStep13cCLRHost.TestInlineMarshalling(TestSession.LastSession.Appdomain);

        public static void RedirectPair()
        {
            var target = new NeoStep13cCLRHost.Pair { Number = 1, Text = "original" };
            var previous = NeoStep13cCLRHost.ExchangePair(ref target,
                new NeoStep13cCLRHost.Pair { Number = 2, Text = "left" },
                new NeoStep13cCLRHost.Pair { Number = 3, Text = "right" });
            if (previous.Number != 1 || previous.Text != "original" || target.Number != 2 || target.Text != "right")
                throw new Exception("Incorrect ref argument, value argument or return reference slot");
        }

        static float ChangeCopy(TestVector3NoBinding value) => ++value.x;

        public static void InlineBoxedCopy()
        {
            var v = new TestVector3NoBinding { x = 5 };
            if (ChangeCopy(v) != 6 || v.x != 5)
                throw new Exception("By-value parameter aliased caller");
        }

        sealed class Derived : TestClass2
        {
            public int Calls;
            public override string ToString() { Calls++; return base.ToString(); }
            protected override void AbMethod1() { }
            public override float AbMethod2(int arg1) => arg1;
            public override int Mixed(ref float number, ref int count, out string text,
                ref DayOfWeek day, ref NeoStep13cCLRHost.Pair pair)
            {
                number += count;
                count++;
                text = pair.Text;
                day++;
                pair.Number++;
                pair.Text = "out";
                return count + pair.Number;
            }
        }

        public static void GeneratedMixedAdapter() => NeoStep13cCLRHost.CallMixed(new Derived());

        public static void DirectBaseCall()
        {
            var instance = new Derived();
            object receiver = instance;
            if (string.IsNullOrEmpty(receiver.ToString()) || instance.Calls != 1)
                throw new Exception("base.ToString re-entered override");
        }

        public static void GenericStructBoundary()
        {
            var first = new NeoStep13cTargets.Item { Number = 3, Text = "first" };
            var copy = NeoStep13cCLRHost.Echo(first);
            var second = new NeoStep13cTargets.Item { Number = 8, Text = "second" };
            NeoStep13cCLRHost.Replace(ref copy, second, out var old);
            if (old.Number != 3 || old.Text != "first" || copy.Number != 8 || copy.Text != "second")
                throw new Exception("generic ref/out");
            var map = new System.Collections.Generic.Dictionary<int, NeoStep13cTargets.Item>();
            map.Add(1, copy);
            copy.Number++;
            if (!map.TryGetValue(1, out var found) || found.Number != 8 || found.Text != "second")
                throw new Exception("generic copy");
            if (map.TryGetValue(2, out found) || found.Number != 0 || found.Text != null)
                throw new Exception("generic default");
        }

        public static void NeoStep13cPushReferenceIncrement()
            => NeoStep13cCLRHost.TestPushReferenceIncrement(TestSession.LastSession.Appdomain);

        public static void NeoStep13cEnumReadResult()
            => NeoStep13cCLRHost.TestEnumReadResult(TestSession.LastSession.Appdomain);

        public static void NeoStep13cReflectionInvokeStatic()
            => NeoStep13cCLRHost.TestReflectionInvokeStatic(TestSession.LastSession.Appdomain);

        public static void NeoStep13cReflectionInvokeInstance()
            => NeoStep13cCLRHost.TestReflectionInvokeInstance(TestSession.LastSession.Appdomain);
    }

    // Target IL methods that the CLR-side host calls into.
    public class NeoStep13cTargets
    {
        static int _counter;

        public static int AddInts(int a, int b) { return a + b; }
        public static long AddLongs(long a, long b) { return a + b; }
        public static double AddFloatDouble(float a, double b) { return a + b; }
        public static int StringLength(string s) { return s.Length; }
        public static void ResetCounter() { _counter = 0; }
        public static void IncrementCounter() { _counter++; }
        public static int ReadCounter() { return _counter; }
        public struct Item { public int Number; public string Text; }

        public static void Mixed(ref byte a, ref long b, ref string c, ref double d,
            ref TestVector3NoBinding e, ref Item f)
        {
            a++;
            b += a;
            f.Text = c;
            c = null;
            d *= a;
            e.x++;
            f.Number = (int)e.x + 1;
        }

        public static void Increment(ref int x) { x = x + 1; }
        public static TestVector3 MarshalInline(ref TestVector3 first, ref TestVector3 second,
            ref int delta, ref NeoStep13cCLRHost.Pair pair, TestVector3 input,
            NeoStep13cCLRHost.Counter counter, DayOfWeek day, NeoStep13cCLRHost.Pair next)
        {
            pair.Number += next.Number;
            pair.Text = next.Text;
            first.X += counter.Value;
            second.X += (int)day;
            delta++;
            return input;
        }
        public static void UpdateInline(ref TestVector3 vector, ref NeoStep13cCLRHost.Counter counter, ref int delta)
        {
            vector.Y += delta;
            counter.Value += delta;
            delta++;
        }
        public static NeoStep13cColor GetGreen() { return NeoStep13cColor.Green; }
    }

    public class NeoStep13cInstanceTarget
    {
        int _base;
        public void SetBase(int v) { _base = v; }
        public void Update(int delta, ref int x, ref long total, ref int alias)
        {
            x += delta;
            total += alias;
            alias *= 2;
        }
        public int Add(int x) { return _base + x; }
    }
}
