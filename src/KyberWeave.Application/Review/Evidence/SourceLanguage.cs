namespace KyberWeave.Application.Review.Evidence;

/// <summary>Tells which files can share a constant or a method, because they are written in the same language.</summary>
internal static class SourceLanguage
{
    /// <summary>C#, the one language with a parser here.</summary>
    internal const string CSharp = "C#";

    /// <summary>TypeScript and JavaScript, React included.</summary>
    internal const string TypeScript = "TypeScript";

    /// <summary>Rust.</summary>
    internal const string Rust = "Rust";

    /// <summary>Swift.</summary>
    internal const string Swift = "Swift";

    /// <summary>The language of a file, or null when it holds no code that the checks can count.</summary>
    /// <param name="path">The repository-relative path.</param>
    internal static string? Of(string path) => path.EndsWith(".d.ts", StringComparison.OrdinalIgnoreCase)
        ? null
        : Path.GetExtension(path).ToUpperInvariant() switch
        {
            ".CS" => CSharp,
            ".TS" or ".TSX" or ".MTS" or ".CTS" or ".JS" or ".JSX" or ".MJS" or ".CJS" => TypeScript,
            ".RS" => Rust,
            ".SWIFT" => Swift,
            _ => null
        };
}
