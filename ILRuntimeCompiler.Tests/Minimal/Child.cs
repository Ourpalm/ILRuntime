namespace Example
{
    public static class Child
    {
        public static int Sum(int a, int b) => Add(a, b);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static int Add(int a, int b) => a + b;
    }
}
