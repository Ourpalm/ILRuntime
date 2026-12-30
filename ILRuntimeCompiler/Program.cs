using System;
using System.IO;
using System.Linq;
using ILRuntime;
using ILRuntime.Mono.Cecil;
using ILRuntime.Mono.Cecil.Cil;

#if ENABLE_NEO_MODE
const string usage = "ilrtc-neo.exe input.dll [-o output.ilc] [-r directory]... [--debug[=path.pdb]]";
#else
const string usage = "ilrtc.exe input.dll [--register] [-o output.ilc] [-r directory]... [--debug[=path.pdb]]";
#endif
try
{
    if (args.Length == 3 && args[0] == "--generate-opcodes")
    {
        OpcodeGenerator.Generate(args[1], File.ReadAllBytes(args[2]));
        return 0;
    }
    if (args.Length == 1 && args[0] == "--help")
    {
        Console.WriteLine(usage);
        Console.WriteLine("Hardened output: --opcode-psk <32-byte PSK file> [--metadata-key <32-byte key file>] (register VM only, no --debug).");
        Console.WriteLine("Without --metadata-key, metadata is plaintext and the file has no authentication tag.");
        Console.WriteLine("--debug embeds symbols from embedded or adjacent PDB. --debug=path.pdb selects an external PDB.");
        Console.WriteLine("Generate a build-specific opcode map: --generate-opcodes <ILRuntime directory> <32-byte PSK file>");
        return 0;
    }
    string input = null, output = null;
    bool debug = false;
    string pdb = null;
#if !ENABLE_NEO_MODE
    bool register = false;
#endif
    byte[] metadataKey = null;
    byte[] opcodePsk = null;
    using var resolver = new DefaultAssemblyResolver();
    for (int i = 0; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "--debug":
            case string option when option.StartsWith("--debug=", StringComparison.Ordinal):
                if (debug) throw new ArgumentException("Duplicate --debug");
                debug = true;
                if (args[i] != "--debug") pdb = Path.GetFullPath(args[i].Substring(8));
                break;
#if !ENABLE_NEO_MODE
            case "--register" when !register:
                register = true;
                break;
#endif
            case "--opcode-psk" when opcodePsk == null && i + 1 < args.Length:
                opcodePsk = File.ReadAllBytes(args[++i]);
                break;
            case "--metadata-key" when metadataKey == null && i + 1 < args.Length:
                metadataKey = File.ReadAllBytes(args[++i]);
                break;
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
    if (metadataKey != null && opcodePsk == null)
        throw new ArgumentException("--metadata-key requires --opcode-psk");
    if (opcodePsk != null)
    {
        if (debug) throw new ArgumentException("--debug is incompatible with hardened builds");
#if !ENABLE_NEO_MODE
        if (!register) throw new ArgumentException("Hardened output requires --register");
#endif
        if (opcodePsk.Length != 32 || (metadataKey != null && metadataKey.Length != 32))
            throw new ArgumentException("Each supplied key must be a 32-byte file");
    }
    resolver.AddSearchDirectory(Path.GetDirectoryName(input));
    resolver.AddSearchDirectory(Path.GetDirectoryName(typeof(object).Assembly.Location));
    using var module = ModuleDefinition.ReadModule(input, new ReaderParameters { AssemblyResolver = resolver });
    using var symbols = debug && (pdb != null || !module.GetDebugHeader().Entries.Any(e =>
        e.Directory.Type == ImageDebugType.EmbeddedPortablePdb))
        ? File.OpenRead(pdb ?? Path.ChangeExtension(input, ".pdb")) : null;
    if (debug)
        module.ReadSymbols(symbols == null
            ? new EmbeddedPortablePdbReaderProvider().GetSymbolReader(module, input)
            : new ILRuntime.Mono.Cecil.Pdb.PdbReaderProvider().GetSymbolReader(module, symbols));
#if ENABLE_NEO_MODE
    // The Neo layout engine resolves CLR types against the assemblies loaded
    // when the domain is created. Never load the input DLL as a CLR assembly.
    foreach (var reference in module.AssemblyReferences)
    {
        // Cecil-generated modules can reference the running core library directly.
        if (reference.FullName == typeof(object).Assembly.FullName) continue;
        // Unity builds ILRuntime with a different version. Bind to the compiler's
        // runtime through the CLR binder so version compatibility is checked.
        if (reference.Name == typeof(AssemblyCompiler).Assembly.GetName().Name)
        {
            System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromAssemblyName(
                new System.Reflection.AssemblyName(reference.FullName));
            continue;
        }
        var dependency = resolver.Resolve(reference);
        System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromAssemblyPath(
            Path.GetFullPath(dependency.MainModule.FileName));
    }
    var assembly = AssemblyCompiler.Compile(module, debug);
#else
    var assembly = AssemblyCompiler.Compile(module, register, debug);
#endif
    using var data = new MemoryStream();
    using var writer = new BinaryWriter(data);
    if (opcodePsk == null)
        assembly.WriteToStream(writer);
    else
    {
        var map = OpcodeGenerator.CreateMap(opcodePsk);
        assembly.WriteHardened(writer, metadataKey, map.TableId, map.Ids);
    }
    File.WriteAllBytes(output, data.ToArray());
    Console.WriteLine($"{output}: Mode={assembly.Mode}, {assembly.Types.Length} types, {data.Length} bytes");
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error);
    return 1;
}
