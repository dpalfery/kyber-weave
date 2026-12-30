namespace KyberWeave.Domain.Files;

/// <summary>One entry of a directory listing.</summary>
/// <param name="Path">The absolute path.</param>
/// <param name="IsDirectory">Whether the entry is a directory.</param>
/// <param name="IsLink">Whether the entry is a symbolic link or other reparse point.</param>
public readonly record struct RepositoryEntry(string Path, bool IsDirectory, bool IsLink);
