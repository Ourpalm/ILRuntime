using System;
using ILRuntimeTest.TestBase;
using ILRuntimeTest.TestFramework;

namespace TestCases
{
    public static class NeoStep19Test
    {
        private delegate int OtherFunction(int value);
        private delegate void Change(ref int value);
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
        private static void RecordFirst() => NeoStep19CLRHost.Record(1);
        private static void RecordSecond() => NeoStep19CLRHost.Record(2);
        private static void Increment(ref int value) => value++;
        private static void Double(ref int value) => value *= 2;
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
