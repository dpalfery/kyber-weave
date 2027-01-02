namespace KyberWeave.Domain.Review.Rules;

/// <summary>The change under review: everything between the commit it starts from and the files on disk.</summary>
/// <param name="BaseCommit">The commit the change starts from.</param>
/// <param name="Files">The changed files, files that git does not track yet included.</param>
public sealed record ReviewedChange(string BaseCommit, IReadOnlyList<ReviewChangedFile> Files);

/// <summary>One changed file.</summary>
/// <param name="Path">The repository-relative path, or the old one when the file is deleted.</param>
/// <param name="OldPath">Where the file was before, when the change moved it; otherwise null.</param>
/// <param name="Kind">What happened to it.</param>
/// <param name="Hunks">The changed places; none when the file is binary, or only its name or mode changed.</param>
public sealed record ReviewChangedFile(string Path, string? OldPath, ReviewChangeKind Kind, IReadOnlyList<ReviewChangeHunk> Hunks)
{
    /// <summary>The lines the change adds.</summary>
    public IEnumerable<int> AddedLines => Hunks.SelectMany(hunk => Enumerable.Range(hunk.NewStart, hunk.Added.Count));
}

/// <summary>What happened to a changed file.</summary>
public enum ReviewChangeKind
{
    /// <summary>It was there before, in the same place.</summary>
    Modified,

    /// <summary>It is new.</summary>
    Added,

    /// <summary>It moved, with or without other changes.</summary>
    Moved,

    /// <summary>It is gone.</summary>
    Deleted
}

/// <summary>One changed place, without the lines around it.</summary>
/// <param name="OldStart">The line before the change where the removed lines start.</param>
/// <param name="NewStart">The line after the change where the added lines start, or the line the removed ones stood after.</param>
/// <param name="Removed">The removed lines.</param>
/// <param name="Added">The added lines.</param>
public sealed record ReviewChangeHunk(int OldStart, int NewStart, IReadOnlyList<string> Removed, IReadOnlyList<string> Added);
