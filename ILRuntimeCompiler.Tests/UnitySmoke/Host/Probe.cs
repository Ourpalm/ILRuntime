using ILRuntime.Runtime;

[ILRuntimePatch]
public class Probe
{
    public static int Add(int a, int b)
    {
#if PATCHED
        return a + b + 1;
#else
        return a + b;
#endif
    }
}
