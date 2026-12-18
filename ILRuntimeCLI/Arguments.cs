namespace ILRuntimeDebugEngine;

sealed class Arguments
{
    public readonly string Command;
    public EvaluationResult Result;
    public string Source, Origin;
    public readonly List<string> Items = new();
    readonly Dictionary<string,string> options = new();
    public string this[string key] => options.GetValueOrDefault(key);
    public bool Has(string key) => options.ContainsKey(key);
    public int Number(string name, int standard, int min = 0)
    {
        int n = Has(name) ? int.Parse(this[name]) : standard;
        return n >= min ? n : throw new ArgumentException("Invalid --" + name);
    }
    public int Timeout => Number("timeout", Help.Timeout(Command), 1);
    public Arguments(string[] args)
    {
        Command = args[0];
        if (!Help.Commands.TryGetValue(Command, out var spec) || Command.Contains(' '))
            throw new ArgumentException($"Unknown command '{Command}'. Run ilruntime-cli --help.");
        for (int i = 1; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--")) { Items.Add(args[i]); continue; }
            string name = args[i][2..];
            if (!Help.KnowsOption(name))
                throw new ArgumentException($"Unknown option '{args[i]}'. Run ilruntime-cli {Command} --help.");
            if (Help.TakesValue(name) && i + 1 == args.Length)
                throw new ArgumentException($"Missing value for --{name}. Run ilruntime-cli {Command} --help.");
            options.Add(name, Help.TakesValue(name) ? args[++i] : "true");
        }
        int expected = Command switch
        {
            "attach" when !Has("pid") && !Has("project") => 1,
            "release" when Has("all") => 0,
            "eval" or "exec" => Has("file") || Has("stdin") ? 0 : 1,
            "use" or "release" or "children" or "step" or "disasm" or "call-map" or "frame-layout" => 1,
            "skill" => 2,
            "break" => Items.FirstOrDefault() switch { "list" or "clear" => 1, "condition" => 3, _ => 2 },
            _ => 0
        };
        if (Items.Count != expected ||
            (Has("stdin") && Has("file")) ||
            (Has("expect-stop") && string.IsNullOrWhiteSpace(this["expect-stop"])) ||
            (Has("pid") && Has("project")) ||
            (Command != "release" && Has("all") && Has("session")) ||
            (Command == "call-map" && !Has("instruction")) || (Has("cil") && Has("compile")))
            throw new ArgumentException($"Invalid arguments. Run ilruntime-cli {Command} --help.");
        string topic = Command is "break" or "skill" ? Command + " " + Items[0] : Command;
        if (!Help.Commands.TryGetValue(topic, out spec))
            throw new ArgumentException($"Unknown action '{Items[0]}'. Run ilruntime-cli {Command} --help.");
        foreach (var key in options.Keys)
            if (key != "pretty" && !spec.Flags.Contains(key))
                throw new ArgumentException($"Unknown option '--{key}'. Run ilruntime-cli {topic} --help.");
    }
}
