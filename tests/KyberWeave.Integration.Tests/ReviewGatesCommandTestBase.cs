using System.Text.Json;
using KyberWeave.Core.Processes;
using Spectre.Console.Cli;
using Xunit;

namespace KyberWeave.Integration.Tests;

/// <summary>
///     Drives <c>kyber-weave review gates</c> through a real <see cref="CommandApp" /> against a temporary git
///     repository, and reads back the exit code, the console and the report written by <c>--out</c>.
/// </summary>
public abstract class ReviewGatesCommandTestBase : IDisposable
{
    /// <summary>The exit code of a run whose arguments or configuration were refused.</summary>
    private protected const int ClientInputExitCode = 2;

    private protected ReviewGatesCommandTestBase(Action<string> createRepository)
    {
        Repo = Path.Combine(Temp.Path, "repo");
        createRepository(Repo);
    }

    /// <summary>The temporary root everything the test writes stays under.</summary>
    private protected TempDirectory Temp { get; } = new();

    /// <summary>The repository the command runs against.</summary>
    private protected string Repo { get; }

    private protected string ReportPath => Path.Combine(Temp.Path, "gates.json");

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
            Temp.Dispose();
    }

    /// <summary>
    ///     The <c>review gates</c> invocation against the temporary repository, always writing the report to a path
    ///     inside the temporary root so the test can read it back.
    /// </summary>
    private protected string[] GatesCommand(params string[] options)
    {
        List<string> arguments = ["review", "gates", Repo];
        arguments.AddRange(options);
        arguments.AddRange(["--out", ReportPath]);
        return [.. arguments];
    }

    /// <summary>
    ///     The CLI boundary: a strict-parsing <see cref="CommandApp" /> with the review branch registered,
    ///     driven with console output captured and the process-wide console lock held.
    /// </summary>
    private protected static CliRun Cli(string[] arguments)
    {
        CapturedConsoleExecution<int> execution = ProcessConsoleCapture.Run(
            () => CommandAppFixture.ReviewGates().Run(arguments));
        return new CliRun(execution.Result, execution.Output);
    }

    private protected JsonDocument ReadReport()
    {
        return JsonDocument.Parse(File.ReadAllText(ReportPath));
    }

    private protected static string[] GateIds(JsonDocument report)
    {
        return report.RootElement.GetProperty("gates").EnumerateArray()
            .Select(gate => gate.GetProperty("id").GetString() ?? string.Empty)
            .ToArray();
    }

    private protected static JsonElement GateElement(JsonDocument report, string id)
    {
        return report.RootElement.GetProperty("gates").EnumerateArray()
            .Single(gate => gate.GetProperty("id").GetString() == id);
    }

    private protected static bool GatePassed(JsonDocument report, string id)
    {
        return GateElement(report, id).GetProperty("passed").GetBoolean();
    }

    private protected static void AssertExitCode(int expected, CliRun run)
    {
        Assert.True(
            run.ExitCode == expected,
            $"Expected exit code {expected} but was {run.ExitCode}. Output:{Environment.NewLine}{run.Output}");
    }

    private protected static void AssertRendered(CliRun run, string text)
    {
        Assert.True(
            run.Output.Contains(text, StringComparison.Ordinal),
            $"Expected '{text}' in the output. Output:{Environment.NewLine}{run.Output}");
    }

    /// <summary>Asserts that a flag only an agent's own gate run takes is refused, naming the agent option it needs.</summary>
    private protected void AssertRefusedWithoutAgent(string flag, string configuration)
    {
        WriteConfiguration(configuration);

        CliRun run = Cli(GatesCommand(flag));

        AssertExitCode(ClientInputExitCode, run);
        Assert.Contains("agent", run.Output, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Asserts a diagnostic with the given code and severity in the <c>--format json</c> payload.</summary>
    private protected static void AssertDiagnostic(string output, string code, string severity)
    {
        char[] opening = ['{', '['];
        char[] closing = ['}', ']'];
        int first = output.IndexOfAny(opening);
        int last = output.LastIndexOfAny(closing);
        Assert.True(first >= 0 && last > first, $"No JSON payload in the output:{Environment.NewLine}{output}");

        using JsonDocument document = JsonDocument.Parse(output[first..(last + 1)]);
        Assert.True(
            ContainsDiagnostic(document.RootElement, code, severity),
            $"Expected {code} at severity {severity}. Output:{Environment.NewLine}{output}");
    }

    /// <summary>Writes the configuration the command reads.</summary>
    private protected void WriteConfiguration(string yaml)
    {
        WriteRepositoryFile(".kyber-weave/kyber-weave.yml", yaml);
    }

    private protected void WriteRepositoryFile(string relativePath, string content)
    {
        string path = Path.Combine(Repo, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    /// <summary>Changes a tracked file, leaving it modified and unstaged.</summary>
    private protected void ChangeTracked(string relativePath)
    {
        WriteRepositoryFile(relativePath, "// changed\n");
    }

    private protected Task Commit(string message) =>
        MustGit(
            "-c", "user.name=gates",
            "-c", "user.email=gates@example.invalid",
            "-c", "commit.gpgsign=false",
            "commit", "--quiet", "--allow-empty", "-m", message);

    private protected Task<string> MustGit(params string[] arguments) => TestGit.RunAsync(Repo, arguments);

    private protected Task<ProcessResult> Git(params string[] arguments) => TestGit.TryRunAsync(Repo, arguments);

    private static bool ContainsDiagnostic(JsonElement element, string code, string severity)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in element.EnumerateArray())
                if (ContainsDiagnostic(item, code, severity))
                    return true;

            return false;
        }

        if (element.ValueKind != JsonValueKind.Object)
            return false;

        if (element.TryGetProperty("code", out JsonElement foundCode)
            && foundCode.GetString() == code
            && element.TryGetProperty("severity", out JsonElement foundSeverity)
            && foundSeverity.GetString() == severity)
            return true;

        foreach (JsonProperty property in element.EnumerateObject())
            if (ContainsDiagnostic(property.Value, code, severity))
                return true;

        return false;
    }

    /// <summary>What one invocation of the command answered.</summary>
    private protected sealed record CliRun(int ExitCode, string Output);
}
