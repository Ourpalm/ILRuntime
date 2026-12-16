namespace ILRuntimeDebugEngine;

sealed class Arguments
{
    public static readonly Dictionary<string,string> Usage = new()
    {
        ["discover"] = "[--port N] [--timeout MS]",
        ["attach"] = "HOST:PORT | (--pid PID | --project NAME) [--port N]",
        ["sessions"] = "", ["use"] = "ID", ["status"] = "", ["detach"] = "[--all]",
        ["shutdown"] = "",
        ["break"] = "add FILE:LINE [--condition EXPR] | list | enable ID | disable ID | condition ID EXPR | remove ID | clear",
        ["wait"] = "[--timeout MS]", ["continue"] = "[--wait]", ["step"] = "into|over|out [--thread ID]",
        ["threads"] = "", ["stack"] = "[--thread ID]", ["locals"] = "[--thread ID] [--frame N]",
        ["events"] = "", ["eval"] = "EXPR [--thread ID] [--frame N] [--depth N] [--limit N]",
        ["children"] = "REF [--offset N] [--limit N]", ["release"] = "REF",
        ["install"] = "[--no-path] [--dir PATH] [--json]",
        ["uninstall"] = "[--no-path] [--dir PATH]", ["doctor"] = "[--dir PATH]",
        ["skill"] = "install|uninstall SKILLS_ROOT"
    };
    public readonly string Command;
    public readonly List<string> Items = new();
    readonly Dictionary<string,string> options = new();
    public string this[string key] => options.GetValueOrDefault(key);
    public bool Has(string key) => options.ContainsKey(key);
    public int Number(string name, int standard, int min = 0)
    {
        int n = Has(name) ? int.Parse(this[name]) : standard;
        return n >= min ? n : throw new ArgumentException("Invalid --" + name);
    }
    public int Timeout => Number("timeout", Command == "discover" ? 2000 : Command == "wait" ? 30000 : 5000, 1);
    public Arguments(string[] args)
    {
        Command = args[0];
        if (!Usage.TryGetValue(Command, out string spec)) throw new ArgumentException("Unknown command " + Command);
        for (int i = 1; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--")) { Items.Add(args[i]); continue; }
            string name = args[i][2..];
            if (name is not ("session" or "timeout" or "pretty") &&
                !spec.Split(' ', '[', ']', '(', ')').Contains(args[i])) throw new ArgumentException(args[i]);
            options.Add(name, name is "pretty" or "wait" or "all" or "json" or "no-path" ? "true" : args[++i]);
        }
        int expected = Command switch
        {
            "attach" when !Has("pid") && !Has("project") => 1,
            "use" or "eval" or "release" or "children" or "step" => 1,
            "skill" => 2,
            "break" => Items.FirstOrDefault() switch { "list" or "clear" => 1, "condition" => 3, _ => 2 },
            _ => 0
        };
        if (Items.Count != expected || (Command == "skill" && Items[0] is not ("install" or "uninstall")) ||
            (Has("pid") && Has("project")) ||
            (Has("condition") && Items[0] != "add") || (Has("all") && Has("session")))
            throw new ArgumentException(Command + " " + spec);
    }
}
