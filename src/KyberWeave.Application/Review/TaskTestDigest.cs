using System.Text.RegularExpressions;

namespace KyberWeave.Core.Review;

/// <summary>
/// One gate's run in a few lines a model can act on: pass or fail, the test totals, and for a failure each failing test
/// with the first line of its error, or each compile error, then where the full output is. The full output is never
/// printed: a harness spills a long tool result to a file, and the worker then spends turns reading it back.
/// </summary>
/// <remarks>
/// The totals, failing test names and compile errors come from <see cref="RedLanguages"/> and
/// <see cref="RedClassifier.ParseErrors"/>, the same readers the failing-run classifier uses, so the short form and the
/// evidence never disagree about what failed.
/// </remarks>
public static partial class TaskTestDigest
{
    /// <summary>The most failing tests or compile errors listed for one gate; the rest are counted.</summary>
    public const int MaxItems = 10;

    /// <summary>The longest line printed; a longer one is cut and marked.</summary>
    public const int MaxLineLength = 200;

    private const int LinesSearchedAfterName = 8;

    /// <summary>The longest path shown for a source finding; a longer one keeps its end, which names the file.</summary>
    private const int MaxPathLength = 90;

    /// <summary>The short form of one gate's run.</summary>
    /// <param name="gateId">The gate's id.</param>
    /// <param name="passed">Whether the gate passed.</param>
    /// <param name="output">What the gate's command printed, standard output then standard error.</param>
    /// <param name="logPath">Where the full output was written, or null when it was not.</param>
    public static IReadOnlyList<string> Lines(string gateId, bool passed, string output, string? logPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gateId);
        ArgumentNullException.ThrowIfNull(output);

        List<string> lines = Body(gateId, passed, output, Parse(output, passed));

        if (logPath is not null)
            lines.Add(Item("full output: " + logPath));

        return lines;
    }

    /// <summary>
    ///     What a failed gate's recorded summary says: the same totals and each failing test with the first line of its
    ///     error, or the compile errors, or the source lines a scanner named, joined onto one line because a gate result's summary is one line in
    ///     <c>gates.json</c> and in the printed report. Null when the output names none of them, so the caller keeps the summary it had.
    /// </summary>
    /// <param name="output">What the gate's command printed, standard output then standard error.</param>
    public static string? FailingSummary(string output)
    {
        ArgumentNullException.ThrowIfNull(output);

        Parsed parsed = Parse(output, passed: false);
        return parsed.Errors.Count == 0 && parsed.Run is null && parsed.Findings.Count == 0
            ? null
            : string.Join(" | ", Body(gateId: null, passed: false, output, parsed).Select(line => line.Trim()));
    }

    private static List<string> Body(string? gateId, bool passed, string output, Parsed parsed)
    {
        string name = gateId is null ? string.Empty : gateId + ": ";
        List<string> lines = [];

        if (parsed.Errors.Count > 0)
        {
            lines.Add($"{name}FAIL — the build failed with {parsed.Errors.Count} compile error{(parsed.Errors.Count == 1 ? string.Empty : "s")}, so no test ran");
            lines.AddRange(parsed.Errors.Take(MaxItems).Select(error => Item($"{error.File}: {error.Code} {error.Message}")));
            AddRemainder(lines, parsed.Errors.Count);
        }
        else if (passed && (parsed.Run is { Total: 0 } || RedLanguages.All.Any(language => language.ZeroTests(0, output))))
        {
            lines.Add($"{name}NO TESTS RAN — its filter matched no test, so nothing is verified; check the test class names");
        }
        else if (parsed.Run is not null && parsed.Runner is not null)
        {
            lines.Add($"{name}{(passed ? "PASS" : "FAIL")} — tests: total={parsed.Run.Total} failed={parsed.Run.Failed} passed={parsed.Run.Total - parsed.Run.Failed}");
            IReadOnlyList<string> failing = passed ? [] : parsed.Runner.FailedTests(output);
            string[] outputLines = output.Split('\n');
            foreach (string testName in failing.Take(MaxItems))
                lines.Add(Item(FirstErrorLine(outputLines, testName) is { } error ? $"{testName} — {error}" : testName));
            AddRemainder(lines, failing.Count);
        }
        else if (parsed.Findings.Count > 0)
        {
            lines.Add($"{name}FAIL — {parsed.Findings.Count} finding{(parsed.Findings.Count == 1 ? string.Empty : "s")}:");
            lines.AddRange(parsed.Findings.Take(MaxItems).Select(finding => Item(finding.Text)));
            AddRemainder(lines, parsed.Findings.Count);

            // Warnings alone may not be why the command failed, so its last lines stay visible.
            if (!parsed.Findings.Any(finding => finding.IsError))
                lines.AddRange(LastLines(output));
        }
        else if (!passed)
        {
            lines.Add($"{name}FAIL — no test summary or compile error in its output; its last lines:");
            lines.AddRange(LastLines(output));
        }
        else
        {
            lines.Add($"{name}PASS");
        }

        return lines;
    }

    private static Parsed Parse(string output, bool passed)
    {
        IReadOnlyList<CompileError> errors = passed ? [] : RedClassifier.ParseErrors(output);
        RedLanguage? runner = RedLanguages.All.FirstOrDefault(language => language.ReadTests(output) is not null);
        return new Parsed(errors, runner, runner?.ReadTests(output), passed ? [] : SourceFindings(output));
    }

    private sealed record Parsed(
        IReadOnlyList<CompileError> Errors, RedLanguage? Runner, TestRunSummary? Run, IReadOnlyList<SourceFinding> Findings);

    private sealed record SourceFinding(string Text, bool IsError);

    /// <summary>
    /// Each line in the compiler's form, <c>path(line,column): error CODE: message</c>, or <c>path : error CODE: message</c>
    /// for a finding about a whole file, such as a package restore error.
    /// Scanners such as slopwatch print it too, followed by advice, so the last lines alone would lose the position.
    /// </summary>
    private static SourceFinding[] SourceFindings(string output) =>
        [
            // Compared as whole lines: two long paths can shorten to the same text.
            .. output.Split('\n').Select(line => line.Trim()).Distinct().Select(ReadFinding).OfType<SourceFinding>()
                .OrderByDescending(finding => finding.IsError),
        ];

    /// <summary>The last lines that are not findings, which are already listed.</summary>
    private static IEnumerable<string> LastLines(string output) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => ReadFinding(line) is null).TakeLast(3).Select(Item);

    private static SourceFinding? ReadFinding(string outputLine)
    {
        // Only the position is a pattern. Matching the path as one too would rescan a long line from every character.
        string line = outputLine.Trim();
        Match position = SourcePosition().Match(line);
        return position is { Success: true, Index: > 0 }
            ? new SourceFinding(ShortPath(line[..position.Index]) + line[position.Index..], position.Groups["severity"].Value == "error")
            : null;
    }

    private static string ShortPath(string path) =>
        path.Length <= MaxPathLength ? path : "…" + path[^(MaxPathLength - 1)..];

    [GeneratedRegex(@"(?:\(\d+(?:,\d+)*\)| ): (?<severity>error|warning) [A-Za-z]+\d*: ", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex SourcePosition();

    /// <summary>
    /// The first line after the one naming <paramref name="name"/> that says what went wrong: runners print the test's
    /// name, then a label such as <c>Error Message:</c>, then the assertion.
    /// </summary>
    internal static string? FirstErrorLine(IReadOnlyList<string> outputLines, string name)
    {
        for (int index = 0; index < outputLines.Count; index++)
        {
            if (!NamesTest(outputLines[index], name))
                continue;

            for (int next = index + 1; next < outputLines.Count && next <= index + LinesSearchedAfterName; next++)
            {
                string line = WithoutRunnerPrefix(outputLines[next].Trim());
                if (line.Length == 0 || IsLabel(line))
                    continue;

                // Another test's result line or a stack frame: this mention of the name has no error after it, so the
                // next mention is tried (xUnit names a test once in its own log line and again in the result line).
                if (line.StartsWith("Failed ", StringComparison.OrdinalIgnoreCase) || line.StartsWith("Passed ", StringComparison.OrdinalIgnoreCase)
                    || line.StartsWith("at ", StringComparison.Ordinal) || line.EndsWith("[FAIL]", StringComparison.Ordinal))
                    break;

                return line;
            }
        }

        return null;
    }

    /// <summary>Whether <paramref name="line"/> names <paramref name="name"/> itself, not a longer name that starts with it.</summary>
    private static bool NamesTest(string line, string name)
    {
        for (int at = line.IndexOf(name, StringComparison.Ordinal); at >= 0; at = line.IndexOf(name, at + 1, StringComparison.Ordinal))
        {
            int end = at + name.Length;
            if (end == line.Length || !(char.IsLetterOrDigit(line[end]) || line[end] == '_'))
                return true;
        }

        return false;
    }

    private static string WithoutRunnerPrefix(string line)
    {
        if (!line.StartsWith("[xUnit.net", StringComparison.Ordinal))
            return line;

        int end = line.IndexOf(']', StringComparison.Ordinal);
        return end < 0 ? line : line[(end + 1)..].Trim();
    }

    // Microsoft.Testing.Platform prints "from <assembly> (<framework>)" under a failed test's name, before its error.
    private static bool IsLabel(string line) =>
        line is "Error Message:" or "Stack Trace:" or "Standard Output Messages:" or "Output:"
        || (line.StartsWith("from ", StringComparison.Ordinal) && line.EndsWith(')'));

    private static void AddRemainder(List<string> lines, int count)
    {
        if (count > MaxItems)
            lines.Add(Item($"and {count - MaxItems} more"));
    }

    private static string Item(string text)
    {
        string line = "  " + text.Trim();
        return line.Length <= MaxLineLength ? line : line[..(MaxLineLength - 1)] + "…";
    }
}
