using System;

namespace TestCases
{
    public static class NeoFilterTest
    {
        static bool Record(ref int order, int digit, bool accept)
        {
            order = order * 10 + digit;
            return accept;
        }

        static bool Fail(ref int order)
        {
            try { throw new InvalidOperationException(); }
            finally { Record(ref order, 2, false); }
        }

        public static void NeoFilterOrder()
        {
            int order = 0;
            var original = new ArgumentException();
            try { throw original; }
            catch (InvalidOperationException) when (Record(ref order, 9, true)) { throw; }
            catch (Exception e) when (e == original && Record(ref order, 1, false)) { throw; }
            catch when (Fail(ref order)) { throw; }
            catch (ArgumentException e) when (Record(ref order, 3, true))
            {
                if (e != original || order != 123) throw new Exception("Filter identity or order");
            }
            catch when (Record(ref order, 4, true)) { throw; }
            if (order != 123) throw new Exception("Extra filter evaluated");
        }

        static void ThrowWithCleanup(ref int order, Exception error)
        {
            try { throw error; }
            finally { Record(ref order, 2, false); }
        }

        public static void NeoFilterBeforeUnwind()
        {
            int order = 0;
            var original = new Exception();
            try
            {
                try { ThrowWithCleanup(ref order, original); }
                finally { Record(ref order, 3, false); }
            }
            catch (Exception e) when (e == original && Record(ref order, 1, true))
            {
                Record(ref order, 4, true);
            }
            if (order != 1234) throw new Exception("Unexpected unwind order " + order);
        }

        public static void NeoFilterRethrow()
        {
            int order = 0;
            var original = new ArgumentException();
            try
            {
                try { throw original; }
                catch when (Record(ref order, 1, true)) { throw; }
            }
            catch (Exception e) when (e == original && Record(ref order, 2, false)) { throw; }
            catch (ArgumentException e)
            {
                if (e != original || order != 12) throw new Exception("Rethrow failed");
            }
        }

        public static void NeoFilterRejectAcrossFrames()
        {
            int order = 0;
            var original = new ArgumentException();
            try
            {
                try { ThrowWithCleanup(ref order, original); }
                catch when (Record(ref order, 1, false)) { throw; }
            }
            catch (Exception e)
            {
                if (e != original || order != 12) throw new Exception("Rejected filter repeated");
                return;
            }
            throw new Exception("Lost exception");
        }

        public static void NeoFilterFinallyReplacesException()
        {
            int order = 0;
            var original = new ArgumentException();
            var replacement = new InvalidOperationException();
            try
            {
                try { throw original; }
                finally { throw replacement; }
            }
            catch (ArgumentException) when (Record(ref order, 1, true)) { throw; }
            catch (Exception e) when (e == replacement && Record(ref order, 2, true))
            {
                if (order != 12) throw new Exception("Wrong filter after replacement");
            }
        }
    }
}
