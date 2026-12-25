using System;

namespace TestCases
{
    public static class NeoStackOverflowTest
    {
        struct Block { public long A, B, C, D, E, F, G, H; }
        struct Page { public Block A, B, C, D, E, F, G, H; }
        struct Buffer { public Page A, B, C, D, E, F, G, H; }

        static long Recurse(Buffer buffer, int depth)
        {
            buffer.A.A.A = depth;
            return depth == 0 ? 0 : Recurse(buffer, depth - 1) + buffer.A.A.A;
        }

        public static void NeoStackOverflowRecovery()
        {
            try
            {
                Recurse(default, 64);
                throw new Exception("Expected a Neo stack overflow.");
            }
            catch (StackOverflowException)
            {
                if (Recurse(default, 2) != 3)
                    throw new Exception("The caller frame was corrupted.");
            }
        }
    }
}
