using KyberWeave.Domain.Review.Evidence;

namespace KyberWeave.Domain.Review.Rules;

/// <summary>What the code index recorded about the source files of a checkout, C# left out.</summary>
/// <param name="Files">The files by repository-relative path; empty when the index could not be read.</param>
/// <param name="Problem">Why the index could not be read, or null.</param>
public sealed record SourceIndexReading(IReadOnlyDictionary<string, IndexedSource> Files, string? Problem);

/// <summary>What the code index recorded about one file.</summary>
/// <param name="ContentHash">The SHA-256 of the file as it was indexed, in lower-case hexadecimal.</param>
/// <param name="Outline">The types, imports and uses it found. An index holds no texts and no modifiers other than <c>public</c>.</param>
public sealed record IndexedSource(string ContentHash, SourceOutline Outline)
{
    /// <summary>Where its methods and functions are.</summary>
    public IReadOnlyList<SourceSpan> Methods { get; init; } = [];
}
