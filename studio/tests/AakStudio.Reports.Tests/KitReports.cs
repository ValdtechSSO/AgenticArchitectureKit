using System.Diagnostics;

namespace AakStudio.Reports.Tests;

/// <summary>Reports generated from the checked-out kit at test time, with the CLI's exit code.</summary>
internal static class KitReports
{
    public static string RepositoryRoot { get; } = FindRepositoryRoot();

    public static (string Json, int ExitCode) Validate(string root) =>
        Run(["tools/aak.py", "validate", "--root", root, "--format", "json", "--fail-on-review"], root);

    /// <summary>The architecture view `aak studio` serves, from `aak context architecture`.</summary>
    public static string Architecture(string root) =>
        Run(["tools/aak.py", "context", "--root", root, "architecture"], root).Json;

    private static (string Json, int ExitCode) Run(string[] arguments, string root)
    {
        var start = new ProcessStartInfo("python3")
        {
            WorkingDirectory = RepositoryRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("python3 did not start.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        if (process.ExitCode is not (0 or 1))
        {
            throw new InvalidOperationException($"{string.Join(' ', arguments)} exited with {process.ExitCode}: {stderr.Result}");
        }
        return (stdout.Result, process.ExitCode);
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "tools", "aak.py")) && File.Exists(Path.Combine(directory.FullName, "pyproject.toml")))
            {
                return directory.FullName;
            }
        }
        throw new InvalidOperationException("The Agentic Architecture Kit checkout was not found above the test output.");
    }
}
