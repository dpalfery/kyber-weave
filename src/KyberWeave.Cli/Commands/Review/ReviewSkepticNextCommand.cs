using KyberWeave.Contracts.Services;
using KyberWeave.Core.Review;
using Spectre.Console;
using Spectre.Console.Cli;

namespace KyberWeave.Cli.Commands.Review;

/// <summary>Goes on with a skeptic review after its workers answered.</summary>
/// <remarks>The use case is <see cref="ISkepticReviewService"/>; this command parses its options and renders what it returns.</remarks>
public sealed class ReviewSkepticNextCommand(ISkepticReviewService service, IAnsiConsole console) : AsyncCommand<ReviewSkepticNextSettings>
{
    /// <inheritdoc />
    public override async Task<int> ExecuteAsync(CommandContext context, ReviewSkepticNextSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);

        ReviewCommandResult result = await service.NextAsync(settings.Work, cancellationToken).ConfigureAwait(false);
        return ReviewCommandOutput.Write(console, result, "review skeptic next");
    }
}
