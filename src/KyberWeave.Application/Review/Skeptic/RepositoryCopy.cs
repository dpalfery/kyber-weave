using KyberWeave.Contracts.Repositories;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Copies a repository without its history and without what git ignores, for work that must not touch the original.</summary>
internal static class RepositoryCopy
{
    /// <summary>What every program that runs in a copy is told.</summary>
    internal static readonly IReadOnlyDictionary<string, string> Variables = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        // A build that installs git hooks or prompts for input does neither on a build server.
        ["CI"] = "true",
        ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1"
    };

    /// <summary>Copies the listed files. One that is a link, or that a linked folder holds, can lead out of the repository and is left out.</summary>
    /// <param name="disk">Reads and writes them.</param>
    /// <param name="root">The repository root.</param>
    /// <param name="files">The repository's files.</param>
    /// <param name="copy">The folder to copy them to.</param>
    internal static void Make(IWritableFileSystem disk, string root, IReadOnlyList<string> files, string copy)
    {
        Dictionary<string, bool> isLinked = new(StringComparer.Ordinal) { [string.Empty] = false };
        foreach (string path in files)
        {
            if (Path.IsPathRooted(path) || path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Contains("..", StringComparer.Ordinal))
                throw new ArgumentException($"'{path}' is not a path inside the repository.", nameof(files));
            if (IsLinked(path))
                continue;

            string target = Path.Combine(copy, path);
            disk.CreateDirectory(Path.GetDirectoryName(target)!);
            disk.WriteAllBytes(target, disk.ReadAllBytes(Path.Combine(root, path)));
        }

        bool IsLinked(string path)
        {
            if (!isLinked.TryGetValue(path, out bool known))
                isLinked[path] = known = IsLinked(Path.GetDirectoryName(path) ?? string.Empty) || disk.GetLinkTarget(Path.Combine(root, path)) is not null;
            return known;
        }
    }
}
