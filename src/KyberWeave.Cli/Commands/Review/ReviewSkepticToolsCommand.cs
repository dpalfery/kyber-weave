using KyberWeave.Contracts.Services;
using Spectre.Console;
using Spectre.Console.Cli;

namespace KyberWeave.Cli.Commands.Review;

/// <summary>Says which tools the workers of skeptic reviews really use.</summary>
/// <remarks>The use case is <see cref="ISkepticToolReportService"/>; this command renders what it returns.</remarks>
public sealed class ReviewSkepticToolsCommand(ISkepticToolReportService service, IAnsiConsole console) : Command
{
    /// <inheritdoc />
    public override int Execute(CommandContext context, CancellationToken cancellationToken) =>
        ReviewCommandOutput.Write(console, service.Report(), "review skeptic tools");
}
