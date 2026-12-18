using System.Diagnostics;
using System.Text;

static class BashPipeline
{
    public static void Verify(string cli, string profile, string shell)
    {
        var start = new ProcessStartInfo(shell)
        {
            WorkingDirectory = Path.GetDirectoryName(cli),
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false)
        };
        start.Environment["ILRUNTIME_CLI_PROFILE"] = profile;
        start.ArgumentList.Add("-s");
        using var process = Process.Start(start);
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        var script = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Pipeline.sh"));
        process.StandardInput.Write("export PATH=\"$PWD:$PATH\"\n" + script.ReplaceLineEndings("\n") + "\n");
        process.StandardInput.Close();
        if (!process.WaitForExit(30000))
        {
            process.Kill(true);
            throw new TimeoutException("Bash pipeline");
        }
        var actual = output.Result.ReplaceLineEndings("\n").TrimEnd('\n');
        if (process.ExitCode != 0 || actual != "90\n2\nChecking 3 players\n2\tCy\t-5\n1\tBo\t0")
            throw new Exception($"Bash pipeline exited {process.ExitCode}\n{errors.Result}\n{actual}");
        Console.WriteLine("Bash pipeline passed\n" + actual);
    }
}
