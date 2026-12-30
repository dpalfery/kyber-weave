using KyberWeave.Domain.Files;

namespace KyberWeave.Contracts.Repositories;

/// <summary>Lists the seat output files a review council wrote into one folder.</summary>
public interface ISeatFolder
{
    /// <summary>Whether <paramref name="folder"/> exists as a directory.</summary>
    /// <param name="folder">The seat folder.</param>
    bool Exists(string folder);

    /// <summary>The <c>*.md</c> entries directly inside <paramref name="folder"/>, in no particular order.</summary>
    /// <remarks>An inaccessible folder is not read as an empty one: the listing throws the file-system exception instead.</remarks>
    /// <param name="folder">The seat folder.</param>
    IReadOnlyList<SeatFolderEntry> ListMarkdown(string folder);
}
