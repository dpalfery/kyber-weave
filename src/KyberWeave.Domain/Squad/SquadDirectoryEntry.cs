namespace KyberWeave.Domain.Squad;

/// <summary>A directory found under another directory.</summary>
/// <param name="Name">The directory's name.</param>
/// <param name="FullPath">The directory's full path.</param>
public sealed record SquadDirectoryEntry(string Name, string FullPath);
