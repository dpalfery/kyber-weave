namespace KyberWeave.Domain.Review.Skeptic;

/// <summary>The receipt of a test run that passed.</summary>
/// <param name="Code">The <see cref="CodeFingerprint.Id"/> of the code the tests ran on.</param>
/// <param name="Command">The command that ran them.</param>
/// <param name="Tests">How many tests the run had. None failed.</param>
/// <param name="StartedAt">When the run started. Coverage reports older than this belong to another run.</param>
public sealed record TestProof(string Code, string Command, int Tests, DateTimeOffset StartedAt)
{
    /// <summary>What came of breaking the change on purpose after the tests passed, or null when nobody did.</summary>
    public MistakeProof? Mistakes { get; init; }
}

/// <summary>Which mistakes the tests noticed, for the change since one commit.</summary>
/// <param name="BaseCommit">The commit the change starts from.</param>
/// <param name="Result">What came of it.</param>
public sealed record MistakeProof(string BaseCommit, MistakeResult Result);

/// <summary>Whether the tests are known to pass on the code as it is.</summary>
/// <param name="HasTests">Whether the project has tests at all.</param>
/// <param name="Proof">The receipt, or null when there is none for exactly this code.</param>
/// <param name="Problem">Why there is no receipt, or null.</param>
public sealed record TestProofState(bool HasTests, TestProof? Proof, string? Problem);

/// <summary>What <c>review test-proof</c> was asked.</summary>
/// <param name="Path">The repository.</param>
/// <param name="Config">The configuration file, or null for the repository's own.</param>
/// <param name="Command">The test command, or empty for the configured one.</param>
public sealed record TestProofRequest(string Path, string? Config, IReadOnlyList<string> Command)
{
    /// <summary>The branch the change goes to, or null for the default one. Mistakes are made only in changed lines.</summary>
    public string? BaseRef { get; init; }

    /// <summary>Whether to leave out the deliberate mistakes this once.</summary>
    public bool SkipMistakes { get; init; }
}
