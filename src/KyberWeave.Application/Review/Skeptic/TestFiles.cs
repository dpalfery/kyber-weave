using System.Text.RegularExpressions;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Tells test code from product code by its path, in any language.</summary>
internal static partial class TestFiles
{
    /// <summary>Whether a path names a test, or something only tests use.</summary>
    /// <param name="path">The repository-relative path.</param>
    /// <remarks>A word <c>Test</c> or <c>Tests</c> counts, <c>Latest</c> and <c>Testimonial</c> do not.</remarks>
    internal static bool Holds(string path) => Marker().IsMatch(path);

    [GeneratedRegex(@"Test(?:s|ing)?(?![a-z])|(?<![A-Za-z])tests?(?![A-Za-z])|\.spec\.|(?<![A-Za-z])e2e/", RegexOptions.CultureInvariant)]
    private static partial Regex Marker();
}
