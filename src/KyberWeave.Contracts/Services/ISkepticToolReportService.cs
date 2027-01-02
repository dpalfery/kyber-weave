using KyberWeave.Core.Review;

namespace KyberWeave.Contracts.Services;

/// <summary>Says which tools the workers of skeptic reviews really use.</summary>
public interface ISkepticToolReportService
{
    /// <summary>Counts over every review on this machine.</summary>
    /// <returns>One line for each tool, the most used first and the never used last.</returns>
    ReviewCommandResult Report();
}
