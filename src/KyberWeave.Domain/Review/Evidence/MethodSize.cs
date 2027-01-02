namespace KyberWeave.Domain.Review.Evidence;

/// <summary>How much a reader of one method has to keep in mind.</summary>
/// <param name="Name">Its name, in C# with its type: <c>Type.Method</c>, or <c>new Type</c> for a constructor.</param>
/// <param name="Line">The line it starts on.</param>
/// <param name="EndLine">The line it ends on.</param>
/// <param name="Lines">Its lines of code, without blank lines and comments.</param>
/// <param name="Parameters">Its parameters.</param>
public sealed record MethodSize(string Name, int Line, int EndLine, int Lines, int Parameters)
{
    /// <summary>The places where it goes one way or another, or null in a language where nobody counts them.</summary>
    public int? Branches { get; init; }
}
