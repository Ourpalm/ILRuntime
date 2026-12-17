using System;
using ILRuntimeTest.TestBase;
using ILRuntimeTest.TestFramework;

namespace TestCases
{
    public static class NeoStep19Test
    {
        private delegate int OtherFunction(int value);
        private delegate void Change(ref int value);
        private delegate void Alias(ref int left, ref int right, out int snapshot);
        private delegate Payload Transform(Payload value);

        private struct Payload
        {
            public string Text;
            public int Number;
        }

        private sealed class Receiver : BaseReceiver, IReceiver
        {
            public override int Apply(int value) => value + 2;
            int IReceiver.Apply(int value) => value + 3;
        }

        private interface IReceiver
        {
            int Apply(int value);
        }

        private class BaseReceiver
        {
            public virtual int Apply(int value) => value + 1;
        }

        private sealed class Publisher
        {
            public event Action Changed;
            private Action custom;

            public event Action Custom
            {
                add { custom += value; }
                remove { custom -= value; }
            }

            public void Raise() => Changed?.Invoke();
            public void RaiseCustom() => custom?.Invoke();
        }

        private static int A(int value) => value * 10 + 1;
        private static int B(int value) => value * 10 + 2;
        private static int C(int value) => value * 10 + 3;
        private static int trace;
        private static event Action SharedChanged;
        private static void First() => trace = trace * 10 + 1;
        private static void Second() => trace = trace * 10 + 2;
        private static void Third() => trace = trace * 10 + 3;
        private sealed class Subscriber
        {
            public int Calls;
            public void Refresh() => Calls++;
        }

        public static void NeoStep19UnsubscribeFirst()
        {
            var closed = new Subscriber();
            var open = new Subscriber();
            var notify = (Action)NeoStep19CLRHost.UnsubscribeFirst(
                new Action(closed.Refresh), new Action(open.Refresh));
            notify();
            Check(closed.Calls == 0 && open.Calls == 1);
        }
        private static void RecordFirst() => NeoStep19CLRHost.Record(1);
        private static void RecordSecond() => NeoStep19CLRHost.Record(2);
        private static void Increment(ref int value) => value++;
        private static void Double(ref int value) => value *= 2;
        private static void Mutate(ref int left, ref int right, out int snapshot)
        {
            left += 3;
            right *= 2;
            snapshot = left;
        }
        private static int Overwrite(int value)
        {
            value = 900;
            trace = value;
            return value;
        }
        private static int Recursive(int value)
        {
            if (value == 0) return 1;
            Func<int, int> recurse = new Func<int, int>(Recursive);
            return value + NeoStep19CLRHost.Call(recurse, value - 1);
        }

        public static void NeoStep191AliasAndReuse()
        {
            Alias alias = new Alias(Mutate) + new Alias(Mutate);
            int shared = 2;
            alias(ref shared, ref shared, out int seen);
            Check(shared == 26 && seen == 26);
            Func<int, int> chain = new Func<int, int>(A) + Overwrite + new Receiver().Apply;
            trace = 0;
            Check(chain(40) == 42 && trace == 900);
            Check(NeoStep19CLRHost.Call(chain, 40) == 42);
            Check(Recursive(5) == 16);
        }

        public static void NeoStep191SwitchTargets()
        {
            Func<int, int> a = new Func<int, int>(A);
            Func<int, int> b = a + new Receiver().Apply;
            Func<int, int> native = new Func<int, int>(Math.Abs);
            for (int i = 0; i < 12; i++)
            {
                Func<int, int> current = i % 3 == 0 ? a : i % 3 == 1 ? b : native;
                Check(current(-4) == (i % 3 == 0 ? -39 : i % 3 == 1 ? -2 : 4));
            }
        }

        public static void NeoStep191NativeSignatures()
        {
            IntDelegate2 a = new IntDelegate2(Math.Abs);
            IntDelegate2 b = new IntDelegate2(Math.Sign);
            IntDelegate2 chain = a + b;
            Check(a(-42) == 42 && chain(-42) == -1);
            IntDelegate record = new IntDelegate(NeoStep19CLRHost.Record);
            NeoStep19CLRHost.Reset();
            record(7);
            Check(NeoStep19CLRHost.Trace() == 7);
            Func<int, int> typed = new Func<int, int>(Math.Abs);
            Check(typed(-41) == (int)typed.DynamicInvoke(new object[] { -41 }));
        }

        private static int MaybeThrow(int value)
        {
            if (value % 2 == 0) throw new InvalidOperationException("callback failure");
            return value;
        }

        public static int ReuseTarget(int value)
        {
            Func<int, int> chain = new Func<int, int>(A) + MaybeThrow + B;
            return NeoStep19CLRHost.Call(chain, value);
        }

        public static void NeoStep191InterpreterReuse()
            => NeoStep19CLRHost.CheckDelegateReuse(TestSession.LastSession.Appdomain);

        private static int ReenterByRef(int input)
        {
            int inner = 3;
            NeoStep19CLRHost.CallByRef(new Func<int, int>(A), ref inner, out int result);
            Check(inner == 34 && result == 31);
            if (input < 0) throw new InvalidOperationException("outer callback");
            return inner;
        }

        public static void NeoStep191ReflectionReentry()
        {
            Func<int, int> callback = new Func<int, int>(ReenterByRef);
            int value = -1;
            try
            {
                NeoStep19CLRHost.CallByRef(callback, ref value, out _);
                throw new Exception("Lost outer callback exception");
            }
            catch (InvalidOperationException)
            {
                Check(value == -1);
            }
            value = 8;
            NeoStep19CLRHost.CallByRef(callback, ref value, out int result);
            Check(value == 42 && result == 34);
        }

        private static int UpdateLocal(int seed, int divisor)
        {
            int x = seed;
            int previous = x++;
            int copied = x *= 3;
            x = 100 - x;
            x ^= previous;
            try
            {
                x /= divisor;
            }
            catch (DivideByZeroException)
            {
                return x + copied;
            }
            return x - copied;
        }

        public static void NeoStep191ScalarCopies()
        {
            // For seed 4 the pre-division value is (100 - 15) ^ 4 = 81.
            Check(UpdateLocal(4, 3) == 12);
            Check(UpdateLocal(4, 0) == 96);
            long total = 1L << 36;
            for (int i = 0; i < 5; i++)
            {
                total += i;
                total <<= 1;
            }
            Check(total == (1L << 41) + 52);
            Check((-total >> 2) == -(1L << 39) - 13);
            Check(((ulong)(-total) >> 2) == (1UL << 62) - (1UL << 39) - 13);
        }

        public static void NeoStep191ExceptionPositions()
        {
            Action fail = new Action(Throw);
            Action mark = new Action(First);
            for (int i = 0; i < 3; i++)
            {
                trace = 0;
                Action chain = i == 0 ? fail + mark + mark : i == 1 ? mark + fail + mark : mark + mark + fail;
                try
                {
                    chain();
                    throw new Exception("Delegate exception was lost");
                }
                catch (InvalidOperationException)
                {
                    Check(trace == (i == 0 ? 0 : i == 1 ? 1 : 11));
                }
                mark();
                Check(trace == (i == 0 ? 1 : i == 1 ? 11 : 111));
            }
        }
        private static void Throw() => throw new InvalidOperationException("Step 19");

        private static void Check(bool success, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
        {
            if (!success)
                NeoStep19CLRHost.Fail(line);
        }

        public static void NeoStep19SharedDelegateSemantics()
        {
            Action first = new Action(First);
            Action second = new Action(Second);
            Action third = new Action(Third);
            Action pair = first + second;
            Action original = pair + third + pair;
            Action shortened = original - pair;
            trace = 0;
            shortened();
            Check(trace == 123);
            trace = 0;
            original();
            Check(trace == 12312);
            Check(pair == first + second && pair != first + third && pair != first);
            Check(original - original == null && original - null == original);
            var saved = pair;
            pair += third;
            trace = 0;
            saved();
            Check(trace == 12);

            var publisher = new Publisher();
            publisher.Changed += first;
            publisher.Changed += second;
            publisher.Changed += first;
            publisher.Changed -= first;
            trace = 0;
            publisher.Raise();
            Check(trace == 12);

            SharedChanged += first;
            SharedChanged += second;
            SharedChanged -= first;
            trace = 0;
            SharedChanged?.Invoke();
            SharedChanged = null;
            Check(trace == 2);

            publisher.Custom += first;
            publisher.Custom += second;
            publisher.Custom -= second;
            trace = 0;
            publisher.RaiseCustom();
            Check(trace == 1);
            Func<int, int> functions = new Func<int, int>(A) + new Func<int, int>(B);
            Check(functions(4) == 42);
        }

        public static void NeoStep19SharedMixedMulticast()
        {
            Action first = new Action(RecordFirst);
            Action second = new Action(RecordSecond);
            Action native = new Action(NeoStep19CLRHost.Mark);
            NeoStep19CLRHost.Reset();
            Action list = first + native + second + native;
            list();
            Check(NeoStep19CLRHost.Trace() == 1323);
            NeoStep19CLRHost.Reset();
            (list - native - second)();
            Check(NeoStep19CLRHost.Trace() == 13);
        }

        public static void NeoStep19SharedVirtualAndCLRTargets()
        {
            var receiver = new Receiver();
            Func<int, int> virtualCall = new Func<int, int>(((BaseReceiver)receiver).Apply);
            OtherFunction otherType = new OtherFunction(receiver.Apply);
            Func<int, int> interfaceCall = new Func<int, int>(((IReceiver)receiver).Apply);
            Func<int, int> native = new Func<int, int>(Math.Abs);
            Func<string> clrVirtual = new Func<string>(((object)"value").ToString);
            Check(virtualCall(40) == 42);
            Check(otherType(40) == 42);
            Check(virtualCall == new Func<int, int>(receiver.Apply));
            Check(otherType == new OtherFunction(receiver.Apply));
            Check(interfaceCall(39) == 42);
            Check(native(-42) == 42);
            Check(clrVirtual() == "value");
        }

        public static void NeoStep19SharedCLRCallback()
        {
            Func<int, int> callback = new Func<int, int>(A) + new Func<int, int>(C);
            Check(NeoStep19CLRHost.Call(callback, 4) == 43);
            var receiver = new Receiver();
            Check(NeoStep19CLRHost.Call(new Func<int, int>(receiver.Apply), 40) == 42);
        }

        public static void NeoStep19RefAndException()
        {
            Change change = new Change(Increment) + new Change(Double);
            int value = 20;
            change(ref value);
            Check(value == 42);

            trace = 0;
            Action sequence = new Action(First) + new Action(Throw) + new Action(Second);
            try
            {
                sequence();
            }
            catch (InvalidOperationException)
            {
                Check(trace == 1);
                return;
            }
            throw new Exception("Delegate exception was lost");
        }

        public static void NeoStep19ValueArguments()
        {
            Transform transform = new Transform(FirstValue) + new Transform(SecondValue);
            var input = new Payload { Text = "caller", Number = 40 };
            var output = transform(input);
            Check(input.Text == "caller" && input.Number == 40);
            Check(output.Text == "caller" && output.Number == 42);
        }

        private static Payload FirstValue(Payload value)
        {
            value.Text = "first";
            value.Number++;
            return value;
        }

        private static Payload SecondValue(Payload value)
        {
            value.Number += 2;
            return value;
        }

        public static void NeoStep19Variance()
        {
            Func<string, object> variant = new Func<string, object>(ReflectionVariant);
            Check((string)variant("value") == "value");
        }

        public static string ReflectionVariant(object value) => (string)value;

        public static void NeoStep19NullVirtualTarget()
        {
            BaseReceiver receiver = null;
            try
            {
                var callback = new Func<int, int>(receiver.Apply);
                callback(0);
            }
            catch (NullReferenceException)
            {
                return;
            }
            throw new Exception("A null virtual target was bound");
        }

        public static void NeoStep19Reflection()
        {
            var type = typeof(NeoStep19Test);
            var method = type.GetMethod("ReflectionTarget");
            var typeOfDelegate = typeof(Func<int, int>);
            var first = (Func<int, int>)Delegate.CreateDelegate(typeOfDelegate, method);
            var second = (Func<int, int>)method.CreateDelegate(typeOfDelegate);
            var receiver = new Receiver();
            var instanceMethod = typeof(BaseReceiver).GetMethod("Apply");
            var third = (Func<int, int>)Delegate.CreateDelegate(typeOfDelegate, receiver, "Apply");
            var fourth = (Func<int, int>)instanceMethod.CreateDelegate(typeOfDelegate, receiver);
            var fifth = (Func<int, int>)Delegate.CreateDelegate(typeOfDelegate, receiver, instanceMethod);
            Check(first(40) == 42);
            Check(second(40) == 42);
            Check(third(40) == 42);
            Check(fourth(40) == 42);
            Check(fifth(40) == 42);
            Check((int)method.Invoke(null, new object[] { 40 }) == 42);
            Check(first.Method.Name == "ReflectionTarget" && fourth.Target == receiver);
        }

        public static int ReflectionTarget(int value) => value + 2;

        public static void NeoStep19MethodTokens()
            => NeoStep19CLRHost.CheckMethodTokens(TestSession.LastSession.Appdomain);
    }
}
