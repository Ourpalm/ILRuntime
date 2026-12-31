namespace Example
{
    public static class Call
    {
        public static int Cross() => Child.Sum(19, 23);

        public static int AcrossGrowth() => Child.Sum(1, 2) + Grow() + Child.Sum(15, 16);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static int Grow() => One<byte>() + One<short>() + One<int>() + One<long>() +
            One<float>() + One<double>() + One<char>() + One<bool>();

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static int One<T>() => 1;

        public static string Text() => "caller-literal-351a";

        public static int AcrossTypes()
        {
            var values = (int[])Child.MakeArray();
            var box = new System.Runtime.CompilerServices.StrongBox<int>(40);
            ref int item = ref box.Value;
            item += values.Length;
            return typeof(int[]) == values.GetType() && string.Empty.Length == 0 ? box.Value : -1;
        }

        public static int WarmRoot(int n) => WarmLeft(n) + WarmLeft(n) + WarmLeft(n) + WarmLeft(n);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static int WarmLeft(int n) => n == 0 ? 1 : WarmRight(n - 1);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static int WarmRight(int n) => n == 0 ? 2 : WarmLeft(n - 1);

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
