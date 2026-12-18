using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace ILRuntimeDebugEngine;

static class Installer
{
    static readonly bool Windows = OperatingSystem.IsWindows();
    static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    // A bundled assembly has an empty Location. An unpackaged apphost needs its adjacent files.
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("SingleFile", "IL3000",
        Justification = "The empty assembly location identifies a bundled executable.")]
    static bool SingleFile => Assembly.GetExecutingAssembly().Location.Length == 0;

    public static object Run(Arguments a)
    {
        if (a.Command == "skill") return ManageSkill(a.Items[0], a.Items[1]);
        string dir = Path.GetFullPath(a["dir"] ?? Path.Combine(Windows ?
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) : Path.Combine(Home, ".local"), "ilruntime-cli"));
        string exe = "ilruntime-cli" + (Windows ? ".exe" : "");
        string path = Path.Combine(dir, exe);
        bool remove = a.Command == "uninstall";
        if (a.Command == "doctor")
            return new { path, installed = File.Exists(path),
                installedVersion = File.Exists(path) ? System.Diagnostics.FileVersionInfo.GetVersionInfo(path).ProductVersion : null,
                clientProtocol = ILRuntime.Runtime.Debugger.CliProtocol.Version,
                onPath = Environment.GetEnvironmentVariable("PATH").Split(Path.PathSeparator).Contains(dir),
                runtime = Environment.Version.ToString() };
        string manifest = Path.Combine(dir, ".ilruntime-cli-files");
        var owned = File.Exists(manifest)
            ? JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(manifest))
            : new Dictionary<string,string>();
        string Hash(string file)
        {
            using var stream = File.OpenRead(file);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
        foreach (var (name, hash) in owned)
            if (name != exe || Hash(Path.Combine(dir, name)) != hash)
                throw new IOException("Unmanaged or modified file: " + name);
        if (remove)
        {
            if (owned.Count == 0) throw new IOException("No installation manifest in " + dir);
            foreach (string name in owned.Keys) File.Delete(Path.Combine(dir, name));
            File.Delete(manifest);
        }
        else
        {
            if (!SingleFile) throw new InvalidOperationException("Install requires the published single-file executable.");
            string source = Environment.ProcessPath;
            string hash = Hash(source);
            if (File.Exists(path) && !owned.ContainsKey(exe))
                throw new IOException("Unmanaged file: " + path);
            Directory.CreateDirectory(dir);
            if (!owned.TryGetValue(exe, out var previous) || previous != hash)
                File.Copy(source, path, true);
            owned[exe] = hash;
            File.WriteAllText(manifest, JsonSerializer.Serialize(owned));
        }
        if (!a.Has("no-path")) UpdatePath(dir, remove);
        if (remove) return new { path, removed = true, restartShell = !a.Has("no-path") };
        return new { path, restartShell = !a.Has("no-path"), prompt = Prompt };
    }

    public const string Prompt =
        "Find the user-level skills directory for this AI tool and run ilruntime-cli skill install \"<absolute path to skills directory>\" " +
        "with the actual path. This installs or replaces ilruntime-cli/SKILL.md, including local edits. Check the returned path and verify that the tool can find the skill.";

    static object ManageSkill(string operation, string root)
    {
        if (string.IsNullOrWhiteSpace(root)) throw new ArgumentException("A Skills root directory is required.");
        string skill = Path.Combine(Path.GetFullPath(root), "ilruntime-cli", "SKILL.md");
        using var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("SKILL.md"));
        string content = reader.ReadToEnd();
        if (operation == "uninstall")
        {
            if (File.ReadAllText(skill) != content) throw new InvalidOperationException("Refusing to remove a modified SKILL.md: " + skill);
            File.Delete(skill);
            return new { skill, removed = true };
        }
        if (operation != "install") throw new ArgumentException("Unknown skill operation: " + operation);
        bool exists = File.Exists(skill);
        if (exists && File.ReadAllText(skill) == content)
            return new { skill, removed = false, action = "unchanged" };

        Directory.CreateDirectory(Path.GetDirectoryName(skill));
        string temporary = skill + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, content);
            File.Move(temporary, skill, overwrite: true);
        }
        finally { File.Delete(temporary); }
        return new { skill, removed = false, action = exists ? "updated" : "installed" };
    }

    static void UpdatePath(string dir, bool remove)
    {
        if (Windows)
        {
            var entries = (Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User) ?? "")
                .Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();
            entries.RemoveAll(p => string.Equals(p, dir, StringComparison.OrdinalIgnoreCase));
            if (!remove) entries.Add(dir);
            Environment.SetEnvironmentVariable("Path", string.Join(';', entries), EnvironmentVariableTarget.User);
            return;
        }
        string profile = Path.Combine(Home, Path.GetFileName(Environment.GetEnvironmentVariable("SHELL")) switch
        {
            "zsh" => ".zshrc", "bash" => ".bashrc", "sh" => ".profile",
            _ => throw new NotSupportedException("Use bash, zsh or sh.")
        });
        string entry = "\nexport PATH='" + dir.Replace("'", "'\\''") + "':\"$PATH\" # ilruntime-cli\n";
        string original = File.Exists(profile) ? File.ReadAllText(profile) : "";
        string updated = original.Replace(entry, "");
        if (!remove) updated += entry;
        if (updated != original) File.WriteAllText(profile, updated);
    }
}
