using KyberWeave.Domain.Review.Evidence;

namespace KyberWeave.Application.Review.Evidence;

/// <summary>Reads how each method of a file can end and what it uses. Nothing is built or run.</summary>
internal static class MethodReader
{
    // Long enough to tell one condition or result from another.
    private const int Shown = 140;

    /// <summary>Whether the file is read by its parser, which needs no help to find the methods.</summary>
    /// <param name="path">The repository-relative path.</param>
    internal static bool Parses(string path) => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);

    /// <summary>The methods of a file.</summary>
    /// <param name="path">The repository-relative path.</param>
    /// <param name="text">The text of the file.</param>
    /// <param name="spans">Where the code index found methods. C# does not need them.</param>
    /// <remarks>C# is read with its parser. Any other language is read by its layout: what stands further in belongs to the line above it.</remarks>
    internal static IReadOnlyList<MethodFacts> Read(string path, string text, IReadOnlyList<SourceSpan> spans) =>
        Parses(path) ? CSharpMethods.Read(text) : PlainMethods.Read(path, text, spans);

    /// <summary>Code on one line, and not too much of it.</summary>
    /// <param name="code">The code.</param>
    internal static string OneLine(string code)
    {
        string line = string.Join(' ', code.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= Shown ? line : line[..Shown] + "…";
    }
}
