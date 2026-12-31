namespace Example
{
    public static class Child
    {
        public static int Sum(int a, int b) => Add(a, b);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static int Add(int a, int b) => a + b;

        public static string Text() => "library-literal-351a";

        public static object MakeArray() => new int[2];

        public static int Fail() => throw new System.InvalidOperationException();
    }
}
