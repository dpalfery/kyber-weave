using KyberWeave.Domain.Review.Evidence;
using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Application.Review.Evidence;

/// <summary>One changed file of product code, read once for every check.</summary>
/// <param name="File">What changed in it.</param>
/// <param name="Text">Its text, with <c>\n</c> at the end of each line.</param>
internal sealed record ChangedSource(ReviewChangedFile File, string Text)
{
    /// <summary>The repository-relative path.</summary>
    internal string Path => File.Path;

    /// <summary>The language, or null when only the code index knows it.</summary>
    internal string? Language { get; init; }

    /// <summary>Its lines as written.</summary>
    internal string[] Lines { get; init; } = [];

    /// <summary>Its lines with comments and texts in quotes blanked.</summary>
    internal string[] Code { get; init; } = [];

    /// <summary>The changed lines, without tests that stand in the same file.</summary>
    internal IReadOnlySet<int> Added { get; init; } = new HashSet<int>();

    /// <summary>Whether the change touches a test that stands in this file, as Rust has them.</summary>
    internal bool TouchesOwnTests { get; init; }

    /// <summary>Its methods; none when nobody knows where they are.</summary>
    internal IReadOnlyList<MethodFacts> Methods { get; init; } = [];

    /// <summary>The innermost method around a line, or null.</summary>
    /// <param name="line">The line.</param>
    internal MethodFacts? MethodAt(int line) => Methods.Where(one => one.Line <= line && line <= one.EndLine).MaxBy(one => one.Line);

    /// <summary>Whether the change adds one of these lines.</summary>
    /// <param name="first">The first line.</param>
    /// <param name="last">The last line.</param>
    internal bool IsTouched(int first, int last) => Added.Any(line => line >= first && line <= last);
}
