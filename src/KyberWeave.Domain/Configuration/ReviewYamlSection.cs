namespace KyberWeave.Core.Configuration;

/// <summary>The <c>review:</c> section of <c>kyber-weave.yml</c>.</summary>
internal sealed class ReviewYamlSection
{
    public List<ReviewGateYaml>? Gates { get; init; }

    /// <summary>Agent slug to its ordered task gates, as the operator wrote them.</summary>
    public Dictionary<string, List<ReviewTaskGateYaml>?>? TaskGates { get; init; }

    /// <summary>Technology name to its ordered task gates, as the operator wrote them.</summary>
    public Dictionary<string, List<ReviewTaskGateYaml>?>? TechnologyGates { get; init; }

    /// <summary>Source glob to the fully qualified test classes that cover it, as the operator wrote them.</summary>
    public Dictionary<string, List<string>?>? TestMap { get; init; }

    public ReviewCoverageYaml? Coverage { get; init; }

    public ReviewDuplicatesYaml? Duplicates { get; init; }

    public ReviewPolicyYaml? Policy { get; init; }

    /// <summary>The experimental end-of-run review council, off unless the host turns it on.</summary>
    public ReviewCouncilYaml? Council { get; init; }

    /// <summary>The skeptic review: what it needs before it starts, and what it skips.</summary>
    public ReviewSkepticYaml? Skeptic { get; init; }

    /// <summary>Maximum concurrent workers the ready-queue dispatcher may run.</summary>
    public int? MaxConcurrentWorkers { get; init; }

    /// <summary>Seconds the full council gate run may take before the deadline stops it.</summary>
    public int? CouncilDeadlineSeconds { get; init; }

    /// <summary>The most gates a run has running at one time.</summary>
    public int? Parallelism { get; init; }
}

/// <summary>The <c>review.council</c> mapping.</summary>
internal sealed class ReviewCouncilYaml
{
    public bool? Enabled { get; init; }
}

/// <summary>The <c>review.skeptic</c> mapping.</summary>
internal sealed class ReviewSkepticYaml
{
    public string? MinimumSeverity { get; init; }

    public bool? RequireTestProof { get; init; }

    public List<string>? TestCommand { get; init; }

    public bool? Coverage { get; init; }

    public bool? DeliberateMistakes { get; init; }

    public List<string>? MistakeTestProjects { get; init; }

    public decimal? MaxCostUsd { get; init; }

    public List<string>? RuleSources { get; init; }

    public List<ReviewToolYaml>? Tools { get; init; }
}

/// <summary>One entry of <c>review.skeptic.tools</c>.</summary>
internal sealed class ReviewToolYaml
{
    public string? Id { get; init; }

    public List<string>? Run { get; init; }

    public List<string>? Include { get; init; }

    public int? TimeoutSeconds { get; init; }

    public List<int>? ExitCodes { get; init; }

    public List<string>? Findings { get; init; }
}

/// <summary>The <c>review.duplicates</c> mapping.</summary>
internal sealed class ReviewDuplicatesYaml
{
    public int? MinimumLines { get; init; }
}

/// <summary>One entry of <c>review.gates</c>.</summary>
internal sealed class ReviewGateYaml
{
    public string? Id { get; init; }

    public List<string>? Include { get; init; }

    public string? Os { get; init; }

    public List<string>? Run { get; init; }

    public bool? Blocking { get; init; }

    public int? TimeoutSeconds { get; init; }

    public ReviewAppliesWhenYaml? AppliesWhen { get; init; }

    public string? WorkingDirectory { get; init; }

    public bool? FailOnOutput { get; init; }

    public bool? FullSuite { get; init; }

    public List<string>? RequiresPaths { get; init; }

    public bool? Concurrent { get; init; }
}

/// <summary>One entry's <c>applies-when</c> mapping: the paths the gate applies to.</summary>
internal sealed class ReviewAppliesWhenYaml
{
    public List<string>? Paths { get; init; }
}

/// <summary>One entry of <c>review.task-gates.&lt;agent&gt;</c>.</summary>
internal sealed class ReviewTaskGateYaml
{
    public string? Id { get; init; }

    public List<string>? Include { get; init; }

    public string? Os { get; init; }

    public List<string>? Run { get; init; }

    public List<string>? Fix { get; init; }

    public bool? Blocking { get; init; }

    public int? Timeout { get; init; }

    public string? WorkingDirectory { get; init; }

    public bool? FailOnOutput { get; init; }
}

/// <summary>The <c>review.coverage</c> mapping.</summary>
internal sealed class ReviewCoverageYaml
{
    public double? FileLinePercent { get; init; }

    public double? ClassLinePercent { get; init; }
}

/// <summary>The <c>review.policy</c> mapping.</summary>
internal sealed class ReviewPolicyYaml
{
    public int? MajorCountBlocks { get; init; }

    public int? MinConfidence { get; init; }

    public string? Strictness { get; init; }

    public string? FixLevel { get; init; }

    /// <summary>The key <c>fix-level</c> replaced: <c>follow-up</c> reads as <c>major</c>, <c>fix</c> as <c>minor</c>.</summary>
    public string? MinorFindings { get; init; }

    public List<ReviewSuppressionYaml>? Suppressions { get; init; }
}

/// <summary>One entry of <c>review.policy.suppressions</c>.</summary>
internal sealed class ReviewSuppressionYaml
{
    public string? Id { get; init; }

    public string? Reason { get; init; }

    public string? Expires { get; init; }
}
