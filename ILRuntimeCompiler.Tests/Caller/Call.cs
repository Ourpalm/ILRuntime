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
    }
}
