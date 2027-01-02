namespace KyberWeave.Application.Review.Tools;

/// <summary>The parts of a SARIF 2.1.0 file that a review reads. Every one of them can be missing, and a list can hold empty entries.</summary>
/// <param name="Version">The version of the format.</param>
/// <param name="Runs">What each tool reported.</param>
internal sealed record SarifLog(string? Version, IReadOnlyList<SarifRun?>? Runs);

/// <summary>One run of a tool.</summary>
internal sealed record SarifRun(
    SarifTool? Tool,
    IReadOnlyList<SarifResult?>? Results,
    IReadOnlyList<SarifInvocation?>? Invocations,
    IReadOnlyDictionary<string, SarifFile>? OriginalUriBaseIds,
    IReadOnlyList<SarifArtifact>? Artifacts);

/// <summary>Who wrote the run.</summary>
internal sealed record SarifTool(SarifDriver? Driver);

/// <summary>The tool itself, without its add-ons.</summary>
internal sealed record SarifDriver(
    string? Name,
    string? Version,
    string? SemanticVersion,
    IReadOnlyList<SarifRule?>? Rules,
    IReadOnlyDictionary<string, SarifMessage?>? GlobalMessageStrings);

/// <summary>A rule: its name, and the messages its results can name. A result can also point to one by its place in the tool's list.</summary>
internal sealed record SarifRule(string? Id, int? Index, IReadOnlyDictionary<string, SarifMessage?>? MessageStrings);

/// <summary>Whether the tool ran to its end.</summary>
internal sealed record SarifInvocation(bool? ExecutionSuccessful);

/// <summary>One result. The rule is named directly, or by its place in the tool's list of rules.</summary>
internal sealed record SarifResult(
    string? RuleId,
    int? RuleIndex,
    SarifRule? Rule,
    string? Kind,
    SarifMessage? Message,
    IReadOnlyList<SarifLocation?>? Locations,
    IReadOnlyList<SarifSuppression?>? Suppressions);

/// <summary>A request to hide a result. Without a status it is accepted.</summary>
internal sealed record SarifSuppression(string? Status);

/// <summary>What the tool says: directly, or as the name of a message with what belongs in its places.</summary>
internal sealed record SarifMessage(string? Text, string? Id, IReadOnlyList<string>? Arguments);

/// <summary>Where a result stands.</summary>
internal sealed record SarifLocation(SarifPhysicalLocation? PhysicalLocation);

/// <summary>A file and a place in it.</summary>
internal sealed record SarifPhysicalLocation(SarifFile? ArtifactLocation, SarifRegion? Region);

/// <summary>A file: its address, which can be relative to a named folder, or its place in the run's list of files.</summary>
internal sealed record SarifFile(string? Uri, string? UriBaseId, int? Index);

/// <summary>An entry in the run's list of files.</summary>
internal sealed record SarifArtifact(SarifFile? Location);

/// <summary>A place in a file.</summary>
internal sealed record SarifRegion(int? StartLine);
