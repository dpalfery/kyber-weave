using System.Text.Json;
using System.Text.RegularExpressions;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Arbiter.Facts;
using KyberWeave.Core.Configuration;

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

    private static readonly char[] GlobCharacters = ['*', '?', '[', '{'];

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
                if (normalized.Contains(dir, StringComparison.Ordinal))
                {
                    return Deny(toolName, command, dir);
                }
            }

            return ReadGuardResult.Allow;
        }

        if (string.Equals(toolName, "Glob", StringComparison.Ordinal)
            && HookEventFields.GetString(toolInput, "path") is null)
        {
            // A bare pattern with no path is checked against its literal prefix alone.
            string? pattern = HookEventFields.GetString(toolInput, "pattern");
            if (string.IsNullOrEmpty(pattern))
            {
                return ReadGuardResult.Allow;
            }

            string literal = LiteralPrefix(pattern);
            if (literal.Length == 0)
            {
                return ReadGuardResult.Allow;
            }

            foreach (string dir in protectedDirs)
            {
                if (IsInside(literal, dir) || PatternReaches(pattern, repoRoot, repositoryRoots, dir))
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

        string? relative = ToRepoRelative(value, repoRoot, repositoryRoots);
        if (relative is null)
        {
            return ReadGuardResult.Allow;
        }

        foreach (string dir in protectedDirs)
        {
            // Both directions, as the bare-pattern Glob branch already does. A search or a
            // glob rooted at "." or "docs" sweeps the planning directories on the way down,
            // so only checking "is the path inside a protected directory" let the whole
            // corpus be searched through a single ancestor.
            if (IsInside(relative, dir) || IsInside(dir, relative))
            {
                return Deny(toolName, value, dir);
            }
        }

        return ReadGuardResult.Allow;
    }

    /// <summary>
    /// Whether a search call sweeps <paramref name="dir"/> on the way down from a folder above it. For a harness whose
    /// tool names are not documented: a call is a search when it carries a <c>pattern</c> or a <c>query</c>, and only the
    /// fields that say where it looks count, so a searched word that happens to be a folder name is left alone.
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

        List<string> roots = SearchRoots(toolInput);
        foreach (string root in roots)
        {
            if (root.IndexOfAny(GlobCharacters) >= 0
                ? PatternReaches(root, repoRoot, repositoryRoots, dir)
                : ToRepoRelative(root, repoRoot, repositoryRoots) is { } relative && IsInside(dir, relative))
            {
                return true;
            }
        }

        string? pattern = HookEventFields.GetString(toolInput, "includePattern");
        if (pattern is null && roots.Count == 0)
        {
            pattern = toolName.ToUpperInvariant() switch
            {
                "GLOB" => HookEventFields.GetString(toolInput, "pattern"),
                "FILE_SEARCH" => HookEventFields.GetString(toolInput, "query"),
                _ => null,
            };
        }

        return pattern is not null && PatternReaches(pattern, repoRoot, repositoryRoots, dir);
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
    /// Whether a glob pattern can match something in <paramref name="dir"/> from above it: its literal start is a parent
    /// of the directory, or stops part way through the directory's own name (<c>docs/pl*</c>). A pattern with no
    /// literal start is left alone.
    /// </summary>
    private static bool PatternReaches(
        string pattern,
        string repoRoot,
        IReadOnlyList<string>? repositoryRoots,
        string dir)
    {
        int glob = pattern.IndexOfAny(GlobCharacters);
        string literal = glob < 0 ? pattern : pattern[..glob];
        string? start = ToRepoRelative(literal, repoRoot, repositoryRoots);
        if (string.IsNullOrEmpty(start))
        {
            return false;
        }

        bool stopsInsideAName = glob > 0 && literal[^1] is not ('/' or '\\');
        return IsInside(dir, start) || (stopsInsideAName && dir.StartsWith(start, StringComparison.Ordinal));
    }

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
            $"resolves inside protected planning directory '{dir}' (Req 25.2, Req 25.4).");

    private static string LiteralPrefix(string pattern)
    {
        int glob = pattern.IndexOfAny(GlobCharacters);
        string literal = (glob < 0 ? pattern : pattern.Substring(0, glob)).TrimEnd('/');
        return NormalizeLexically(literal) ?? string.Empty;
    }

    /// <summary>
    /// The path relative to the first root that contains it, <c>.</c> and <c>..</c> resolved lexically, or null when it
    /// lies outside every root. A relative path is taken as repository relative.
    /// </summary>
    internal static string? ToRepoRelative(string value, string repoRoot, IReadOnlyList<string>? repositoryRoots)
    {
        string forward = value.Replace('\\', '/');
        if (!Path.IsPathFullyQualified(forward))
        {
            return NormalizeLexically(forward);
        }

        foreach (string root in Roots(repoRoot, repositoryRoots))
        {
            string relative = Path.GetRelativePath(root, forward).Replace('\\', '/');
            if (!relative.StartsWith("..", StringComparison.Ordinal))
            {
                return NormalizeLexically(relative);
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

            // A token that climbs above the working directory has no lexical form to
            // match on, so it keeps its text and is left to the substring check.
            tokens.Add(NormalizeLexically(forward) ?? forward);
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

    private static bool IsInside(string path, string dir) =>
        string.Equals(path, dir, StringComparison.Ordinal)
        // The repository root normalises to an empty path and contains every protected
        // directory, so it has to read as a parent of them all.
        || dir.Length == 0
        || path.StartsWith(dir + "/", StringComparison.Ordinal);
}

/// <summary>One Read guard verdict.</summary>
/// <param name="Allowed">True when the call names no protected path.</param>
/// <param name="Reason">The Req 25 denial reason, when denied.</param>
public sealed record ReadGuardResult(bool Allowed, string? Reason)
{
    /// <summary>The allow verdict.</summary>
    public static ReadGuardResult Allow { get; } = new(true, null);
}
