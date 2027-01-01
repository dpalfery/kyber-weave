using KyberWeave.Domain.Review.Rules;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Contracts.Services;

/// <summary>Finds the changed lines that no test ran, in the coverage reports of a test run.</summary>
public interface IUntestedLineFinder
{
    /// <summary>Reads the reports written since a test run started.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="change">The change.</param>
    /// <param name="since">When the run started.</param>
    UntestedLines Find(string root, ReviewedChange change, DateTimeOffset since);
}
