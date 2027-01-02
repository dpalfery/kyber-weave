using KyberWeave.Contracts.Services;
using KyberWeave.Core.Review;
using Spectre.Console;
using Spectre.Console.Cli;

namespace KyberWeave.Cli.Commands.Review;

/// <summary>Checks a change against the project's own structure rules, without a model.</summary>
/// <remarks>The use case is <see cref="IReviewRulesService"/>; this command parses its options and renders what it returns.</remarks>
public sealed class ReviewRulesCommand(IReviewRulesService service, IAnsiConsole console) : AsyncCommand<ReviewRulesSettings>
{
    /// <inheritdoc />
    public override async Task<int> ExecuteAsync(CommandContext context, ReviewRulesSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);

        ReviewCommandResult result = await service
            .RunAsync(new ReviewRulesRequest(settings.Path, settings.BaseRef, settings.All, settings.PullRequest, settings.Config), cancellationToken)
            .ConfigureAwait(false);
        return ReviewCommandOutput.Write(console, result, settings, "review rules", "Rule");
    }
}
