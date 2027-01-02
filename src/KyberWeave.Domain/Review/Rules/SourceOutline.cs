namespace KyberWeave.Domain.Review.Rules;

/// <summary>What one source file declares and uses, in the same form for every language.</summary>
/// <remarks>The rules read only this, so a new language needs a new parser and no new rule.</remarks>
public sealed record SourceOutline
{
    /// <summary>The types the file declares.</summary>
    public IReadOnlyList<SourceType> Types { get; init; } = [];

    /// <summary>The members the code uses, as <c>Type.Member</c>, and the types it creates, as <c>new Type</c>.</summary>
    public IReadOnlyList<SourceName> Uses { get; init; } = [];

    /// <summary>The namespaces or modules the file imports.</summary>
    public IReadOnlyList<SourceName> Imports { get; init; } = [];

    /// <summary>The text in quotes.</summary>
    public IReadOnlyList<SourceName> Texts { get; init; } = [];

    /// <summary>The injected services that are optional, as <c>IService name</c>.</summary>
    public IReadOnlyList<SourceName> OptionalServices { get; init; } = [];

    /// <summary>The projects a project file references.</summary>
    public IReadOnlyList<SourceName> Projects { get; init; } = [];

    /// <summary>The packages a project file references.</summary>
    public IReadOnlyList<SourceName> Packages { get; init; } = [];
}

/// <summary>One declared type.</summary>
/// <param name="Kind">The kind in the language's own word: <c>interface</c>, <c>class</c>, <c>record</c> and so on.</param>
/// <param name="Name">The name of the type.</param>
/// <param name="Line">The line the name is on.</param>
/// <param name="Modifiers">The modifiers written before it.</param>
public sealed record SourceType(string Kind, string Name, int Line, IReadOnlyList<string> Modifiers);

/// <summary>One name or text in a file, and the line it is on.</summary>
/// <param name="Text">The name or text.</param>
/// <param name="Line">The line.</param>
public sealed record SourceName(string Text, int Line);
