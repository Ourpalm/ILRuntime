namespace Example
{
    public static class Call
    {
        public static int Cross() => Child.Sum(19, 23);

        public static int InlineRoot(int value) => Increment(value);
        static int Increment(int value) => value + 1;

        public static int AcrossGrowth() => Child.Sum(1, 2) + Grow() + Child.Sum(15, 16);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static int Grow() => One<byte>() + One<short>() + One<int>() + One<long>() +
            One<float>() + One<double>() + One<char>() + One<bool>();

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static int One<T>() => Unit<T>();

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static int Unit<T>() => 1;

        public static string Text() => "caller-literal-351a";

        struct Payload
        {
            public object Tag;
            public int Value;
        }

        public static int LayoutCaller(int seed)
        {
            var payload = new Payload { Tag = "tag", Value = seed };
            ref int result = ref LayoutTarget(payload, payload.Tag, 2L, ref seed);
            result++;
            return seed;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static ref int LayoutTarget(Payload payload, object tag, long ticks, ref int result)
        {
            var duration = new System.TimeSpan(ticks);
            if (payload.Tag == tag) result = payload.Value + (int)duration.Ticks;
            return ref result;
        }

        public static int AcrossTypes()
        {
            var values = (int[])Child.MakeArray();
            var box = new System.Runtime.CompilerServices.StrongBox<int>(40);
            ref int item = ref box.Value;
            item += values.Length;
            return typeof(int[]) == values.GetType() && string.Empty.Length == 0 ? box.Value : -1;
        }

        public static int WarmRoot(int n) => WarmLeft(n) + WarmLeft(n) + WarmLeft(n) + WarmLeft(n)
            + WarmLeft(n) + WarmLeft(n) + WarmLeft(n) + WarmLeft(n);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static int WarmLeft(int n) => n == 0 ? 1 : WarmRight(n - 1);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static int WarmRight(int n) => n == 0 ? 2 : WarmLeft(n - 1);

        public static int WarmPointers()
        {
            Receiver receiver = new OverrideReceiver();
            System.Func<int, int> closed = Identity<int>;
            System.Func<int, int> dispatched = receiver.Apply;
            return dispatched(closed(40));
        }

        static T Identity<T>(T value) => value;

        public class Receiver
        {
            public virtual int Apply(int value) => value + 1;
        }

        public sealed class OverrideReceiver : Receiver
        {
            public override int Apply(int value) => value + 2;
        }

        static class Cell<T>
        {
            public static int Value;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static T Store<T>(T value, int number)
        {
            var box = new System.Runtime.CompilerServices.StrongBox<T>();
            box.Value = value;
            Cell<T>.Value = number;
            return box.Value;
        }

        public static int AcrossGenericFields()
        {
            int number = Store(20, 11);
            string text = Store("ab", 8);
            ref int slot = ref Cell<string>.Value;
            slot++;
            return number + text.Length + Cell<int>.Value + slot;
        }

        public static int CatchAcrossModules()
        {
            try { return Child.Fail(); }
            catch (System.InvalidOperationException) { return 42; }
        }

        public static string AcrossStrings() => Text() + Child.Text() + MoreText(8) + "caller-literal-351a";

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static string MoreText(int index) => index switch
        {
            0 => "zero", 1 => "one", 2 => "two", 3 => "three", 4 => "four",
            5 => "five", 6 => "six", 7 => "seven", 8 => "eight",
            _ => throw new System.ArgumentOutOfRangeException()
        };
    }
}
