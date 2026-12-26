using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Arbiter.Facts;
using KyberWeave.Core.Configuration;
using KyberWeave.Domain.FileSystem;

namespace KyberWeave.Arbiter.Hooks;

/// <summary>
/// The Req 25 enforcement point (design section 12): the planning-path Read guard and
/// the implementation-specialist test behind header stripping.
/// </summary>
/// <remarks>
/// A guarded caller is an agent in a <c>worker</c> or <c>publishing-worker</c> capability
/// profile — the same set the Squad wiring guards. docs-dev carries the
/// <c>documentation</c> profile, so Req 25.3 (docs-dev keeps unguarded document access)
/// holds structurally: there is deliberately no name-based carve-out. Shell commands
/// match by substring, which is best effort because indirection escapes it (R24).
/// </remarks>
public static partial class ReadGuard
{
    private static readonly IReadOnlySet<string> GuardedProfiles = new HashSet<string>(StringComparer.Ordinal)
    {
        "worker",
        "publishing-worker",
    };

    private const int MaxAlternatives = 256;

    private static readonly char[] GlobCharacters = ['*', '?', '['];

    /// <summary>How two paths compare on this host: Windows ignores case.</summary>
    internal static StringComparison PathComparison =>
        ReferenceEquals(DocsRootPath.PathComparer, StringComparer.OrdinalIgnoreCase)
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

    /// <summary>Whether <paramref name="name"/> is an implementation specialist subject to the guard.</summary>
    public static bool IsImplementationSpecialist(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        ArbiterSquadCatalog catalog = ArbiterSquadCatalog.LoadEmbedded();
        return catalog.Agents.TryGetValue(name, out ArbiterSquadAgent? agent)
            && GuardedProfiles.Contains(agent.CapabilityProfile);
    }

    /// <summary>
    /// The protected directories: the folders of the plan, specification and todo index
    /// properties resolved against <paramref name="config"/>. Mirrors the
    /// <c>config.planning-dirs</c> fact so the guard and the rules cannot drift apart.
    /// Empty entries protect nothing.
    /// </summary>
    public static IReadOnlyList<string> ProtectedDirectories(KyberWeaveConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        IReadOnlyList<ConfigRegEntry> entries = config.ConfigReg.Resolve(config.Ontology);
        string? Find(string name)
        {
            foreach (ConfigRegEntry entry in entries)
            {
                if (string.Equals(entry.Name, name, StringComparison.Ordinal))
                {
                    return entry.Path;
                }
            }

            return null;
        }

        List<string> dirs = [];
        foreach (string? path in new[]
                 {
                     Find(ConfigRegConfig.PlanIndexProperty),
                     Find(ConfigRegConfig.SpecificationIndexProperty),
                     Find(ConfigRegConfig.TodoIndexProperty),
                 })
        {
            string directory = TriggerFactBuilder.DirectoryOf(path);
            if (directory.Length > 0 && !dirs.Contains(directory, StringComparer.Ordinal))
            {
                dirs.Add(directory);
            }
        }

        return dirs;
    }

    /// <summary>
    /// Checks one read tool call (<c>Read</c>, <c>Grep</c>, <c>Glob</c>, <c>Bash</c>, <c>PowerShell</c>)
    /// against <paramref name="protectedDirs"/>. Path-valued inputs resolve after
    /// normalisation relative to <paramref name="repoRoot"/>; shell commands match by
    /// substring. The reason names Req 25.
    /// </summary>
    /// <param name="toolName">The read tool's name.</param>
    /// <param name="toolInput">The call's arguments.</param>
    /// <param name="repoRoot">The root a relative path resolves against, and that an absolute path is judged from.</param>
    /// <param name="protectedDirs">The planning directories the guard protects, repository-relative.</param>
    /// <param name="repositoryRoots">
    /// The repository's other worktrees, when the run context resolved them. An absolute path inside one of them is
    /// judged by its path there, so a worker's read of the run's plan cannot escape the guard by naming the worktree.
    /// A path outside every root is left alone: the guard protects planning paths, it does not sandbox reads.
    /// </param>
    public static ReadGuardResult Check(
        string toolName,
        JsonElement toolInput,
        string repoRoot,
        IReadOnlyList<string> protectedDirs,
        IReadOnlyList<string>? repositoryRoots = null)
    {
        ArgumentNullException.ThrowIfNull(toolName);
        ArgumentNullException.ThrowIfNull(repoRoot);
        ArgumentNullException.ThrowIfNull(protectedDirs);

        if (protectedDirs.Count == 0 || toolInput.ValueKind != JsonValueKind.Object)
        {
            return ReadGuardResult.Allow;
        }

        if (string.Equals(toolName, "Bash", StringComparison.Ordinal)
            || string.Equals(toolName, "PowerShell", StringComparison.Ordinal))
        {
            string? command = HookEventFields.GetString(toolInput, "command");
            if (string.IsNullOrEmpty(command))
            {
                return ReadGuardResult.Allow;
            }

            // The one command that hands a worker its own task's packet reads the plan itself, so the worker
            // never has to; it may name the plan, and it may not chain anything else behind it.
            if (PacketCommandRegex().IsMatch(command))
            {
                return ReadGuardResult.Allow;
            }

            string normalized = NormalizeCommand(command);
            foreach (string dir in protectedDirs)
            {
                if (normalized.Contains(dir, PathComparison))
                {
                    return Deny(toolName, command, dir);
                }
            }

            return ReadGuardResult.Allow;
        }

        if (string.Equals(toolName, "Glob", StringComparison.Ordinal)
            && HookEventFields.GetString(toolInput, "path") is null)
        {
            string? pattern = HookEventFields.GetString(toolInput, "pattern");
            if (string.IsNullOrEmpty(pattern))
            {
                return ReadGuardResult.Allow;
            }

            foreach (string dir in protectedDirs)
            {
                if (Reaches(pattern, isPattern: true, repoRoot, repositoryRoots, dir))
                {
                    return Deny(toolName, pattern, dir);
                }
            }

            return ReadGuardResult.Allow;
        }

        string? value = toolName switch
        {
            "Read" => HookEventFields.GetString(toolInput, "file_path"),
            "Grep" => HookEventFields.GetString(toolInput, "path"),
            "Glob" => HookEventFields.GetString(toolInput, "path"),
            _ => null,
        };

        if (string.IsNullOrEmpty(value))
        {
            return ReadGuardResult.Allow;
        }

        foreach (string dir in protectedDirs)
        {
            // Both directions, as the bare-pattern Glob branch does. A search or a
            // glob rooted at "." or "docs" sweeps the planning directories on the way down,
            // so only checking "is the path inside a protected directory" let the whole
            // corpus be searched through a single ancestor.
            if (Reaches(value, isPattern: false, repoRoot, repositoryRoots, dir))
            {
                return Deny(toolName, value, dir);
            }
        }

        return ReadGuardResult.Allow;
    }

    /// <summary>
    /// Whether a search call sweeps <paramref name="dir"/> on the way down from a folder above it. For a harness whose
    /// tool names are not documented: a call is a search when it carries a <c>pattern</c> or a <c>query</c>, and only the
    /// fields that say where it looks count, so a searched word that happens to be a folder name is left alone. A search
    /// that names no folder is left alone too, as <see cref="Check"/> leaves it: denying it would deny ordinary searches.
    /// </summary>
    internal static bool SearchCovers(
        string toolName,
        JsonElement toolInput,
        string repoRoot,
        IReadOnlyList<string>? repositoryRoots,
        string dir)
    {
        if (toolInput.ValueKind != JsonValueKind.Object
            || (HookEventFields.GetString(toolInput, "pattern") is null
                && HookEventFields.GetString(toolInput, "query") is null))
        {
            return false;
        }

        // A named folder decides alone: a file filter beside it only narrows the search.
        List<string> roots = SearchRoots(toolInput);
        if (roots.Count > 0)
        {
            return roots.Any(root => Reaches(root, isPattern: true, repoRoot, repositoryRoots, dir));
        }

        string? pattern = HookEventFields.GetString(toolInput, "includePattern")
            ?? HookEventFields.GetString(toolInput, "glob")
            ?? toolName.ToUpperInvariant() switch
            {
                "GLOB" => HookEventFields.GetString(toolInput, "pattern"),
                "FILE_SEARCH" => HookEventFields.GetString(toolInput, "query"),
                _ => null,
            };

        return !string.IsNullOrEmpty(pattern) && Reaches(pattern, isPattern: true, repoRoot, repositoryRoots, dir);
    }

    private static List<string> SearchRoots(JsonElement toolInput)
    {
        List<string> roots = [];
        foreach (string name in new[] { "path", "paths" })
        {
            if (!toolInput.TryGetProperty(name, out JsonElement value))
            {
                continue;
            }

            if (value.ValueKind == JsonValueKind.Array)
            {
                roots.AddRange(value.EnumerateArray()
                    .Where(item => item.ValueKind == JsonValueKind.String)
                    .Select(item => item.GetString()!));
            }
            else if (value.ValueKind == JsonValueKind.String)
            {
                roots.Add(value.GetString()!);
            }
        }

        roots.RemoveAll(string.IsNullOrEmpty);
        return roots;
    }

    /// <summary>
    /// Whether a path or glob pattern names <paramref name="dir"/>, something in it, or a folder above it, compared folder
    /// by folder in every root. A pattern that starts with <c>**</c> at a root (<c>**/*.cs</c>) is left alone, because
    /// denying it would deny ordinary searches.
    /// </summary>
    private static bool Reaches(
        string value,
        bool isPattern,
        string repoRoot,
        IReadOnlyList<string>? repositoryRoots,
        string dir)
    {
        string forward = value.Replace('\\', '/');
        List<string>? spellings = isPattern ? Alternatives(forward) : [forward];
        if (spellings is null)
        {
            return true;
        }

        List<string[]> roots = [.. Roots(repoRoot, repositoryRoots).Select(root => Segments(root.Replace('\\', '/')))];
        return spellings.Any(spelling => SpellingReaches(spelling, isPattern, repoRoot, roots, dir));
    }

    private static bool SpellingReaches(
        string spelling,
        bool isPattern,
        string repoRoot,
        List<string[]> roots,
        string dir)
    {
        string start = repoRoot.Replace('\\', '/');
        string[] parts = Segments(NormalizeRooted(Rooted(spelling, start), TopOf(start).Length > 0));
        if (isPattern && roots.Any(root => parts.Length > root.Length
            && parts.AsSpan(0, root.Length).SequenceEqual(root, DocsRootPath.PathComparer)
            && string.Equals(parts[root.Length], "**", StringComparison.Ordinal)))
        {
            return false;
        }

        return roots.Any(root => Meets(parts, isPattern, [.. root, .. Segments(dir)]));
    }

    /// <summary>
    /// The patterns that <c>{a,b}</c> alternatives stand for, or null when there are more than
    /// <see cref="MaxAlternatives"/>. A brace with no partner is kept as text.
    /// </summary>
    private static List<string>? Alternatives(string pattern)
    {
        List<string> done = [];
        Stack<string> pending = new([pattern]);
        while (pending.TryPop(out string? next))
        {
            List<int> cuts = InnermostAlternatives(next);
            if (cuts.Count == 0)
            {
                done.Add(next);
            }

            for (int index = 1; index < cuts.Count; index++)
            {
                pending.Push(next[..cuts[0]] + next[(cuts[index - 1] + 1)..cuts[index]] + next[(cuts[^1] + 1)..]);
            }

            if (done.Count + pending.Count > MaxAlternatives)
            {
                return null;
            }
        }

        return done;
    }

    /// <summary>
    /// Where the first innermost <c>{a,b}</c> opens, separates and closes, or nothing when there is none. A brace or comma
    /// in a character set is one of the set's characters.
    /// </summary>
    private static List<int> InnermostAlternatives(string pattern)
    {
        List<int> cuts = [];
        for (int index = 0; index < pattern.Length; index++)
        {
            switch (pattern[index])
            {
                case '[':
                    index = Math.Max(index, SetEnd(pattern, index));
                    break;
                case '{':
                    cuts = [index];
                    break;
                case ',' when cuts.Count > 0:
                    cuts.Add(index);
                    break;
                case '}' when cuts.Count > 0:
                    cuts.Add(index);
                    return cuts;
                default:
                    break;
            }
        }

        return [];
    }

    /// <summary>
    /// Where the character set opened at <paramref name="open"/> closes, or -1 when it does not close within its folder
    /// name. A <c>]</c> that comes first, after any negation, is one of the set's characters.
    /// </summary>
    private static int SetEnd(string pattern, int open)
    {
        int first = open + 1;
        if (first < pattern.Length && pattern[first] is '!' or '^')
        {
            first++;
        }

        for (int index = first + 1; index < pattern.Length && pattern[index] != '/'; index++)
        {
            if (pattern[index] == ']')
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>
    /// Whether <paramref name="parts"/> matches every folder of <paramref name="target"/>, reaches <c>**</c> first, or
    /// stops at a folder above it that it names without a wildcard.
    /// </summary>
    private static bool Meets(string[] parts, bool isPattern, string[] target)
    {
        for (int index = 0; index < target.Length; index++)
        {
            if (index == parts.Length)
            {
                return !isPattern || parts.All(part => part.IndexOfAny(GlobCharacters) < 0);
            }

            string part = parts[index];
            if (isPattern && string.Equals(part, "**", StringComparison.Ordinal))
            {
                return true;
            }

            if (!DocsRootPath.PathComparer.Equals(part, target[index])
                && !(isPattern && part.IndexOfAny(GlobCharacters) >= 0 && NameMatches(part, target[index])))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Whether a folder name matches one pattern segment: <c>*</c>, <c>?</c> and <c>[a-z]</c> or <c>[!a-z]</c>.</summary>
    private static bool NameMatches(string pattern, string name)
    {
        StringBuilder expression = new(@"\A");
        for (int index = 0; index < pattern.Length; index++)
        {
            int close = pattern[index] == '[' ? SetEnd(pattern, index) : -1;
            if (close > 0)
            {
                string set = pattern[(index + 1)..close];
                bool negated = set[0] is '!' or '^';
                _ = expression.Append(negated ? "[^" : "[")
                    .Append((negated ? set[1..] : set)
                        .Replace("[", @"\[", StringComparison.Ordinal)
                        .Replace("]", @"\]", StringComparison.Ordinal))
                    .Append(']');
                index = close;
                continue;
            }

            _ = expression.Append(pattern[index] switch
            {
                '*' => ".*",
                '?' => ".",
                char other => Regex.Escape(other.ToString()),
            });
        }

        RegexOptions options = RegexOptions.CultureInvariant | RegexOptions.NonBacktracking
            | (PathComparison == StringComparison.OrdinalIgnoreCase ? RegexOptions.IgnoreCase : RegexOptions.None);
        try
        {
            return Regex.IsMatch(name, expression.Append(@"\z").ToString(), options);
        }
        catch (ArgumentException)
        {
            // A set no search tool accepts either, such as [z-a]: the guard cannot rule the folder out.
            return true;
        }
    }

    /// <summary>
    /// The path from the top, for a repository on a drive as Windows reads it: <c>C:docs</c> starts at the repository when
    /// that is its drive, and <c>/docs</c> starts at the top of the repository's drive or network share.
    /// </summary>
    private static string Rooted(string path, string repoRoot)
    {
        if (HasDrive(path) || IsShare(path))
        {
            return path;
        }

        if (path.StartsWith('/'))
        {
            return TopOf(repoRoot) + path;
        }

        bool onRepositoryDrive = HasDrive(repoRoot) && path.StartsWith(repoRoot[..2], StringComparison.OrdinalIgnoreCase);
        return $"{repoRoot}/{(onRepositoryDrive ? path[2..] : path)}";
    }

    /// <summary>The drive (<c>C:</c>) or network share (<c>//server/share</c>) an absolute path is on, or nothing.</summary>
    private static string TopOf(string path) =>
        HasDrive(path) ? path[..2] : IsShare(path) ? "//" + string.Join('/', Segments(path).Take(2)) : string.Empty;

    /// <summary>Whether the path starts at a network share: exactly two slashes, then a server name.</summary>
    private static bool IsShare(string path) =>
        path.Length > 2 && path.StartsWith("//", StringComparison.Ordinal) && path[2] != '/';

    private static bool HasDrive(string path) =>
        path.Length > 2 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '/';

    /// <summary>
    /// Resolves <c>.</c> and <c>..</c> in an absolute path; as in a file system, <c>..</c> at the top stays there. The top
    /// is the drive where the path has one, and the network share when <paramref name="onWindows"/>: two leading slashes name
    /// a share only there, which the caller tells from the repository being on a drive or a share.
    /// </summary>
    private static string NormalizeRooted(string path, bool onWindows)
    {
        int top = HasDrive(path) ? 1 : onWindows && IsShare(path) ? 2 : 0;
        List<string> parts = [];
        foreach (string segment in Segments(path))
        {
            if (string.Equals(segment, "..", StringComparison.Ordinal))
            {
                if (parts.Count > top)
                {
                    parts.RemoveAt(parts.Count - 1);
                }
            }
            else if (!string.Equals(segment, ".", StringComparison.Ordinal))
            {
                parts.Add(segment);
            }
        }

        return string.Join('/', parts);
    }

    private static string[] Segments(string path) =>
        path.Split('/', StringSplitOptions.RemoveEmptyEntries);

    // `kyber-weave docs packet <task> [--agent <name>] [--plan <plan>] [--prior-results <file>]` and nothing else: one
    // line (horizontal whitespace only, anchored at both ends of the whole text), no separator, newline, redirect,
    // substitution or second command, and no such character in the path before the program name, so the exemption
    // cannot carry a read of a plan.
    [GeneratedRegex(@"\A[ \t]*(?:[^\s;&|<>`$()\\]*/)?kyber-weave[ \t]+docs[ \t]+packet(?:[ \t]+[^\s;&|<>`$()\\]+)*[ \t]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex PacketCommandRegex();

    private static ReadGuardResult Deny(string toolName, string value, string dir) =>
        new(
            false,
            $"Kyber-Weave Arbiter Read guard denied this {toolName} call: '{value}' " +
            $"reaches protected planning directory '{dir}' (Req 25.2, Req 25.4).");

    /// <summary>
    /// The path relative to the first root that contains it, <c>.</c> and <c>..</c> resolved lexically, or null when it
    /// lies outside every root. A relative path starts at the repository root, and may climb out of it and back in.
    /// </summary>
    internal static string? ToRepoRelative(string value, string repoRoot, IReadOnlyList<string>? repositoryRoots)
    {
        string start = repoRoot.Replace('\\', '/');
        string[] parts = Segments(NormalizeRooted(Rooted(value.Replace('\\', '/'), start), TopOf(start).Length > 0));
        foreach (string root in Roots(repoRoot, repositoryRoots))
        {
            string[] top = Segments(root.Replace('\\', '/'));
            if (parts.Length >= top.Length && parts.AsSpan(0, top.Length).SequenceEqual(top, DocsRootPath.PathComparer))
            {
                return string.Join('/', parts[top.Length..]);
            }
        }

        return null;
    }

    /// <summary>The root first, then each other worktree, each once.</summary>
    private static IEnumerable<string> Roots(string repoRoot, IReadOnlyList<string>? repositoryRoots)
    {
        yield return repoRoot;
        if (repositoryRoots is null)
        {
            yield break;
        }

        foreach (string root in repositoryRoots)
        {
            if (!string.Equals(root, repoRoot, StringComparison.Ordinal))
            {
                yield return root;
            }
        }
    }

    /// <summary>
    /// Collapses each whitespace-separated token of a shell command lexically before the
    /// substring match, so one protected directory has one spelling to match.
    /// </summary>
    /// <remarks>
    /// Matching raw text alone let the same path through as <c>docs//plans</c>,
    /// <c>docs/./plans</c> or <c>docs/specs/../plans</c>, because none of those contains
    /// the protected directory literally. Normalising first is still best effort in the
    /// sense of R24: a command that reaches the path indirectly, through a variable, a
    /// substitution or a constructed string, is not matched here, and no amount of
    /// text normalisation would catch it. Normalising narrows the obvious spellings; it
    /// does not make the check sound.
    /// </remarks>
    private static string NormalizeCommand(string command)
    {
        List<string> tokens = [];
        foreach (string token in command.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            string forward = token.Replace('\\', '/');

            // A token that climbs above the working directory may come back down into it, so it is matched both
            // as written and with the climb taken out.
            tokens.Add(NormalizeLexically(forward) ?? $"{forward} {NormalizeRooted(forward, onWindows: false)}");
        }

        return string.Join(' ', tokens);
    }

    private static string? NormalizeLexically(string path)
    {
        List<string> parts = [];
        foreach (string segment in path.Split('/'))
        {
            if (segment.Length == 0 || string.Equals(segment, ".", StringComparison.Ordinal))
            {
                continue;
            }

            if (string.Equals(segment, "..", StringComparison.Ordinal))
            {
                if (parts.Count == 0)
                {
                    return null;
                }

                parts.RemoveAt(parts.Count - 1);
                continue;
            }

            parts.Add(segment);
        }

        return string.Join("/", parts);
    }
}

/// <summary>One Read guard verdict.</summary>
/// <param name="Allowed">True when the call names no protected path.</param>
/// <param name="Reason">The Req 25 denial reason, when denied.</param>
public sealed record ReadGuardResult(bool Allowed, string? Reason)
{
    /// <summary>The allow verdict.</summary>
    public static ReadGuardResult Allow { get; } = new(true, null);
}
