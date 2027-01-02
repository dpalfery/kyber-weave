namespace KyberWeave.Domain.Review.Skeptic;

/// <summary>One thing an analysis tool reported.</summary>
/// <param name="Path">The repository-relative file, or an empty text when the result is about the whole project.</param>
/// <param name="Line">The line, or 0 when the tool named none.</param>
/// <param name="Rule">The tool's name for the rule.</param>
/// <param name="Message">What the tool says.</param>
public sealed record ToolResult(string Path, int Line, string Rule, string Message);

/// <summary>What an analysis tool reported about one version of the code.</summary>
/// <param name="Tool">The name and version the tool gives itself.</param>
/// <param name="Results">The results.</param>
public sealed record ToolReading(string Tool, IReadOnlyList<ToolResult> Results);

/// <summary>How one run of an analysis tool ended.</summary>
/// <param name="Reading">What it reported, or null when nothing can be said about the code.</param>
/// <param name="Problem">Why nothing can be said, or null.</param>
/// <param name="WasStopped">Whether its report was complete, but the tool did not end by itself.</param>
public sealed record ToolRun(ToolReading? Reading, string? Problem, bool WasStopped = false);
