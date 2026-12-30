using System.IO;
using ILRuntime.Runtime.Enviorment;

public static class Bootstrap
{
    public static int Run(Stream application, byte[] key)
    {
        var domain = new AppDomain();
        try
        {
            domain.SetAssemblyMetadataKey(key);
            domain.LoadAssembly(application, precompiledAsm: true);
            return (int)domain.Invoke("Example.Child", "Sum", null, 17, 25);
        }
        finally
        {
            domain.Dispose();
        }
    }
}
