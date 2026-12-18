namespace ILRuntimeDebugEngine;

static class Help
{
    internal record Command(string Group, string Summary, string Usage = "", string Options = "",
        string Notes = "", string Example = "")
    {
        public string[] Flags => Options.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    const string Sessions = "Sessions";
    const string Control = "Breakpoints and execution";
    const string Inspect = "Inspection";
    const string Setup = "Setup";

    internal static readonly Dictionary<string, Command> Commands = new()
    {
        ["discover"] = new(Sessions, "Find Hosts broadcasting on this machine by default.", "", "all port timeout",
            "Use the returned TCP port for attach. Connected Hosts stop broadcasting.\nCheck sessions for existing connections.", "discover --timeout 3000"),
        ["attach"] = new(Sessions, "Connect to a Host or reuse its session.", "HOST:PORT | --pid PID | --project NAME", "pid project port timeout",
            "Selects the session for later commands. Use one target selector.\nPID and project lookups check active sessions before UDP discovery.\nAfter a disconnect, attach again explicitly.",
            "attach 127.0.0.1:56000\nattach --project MyGame"),
        ["status"] = new(Sessions, "Check whether the selected Host is running or paused.", "", "session",
            "Start here. If no session exists, use discover or attach."),
        ["sessions"] = new(Sessions, "List sessions and identify the current one."),
        ["use"] = new(Sessions, "Select the default session for later commands.", "ID", "",
            "Find the session ID with sessions. Use --session ID for a single command.", "use 2"),
        ["detach"] = new(Sessions, "Disconnect, clear breakpoints and resume the Host.", "", "session all",
            "Without --all, only the selected session is detached. The manager exits after the last session closes."),
        ["shutdown"] = new(Sessions, "Confirm the local session manager has no active sessions."),

        ["break"] = new(Control, "Set and manage source breakpoints.", "<action>", "session",
            "Use local source that matches the Host symbols. Lines start at 1.\nTypeNotFound means binding is pending until a module loads.",
            "break add Player.cs:128 --condition \"hp <= 0\"\nwait --timeout 30000"),
        ["break add"] = new(Control, "Bind a breakpoint to a local C# source line.", "FILE:LINE", "condition session timeout",
            "Lines start at 1. Check binding before wait. TypeNotFound is pending.",
            "break add Player.cs:128 --condition \"hp <= 0\""),
        ["break list"] = new(Control, "Show breakpoint IDs, conditions and binding states.", "", "session"),
        ["break enable"] = new(Control, "Enable a breakpoint by ID.", "ID", "session"),
        ["break disable"] = new(Control, "Disable a breakpoint without deleting it.", "ID", "session"),
        ["break condition"] = new(Control, "Replace the boolean condition on a breakpoint.", "ID EXPR", "session", "",
            "break condition 1 \"hp > 0 && hp < 10\""),
        ["break remove"] = new(Control, "Delete one breakpoint by ID.", "ID", "session"),
        ["break clear"] = new(Control, "Delete all breakpoints in this session.", "", "session"),
        ["wait"] = new(Control, "Wait for a breakpoint or step to stop execution.", "", "timeout session",
            "Returns immediately if paused. A timeout leaves the Host running.", "wait --timeout 30000"),
        ["continue"] = new(Control, "Resume a paused Host.", "", "wait timeout session",
            "Resuming invalidates object references. --timeout applies to --wait.", "continue --wait"),
        ["step"] = new(Control, "Step a paused thread and wait for the next stop.", "into|over|out", "thread timeout session",
            "into enters a call, over advances past it, out returns to the caller.", "step over"),
        ["events"] = new(Control, "Read and clear queued events for this session.", "", "session"),

        ["disasm"] = new(Inspect, "List instructions by index and mnemonic.", "METHOD", "cil compile offset limit session timeout json",
            "Use Type.Method(System.Int32) to select an overload. --json or --pretty includes raw operands and source locations.", "disasm Game.Player.Update --cil"),
        ["frame-layout"] = new(Inspect, "Inspect NEO parameter and local storage.", "METHOD", "compile session timeout"),
        ["call-map"] = new(Inspect, "Inspect NEO argument copies at a call site.", "METHOD --instruction N", "instruction compile session timeout"),
        ["eval"] = new(Inspect, "Evaluate one expression or simple statement. Use exec for blocks and loops.", "CODE | --file PATH | --stdin", "file stdin expect-stop thread frame depth limit timeout session",
            "Running: start with a fully qualified static member.\nPaused: locals, arguments and this are also available.\nUse children REF to expand data.ref without repeating the call.\nGetters and calls can change state. Never retry a timed-out call automatically.",
            "eval \"Game.Manager.Instance.HP\"\neval \"this.GetHP()\" --frame 0"),
        ["exec"] = new(Inspect, "Compile and run top-level C# statements and type declarations.", "CODE | --file PATH | --stdin", "file stdin check expect-stop thread frame depth limit timeout session",
            "Use return to send a value back. Put using directives first and types after statements.\nPaused: locals, arguments and this are available. Never retry a timed-out call automatically.",
            "exec \"int Twice(int n) => 2*n; return Twice(3);\"\nexec --file inspect.cs --frame 0"),
        ["children"] = new(Inspect, "Expand a returned object reference by page.", "REF", "offset limit timeout session",
            "Use data.ref from eval or exec. Stops, resumes and disconnects invalidate refs.", "children 1 --offset 20 --limit 10"),
        ["release"] = new(Inspect, "Free one or all references in the selected session.", "REF | --all", "all session timeout", "", "release --all"),
        ["threads"] = new(Inspect, "List thread IDs for stack inspection and stepping.", "", "session"),
        ["stack"] = new(Inspect, "Show stack frames and source lines while paused.", "", "thread session"),
        ["locals"] = new(Inspect, "Show arguments and locals in a paused frame.", "", "thread frame session", "", "locals --frame 1"),

        ["install"] = new(Setup, "Install the CLI on PATH and print an AI setup prompt.", "", "dir no-path json",
            "Run the published executable. Restart your shell after changing PATH.\nUse skill install separately for the agent's Skills directory."),
        ["uninstall"] = new(Setup, "Remove the CLI and PATH entry, keeping Skills.", "", "dir no-path",
            "Detach all sessions first. Use the same installation options from an external copy."),
        ["doctor"] = new(Setup, "Check the CLI installation, PATH and .NET runtime.", "", "dir"),
        ["skill"] = new(Setup, "Install or remove the embedded Agent Skill.", "<action> SKILLS_ROOT", "",
            "Supply the agent's Skills root. The CLI appends ilruntime-cli/SKILL.md.",
            "skill install \"/path/to/skills\""),
        ["skill install"] = new(Setup, "Install or update ilruntime-cli/SKILL.md under the given root.", "SKILLS_ROOT", "",
            "Replaces the existing SKILL.md, including local edits. Identical content is left unchanged.", "skill install \"/path/to/skills\""),
        ["skill uninstall"] = new(Setup, "Remove the matching Skill under the given root.", "SKILLS_ROOT")
    };

    static readonly Dictionary<string, (string Value, string Description)> Options = new()
    {
        ["port"] = ("PORT", "UDP discovery port (default 56000)."),
        ["pid"] = ("PID", "Select by Host process ID."),
        ["project"] = ("NAME", "Select by exact project name."),
        ["session"] = ("ID", "Use this session once without switching the default."),
        ["thread"] = ("ID", "Paused thread (default: thread that stopped)."),
        ["frame"] = ("N", "Stack frame index (0 is the top frame)."),
        ["condition"] = ("EXPR", "Stop only when this expression returns true."),
        ["timeout"] = ("MS", "Timeout in milliseconds"),
        ["wait"] = ("", "Wait for the next stop after resuming."),
        ["all"] = ("", "All references for release, all sessions for detach, or all interfaces for discover."),
        ["file"] = ("PATH", "Read C# code from a local file."),
        ["stdin"] = ("", "Read UTF-8 C# from stdin to EOF."),
        ["check"] = ("", "Compile only. Do not load or execute the snippet."),
        ["expect-stop"] = ("TOKEN", "Require the stopToken from status or the selected stack frame."),
        ["cil"] = ("", "Show original CIL offsets without compiling."),
        ["compile"] = ("", "Permit compilation of an uncompiled method."),
        ["instruction"] = ("N", "Zero-based execution instruction index."),
        ["depth"] = ("N", "Levels to expand (default 0)."),
        ["limit"] = ("N", "Maximum items per page (100 instructions or 20 children by default)."),
        ["offset"] = ("N", "Skip this many items (default 0)."),
        ["dir"] = ("PATH", "Use a custom CLI installation directory."),
        ["no-path"] = ("", "Leave PATH unchanged."),
        ["json"] = ("", "Return structured JSON."),
        ["pretty"] = ("", "Indent JSON output.")
    };

    internal static bool KnowsOption(string key) => Options.ContainsKey(key);
    internal static bool TakesValue(string key) => Options[key].Value.Length > 0;
    internal static int Timeout(string name) => name switch { "discover" => 2000, "wait" => 30000, _ => 5000 };

    static void Row(string label, string description, int width = 15) =>
        Console.WriteLine("  " + label.PadRight(width) + description);

    static void Overview()
    {
        Console.WriteLine("Debug a running ILRuntime Host.\n\nUsage: ilruntime-cli <command> [arguments] [options]");
        foreach (var group in Commands.Where(x => !x.Key.Contains(' ')).GroupBy(x => x.Value.Group))
        {
            Console.WriteLine("\n" + group.Key);
            foreach (var item in group) Row(item.Key, item.Value.Summary);
        }
        Console.WriteLine("\nOptions");
        Row("-h, --help", "Show help for the CLI or a command.");
        Row("--version", "Show CLI and protocol versions.");
        Row("--pretty", "Indent JSON output.");
        Console.WriteLine("\nStart with status. Use discover or attach if no session is active.");
        Console.WriteLine("Errors use a nonzero exit code and stderr. For eval and exec, read failures from stdout.");
        Console.WriteLine("Run 'ilruntime-cli <command> --help' for arguments and examples.");
    }

    public static void Print(string[] args)
    {
        var words = args.TakeWhile(x => x is not ("-h" or "--help")).ToArray();
        if (words.FirstOrDefault() == "help") words = words[1..];
        if (words.Length == 0) { Overview(); return; }
        string name = words[0];
        if (words.Length > 1 && name is "break" or "skill") name += " " + words[1];
        if (!Commands.TryGetValue(name, out var cmd))
            throw new ArgumentException($"Unknown command '{name}'. Run ilruntime-cli --help.");
        Console.WriteLine(cmd.Summary);
        Console.WriteLine($"\nUsage: ilruntime-cli {name} {cmd.Usage}".TrimEnd() + " [options]");
        var actions = Commands.Where(x => x.Key.StartsWith(name + " ", StringComparison.Ordinal)).ToArray();
        if (actions.Length != 0)
        {
            Console.WriteLine("\nActions");
            foreach (var (key, action) in actions)
                Row((key[(name.Length + 1)..] + " " + action.Usage).TrimEnd(), action.Summary, 24);
        }
        if (name is "eval" or "exec")
            Console.WriteLine("Read one JSON object from stdout even on failure. Check execution and partial.");
        if (name == "exec") Console.WriteLine("Use Report.WriteLine and Report.Row for ordered output (64 KiB).");
        if (cmd.Notes.Length > 0) Console.WriteLine("\n" + cmd.Notes);
        Console.WriteLine("\nOptions");
        foreach (string key in cmd.Flags.Append("pretty"))
        {
            var (value, description) = Options[key];
            if (name == "discover" && key == "all") description = "Include remote Hosts on the local network.";
            if (key == "timeout") description += $" (default {Timeout(words[0])}).";
            Row(("--" + key + " " + value).TrimEnd(), description, 20);
        }
        Row("-h, --help", "Show this help.", 20);
        if (cmd.Example.Length > 0)
        {
            Console.WriteLine("\nExamples");
            foreach (var example in cmd.Example.Split('\n')) Console.WriteLine("  ilruntime-cli " + example);
        }
    }
}
