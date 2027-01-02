using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Domain.Review.Evidence;

/// <summary>What one method promises, how it can end and what it uses: the facts a reader needs to check it.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Line">The line it starts on.</param>
/// <param name="EndLine">The line it ends on.</param>
public sealed record MethodFacts(string Name, int Line, int EndLine)
{
    /// <summary>What the comment above it says, without markup, or null when there is none.</summary>
    public string? Promise { get; init; }

    /// <summary>Every place where it can end, in the order of the text.</summary>
    public IReadOnlyList<WayOut> WaysOut { get; init; } = [];

    /// <summary>The names it calls, and the types it creates as <c>new Type</c>.</summary>
    public IReadOnlyList<SourceName> Calls { get; init; } = [];

    /// <summary>The exceptions it catches; <c>everything</c> when it names none.</summary>
    public IReadOnlyList<SourceName> Caught { get; init; } = [];
}

/// <summary>One place where a method ends.</summary>
/// <param name="Line">The line.</param>
/// <param name="Code">What it returns or throws, as written.</param>
/// <param name="When">The conditions around it, the outermost first.</param>
public sealed record WayOut(int Line, string Code, IReadOnlyList<string> When);

/// <summary>The lines one method or function takes.</summary>
/// <param name="Name">Its name.</param>
/// <param name="First">The first line.</param>
/// <param name="Last">The last line.</param>
public sealed record SourceSpan(string Name, int First, int Last);
