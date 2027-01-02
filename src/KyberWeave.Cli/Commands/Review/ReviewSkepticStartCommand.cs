using KyberWeave.Contracts.Services;
using KyberWeave.Core.Review;
using KyberWeave.Domain.Review.Skeptic;
using Spectre.Console;
using Spectre.Console.Cli;

namespace KyberWeave.Cli.Commands.Review;

/// <summary>Starts a skeptic review.</summary>
/// <remarks>The use case is <see cref="ISkepticReviewService"/>; this command parses its options and renders what it returns.</remarks>
public sealed class ReviewSkepticStartCommand(ISkepticReviewService service, IAnsiConsole console) : AsyncCommand<ReviewSkepticStartSettings>
{
    /// <inheritdoc />
    public override async Task<int> ExecuteAsync(CommandContext context, ReviewSkepticStartSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);

        SkepticRequest review = new(settings.Path, settings.Config, settings.BaseRef, settings.PullRequest);
        ReviewCommandResult result = await service
            .StartAsync(new SkepticStartRequest(review, settings.Intent, settings.NoIntent), cancellationToken)
            .ConfigureAwait(false);
        return ReviewCommandOutput.Write(console, result, settings, "review skeptic start", "Review");
    }
}
