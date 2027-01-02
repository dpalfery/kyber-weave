using System.Collections.ObjectModel;
using System.Globalization;
using KyberWeave.Core.Review;
using KyberWeave.Core.Review.Catalogue;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace KyberWeave.Core.Configuration;

/// <summary>Merges and validates the <c>review:</c> host configuration section.</summary>
/// <remarks>The questions about the file system that a gate's <c>working-directory</c> raises are answered by the caller, through <see cref="ReviewWorkingDirectoryFacts"/>.</remarks>
public static class ReviewConfigParser
{
    /// <summary>
    /// The only argv tokens the runner expands. Anything else in braces is refused here, because a
    /// misspelt token would otherwise reach the runner as a literal argument and fail far from the
    /// line that caused it.
    /// </summary>
    private static readonly string[] KnownTokens = ["changed", "task", "tests"];

    /// <summary>Keys the typed reader maps on a <c>review.gates</c> entry. Any other key is ignored and reported.</summary>
    private static readonly string[] CouncilGateKeys =
    [
        "id", "run", "blocking", "timeout-seconds", "include", "os", "working-directory", "fail-on-output",
        "applies-when", "full-suite", "requires-paths", "concurrent"
    ];

    /// <summary>Keys the typed reader maps on a <c>review.task-gates</c> entry. Any other key is ignored and reported.</summary>
    private static readonly string[] TaskGateKeys =
        ["id", "include", "os", "run", "fix", "blocking", "timeout", "working-directory", "fail-on-output"];

    /// <summary>Keys the typed reader maps on <c>review.policy</c>. Any other key is ignored and reported.</summary>
    private static readonly string[] PolicyKeys =
        ["fix-level", "major-count-blocks", "min-confidence", "minor-findings", "strictness", "suppressions"];

    /// <summary>Keys the typed reader maps on <c>review.council</c>. Any other key is ignored and reported.</summary>
    private static readonly string[] CouncilKeys = ["enabled"];

    /// <summary>Keys the typed reader maps on <c>review.skeptic</c>. Any other key is ignored and reported.</summary>
    private static readonly string[] SkepticKeys =
    [
        "minimum-severity", "require-test-proof", "test-command", "coverage", "deliberate-mistakes", "mistake-test-projects", "max-cost-usd",
        "rule-sources", "tools"
    ];

    /// <summary>Keys the typed reader maps on one of the <c>review.skeptic.tools</c>. Any other key is ignored and reported.</summary>
    private static readonly string[] ToolKeys = ["id", "run", "include", "findings", "exit-codes", "timeout-seconds"];

    /// <summary>Merges the parsed <c>review:</c> section over the defaults.</summary>
    /// <param name="defaults">The configuration a host gets when a key is absent.</param>
    /// <param name="section">The parsed section, or null when the host declares none.</param>
    /// <param name="repositoryRoot">
    /// The directory a <c>working-directory</c> is resolved against. Null when the configuration was not read
    /// from a repository; a gate that sets <c>working-directory</c> is then refused, because it cannot be checked.
    /// </param>
    /// <param name="warnings">Non-fatal findings from <see cref="UnknownKeyWarnings"/>.</param>
    /// <param name="facts">What the file system says about a gate's <c>working-directory</c>; needed only when a gate sets one and <paramref name="repositoryRoot"/> is not null.</param>
    internal static ReviewConfig Merge(
        ReviewConfig defaults,
        ReviewYamlSection? section,
        string? repositoryRoot = null,
        IReadOnlyList<string>? warnings = null,
        ReviewWorkingDirectoryFacts? facts = null)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        if (section is null)
            return defaults;

        return new ReviewConfig
        {
            Gates = section.Gates is null ? defaults.Gates : ParseGates(section.Gates, repositoryRoot, facts),
            TaskGates = section.TaskGates is null
                ? defaults.TaskGates
                : ParseTaskGates(section.TaskGates, repositoryRoot, facts),
            TechnologyGates = section.TechnologyGates is null
                ? defaults.TechnologyGates
                : ParseTechnologyGates(section.TechnologyGates, repositoryRoot, facts),
            TestMap = section.TestMap is null ? defaults.TestMap : ParseTestMap(section.TestMap),
            Coverage = ParseCoverage(section.Coverage, defaults.Coverage),
            Duplicates = ParseDuplicates(section.Duplicates, defaults.Duplicates),
            MaxConcurrentWorkers =
                ParseMaxConcurrentWorkers(section.MaxConcurrentWorkers, defaults.MaxConcurrentWorkers),
            CouncilDeadlineSeconds =
                ParseCouncilDeadlineSeconds(section.CouncilDeadlineSeconds, defaults.CouncilDeadlineSeconds),
            Parallelism = ParseParallelism(section.Parallelism, defaults.Parallelism),
            Policy = ParsePolicy(section.Policy, defaults.Policy),
            Skeptic = ParseSkeptic(section.Skeptic, defaults.Skeptic),
            CouncilEnabled = section.Council?.Enabled ?? defaults.CouncilEnabled,
            Warnings = warnings ?? defaults.Warnings
        };
    }

    private static IReadOnlyList<ReviewGate> ParseGates(List<ReviewGateYaml> gates, string? repositoryRoot, ReviewWorkingDirectoryFacts? facts)
    {
        List<ReviewGate> parsed = new(gates.Count);
        HashSet<string> seen = new(StringComparer.Ordinal);

        foreach (ReviewGateYaml? gate in gates)
        {
            if (gate is null)
            {
                throw new YamlException(
                    "review.gates has an empty gate entry. Each entry is a mapping with " +
                    "an id and a run command.");
            }

            if (gate.Id is not { } id || !ConfigSlug.IsValid(id))
            {
                throw new YamlException(
                    $"review.gates id '{gate.Id}' is not a valid lookup name. Use lowercase " +
                    "alphanumerics separated by single hyphens.");
            }

            // A gate id is cited in findings, reports, and suppressions, so two gates
            // sharing one makes every downstream reference ambiguous.
            if (!seen.Add(id))
                throw new YamlException($"review.gates declares '{gate.Id}' more than once.");

            if (gate.Run is null || gate.Run.Count == 0)
            {
                throw new YamlException(
                    $"review.gates '{gate.Id}' has no run command. Declare it as a list: " +
                    "run: [dotnet, test, -c, Release].");
            }

            if (gate.Run.Exists(string.IsNullOrWhiteSpace))
                throw new YamlException($"review.gates '{gate.Id}' has an empty run argument.");

            int timeoutSeconds = gate.TimeoutSeconds ?? 900;
            if (timeoutSeconds <= 0)
            {
                throw new YamlException(
                    $"review.gates '{gate.Id}' timeout-seconds must be greater than zero.");
            }

            string gateWhere = $"review.gates '{gate.Id}'";
            IReadOnlyList<string> include = ParseInclude(gate.Include, gateWhere);
            string? os = ParseOs(gate.Os, gateWhere);
            string? workingDirectory = ParseWorkingDirectory(
                gate.WorkingDirectory, gateWhere, repositoryRoot, facts, [gate.Run]);

            parsed.Add(new ReviewGate(
                id,
                [.. gate.Run],
                gate.Blocking ?? true,
                timeoutSeconds,
                os,
                workingDirectory,
                ParseAppliesWhen(id, gate.AppliesWhen))
            {
                Include = include,
                FailOnOutput = gate.FailOnOutput ?? false,
                FullSuite = gate.FullSuite ?? false,
                RequiresPaths = ParseRequiresPaths(gate.RequiresPaths, gateWhere),
                Concurrent = gate.Concurrent ?? false
            });
        }

        return parsed;
    }

    private static ReviewGateAppliesWhen? ParseAppliesWhen(string id, ReviewAppliesWhenYaml? yaml)
    {
        if (yaml is null)
            return null;

        // An applies-when that matches nothing would skip its gate on every change, which
        // is a gate that never runs wearing the uniform of one that does.
        if (yaml.Paths is null || yaml.Paths.Count == 0)
        {
            throw new YamlException(
                $"review.gates '{id}' applies-when.paths must list at least one path pattern.");
        }

        if (yaml.Paths.Exists(string.IsNullOrWhiteSpace))
            throw new YamlException($"review.gates '{id}' applies-when.paths has an empty path pattern.");

        return new ReviewGateAppliesWhen([.. yaml.Paths]);
    }

    /// <summary>
    /// Validates <c>review.task-gates</c>. Every refusal is raised here, where the operator wrote the
    /// entry, because a gate that only fails when a developer agent runs it would surface in the middle
    /// of someone else's task.
    /// </summary>
    private static IReadOnlyDictionary<string, IReadOnlyList<ReviewTaskGate>> ParseTaskGates(
        Dictionary<string, List<ReviewTaskGateYaml>?> taskGates,
        string? repositoryRoot,
        ReviewWorkingDirectoryFacts? facts)
    {
        Dictionary<string, IReadOnlyList<ReviewTaskGate>> parsed = new(taskGates.Count, StringComparer.Ordinal);

        foreach (KeyValuePair<string, List<ReviewTaskGateYaml>?> entry in taskGates)
        {
            // The agent slug is looked up by name and reported under that name, so it has the same
            // lookup-name constraint as a gate id.
            if (!ConfigSlug.IsValid(entry.Key))
            {
                throw new YamlException(
                    $"review.task-gates agent '{entry.Key}' is not a valid lookup name. Use the agent's slug: " +
                    "lowercase alphanumerics separated by single hyphens, e.g. 'dev-medium'.");
            }

            if (entry.Value is null || entry.Value.Count == 0)
            {
                throw new YamlException(
                    $"review.task-gates '{entry.Key}' declares no gates. Give it at least one gate, " +
                    "or remove the agent.");
            }

            parsed[entry.Key] = ParseGateList($"review.task-gates '{entry.Key}'", entry.Value, repositoryRoot, facts);
        }

        return new ReadOnlyDictionary<string, IReadOnlyList<ReviewTaskGate>>(parsed);
    }

    /// <summary>
    /// Validates <c>review.technology-gates</c>, keyed by the one technology a task names. A gate is refused
    /// where the operator wrote it, for the same reason a task gate is.
    /// </summary>
    private static IReadOnlyDictionary<string, IReadOnlyList<ReviewTaskGate>> ParseTechnologyGates(
        Dictionary<string, List<ReviewTaskGateYaml>?> technologyGates,
        string? repositoryRoot,
        ReviewWorkingDirectoryFacts? facts)
    {
        Dictionary<string, IReadOnlyList<ReviewTaskGate>> parsed = new(technologyGates.Count, StringComparer.Ordinal);

        foreach (KeyValuePair<string, List<ReviewTaskGateYaml>?> entry in technologyGates)
        {
            if (!ConfigSlug.IsValid(entry.Key))
            {
                throw new YamlException(
                    $"review.technology-gates technology '{entry.Key}' is not a valid lookup name. Use the " +
                    "technology's name: lowercase alphanumerics separated by single hyphens, e.g. 'csharp' " +
                    "or 'sql-server'.");
            }

            if (entry.Value is null || entry.Value.Count == 0)
            {
                throw new YamlException(
                    $"review.technology-gates '{entry.Key}' declares no gates. Give it at least one gate, " +
                    "or remove the technology.");
            }

            parsed[entry.Key] = ParseGateList(
                $"review.technology-gates '{entry.Key}'", entry.Value, repositoryRoot, facts);
        }

        return new ReadOnlyDictionary<string, IReadOnlyList<ReviewTaskGate>>(parsed);
    }

    /// <summary>
    /// Validates <c>review.test-map</c>: a source glob to the fully qualified test classes that cover it.
    /// </summary>
    /// <remarks>
    /// Entries are checked where the operator wrote them, for the same reason the gates are: a value that is
    /// not a fully qualified class name reaches the runner as a filter that matches nothing, and a filter
    /// that matches nothing exits zero.
    /// </remarks>
    private static IReadOnlyDictionary<string, IReadOnlyList<string>> ParseTestMap(
        Dictionary<string, List<string>?> declared)
    {
        Dictionary<string, IReadOnlyList<string>> parsed = new(declared.Count, StringComparer.Ordinal);

        foreach (KeyValuePair<string, List<string>?> entry in declared)
        {
            if (string.IsNullOrWhiteSpace(entry.Key))
            {
                throw new YamlException(
                    "review.test-map has an empty path pattern. Name the source glob the classes cover, such as " +
                    "\"src/KyberWeave.Core/Review/**\".");
            }

            string pattern = entry.Key.Trim();

            if (entry.Value is null || entry.Value.Count == 0)
            {
                throw new YamlException(
                    $"review.test-map '{pattern}' declares no test classes. Name at least one, or remove the entry.");
            }

            List<string> classes = new(entry.Value.Count);
            foreach (string? name in entry.Value)
            {
                if (string.IsNullOrWhiteSpace(name))
                {
                    throw new YamlException(
                        $"review.test-map '{pattern}' has an empty class name. Name a fully qualified test class, " +
                        "such as 'KyberWeave.Tests.TaskGateSelectionTests'.");
                }

                string trimmed = name.Trim();
                if (!IsClassName(trimmed))
                {
                    throw new YamlException(
                        $"review.test-map '{pattern}' has '{name}', which is not a fully qualified class name. " +
                        "Give the class's namespace and name, such as 'KyberWeave.Tests.TaskGateSelectionTests'.");
                }

                classes.Add(trimmed);
            }

            if (!parsed.TryAdd(pattern, classes))
            {
                throw new YamlException(
                    $"review.test-map declares duplicate pattern '{pattern}'. Consolidate its test classes under one key.");
            }
        }

        return new ReadOnlyDictionary<string, IReadOnlyList<string>>(parsed);
    }

    /// <summary>Whether the value has the shape of a fully qualified type name: dot-separated identifiers.</summary>
    private static bool IsClassName(string name)
    {
        if (name.Length == 0 || !name.Contains('.', StringComparison.Ordinal))
            return false;

        foreach (string segment in name.Split('.'))
        {
            if (segment.Length == 0 || (!char.IsLetter(segment[0]) && segment[0] != '_'))
                return false;

            foreach (char character in segment)
            {
                if (!char.IsLetterOrDigit(character) && character != '_')
                    return false;
            }
        }

        return true;
    }

    private static IReadOnlyList<ReviewTaskGate> ParseGateList(
        string gatesWhere,
        List<ReviewTaskGateYaml> gates,
        string? repositoryRoot,
        ReviewWorkingDirectoryFacts? facts)
    {
        List<ReviewTaskGate> parsed = new(gates.Count);
        HashSet<string> seen = new(StringComparer.Ordinal);

        foreach (ReviewTaskGateYaml? gate in gates)
        {
            if (gate is null)
            {
                throw new YamlException(
                    $"{gatesWhere} has an empty gate entry. Each entry is a mapping with " +
                    "an id and a run command.");
            }

            if (gate.Id is not { } id)
            {
                throw new YamlException(
                    $"{gatesWhere} has a gate with no id. Give every gate a lookup-name id " +
                    "such as 'format-whitespace'.");
            }

            if (!ConfigSlug.IsValid(id))
            {
                throw new YamlException(
                    $"{gatesWhere} gate id '{id}' is not a valid lookup name. Use lowercase " +
                    "alphanumerics separated by single hyphens.");
            }

            // Gate ids are unique within one key only: each key's gates are reported as that key's
            // list, so the same id under two keys is the natural shared shape and is allowed.
            if (!seen.Add(id))
                throw new YamlException($"{gatesWhere} declares gate '{id}' more than once.");

            string gateWhere = $"{gatesWhere} gate '{id}'";

            IReadOnlyList<string> run = ParseArgv(gate.Run, "run", gateWhere, true);
            IReadOnlyList<string> fix = ParseArgv(gate.Fix, "fix", gateWhere, false);

            IReadOnlyList<string> include = ParseInclude(gate.Include, gateWhere);
            string? os = ParseOs(gate.Os, gateWhere);

            int timeoutSeconds = gate.Timeout ?? 900;
            if (timeoutSeconds <= 0)
                throw new YamlException($"{gateWhere} timeout must be greater than zero seconds.");

            string? workingDirectory = ParseWorkingDirectory(gate.WorkingDirectory, gateWhere, repositoryRoot, facts, [run, fix]);

            parsed.Add(new ReviewTaskGate(
                id, include, os, run, fix, gate.Blocking ?? true, timeoutSeconds, workingDirectory)
            {
                FailOnOutput = gate.FailOnOutput ?? false
            });
        }

        return parsed;
    }

    /// <summary>Validates a gate's <c>include</c> globs. Council and task gates share this rule.</summary>
    internal static IReadOnlyList<string> ParseInclude(List<string>? include, string gateWhere)
    {
        if (include is null)
            return [];

        if (include.Exists(string.IsNullOrWhiteSpace))
            throw new YamlException($"{gateWhere} has an empty include pattern. Name a glob such as \"**/*.cs\".");

        return [.. include.Select(static glob => glob.Trim())];
    }

    /// <summary>
    /// Validates a gate's <c>requires-paths</c> and returns them with '/' separators.
    /// </summary>
    /// <remarks>
    /// Unlike <c>working-directory</c>, a declared path is not required to exist here: its absence is the very
    /// fact the gate reports at run time, and a host whose dependencies are not installed must still load its
    /// configuration. A path that could never name something inside the repository is refused here, where the
    /// operator wrote it.
    /// </remarks>
    private static IReadOnlyList<string> ParseRequiresPaths(List<string>? declared, string gateWhere)
    {
        if (declared is null)
            return [];

        string where = $"{gateWhere} requires-paths";
        if (declared.Count == 0)
            throw new YamlException(
                $"{where} is an empty list. Name a path such as 'dash/node_modules', or remove the key.");

        List<string> parsed = new(declared.Count);
        foreach (string? path in declared)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new YamlException($"{where} has an empty entry. Name a path such as 'dash/node_modules'.");

            string trimmed = path.Trim();
            // Both separators are accepted on every host; the stored form uses '/' only.
            string spelled = trimmed.Replace('\\', '/');
            if (spelled.StartsWith('/') || Path.IsPathRooted(trimmed) || LooksLikeWindowsDriveAbsolute(spelled))
            {
                throw new YamlException(
                    $"{where} '{path}' is absolute. Name a path relative to the repository root, such as 'dash/node_modules'.");
            }

            List<string> segments = [];
            foreach (string segment in spelled.Split('/'))
            {
                string clean = segment.Trim();
                if (clean is "" or ".")
                    continue;

                if (clean == "..")
                {
                    throw new YamlException(
                        $"{where} '{path}' contains '..' and would leave the repository root. Name a path inside it.");
                }

                segments.Add(clean);
            }

            if (segments.Count == 0)
            {
                throw new YamlException(
                    $"{where} '{path}' names the repository root. Name a path inside it, such as 'dash/node_modules'.");
            }

            if (segments[0] == "~")
            {
                throw new YamlException(
                    $"{where} '{path}' is absolute. Name a path relative to the repository root, such as 'dash/node_modules'.");
            }

            parsed.Add(string.Join('/', segments));
        }

        return parsed;
    }

    private static bool LooksLikeWindowsDriveAbsolute(string path) =>
        path.Length >= 2
        && char.IsAsciiLetter(path[0])
        && path[1] == ':';

    /// <summary>Validates a gate's <c>os</c>. Council and task gates share this rule.</summary>
    private static string? ParseOs(string? os, string gateWhere)
    {
        if (os is null)
            return null;

        if (os is not ("windows" or "unix"))
        {
            throw new YamlException(
                $"{gateWhere} os '{os}' is not recognised. Use 'windows' or 'unix', or omit os to " +
                "run the gate on every platform.");
        }

        return os;
    }

    /// <summary>
    /// Validates a gate's <c>working-directory</c> and returns it normalized and repository-relative, or null
    /// for the repository root. A refusal is raised here, where the operator wrote the gate, because a gate
    /// that runs in the wrong directory fails in the middle of someone else's work.
    /// </summary>
    /// <param name="declared">The <c>working-directory</c> as written, or null when absent.</param>
    /// <param name="gateWhere">The gate's name for diagnostics.</param>
    /// <param name="repositoryRoot">The repository root, or null when there is none.</param>
    /// <param name="facts">What the file system says about the directory.</param>
    /// <param name="commands">The gate's argv lists, checked for <c>{changed}</c>.</param>
    private static string? ParseWorkingDirectory(
        string? declared,
        string gateWhere,
        string? repositoryRoot,
        ReviewWorkingDirectoryFacts? facts,
        IReadOnlyList<IReadOnlyList<string>> commands)
    {
        if (declared is null)
            return null;

        string where = $"{gateWhere} working-directory";
        if (string.IsNullOrWhiteSpace(declared))
        {
            throw new YamlException(
                $"{where} is empty. Name a directory relative to the repository root, or remove the key.");
        }

        string trimmed = declared.Trim();
        // Both separators are accepted on every host; the stored form uses '/' only.
        string spelled = trimmed.Replace('\\', '/');
        if (spelled.StartsWith('/') || Path.IsPathRooted(trimmed) || LooksLikeWindowsDriveAbsolute(spelled))
        {
            throw new YamlException(
                $"{where} '{declared}' is absolute. Name a directory relative to the repository root, such as 'web'.");
        }

        List<string> segments = [];
        foreach (string segment in spelled.Split('/'))
        {
            string clean = segment.Trim();
            if (clean is "" or ".")
                continue;

            if (clean == "..")
            {
                throw new YamlException(
                    $"{where} '{declared}' contains '..' and would leave the repository root. Name a directory inside it.");
            }

            segments.Add(clean);
        }

        // Nothing left means the repository root itself, which is what an absent key already means.
        if (segments.Count == 0)
            return null;

        if (segments[0] == "~")
        {
            throw new YamlException(
                $"{where} '{declared}' is absolute. Name a directory relative to the repository root, such as 'web'.");
        }

        if (commands.Any(argv => argv.Any(element => element.Contains("{changed}", StringComparison.Ordinal))))
        {
            throw new YamlException(
                $"{gateWhere} sets working-directory and uses {{changed}}. Changed paths are repository-relative, " +
                $"so they would be wrong inside '{declared}'. Remove the working-directory or the {{changed}} argument.");
        }

        if (repositoryRoot is null)
        {
            throw new YamlException(
                $"{where} '{declared}' cannot be checked because the configuration was not read from a repository.");
        }

        ArgumentNullException.ThrowIfNull(facts);
        string root = facts.FullPath(repositoryRoot);
        string normalized = string.Join('/', segments);
        string full = facts.FullPath(Path.Combine(root, normalized));

        if (!TaskGatePlanning.IsWithin(root, full))
        {
            throw new YamlException(
                $"{where} '{declared}' leaves the repository root. Name a directory inside the repository.");
        }

        if (facts.LeadsOutsideThroughSymlink(root, normalized))
        {
            throw new YamlException(
                $"{where} '{declared}' passes through a symbolic link that leads outside the repository root.");
        }

        if (!facts.DirectoryExists(full))
        {
            throw new YamlException(
                $"{where} '{declared}' does not exist in the repository. Create the directory or correct the path.");
        }

        return normalized;
    }

    /// <summary>
    /// Reports the non-fatal findings in a host's <c>review:</c> section: a key the typed reader does not map, and an
    /// agent-keyed task gate that belongs to an agent the removal phase deletes. Each is reported, not dropped.
    /// </summary>
    /// <remarks>
    /// A second pass over the raw YAML, because the typed reader ignores unknown keys by design, so that no host
    /// breaks on them. The load still succeeds; the operator is told the key does nothing.
    /// </remarks>
    public static IReadOnlyList<string> UnknownKeyWarnings(string yaml)
    {
        ArgumentNullException.ThrowIfNull(yaml);

        YamlStream stream = new();
        stream.Load(new StringReader(yaml));
        if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlMappingNode root)
            return [];

        if (ChildOf(root, "review") is not YamlMappingNode review)
            return [];

        List<string> warnings = [];

        if (ChildOf(review, "gates") is YamlSequenceNode gates)
        {
            foreach (YamlNode entry in gates.Children)
            {
                if (entry is not YamlMappingNode gate)
                    continue;

                string id = ScalarOf(ChildOf(gate, "id"));
                string where = id.Length == 0 ? "review.gates" : $"review.gates '{id}'";
                AddUnknownKeys(gate, CouncilGateKeys, where, warnings);
            }
        }

        if (ChildOf(review, "policy") is YamlMappingNode policy)
        {
            AddUnknownKeys(policy, PolicyKeys, "review.policy", warnings);
        }

        if (ChildOf(review, "council") is YamlMappingNode council)
        {
            AddUnknownKeys(council, CouncilKeys, "review.council", warnings);
        }

        if (ChildOf(review, "skeptic") is YamlMappingNode skeptic)
        {
            AddUnknownKeys(skeptic, SkepticKeys, "review.skeptic", warnings);
            foreach (YamlMappingNode tool in (ChildOf(skeptic, "tools") as YamlSequenceNode)?.Children.OfType<YamlMappingNode>() ?? [])
                AddUnknownKeys(tool, ToolKeys, $"review.skeptic.tools '{ScalarOf(ChildOf(tool, "id"))}'", warnings);
        }

        if (ChildOf(review, "task-gates") is YamlMappingNode taskGates)
        {
            AddGateKeyWarnings(taskGates, "review.task-gates", warnings);
            AddRemovalWarnings(root, taskGates, warnings);
        }

        if (ChildOf(review, "technology-gates") is YamlMappingNode technologyGates)
            AddGateKeyWarnings(technologyGates, "review.technology-gates", warnings);

        return warnings;
    }

    /// <summary>
    /// Reports each agent-keyed task gate whose agent the removal phase deletes.
    /// </summary>
    /// <remarks>
    /// The warning fires only for a host that wrote <c>worker-roster: tiered</c>: that is a host holding a migration
    /// it has not run yet, and the warning names the command that runs it. A host that never wrote the key is not
    /// mid-migration, so its agent keys are read without a warning.
    /// </remarks>
    private static void AddRemovalWarnings(YamlMappingNode root, YamlMappingNode taskGates, List<string> warnings)
    {
        if (!string.Equals(ScalarOf(ChildOf(root, "worker-roster")), WorkerRosters.Tiered, StringComparison.Ordinal))
            return;

        foreach (KeyValuePair<YamlNode, YamlNode> entry in taskGates.Children)
        {
            string agent = ScalarOf(entry.Key);
            if (!RemovedAgentMap.IsRemoved(agent))
                continue;

            warnings.Add(
                $"review.task-gates '{agent}' is keyed by an agent the removal phase deletes. Run " +
                $"'{RemovedAgentMap.MigrationCommand}' to rewrite it as review.technology-gates.");
        }
    }

    /// <summary>Reports a key each <c>{section}.&lt;key&gt;</c> gate carries that the typed reader does not map.</summary>
    private static void AddGateKeyWarnings(YamlMappingNode gatesByKey, string section, List<string> warnings)
    {
        foreach (KeyValuePair<YamlNode, YamlNode> entry in gatesByKey.Children)
        {
            if (entry.Value is not YamlSequenceNode gates)
                continue;

            string key = ScalarOf(entry.Key);
            foreach (YamlNode node in gates.Children)
            {
                if (node is not YamlMappingNode gate)
                    continue;

                string id = ScalarOf(ChildOf(gate, "id"));
                string where = id.Length == 0
                    ? $"{section} '{key}' gate"
                    : $"{section} '{key}' gate '{id}'";
                AddUnknownKeys(gate, TaskGateKeys, where, warnings);
            }
        }
    }

    private static void AddUnknownKeys(
        YamlMappingNode mapping,
        string[] knownKeys,
        string where,
        List<string> warnings)
    {
        foreach (KeyValuePair<YamlNode, YamlNode> pair in mapping.Children)
        {
            string key = ScalarOf(pair.Key);
            if (key.Length > 0 && !knownKeys.Contains(key, StringComparer.Ordinal))
                warnings.Add($"{where} has unknown key '{key}'; it is ignored.");
        }
    }

    private static YamlNode? ChildOf(YamlMappingNode mapping, string name)
    {
        foreach (KeyValuePair<YamlNode, YamlNode> pair in mapping.Children)
        {
            if (ScalarOf(pair.Key) == name)
                return pair.Value;
        }

        return null;
    }

    private static string ScalarOf(YamlNode? node) => node is YamlScalarNode scalar ? scalar.Value ?? string.Empty : string.Empty;

    /// <summary>
    /// Validates one argv list. A required list must exist and name a command; an optional one may be
    /// absent but, when written, must not be empty, because an empty fix list would look like a fix
    /// that was declared and quietly does nothing.
    /// </summary>
    private static IReadOnlyList<string> ParseArgv(List<string>? argv, string field, string gateWhere, bool required)
    {
        string where = $"{gateWhere} {field}";

        if (argv is null)
        {
            if (required)
            {
                throw new YamlException(
                    $"{where} has no command. Declare it as a list: {field}: [dotnet, format, KyberWeave.sln].");
            }

            return [];
        }

        if (argv.Count == 0)
            throw new YamlException($"{where} is an empty list. Give it a command, or remove the key.");

        // The program is never expanded. A token there would let a changed file or a task slug choose
        // what executes, so tokens are taken only as arguments after the program.
        if (argv[0] is { } program && program.IndexOfAny(['{', '}']) >= 0)
        {
            throw new YamlException(
                $"{where} has a brace in its program name '{program}'. The program must be a literal, so pass " +
                "{changed} or {task} as a later argument.");
        }

        foreach (string? element in argv)
        {
            if (string.IsNullOrWhiteSpace(element))
                throw new YamlException(
                    $"{where} has an empty argument. Every argv element must name something to run.");

            ValidateTokens(element, where);
        }

        return [.. argv];
    }

    /// <summary>
    /// Refuses a brace token that the runner would not expand. <c>{changed}</c> is expanded only as a
    /// whole argument, because splicing a file list into a larger string would hand the runner a string
    /// it cannot reason about. <c>{task}</c> and <c>{tests}</c> may sit inside an argument.
    /// </summary>
    private static void ValidateTokens(string element, string where)
    {
        // A character scan rather than string.IndexOf: the culture-neutral overloads read the same
        // on every platform, and the ordinal intent is explicit at each comparison.
        int open = -1;
        for (int i = 0; i < element.Length; i++)
        {
            if (element[i] == '{')
            {
                open = i;
                continue;
            }

            if (element[i] != '}' || open < 0)
                continue;

            string name = element[(open + 1)..i];
            string token = element[open..(i + 1)];
            open = -1;

            if (name is "task" or "tests")
                continue;

            if (name == "changed")
            {
                if (token != element)
                {
                    throw new YamlException(
                        $"{where} embeds '{{changed}}' in '{element}'. {{changed}} is substituted only when it " +
                        "is a whole argument, so give it its own list element.");
                }

                continue;
            }

            throw new YamlException(
                $"{where} has unknown token '{token}' in '{element}'. Did you mean '{{" +
                NearestKnownToken(name) + "}'? Known tokens are {changed} (whole argument only), {task} and {tests}.");
        }
    }

    private static string NearestKnownToken(string name)
    {
        return KnownTokens.OrderBy(token => EditDistance(name, token)).First();
    }

    /// <summary>Levenshtein distance; small inputs only, used to suggest a token spelling.</summary>
    private static int EditDistance(string left, string right)
    {
        int[] previous = new int[right.Length + 1];
        int[] current = new int[right.Length + 1];
        for (int j = 0; j <= right.Length; j++)
            previous[j] = j;

        for (int i = 1; i <= left.Length; i++)
        {
            current[0] = i;
            for (int j = 1; j <= right.Length; j++)
            {
                int cost = left[i - 1] == right[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
            }

            (previous, current) = (current, previous);
        }

        return previous[right.Length];
    }

    private static ReviewCoverage ParseCoverage(ReviewCoverageYaml? coverage, ReviewCoverage defaults)
    {
        if (coverage is null)
            return defaults;

        double file = coverage.FileLinePercent ?? defaults.FileLinePercent;
        double @class = coverage.ClassLinePercent ?? defaults.ClassLinePercent;

        if (file is < 0 or > 100)
            throw new YamlException("review.coverage.file-line-percent must be between 0 and 100.");
        if (@class is < 0 or > 100)
            throw new YamlException("review.coverage.class-line-percent must be between 0 and 100.");

        return new ReviewCoverage(file, @class);
    }

    private static ReviewDuplicates ParseDuplicates(ReviewDuplicatesYaml? duplicates, ReviewDuplicates defaults)
    {
        // A threshold below two cannot mean anything: Normalize drops the signature line, so
        // a one-line body is a single statement and matches everywhere. A host that asks for
        // one is told, rather than silently given a different number.
        if (duplicates?.MinimumLines is not { } minimum)
            return defaults;
        if (minimum <= 1)
            throw new YamlException("review.duplicates.minimum-lines must be greater than one.");
        return new ReviewDuplicates(minimum);
    }

    private static int ParseMaxConcurrentWorkers(int? configured, int defaults)
    {
        if (configured is not { } workers)
            return defaults;

        if (workers <= 0)
            throw new YamlException("review.max-concurrent-workers must be greater than zero.");

        return workers;
    }

    private static int ParseCouncilDeadlineSeconds(int? configured, int defaults)
    {
        if (configured is not { } seconds)
            return defaults;

        // A deadline of zero would stop every council gate before it started, which reads as a review that ran
        // and found nothing to check. It is refused where the operator wrote it instead.
        if (seconds <= 0)
            throw new YamlException("review.council-deadline-seconds must be greater than zero.");

        return seconds;
    }

    private static int ParseParallelism(int? configured, int defaults)
    {
        if (configured is not { } gates)
            return defaults;

        if (gates <= 0)
            throw new YamlException("review.parallelism must be greater than zero.");

        return gates;
    }

    internal static ReviewSkeptic ParseSkeptic(ReviewSkepticYaml? skeptic, ReviewSkeptic defaults)
    {
        if (skeptic is null)
            return defaults;

        if (skeptic.MaxCostUsd is <= 0)
            throw new YamlException("review.skeptic.max-cost-usd must be greater than zero.");
        if (skeptic.TestCommand is { } command && (command.Count == 0 || command.Exists(string.IsNullOrWhiteSpace)))
            throw new YamlException("review.skeptic.test-command must be a list without empty entries: [dotnet, test, -c, Release].");
        if (skeptic.MistakeTestProjects?.Exists(string.IsNullOrWhiteSpace) == true)
            throw new YamlException("review.skeptic.mistake-test-projects has an empty path pattern.");
        if (skeptic.RuleSources?.Exists(static source => string.IsNullOrWhiteSpace(source.TrimStart('!'))) == true)
            throw new YamlException("review.skeptic.rule-sources has an empty entry.");

        return new ReviewSkeptic
        {
            MinimumSeverity = skeptic.MinimumSeverity is null
                ? defaults.MinimumSeverity
                : ParseFixLevel(skeptic.MinimumSeverity, "review.skeptic.minimum-severity"),
            RequireTestProof = skeptic.RequireTestProof ?? defaults.RequireTestProof,
            TestCommand = skeptic.TestCommand ?? defaults.TestCommand,
            Coverage = skeptic.Coverage ?? defaults.Coverage,
            DeliberateMistakes = skeptic.DeliberateMistakes ?? defaults.DeliberateMistakes,
            MistakeTestProjects = skeptic.MistakeTestProjects ?? defaults.MistakeTestProjects,
            MaxCostUsd = skeptic.MaxCostUsd ?? defaults.MaxCostUsd,
            RuleSources = skeptic.RuleSources ?? defaults.RuleSources,
            Tools = skeptic.Tools is null ? defaults.Tools : ReviewToolParser.Parse(skeptic.Tools)
        };
    }

    private static ReviewPolicy ParsePolicy(ReviewPolicyYaml? policy, ReviewPolicy defaults)
    {
        if (policy is null)
            return defaults;

        // A declared strictness replaces the inherited thresholds with its preset; an explicit
        // threshold in the same block still wins over the preset, so a host can say "strict,
        // but a floor of 6".
        ReviewStrictness strictness = defaults.Strictness;
        int baseMajorBlocks = defaults.MajorCountBlocks;
        int baseMinConfidence = defaults.MinConfidence;
        if (policy.Strictness is not null)
        {
            strictness = ParseStrictness(policy.Strictness);
            ReviewPolicy preset = ReviewPolicy.ForStrictness(strictness);
            baseMajorBlocks = preset.MajorCountBlocks;
            baseMinConfidence = preset.MinConfidence;
        }

        int majorBlocks = policy.MajorCountBlocks ?? baseMajorBlocks;
        if (majorBlocks <= 0)
            throw new YamlException("review.policy.major-count-blocks must be greater than zero.");

        int minConfidence = policy.MinConfidence ?? baseMinConfidence;
        if (minConfidence is < 1 or > 10)
            throw new YamlException("review.policy.min-confidence must be between 1 and 10.");

        return new ReviewPolicy
        {
            Strictness = strictness,
            MajorCountBlocks = majorBlocks,
            MinConfidence = minConfidence,
            FixLevel = policy.FixLevel is not null
                ? ParseFixLevel(policy.FixLevel, "review.policy.fix-level")
                : policy.MinorFindings is null ? defaults.FixLevel : ParseLegacyMinorFindings(policy.MinorFindings),
            Suppressions = policy.Suppressions is null
                ? defaults.Suppressions
                : ParseSuppressions(policy.Suppressions)
        };
    }

    private static ReviewFixLevel ParseFixLevel(string value, string key) => value.Trim() switch
    {
        "critical" => ReviewFixLevel.Critical,
        "major" => ReviewFixLevel.Major,
        "minor" => ReviewFixLevel.Minor,
        "nitpick" => ReviewFixLevel.Nitpick,
        _ => throw new YamlException($"{key} '{value}' is not recognised; use critical, major, minor or nitpick.")
    };

    /// <summary>The key before <c>fix-level</c>, which never shipped: <c>follow-up</c> stood for <c>major</c>, <c>fix</c> for <c>minor</c>.</summary>
    private static ReviewFixLevel ParseLegacyMinorFindings(string value) => value.Trim() switch
    {
        "follow-up" => ReviewFixLevel.Major,
        "fix" => ReviewFixLevel.Minor,
        _ => throw new YamlException($"review.policy.minor-findings '{value}' is not recognised; it is replaced by review.policy.fix-level (critical, major, minor or nitpick).")
    };

    private static ReviewStrictness ParseStrictness(string value) =>
        value.Trim() is { Length: > 0 } trimmed && char.IsLetter(trimmed[0]) &&
        Enum.TryParse(trimmed, ignoreCase: true, out ReviewStrictness parsed) &&
        Enum.IsDefined(parsed)
            ? parsed
            : throw new YamlException(
                $"review.policy.strictness '{value}' is not recognised; use lenient, balanced, or strict.");

    private static IReadOnlyList<ReviewSuppression> ParseSuppressions(List<ReviewSuppressionYaml> suppressions)
    {
        List<ReviewSuppression> parsed = new(suppressions.Count);

        foreach (ReviewSuppressionYaml? suppression in suppressions)
        {
            if (suppression is null)
            {
                throw new YamlException(
                    "review.policy.suppressions has an empty entry. Each entry is a mapping with " +
                    "an id, a reason and an expires date.");
            }

            if (suppression.Id is not { } id || string.IsNullOrWhiteSpace(id))
                throw new YamlException("review.policy.suppressions requires an id on every entry.");

            // A suppression without a stated reason is indistinguishable from a mistake by
            // the time anyone reads it, and nobody can judge whether it is still warranted.
            if (suppression.Reason is not { } reason || string.IsNullOrWhiteSpace(reason))
            {
                throw new YamlException(
                    $"review.policy.suppressions '{suppression.Id}' has no reason. A suppression " +
                    "nobody can evaluate later is a permanent one.");
            }

            if (!DateOnly.TryParseExact(
                    suppression.Expires,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out DateOnly expires))
            {
                throw new YamlException(
                    $"review.policy.suppressions '{suppression.Id}' needs an expires date as " +
                    "yyyy-MM-dd. Suppressions do not last forever.");
            }

            parsed.Add(new ReviewSuppression(id, reason, expires));
        }

        return parsed;
    }
}
