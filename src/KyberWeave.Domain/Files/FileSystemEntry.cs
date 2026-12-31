namespace KyberWeave.Domain.Files;

/// <summary>One immediate child of a directory, as a listing sees it.</summary>
/// <param name="Path">The entry's absolute path.</param>
/// <param name="IsDirectory">Whether the entry names a directory rather than a file.</param>
/// <param name="IsLink">Whether the entry is a symbolic link or another reparse point, which the listing does not follow.</param>
public readonly record struct FileSystemEntry(string Path, bool IsDirectory, bool IsLink);
