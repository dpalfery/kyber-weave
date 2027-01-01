using KyberWeave.Contracts.Services;
using KyberWeave.Core.Review;
using KyberWeave.Domain.Review.Skeptic;
using Spectre.Console;
using Spectre.Console.Cli;

namespace KyberWeave.Cli.Commands.Review;

/// <summary>Reports what code alone can find in a change.</summary>
/// <remarks>The use case is <see cref="ISkepticCheckService"/>; this command parses its options and renders what it returns.</remarks>
public sealed class ReviewSkepticCheckCommand(ISkepticCheckService service, IAnsiConsole console) : AsyncCommand<ReviewSkepticSettings>
{
    /// <inheritdoc />
    public override async Task<int> ExecuteAsync(CommandContext context, ReviewSkepticSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);

        ReviewCommandResult result = await service
            .RunAsync(new SkepticRequest(settings.Path, settings.Config, settings.BaseRef, settings.PullRequest), cancellationToken)
            .ConfigureAwait(false);
        return ReviewCommandOutput.Write(console, result, settings, "review skeptic check", "Review");
    }
}
