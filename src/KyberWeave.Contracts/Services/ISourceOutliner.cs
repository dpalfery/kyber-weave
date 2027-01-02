using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Contracts.Services;

/// <summary>Reads what one kind of source file declares and uses, by parsing it. It never builds, loads or runs the code.</summary>
public interface ISourceOutliner
{
    /// <summary>Whether this outliner reads the file, judged by its name.</summary>
    /// <param name="path">The repository-relative path.</param>
    bool Reads(string path);

    /// <summary>Parses the text of one file.</summary>
    /// <param name="text">The text of the file.</param>
    /// <exception cref="InvalidDataException">The text cannot be read as this kind of file.</exception>
    SourceOutline Outline(string text);

    /// <summary>Lists the methods of one file with their bodies; none for a file that holds no code.</summary>
    /// <param name="text">The text of the file.</param>
    IReadOnlyList<SourceMethod> Methods(string text);
}
