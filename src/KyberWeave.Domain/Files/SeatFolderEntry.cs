namespace KyberWeave.Domain.Files;

/// <summary>One entry of a review seat folder.</summary>
/// <param name="Name">The entry's file name.</param>
/// <param name="FullPath">The entry's full path.</param>
/// <param name="IsFile">Whether the entry is a regular file rather than a directory.</param>
public readonly record struct SeatFolderEntry(string Name, string FullPath, bool IsFile);
