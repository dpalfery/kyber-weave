namespace KyberWeave.Domain.Review.Rules;

/// <summary>One method or function with its body, in the same form for every language.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Line">The line it starts on.</param>
/// <param name="EndLine">The line it ends on.</param>
/// <param name="Body">The words of its body, without comments.</param>
public sealed record SourceMethod(string Name, int Line, int EndLine, IReadOnlyList<SourceWord> Body);

/// <summary>One word of code.</summary>
/// <param name="Text">The word as written.</param>
/// <param name="Kind">What it is.</param>
public readonly record struct SourceWord(string Text, SourceWordKind Kind);

/// <summary>What a word of code is.</summary>
public enum SourceWordKind
{
    /// <summary>A keyword, an operator or punctuation: the shape of the code.</summary>
    Shape,

    /// <summary>A name someone chose.</summary>
    Name,

    /// <summary>A text in quotes.</summary>
    Text,

    /// <summary>A number.</summary>
    Number
}
