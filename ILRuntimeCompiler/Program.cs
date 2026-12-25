using System;
using System.IO;
using ILRuntime;
using ILRuntime.Mono.Cecil;

#if ENABLE_NEO_MODE
const string usage = "ilrtc-neo.exe input.dll [-o output.ilc] [-r directory]...";
#else
const string usage = "ilrtc.exe input.dll [--register] [-o output.ilc] [-r directory]...";
#endif
try
{
    if (args.Length == 1 && args[0] == "--help")
    {
        Console.WriteLine(usage);
        return 0;
    }
    string input = null, output = null;
#if !ENABLE_NEO_MODE
    bool register = false;
#endif
    using var resolver = new DefaultAssemblyResolver();
    for (int i = 0; i < args.Length; i++)
    {
        switch (args[i])
        {
#if !ENABLE_NEO_MODE
            case "--register" when !register:
                register = true;
                break;
#endif
            case "-o" when output == null && i + 1 < args.Length:
                output = args[++i];
                break;
            case "-r" when i + 1 < args.Length:
                string directory = args[++i];
                if (!Directory.Exists(directory)) throw new DirectoryNotFoundException(directory);
                resolver.AddSearchDirectory(Path.GetFullPath(directory));
                break;
            default:
                if (args[i].StartsWith("-") || input != null) throw new ArgumentException(args[i] + ": " + usage);
                input = Path.GetFullPath(args[i]);
                break;
        }
    }
    if (input == null || !string.Equals(Path.GetExtension(input), ".dll", StringComparison.OrdinalIgnoreCase))
        throw new ArgumentException(usage);
    output ??= Path.ChangeExtension(input, ".ilc");
    if (!string.Equals(Path.GetExtension(output), ".ilc", StringComparison.OrdinalIgnoreCase))
        throw new ArgumentException(usage);
    resolver.AddSearchDirectory(Path.GetDirectoryName(input));
    resolver.AddSearchDirectory(Path.GetDirectoryName(typeof(object).Assembly.Location));
    using var module = ModuleDefinition.ReadModule(input, new ReaderParameters { AssemblyResolver = resolver });
#if ENABLE_NEO_MODE
    // The Neo layout engine resolves CLR types against the assemblies loaded
    // when the domain is created. Never load the input DLL as a CLR assembly.
    foreach (var reference in module.AssemblyReferences)
    {
        var dependency = resolver.Resolve(reference);
        System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromAssemblyPath(
            Path.GetFullPath(dependency.MainModule.FileName));
    }
    var assembly = AssemblyCompiler.Compile(module);
#else
    var assembly = AssemblyCompiler.Compile(module, register);
#endif
    using var data = new MemoryStream();
    using var writer = new BinaryWriter(data);
    assembly.WriteToStream(writer);
    File.WriteAllBytes(output, data.ToArray());
    Console.WriteLine($"{output}: Mode={assembly.Mode}, {assembly.Types.Length} types, {data.Length} bytes");
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error);
    return 1;
}
