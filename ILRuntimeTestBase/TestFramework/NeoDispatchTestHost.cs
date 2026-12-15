namespace ILRuntimeTest.TestFramework
{
    public static class NeoDispatchTestHost
    {
        // The same TestCases assembly runs against both Debug and Release hosts.
#if ENABLE_NEO_MODE && !DEBUG
        public static bool ChecksDevirtualizedReceiver => false;
#else
        public static bool ChecksDevirtualizedReceiver => true;
#endif
    }
}
