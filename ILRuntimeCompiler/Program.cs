using System;
using System.IO;
using System.Linq;
using ILRuntime;
using ILRuntime.Mono.Cecil;
using ILRuntime.Mono.Cecil.Cil;

#if ENABLE_NEO_MODE
const string tool = "ilrtc-neo.exe";
const string target = "Neo";
const string registerOption = "";
#else
const string tool = "ilrtc.exe";
const string target = "Legacy";
const string registerOption = " --register";
#endif
const string usage = $"""
    Usage:
      {tool} <input.dll> [options]
      {tool} --generate-opcodes <runtime-dir> <psk-file>
    """;

if (args.Length == 0)
{
    Console.Error.WriteLine($"""
        {tool}: missing input DLL.

        {usage}

        Example: {tool} Game.dll -o Game.ilc
        Run '{tool} --help' for all options and examples.
        """);
    return 1;
}

if (args.Length == 1 && args[0] is "--help" or "-h" or "/help" or @"/help\" or "/?")
{
    Console.WriteLine($"""
        ILRuntime {target} compiler
        Compile a .NET assembly (.dll) to a precompiled ILRuntime file (.ilc).

        {usage}

        Options:
          -o <output.ilc>         Set the output path. Defaults to the input path
                                  with the extension changed to .ilc.
          -r <directory>          Add a dependency search directory. Repeatable.
          --debug[=<path.pdb>]    Embed symbols from the specified PDB, or use the
                                  embedded PDB or the PDB beside the DLL.
        """);
#if ENABLE_NEO_MODE
    Console.WriteLine("""
          --binder <types>        Semicolon-separated CLR names of value types for
                                  which the host will register a ValueTypeBinder.
                                  Use once, e.g. --binder "System.TimeSpan;UnityEngine.Vector3".
        """);
#else
    Console.WriteLine("  --register              Use RegisterVM. Required for hardening.");
#endif
    Console.WriteLine($"""
          -h, --help, /?, /help   Show this help and exit.

        Hardening:
          --opcode-psk <file>     Shuffle opcodes using a 32-byte key file.
                                  Cannot be combined with --debug.
          --metadata-key <file>   Encrypt metadata and authenticate the file using
                                  a separate 32-byte key. Requires --opcode-psk.

          With --opcode-psk alone, metadata is plaintext and the file has no HMAC.

        Opcode generation:
          --generate-opcodes <runtime-dir> <psk-file>
              Generate OpCodeREnum.Generated.cs in the ILRuntime source tree.
              Use the same 32-byte key file as --opcode-psk.

        Examples:
          {tool} Game.dll -r Lib -o Game.ilc
          {tool} Game.dll --debug=Game.pdb
          {tool} --generate-opcodes ILRuntime opcode.key
          {tool} Launcher.dll{registerOption} --opcode-psk opcode.key
          {tool} Game.dll{registerOption} --opcode-psk opcode.key --metadata-key meta.key
        """);
    return 0;
}

try
{
    if (args.Length == 3 && args[0] == "--generate-opcodes")
    {
        OpcodeGenerator.Generate(args[1], File.ReadAllBytes(args[2]));
        return 0;
    }
    string input = null, output = null;
    bool debug = false;
    string pdb = null;
#if ENABLE_NEO_MODE
    string[] binderNames = Array.Empty<string>();
#else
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
#if ENABLE_NEO_MODE
            case "--binder" when i + 1 < args.Length:
                if (binderNames.Length != 0) throw new ArgumentException("Duplicate --binder");
                binderNames = args[++i].Split(';');
                if (binderNames.Any(string.IsNullOrWhiteSpace))
                    throw new ArgumentException("Empty type name in --binder");
                break;
#else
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
    // Reflection can request indirect dependencies (e.g. attributes on Unity types)
    // after the direct references below have been loaded.
    var context = System.Runtime.Loader.AssemblyLoadContext.Default;
    var runtimeName = typeof(AssemblyCompiler).Assembly.GetName().Name;
    System.Reflection.Assembly ResolveDependency(System.Runtime.Loader.AssemblyLoadContext loader,
        System.Reflection.AssemblyName name)
    {
        if (string.Equals(name.Name, runtimeName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name.Name, module.Assembly.Name.Name, StringComparison.OrdinalIgnoreCase))
            return null;
        var dependency = resolver.Resolve(AssemblyNameReference.Parse(name.FullName));
        return loader.LoadFromAssemblyPath(Path.GetFullPath(dependency.MainModule.FileName));
    }

    // The Neo layout engine resolves CLR types against the assemblies loaded
    // when the domain is created. Never load the input DLL as a CLR assembly.
    foreach (var reference in module.AssemblyReferences)
    {
        // Cecil-generated modules can reference the running core library directly.
        if (reference.FullName == typeof(object).Assembly.FullName) continue;
        // Unity builds ILRuntime with a different version. Bind to the compiler's
        // runtime through the CLR binder so version compatibility is checked.
        if (reference.Name == runtimeName)
        {
            context.LoadFromAssemblyName(new System.Reflection.AssemblyName(reference.FullName));
            continue;
        }
        var dependency = resolver.Resolve(reference);
        context.LoadFromAssemblyPath(Path.GetFullPath(dependency.MainModule.FileName));
    }
    PrecompiledAssembly assembly;
    context.Resolving += ResolveDependency;
    try
    {
        Type ResolveBinderType(string name)
        {
            var type = context.Assemblies.Select(a => a.GetType(name)).Where(t => t != null).Distinct().SingleOrDefault();
            return type ?? throw new TypeLoadException(name);
        }
        assembly = AssemblyCompiler.Compile(module, debug, binderNames.Select(ResolveBinderType));
    }
    finally { context.Resolving -= ResolveDependency; }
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
