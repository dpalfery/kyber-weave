namespace KyberWeave.Contracts.Services;

/// <summary>Has the structure rules made again from a project's review guidance. The model call itself is the caller's.</summary>
public interface IGuidanceRuleMaker
{
    /// <summary>What a model is asked: the guidance, the project's folders and instructions, and the fields of a rule.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>The assignment, or null when the project has no guidance.</returns>
    Task<string?> AssignmentAsync(string root, CancellationToken cancellationToken = default);

    /// <summary>Checks a model's answer and saves the rules in it.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="answer">The answer.</param>
    /// <returns>Why the answer cannot be used, in which case nothing is written, or null.</returns>
    string? Accept(string root, string answer);
}
