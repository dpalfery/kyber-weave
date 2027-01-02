using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Contracts.Services;

/// <summary>Has structure rules made from what a project wrote down. The model call itself is the caller's.</summary>
public interface IGuidanceRuleMaker
{
    /// <summary>What workers are asked: one assignment for the guidance that is new or changed, or more when it is long.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="config">An explicit configuration file, or null for the project's own.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>The assignments, none when rules were made from every file as it is now.</returns>
    Task<IReadOnlyList<RuleAssignment>> AssignmentsAsync(string root, string? config, CancellationToken cancellationToken = default);

    /// <summary>Checks a worker's answer and adds its rules to the saved ones, without repeating what a rule already checks.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="config">An explicit configuration file, or null for the project's own.</param>
    /// <param name="about">The guidance files the answer is about.</param>
    /// <param name="answer">The answer.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>Why the answer cannot be used, in which case nothing is written, or null.</returns>
    Task<string?> AcceptAsync(string root, string? config, IReadOnlyList<string> about, string answer, CancellationToken cancellationToken = default);
}
