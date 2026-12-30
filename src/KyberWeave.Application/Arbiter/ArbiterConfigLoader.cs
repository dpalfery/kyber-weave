using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text;
using KyberWeave.Core.Arbiter.ModelTargets;
using KyberWeave.Core.Arbiter.Rules;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Diagnostics;
using KyberWeave.Core.Parsing;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace KyberWeave.Core.Arbiter;

/// <summary>Loads, merges, and validates the <c>arbiter:</c> host configuration section.</summary>
public static class ArbiterConfigLoader
{
    private static readonly string[] EmbeddedRulesResources =
    [
        "Standards.conductor.arbiter-rules.yml",
        "Standards.architect.arbiter-rules.yml",
        "Standards.reviewer.arbiter-rules.yml"
    ];

    /// <summary>The role folders a host may override, in the order they are read.</summary>
    private static readonly string[] RoleFolders = ["conductor", "architect", "reviewer"];

    /// <summary>The keys a folder rules file may write at top level.</summary>
    private static readonly HashSet<string> FolderTopLevelKeys = new(StringComparer.Ordinal)
    {
        "rules",
        "test-file-patterns",
        "lens-paths",
    };

    /// <summary>The keys one rule entry in a folder rules file may write.</summary>
    private static readonly HashSet<string> FolderRuleKeys = new(StringComparer.Ordinal)
    {
        "id",
        "enabled",
        "confidence-at-least",
        "probability-below",
        "effects",
        "shadow",
        "for-each",
        "trigger",
        "question",
        "answers",
        "decide",
        "ask",
    };

    /// <summary>
    /// The rule folders one configuration read applies over the shipped role templates, and the technologies whose
    /// folders it reads. Every folder's rules carry that folder's name, so the evaluator judges an event only by the
    /// folders its task technology belongs to.
    /// </summary>
    /// <param name="RepositoryRoot">The repository root the docs roots hang under.</param>
    /// <param name="DocsRoots">Repository-relative docs roots; each root's <c>standards/</c> holds the folders.</param>
    /// <param name="Technologies">Every technology the host declares; each one's folder and its <c>builds-on</c> parents are read.</param>
    /// <param name="ReadFile">
    /// Reads a folder file's text, or returns null when it does not exist. The repository that owns the disk supplies
    /// it: the domain layer never touches the file system (<c>DomainPurityTests</c>).
    /// </param>
    internal sealed record RuleFolderRequest(
        string RepositoryRoot,
        IReadOnlyList<string> DocsRoots,
        IReadOnlyList<string> Technologies,
        Func<string, string?>? ReadFile = null);

    /// <summary>One folder's rules file: its path, its text, or the reason the reader could not supply it.</summary>
    private readonly record struct FolderRulesSource(string Path, string? Text, string? ReadError);

    /// <summary>What one folder rules file contributes: its rules, and the retrieval settings the config form supports.</summary>
    private sealed record FolderRulesDocument(
        List<ArbiterRule> Rules,
        List<string> TestFilePatterns,
        List<ArbiterLensPathEntry> LensPaths);

    /// <summary>The prefix every shipped rule id carries. Host rules must not use it.</summary>
    internal const string ShippedIdPrefix = "KW-ARB-";

    /// <summary>Shipped rules whose shadow state <c>arbiter.model-targeting.mode</c> owns.</summary>
    private static readonly HashSet<string> ModelTargetingRuleIds = new(StringComparer.Ordinal)
    {
        "KW-ARB-DIFFICULTY-001",
        "KW-ARB-LADDER-001",
    };

    /// <summary>Effects the savings families reserve for shipped rules; a host rule may not use them.</summary>
    private static readonly HashSet<string> ShippedOnlyEffects = new(StringComparer.Ordinal)
    {
        RuleEffects.Keep,
        RuleEffects.Retarget,
        RuleEffects.Spawn,
        RuleEffects.Answer,
        RuleEffects.SameFailure,
        RuleEffects.Advise,
        RuleEffects.Drop,
        RuleEffects.Duplicate,
    };

    internal static ArbiterConfig Merge(ArbiterConfig defaults, ArbiterYamlSection? section) =>
        Merge(defaults, section, folders: null);

    /// <summary>
    /// Merges the host configuration over the defaults, first applying the host's role folders and every declared
    /// technology's folder, then the host's <c>arbiter.rules</c> settings last.
    /// </summary>
    /// <param name="defaults">The shipped configuration the folders and the host section apply over.</param>
    /// <param name="section">The host's <c>arbiter:</c> section, or null.</param>
    /// <param name="folders">The folders to read, or null when the caller has no repository to read from.</param>
    internal static ArbiterConfig Merge(
        ArbiterConfig defaults,
        ArbiterYamlSection? section,
        RuleFolderRequest? folders) =>
        Merge(defaults, section, isUserConfig: false, folders);

    private static ArbiterConfig Merge(ArbiterConfig defaults, ArbiterYamlSection? section, bool isUserConfig) =>
        Merge(defaults, section, isUserConfig, folders: null);

    private static ArbiterConfig Merge(
        ArbiterConfig defaults,
        ArbiterYamlSection? section,
        bool isUserConfig,
        RuleFolderRequest? folders)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        if (section is null && folders is null)
            return defaults;

        if (!isUserConfig && section?.Global is not null)
        {
            throw new YamlException(
                $"[{RuleValidator.UserGlobalTargetsForbidden}] arbiter.global is only valid in the user-level config file; project config may not declare global targets.");
        }

        bool enabled = section?.Enabled ?? defaults.Enabled;

        // The folders apply after the shipped templates and before arbiter.rules, and nothing is read when the
        // Arbiter is off: a run with it off needs none of this to work.
        IReadOnlyList<ArbiterRule> baseRules = defaults.Rules;
        IReadOnlyList<Diagnostic> folderFindings = [];
        IReadOnlyList<string> testFilePatterns = defaults.TestFilePatterns;
        IReadOnlyList<ArbiterLensPathEntry> lensPaths = defaults.LensPaths;
        IReadOnlyDictionary<string, string> folderParents = defaults.RuleFolderParents;
        if (enabled && folders is not null && baseRules.Count > 0)
        {
            (IReadOnlyList<ArbiterRule> loaded,
                IReadOnlyList<Diagnostic> findings,
                IReadOnlyList<string> folderPatterns,
                IReadOnlyList<ArbiterLensPathEntry> folderLensPaths,
                IReadOnlyDictionary<string, string> parents) = LoadRuleFolders(baseRules, folders);
            baseRules = loaded;
            folderFindings = findings;
            testFilePatterns = MergeTestFilePatterns(defaults.TestFilePatterns, folderPatterns);
            lensPaths = MergeLensPaths(defaults.LensPaths, folderLensPaths);
            folderParents = parents;
        }

        // A rule id may expand to one rule per trigger, so shipped rules are keyed
        // by distinct id rather than by row.
        IReadOnlyDictionary<string, ArbiterRule> shippedById = baseRules
            .GroupBy(rule => rule.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        List<ArbiterRule> hostRules = [];
        HashSet<string> overridden = CollectHostRules(section, shippedById, hostRules);

        List<ArbiterRule> rules = new(baseRules.Count + hostRules.Count);
        foreach (ArbiterRule shipped in baseRules)
        {
            rules.Add(overridden.Contains(shipped.Id)
                ? ApplyOverride(shipped, FirstOverride(section, shipped.Id))
                : shipped);
        }

        rules.AddRange(hostRules);
        return Compose(defaults, section, enabled, rules, testFilePatterns, folderParents, lensPaths, folderFindings);
    }

    private static ArbiterRuleYaml FirstOverride(ArbiterYamlSection? section, string ruleId) =>
        section?.Rules?.FirstOrDefault(entry =>
            string.Equals(entry.Id?.Trim(), ruleId, StringComparison.Ordinal))
        ?? throw new InvalidOperationException($"No arbiter.rules entry overrides '{ruleId}'.");

    /// <summary>
    /// Validates the host's <c>arbiter.rules</c> entries, collecting the ids that override a shipped rule and the
    /// host rules that extend it. A malformed entry throws the same <see cref="YamlException"/> the loader always did.
    /// </summary>
    private static HashSet<string> CollectHostRules(
        ArbiterYamlSection? section,
        IReadOnlyDictionary<string, ArbiterRule> shippedById,
        List<ArbiterRule> hostRules)
    {
        HashSet<string> overridden = new(StringComparer.Ordinal);
        HashSet<string> seenHost = new(StringComparer.Ordinal);
        if (section?.Rules is null)
            return overridden;

        foreach (ArbiterRuleYaml entry in section.Rules)
        {
            // YAML gives a null entry for an empty list item (`- ` or `~`), whatever the declared type says.
            string id = entry is null ? string.Empty : entry.Id?.Trim() ?? string.Empty;
            if (entry is null || string.IsNullOrEmpty(id))
                throw new YamlException(
                    $"[{RuleValidator.MalformedSection}] arbiter.rules has an entry with no id. Every rule needs one.");

            if (id.Contains(RuleValidator.ExpansionSeparator, StringComparison.Ordinal))
                throw new YamlException(
                    $"[{RuleValidator.MalformedSection}] rule '{id}' contains '{RuleValidator.ExpansionSeparator}', which names a for-each question. Host rule ids may not contain it.");

            if (entry.Shadow is not null && ModelTargetingRuleIds.Contains(id))
                throw new YamlException(
                    $"[{RuleValidator.ShadowOwnedByMode}] rule '{id}' sets shadow, but arbiter.model-targeting.mode owns its shadow state. Set the mode instead.");

            if (!seenHost.Add(id))
                throw new YamlException(
                    $"[{RuleValidator.DuplicateOrReservedId}] arbiter.rules declares '{id}' more than once.");

            if (shippedById.ContainsKey(id))
            {
                string? violation = FindOverrideViolation(entry);
                if (violation is not null)
                    throw new YamlException(violation);
                overridden.Add(id);
            }
            else
            {
                if (id.StartsWith(ShippedIdPrefix, StringComparison.Ordinal))
                    throw new YamlException(
                        $"[{RuleValidator.DuplicateOrReservedId}] rule '{id}' uses the reserved '{ShippedIdPrefix}' prefix. " +
                        "Host rules use their own ids, without that prefix.");
                CheckHostSavingsFields(id, entry);
                if (!TryConvertRules(entry, out IReadOnlyList<ArbiterRule>? hostConverted, out string? error))
                    throw new YamlException($"[{RuleValidator.MalformedSection}] {error}");
                hostRules.AddRange(hostConverted);
            }
        }

        return overridden;
    }

    /// <summary>Builds the merged configuration from the folded folders, the host rules and the remaining sections.</summary>
    private static ArbiterConfig Compose(
        ArbiterConfig defaults,
        ArbiterYamlSection? section,
        bool enabled,
        List<ArbiterRule> rules,
        IReadOnlyList<string> testFilePatterns,
        IReadOnlyDictionary<string, string> folderParents,
        IReadOnlyList<ArbiterLensPathEntry> lensPaths,
        IReadOnlyList<Diagnostic> folderFindings)
    {
        ArbiterModelTargetingConfig modelTargeting = ArbiterConfigMergeSupport.MergeModelTargeting(defaults.ModelTargeting, section?.ModelTargeting);

        return new ArbiterConfig
        {
            Enabled = enabled,
            ExplicitlyEnabled = section?.Enabled,
            DisabledTargets = section?.DisabledTargets ?? defaults.DisabledTargets,
            Provider = MergeProvider(defaults.Provider, section?.Provider),
            Rules = ModelTargetingRules.Apply(rules, modelTargeting.Mode),
            TestFilePatterns = testFilePatterns,
            RuleFolderParents = folderParents,
            LensPaths = lensPaths,
            ModelTargeting = modelTargeting,
            RuleFolderFindings = folderFindings,
            Stores = ArbiterConfigMergeSupport.MergeStores(defaults.Stores, section?.Stores),
            CommentTriage = ArbiterConfigMergeSupport.MergeCommentTriage(defaults.CommentTriage, section?.CommentTriage),
            DispatchBudget = ArbiterConfigMergeSupport.MergeDispatchBudget(defaults.DispatchBudget, section?.DispatchBudget, "dispatch-budget"),
            SeatBudget = ArbiterConfigMergeSupport.MergeDispatchBudget(defaults.SeatBudget, section?.SeatBudget, "seat-budget"),
        };
    }

    /// <summary>Loads the user-level host config YAML, where <c>arbiter.global.targets</c> is valid.</summary>
    public static ArbiterConfig LoadUserConfig(string yaml)
    {
        ArgumentNullException.ThrowIfNull(yaml);

        ArbiterYamlSection? section = KyberWeaveYamlParser.Parse(yaml).Arbiter;
        ArbiterConfig defaults = LoadEmbeddedDefaults();
        ArbiterConfig merged = Merge(defaults, section, isUserConfig: true);

        IReadOnlyList<string> targets = section?.Global?.Targets is null
            ? []
            : [.. section.Global.Targets
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Distinct(StringComparer.Ordinal)];

        return new ArbiterConfig
        {
            Enabled = merged.Enabled,
            ExplicitlyEnabled = merged.ExplicitlyEnabled,
            DisabledTargets = merged.DisabledTargets,
            Global = new ArbiterGlobalConfig(targets),
            Provider = MergeProvider(ArbiterProviderConfig.DefaultNone, section?.Provider),
            Rules = merged.Rules,
            TestFilePatterns = merged.TestFilePatterns,
            RuleFolderParents = merged.RuleFolderParents,
            LensPaths = merged.LensPaths,
            ModelTargeting = merged.ModelTargeting,
            RuleFolderFindings = merged.RuleFolderFindings,
            Stores = merged.Stores,
            CommentTriage = merged.CommentTriage,
            DispatchBudget = merged.DispatchBudget,
            SeatBudget = merged.SeatBudget,
        };
    }

    /// <summary>
    /// Applies the user override (<c>~/.config/kyber-weave/arbiter.yml</c>) to the
    /// repository provider field by field. It may hold <c>provider:</c> and nothing else.
    /// </summary>
    internal static ArbiterProviderConfig ApplyUserProviderOverride(
        ArbiterProviderConfig repository,
        ArbiterProviderYaml? userProvider)
    {
        ArgumentNullException.ThrowIfNull(repository);
        if (userProvider is null)
            return repository;

        ArbiterProviderKind kind = repository.Kind;
        if (userProvider.Kind is not null)
            kind = ParseProviderKind(userProvider.Kind);

        return new ArbiterProviderConfig(
            kind,
            userProvider.Endpoint ?? repository.Endpoint,
            userProvider.Model ?? repository.Model,
            userProvider.TimeoutMs ?? repository.TimeoutMs);
    }

    /// <summary>
    /// Loads the product defaults from the embedded role rules files, one per role folder.
    /// </summary>
    /// <remarks>
    /// The rules are split by role so a role folder can be overridden where its rules are
    /// read. The reader merges the three into the one set the evaluator sees; a file that
    /// fails to parse or an empty set is a build error, because a partial shipped catalogue
    /// would silently stop enforcing rules.
    /// </remarks>
    internal static ArbiterConfig LoadEmbeddedDefaults() => ArbiterEmbeddedDefaultsLoader.Load(EmbeddedRulesResources);

    /// <summary>
    /// Reads the host's role folders over <paramref name="shipped"/> and adds every declared technology's folder.
    /// </summary>
    /// <remarks>
    /// A folder file that cannot be read, or that holds a rule the Arbiter cannot use, is reported and skipped: the
    /// shipped rules for that folder stay in force, so a broken folder narrows nothing and widens nothing. An empty
    /// file is valid and adds nothing. A technology folder's rules carry that folder's name, and the parent map says
    /// which technology each one builds on, so the evaluator can judge an event by its task's technology. The host's
    /// <c>arbiter.rules</c> settings are applied by the caller after this, so they win over a folder.
    /// </remarks>
    /// <param name="shipped">The shipped rules the host folders override and the technology folders extend.</param>
    /// <param name="request">The repository, docs roots and task technologies to read.</param>
    internal static (IReadOnlyList<ArbiterRule> Rules,
        IReadOnlyList<Diagnostic> Findings,
        IReadOnlyList<string> TestFilePatterns,
        IReadOnlyList<ArbiterLensPathEntry> LensPaths,
        IReadOnlyDictionary<string, string> Parents) LoadRuleFolders(
        IReadOnlyList<ArbiterRule> shipped,
        RuleFolderRequest request)
    {
        ArgumentNullException.ThrowIfNull(shipped);
        ArgumentNullException.ThrowIfNull(request);

        List<ArbiterRule> rules = [.. shipped];
        List<Diagnostic> findings = [];
        List<string> testFilePatterns = [];
        List<ArbiterLensPathEntry> lensPaths = [];
        Dictionary<string, string> parents = new(StringComparer.Ordinal);
        HashSet<string> applied = new(StringComparer.Ordinal);
        IReadOnlySet<string> shippedIds = new HashSet<string>(
            shipped.Select(rule => rule.Id), StringComparer.Ordinal);

        foreach (string role in RoleFolders)
        {
            if (applied.Add(role))
                TryApplyFolder(rules, request, role, technology: null, shippedIds, findings, testFilePatterns, lensPaths);
        }

        foreach (string technology in request.Technologies
                     .Where(name => !string.IsNullOrWhiteSpace(name))
                     .Select(name => name.Trim())
                     .Distinct(StringComparer.Ordinal))
        {
            List<string> chain = FolderChain(request, technology, findings);
            for (int index = 1; index < chain.Count; index++)
            {
                if (!string.Equals(chain[index], chain[index - 1], StringComparison.Ordinal))
                    parents[chain[index]] = chain[index - 1];
            }

            foreach (string folder in chain)
            {
                if (applied.Add(folder))
                    TryApplyFolder(rules, request, folder, folder, shippedIds, findings, testFilePatterns, lensPaths);
            }
        }

        return (rules, findings, testFilePatterns, lensPaths, parents);
    }

    /// <summary>
    /// The folders to read for <paramref name="technology"/>, root parent first so a child's rule wins on a shared id.
    /// </summary>
    /// <remarks>
    /// The parent is the one the folder's standard names in <c>builds-on</c>, whether or not the host listed it. A
    /// missing parent or a cycle is a finding, never an exception: the chain stops there and the folders found so far
    /// are read.
    /// </remarks>
    private static List<string> FolderChain(RuleFolderRequest request, string technology, List<Diagnostic> findings)
    {
        List<string> chain = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        string current = technology;
        string? namedBy = null;

        while (true)
        {
            if (!seen.Add(current))
            {
                findings.Add(new Diagnostic(
                    RuleValidator.RuleFolderCycle,
                    Severity.Error,
                    $"The standards' builds-on chain cycles back to '{current}', so the Arbiter stops reading parents there.",
                    current,
                    namedBy,
                    "Remove the cycle from the standards' builds-on keys."));
                break;
            }

            chain.Add(current);

            (string Path, string Text)? standard = FindStandardFile(request, current);
            if (standard is null)
                break;

            string? parent = BuildsOnOf(standard.Value.Text);
            if (parent is null)
                break;

            if (!ConfigSlug.IsValid(parent))
            {
                findings.Add(new Diagnostic(
                    RuleValidator.MissingRuleFolderParent,
                    Severity.Warning,
                    $"'{Path.GetFileName(standard.Value.Path)}' names '{parent}' as its builds-on parent, but that is not a technology folder name, so its Arbiter rules are not read.",
                    parent,
                    standard.Value.Path,
                    "Name a declared technology, or remove the builds-on key."));
                break;
            }

            if (FindStandardFile(request, parent) is null)
            {
                findings.Add(new Diagnostic(
                    RuleValidator.MissingRuleFolderParent,
                    Severity.Warning,
                    $"'{Path.GetFileName(standard.Value.Path)}' names '{parent}' as its builds-on parent, but that folder has no standard, so its Arbiter rules are not read.",
                    parent,
                    standard.Value.Path,
                    "Add the parent's standard, or remove the builds-on key."));
                break;
            }

            namedBy = standard.Value.Path;
            current = parent;
        }

        chain.Reverse();
        return chain;
    }

    /// <summary>The first docs root that holds a scope folder's standard, with its text, or null.</summary>
    private static (string Path, string Text)? FindStandardFile(RuleFolderRequest request, string name)
    {
        if (request.ReadFile is null || !ConfigSlug.IsValid(name))
            return null;

        foreach (string docsRoot in request.DocsRoots)
        {
            if (string.IsNullOrWhiteSpace(docsRoot))
                continue;

            string path = Path.Combine(
                request.RepositoryRoot,
                docsRoot,
                DocsLayout.Standards,
                name,
                $"{name}{DocsLayout.StandardsSuffix}");
            try
            {
                string? text = request.ReadFile(path);
                if (text is not null)
                    return (path, text);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>The <c>builds-on</c> parent a standard's frontmatter names, or null when it names none.</summary>
    private static string? BuildsOnOf(string standardText)
    {
        FrontmatterReadResult frontmatter = MarkdownFrontmatterReader.Read(standardText);
        if (!frontmatter.HasFrontmatter || string.IsNullOrWhiteSpace(frontmatter.Yaml))
            return null;

        try
        {
            StandardBuildsOnYaml? document =
                MarkdownFrontmatterReader.Deserializer.Deserialize<StandardBuildsOnYaml>(frontmatter.Yaml);
            string? parent = document?.BuildsOn?.Trim();
            return string.IsNullOrEmpty(parent) ? null : parent;
        }
        catch (YamlException)
        {
            return null;
        }
    }

    private static void TryApplyFolder(
        List<ArbiterRule> rules,
        RuleFolderRequest request,
        string name,
        string? technology,
        IReadOnlySet<string> shippedIds,
        List<Diagnostic> findings,
        List<string> testFilePatterns,
        List<ArbiterLensPathEntry> lensPaths)
    {
        FolderRulesSource? source = FindFolderRulesFile(request, name);
        if (source is null)
            return;

        FolderRulesSource file = source.Value;
        if (file.Text is null)
        {
            findings.Add(UnreadableFolderFile(file.Path, file.ReadError ?? "the file could not be read"));
            return;
        }

        if (!TryReadFolderRules(file.Path, file.Text, rules, shippedIds, out FolderRulesDocument? document, out IReadOnlyList<Diagnostic> fileFindings))
        {
            findings.AddRange(fileFindings);
            return;
        }

        findings.AddRange(fileFindings);
        testFilePatterns.AddRange(document.TestFilePatterns);
        lensPaths.AddRange(document.LensPaths);

        List<ArbiterRule> loaded = document.Rules;
        if (loaded.Count == 0)
            return;

        if (technology is not null)
        {
            loaded = [.. loaded.Select(rule => rule.Technology is null ? rule with { Technology = technology } : rule)];
        }

        foreach (IGrouping<string, ArbiterRule> group in loaded.GroupBy(rule => rule.Id, StringComparer.Ordinal))
        {
            if (!shippedIds.Contains(group.Key))
                continue;

            bool disabled = group.All(rule => !rule.Enabled);
            string effect = disabled ? "disables" : technology is null ? "replaces" : "overrides";
            string scope = technology is null ? string.Empty : $" for technology '{technology}'";
            findings.Add(new Diagnostic(
                RuleValidator.ShippedRuleOverride,
                Severity.Info,
                $"'{file.Path}' {effect} shipped rule '{group.Key}'{scope}.",
                group.Key,
                file.Path,
                "No rule is locked: the folder's declaration takes effect for its scope. Remove it to use the shipped rule."));
        }

        ReplaceRules(rules, loaded, technology);
    }

    /// <summary>
    /// The first of the docs roots that holds the folder's rules file, with its text or the reason it could not be
    /// read. Null when none does, or when the caller supplied no reader because it has no repository.
    /// </summary>
    /// <remarks>
    /// A reader failure is a finding, never an exception: an unreadable file must leave the rest of the configuration
    /// loading, with the shipped rules still enforced for that folder.
    /// </remarks>
    private static FolderRulesSource? FindFolderRulesFile(RuleFolderRequest request, string name)
    {
        if (request.ReadFile is null || !ConfigSlug.IsValid(name))
            return null;

        foreach (string docsRoot in request.DocsRoots)
        {
            if (string.IsNullOrWhiteSpace(docsRoot))
                continue;

            string path = Path.Combine(
                request.RepositoryRoot,
                docsRoot,
                DocsLayout.Standards,
                name,
                $"{name}{DocsLayout.ArbiterRulesSuffix}");
            try
            {
                string? text = request.ReadFile(path);
                if (text is not null)
                    return new FolderRulesSource(path, text, null);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return new FolderRulesSource(path, null, ex.Message);
            }
        }

        return null;
    }

    /// <summary>
    /// Parses one folder's rules file text. Returns false when the file must not be applied, with the findings that say
    /// why; an empty file returns true with no rules. Any failure — a parse error, an empty rule entry, or anything
    /// else the YAML reader raises — is one finding, so one bad file never takes the configuration down with it.
    /// </summary>
    private static bool TryReadFolderRules(
        string path,
        string text,
        IReadOnlyList<ArbiterRule> knownRules,
        IReadOnlySet<string> shippedIds,
        [NotNullWhen(true)] out FolderRulesDocument? result,
        out IReadOnlyList<Diagnostic> findings)
    {
        result = null;
        List<Diagnostic> collected = [];
        findings = collected;
        string folder = Path.GetFileName(Path.GetDirectoryName(path)) ?? path;

        try
        {
            ArbiterDefaultRulesYaml? document = MarkdownFrontmatterReader.Deserializer.Deserialize<ArbiterDefaultRulesYaml>(text);
            ReportUnknownKeys(path, text, collected);

            List<ArbiterRule> converted = [];
            HashSet<string> seenIds = new(StringComparer.Ordinal);
            foreach (ArbiterRuleYaml? entry in document?.Rules ?? [])
            {
                if (entry is null)
                {
                    collected.Add(new Diagnostic(
                        RuleValidator.RuleFolderInvalid,
                        Severity.Error,
                        $"'{path}' has an empty rule entry, so the shipped rules are used for '{folder}'.",
                        folder,
                        path,
                        "Give every entry under 'rules:' an id, or remove the entry."));
                    return false;
                }

                if (!TryConvertRules(entry, out IReadOnlyList<ArbiterRule>? entryRules, out string? error))
                {
                    collected.Add(new Diagnostic(
                        RuleValidator.RuleFolderInvalid,
                        Severity.Error,
                        $"'{path}' holds an invalid rule, so the shipped rules are used for '{folder}': {error}",
                        entry.Id?.Trim() ?? folder,
                        path,
                        "Fix the rule, or remove the file to use the shipped rules for the folder."));
                    return false;
                }

                Diagnostic? guard = FolderEntryGuard(path, entry, shippedIds);
                if (guard is not null)
                {
                    collected.Add(guard);
                    return false;
                }

                string id = entry.Id?.Trim() ?? string.Empty;
                if (id.Length > 0 && !seenIds.Add(id))
                {
                    collected.Add(new Diagnostic(
                        RuleValidator.DuplicateFolderRule,
                        Severity.Warning,
                        $"'{path}' declares rule '{id}' more than once. The last declaration is used.",
                        id,
                        path,
                        "Remove the earlier declaration."));
                }

                // Replace in place, so a repeated id takes the position of its first declaration and the last
                // declaration's content, exactly as a later file overrides an earlier one.
                ReplaceRules(converted, entryRules);
            }

            foreach (Diagnostic diagnostic in RuleValidator.ValidateRuleFile(converted, knownRules, path))
            {
                if (diagnostic.Severity != Severity.Error)
                    continue;

                collected.Add(diagnostic);
                return false;
            }

            result = new FolderRulesDocument(
                converted,
                document?.TestFilePatterns is null
                    ? []
                    : [.. document.TestFilePatterns
                        .Where(pattern => !string.IsNullOrWhiteSpace(pattern))
                        .Select(pattern => pattern.Trim())],
                document?.LensPaths is null
                    ? []
                    : [.. document.LensPaths
                        .Where(entry => !string.IsNullOrWhiteSpace(entry.Lens))
                        .Select(entry => new ArbiterLensPathEntry(
                            entry.Lens?.Trim() ?? string.Empty,
                            entry.NotApplicableWhenAllMatch is null ? [] : [.. entry.NotApplicableWhenAllMatch]))]);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            collected.Add(UnreadableFolderFile(path, ex.Message));
            return false;
        }
    }

    /// <summary>
    /// The guards <c>arbiter.rules</c> applies to a host rule entry, applied to a folder file's entry: a reserved id
    /// prefix, a rule-level <c>for-each</c>, and an effect only shipped rules may use. A violation drops the file, as a
    /// violation in <c>arbiter.rules</c> refuses the configuration.
    /// </summary>
    private static Diagnostic? FolderEntryGuard(string path, ArbiterRuleYaml entry, IReadOnlySet<string> shippedIds)
    {
        string id = entry.Id?.Trim() ?? string.Empty;
        if (id.Length == 0)
            return null;

        if (!shippedIds.Contains(id) && id.StartsWith(ShippedIdPrefix, StringComparison.Ordinal))
        {
            return new Diagnostic(
                RuleValidator.DuplicateOrReservedId,
                Severity.Error,
                $"'{path}' declares '{id}', which uses the reserved '{ShippedIdPrefix}' prefix. A folder replaces a shipped rule by its id, or declares its own id without that prefix.",
                id,
                path,
                "Give the rule an id without the reserved prefix.");
        }

        if (entry.ForEach is not null)
        {
            return new Diagnostic(
                RuleValidator.SavingsValueInvalid,
                Severity.Error,
                $"'{path}' sets for-each on '{id}' at rule level. List iteration belongs inside an ask.",
                id,
                path,
                "Move for-each inside the ask, or remove it.");
        }

        if (entry.Effects is not null)
        {
            foreach ((string answer, string effect) in entry.Effects)
            {
                if (!ShippedOnlyEffects.Contains(effect))
                    continue;

                return new Diagnostic(
                    RuleValidator.SavingsValueInvalid,
                    Severity.Error,
                    $"'{path}' maps '{answer}' to '{effect}' on '{id}', an effect only shipped rules may use.",
                    id,
                    path,
                    "Use an effect the rule's trigger family allows, such as allow or escalate.");
            }
        }

        return null;
    }

    /// <summary>
    /// Reports a key at top level or in a rule entry that the folder rules shape does not have, so a typo such as
    /// <c>rule:</c> is visible rather than silently ignored. The key is ignored; the rest of the file still loads.
    /// </summary>
    private static void ReportUnknownKeys(string path, string text, List<Diagnostic> found)
    {
        YamlStream stream = new();
        stream.Load(new StringReader(text));
        if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlMappingNode root)
            return;

        HashSet<string> reported = new(StringComparer.Ordinal);
        foreach ((YamlNode node, YamlNode value) in root.Children)
        {
            if (node is not YamlScalarNode { Value: string key })
                continue;

            if (!FolderTopLevelKeys.Contains(key))
            {
                if (reported.Add("top:" + key))
                    found.Add(UnknownKey(path, "top-level", key));
                continue;
            }

            if (!string.Equals(key, "rules", StringComparison.Ordinal) || value is not YamlSequenceNode rules)
                continue;

            foreach (YamlNode item in rules.Children)
            {
                if (item is not YamlMappingNode mapping)
                    continue;

                foreach (YamlNode ruleKeyNode in mapping.Children.Keys)
                {
                    if (ruleKeyNode is not YamlScalarNode { Value: string ruleKey })
                        continue;
                    if (FolderRuleKeys.Contains(ruleKey))
                        continue;

                    if (reported.Add("rule:" + ruleKey))
                        found.Add(UnknownKey(path, "rule", ruleKey));
                }
            }
        }
    }

    private static Diagnostic UnknownKey(string path, string scope, string key) =>
        new(
            RuleValidator.UnknownRuleFolderKey,
            Severity.Warning,
            $"'{path}' has an unknown {scope} key '{key}'.",
            key,
            path,
            "Check the key against the rule file shape: rules, test-file-patterns and lens-paths at top level.");

    private static Diagnostic UnreadableFolderFile(string path, string cause) =>
        new(
            RuleValidator.RuleFolderInvalid,
            Severity.Error,
            $"'{path}' could not be read as an Arbiter rules file, so the shipped rules are used for its folder: {cause}",
            Path.GetFileName(Path.GetDirectoryName(path)) ?? path,
            path,
            "Fix the file, or remove it to use the shipped rules for the folder.");

    /// <summary>
    /// Replaces every rule of the loaded ids with the loaded rules, keeping the position of the first replaced rule so
    /// the shipped order survives an override. An id the set does not hold is appended.
    /// </summary>
    /// <summary>
    /// Replaces the rules of the loaded ids, keeping their first position. A technology folder's declaration
    /// (<paramref name="technology"/> not null) replaces only the rules for that same technology, so an earlier
    /// role-folder or other-technology rule of that id stays in force for every other technology; the scoped
    /// declaration shadows it only where the technology matches.
    /// </summary>
    private static void ReplaceRules(
        List<ArbiterRule> rules,
        IReadOnlyList<ArbiterRule> loaded,
        string? technology = null)
    {
        HashSet<string> ids = new(loaded.Select(rule => rule.Id), StringComparer.Ordinal);
        int index = rules.FindIndex(rule => ids.Contains(rule.Id));
        List<ArbiterRule> kept = technology is null
            ? [.. rules.Where(rule => !ids.Contains(rule.Id))]
            : [.. rules.Where(rule => !ids.Contains(rule.Id)
                || !string.Equals(rule.Technology, technology, StringComparison.Ordinal))];
        if (index < 0)
            index = kept.Count;

        kept.InsertRange(Math.Min(index, kept.Count), loaded);
        rules.Clear();
        rules.AddRange(kept);
    }

    /// <summary>
    /// Converts one rule entry to <see cref="ArbiterRule"/> objects — one per trigger,
    /// since a rule may run on several triggers under one permanent id — returning
    /// false with an explanation when the entry is malformed. Total: the validator
    /// reports the explanation as <c>KW-ARB-CONFIG-001</c> instead of throwing.
    /// </summary>
    internal static bool TryConvertRules(
        ArbiterRuleYaml entry,
        [NotNullWhen(true)] out IReadOnlyList<ArbiterRule>? rules,
        out string? error)
    {
        ArgumentNullException.ThrowIfNull(entry);
        rules = null;

        string id = entry.Id?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(id))
        {
            error = "arbiter.rules has an entry with no id. Every rule needs one.";
            return false;
        }

        if (!TryConvertTriggers(id, entry.Trigger, out IReadOnlyList<string>? triggers, out error))
            return false;
        if (string.IsNullOrWhiteSpace(entry.Question))
        {
            error = $"rule '{id}' has no question. A rule states the question it answers.";
            return false;
        }

        string question = entry.Question.Trim();
        if (entry.Answers is null || entry.Answers.Count == 0)
        {
            error = $"rule '{id}' declares no answers. List the answers the rule may produce.";
            return false;
        }

        List<string> answers = entry.Answers;
        if (answers.Any(string.IsNullOrWhiteSpace) || answers.Distinct(StringComparer.Ordinal).Count() != answers.Count)
        {
            error = $"rule '{id}' has blank or duplicate answers. Answers must be distinct non-empty names.";
            return false;
        }

        if (entry.Decide is not null)
        {
            List<RuleDecideClause> clauses = new(entry.Decide.Count);
            foreach (ArbiterDecideClauseYaml clause in entry.Decide)
            {
                if (clause is null || string.IsNullOrWhiteSpace(clause.Answer))
                {
                    error = $"rule '{id}' has a decide entry with no answer.";
                    return false;
                }

                string answer = clause.Answer.Trim();
                if (!answers.Contains(answer, StringComparer.Ordinal))
                {
                    error = $"rule '{id}' answers '{clause.Answer}' in decide but does not declare it in answers.";
                    return false;
                }

                if (!TryConvertWhen(clause.When, out RulePredicate? predicate, out string? whenError))
                {
                    error = $"rule '{id}': {whenError}";
                    return false;
                }

                clauses.Add(new RuleDecideClause(predicate, answer));
            }

            if (clauses.Count == 0)
            {
                error = $"rule '{id}' declares an empty decide list. Omit decide or give it clauses.";
                rules = null;
                return false;
            }

            return FinishRules(id, triggers, question, answers, entry, clauses, out rules, out error);
        }

        return FinishRules(id, triggers, question, answers, entry, null, out rules, out error);
    }

    private static bool TryConvertTriggers(
        string id,
        object? trigger,
        [NotNullWhen(true)] out IReadOnlyList<string>? triggers,
        out string? error)
    {
        triggers = null;
        List<string> names = trigger switch
        {
            string single => string.IsNullOrWhiteSpace(single) ? [] : [single.Trim()],
            System.Collections.IEnumerable sequence and not string =>
                sequence.Cast<object?>()
                    .Select(item => item?.ToString()?.Trim() ?? string.Empty)
                    .ToList(),
            _ => [],
        };

        if (names.Count == 0 || names.Any(string.IsNullOrWhiteSpace))
        {
            error = $"rule '{id}' has no trigger. Use one of: {string.Join(", ", ArbiterTriggerFamilies.KnownTriggers)}.";
            return false;
        }

        foreach (string name in names)
        {
            if (!IsKnownTrigger(name, out string? triggerError))
            {
                error = triggerError;
                return false;
            }
        }

        triggers = names.Distinct(StringComparer.Ordinal).ToList();
        error = null;
        return true;
    }

    /// <summary>
    /// Reports why a shipped-rule override entry is invalid, or null when the entry
    /// only tunes overridable fields. Anything else must become a host rule.
    /// </summary>
    internal static string? FindOverrideViolation(ArbiterRuleYaml entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        string id = entry.Id?.Trim() ?? string.Empty;

        if (entry.Trigger is not null ||
            entry.Question is not null ||
            entry.Answers is not null ||
            entry.Decide is not null ||
            entry.Ask is not null ||
            entry.ForEach is not null)
        {
            return $"[{RuleValidator.DuplicateOrReservedId}] rule '{id}' sets a field only host rules may set. " +
                "A shipped rule tunes only enabled, confidence-at-least / probability-below and effects; " +
                "add a host rule for anything else.";
        }

        if (entry.ConfidenceAtLeast is { } confidence && (confidence is <= 0 or > 1))
            return $"[{RuleValidator.MalformedSection}] rule '{id}' confidence-at-least must be within (0, 1].";

        if (entry.ProbabilityBelow is { } probability && (probability is < 0 or >= 1))
            return $"[{RuleValidator.MalformedSection}] rule '{id}' probability-below must be within [0, 1).";

        return null;
    }

    private static bool FinishRules(
        string id,
        IReadOnlyList<string> triggers,
        string question,
        List<string> answers,
        ArbiterRuleYaml entry,
        List<RuleDecideClause>? clauses,
        [NotNullWhen(true)] out IReadOnlyList<ArbiterRule>? rules,
        out string? error)
    {
        RuleAsk? ask = null;
        if (entry.Ask is not null)
        {
            if (!TryConvertAsk(id, entry.Ask, out ask, out error))
            {
                rules = null;
                return false;
            }
        }

        // Coverage is the validator's complaint (KW-ARB-CONFIG-004); the loader stays
        // lenient so that `validate` can report every finding at once instead of the
        // load failing on the first incomplete rule.
        Dictionary<string, string> effects = new(StringComparer.Ordinal);
        if (entry.Effects is not null)
        {
            foreach ((string answer, string effect) in entry.Effects)
            {
                if (!answers.Contains(answer, StringComparer.Ordinal))
                {
                    error = $"rule '{id}' maps an effect for undeclared answer '{answer}'.";
                    rules = null;
                    return false;
                }

                effects[answer] = effect;
            }
        }

        rules = triggers.Select(trigger => new ArbiterRule(
            id,
            trigger,
            question,
            [.. answers],
            new Dictionary<string, string>(effects, StringComparer.Ordinal),
            clauses,
            ask,
            entry.Enabled ?? true,
            entry.Shadow ?? false)).ToList();
        error = null;
        return true;
    }

    private static bool TryConvertAsk(
        string id,
        ArbiterAskYaml ask,
        [NotNullWhen(true)] out RuleAsk? result,
        out string? error)
    {
        result = null;

        string? askType = ask.Type;
        if (askType is not ("choice" or "score" or "noul"))
        {
            error = $"rule '{id}' ask type '{askType}' is not supported. Use choice, score or noul.";
            return false;
        }

        if (ask.State is null || ask.State.Count == 0)
        {
            error = $"rule '{id}' ask declares no state. State maps named fields to facts, and to facts only.";
            return false;
        }

        if (ask.ConfidenceAtLeast is { } confidence && (confidence is <= 0 or > 1))
        {
            error = $"rule '{id}' confidence-at-least must be within (0, 1].";
            return false;
        }

        if (ask.ProbabilityBelow is { } probability && (probability is < 0 or >= 1))
        {
            error = $"rule '{id}' probability-below must be within [0, 1).";
            return false;
        }

        result = new RuleAsk(
            askType,
            new Dictionary<string, string>(ask.State, StringComparer.Ordinal),
            ask.Criteria is null ? null : new Dictionary<string, string>(ask.Criteria, StringComparer.Ordinal),
            ask.Levels is null ? null : [.. ask.Levels],
            ask.Question,
            ask.InstructionsFrom,
            ask.ConfidenceAtLeast,
            ask.ProbabilityBelow,
            ask.When,
            ask.TunedFor is null ? null : [.. ask.TunedFor],
            ask.ForEach);
        error = null;
        return true;
    }

    private static bool TryConvertWhen(
        ArbiterWhenYaml? when,
        [NotNullWhen(true)] out RulePredicate? predicate,
        out string? error)
    {
        predicate = null;
        if (when is null)
        {
            error = "a decide entry has no when predicate.";
            return false;
        }

        bool hasAll = when.All is not null;
        bool hasAny = when.Any is not null;
        bool hasNot = when.Not is not null;
        int combinators = (hasAll ? 1 : 0) + (hasAny ? 1 : 0) + (hasNot ? 1 : 0);
        bool hasLeaf = when.Exists is not null || when.Equals is not null || when.In is not null ||
            when.Matches is not null || when.SubsetOf is not null || when.Intersects is not null || when.Count is not null;

        if (combinators > 1 || (combinators == 1 && hasLeaf))
        {
            error = "a when names either one combinator (all, any, not) or one fact and one operator, not both.";
            return false;
        }

        if (hasAll || hasAny)
            return TryConvertCombinator(when, hasAll, out predicate, out error);

        if (hasNot)
        {
            if (!TryConvertWhen(when.Not, out RulePredicate? child, out error))
                return false;
            predicate = RulePredicate.Not(child);
            error = null;
            return true;
        }

        return TryConvertLeaf(when, out predicate, out error);
    }

    /// <summary>Converts an <c>all</c> or <c>any</c> combinator's children into their combined predicate.</summary>
    private static bool TryConvertCombinator(
        ArbiterWhenYaml when,
        bool hasAll,
        [NotNullWhen(true)] out RulePredicate? predicate,
        out string? error)
    {
        predicate = null;
        List<ArbiterWhenYaml> children = (hasAll ? when.All : when.Any)
            ?? throw new InvalidOperationException("An all/any combinator has no child list.");
        if (children.Count == 0)
        {
            error = "an all/any combinator needs at least one child predicate.";
            return false;
        }

        List<RulePredicate> childPredicates = new(children.Count);
        foreach (ArbiterWhenYaml child in children)
        {
            if (!TryConvertWhen(child, out RulePredicate? childPredicate, out error))
                return false;
            childPredicates.Add(childPredicate);
        }

        predicate = hasAll ? RulePredicate.All([.. childPredicates]) : RulePredicate.Any([.. childPredicates]);
        error = null;
        return true;
    }

    /// <summary>Converts a single fact-and-operator predicate.</summary>
    private static bool TryConvertLeaf(
        ArbiterWhenYaml when,
        [NotNullWhen(true)] out RulePredicate? predicate,
        out string? error)
    {
        predicate = null;
        if (string.IsNullOrWhiteSpace(when.Fact))
        {
            error = "a when names one fact and one operator; the fact is missing.";
            return false;
        }

        string fact = when.Fact.Trim();
        int operators = (when.Exists is not null ? 1 : 0) + (when.Equals is not null ? 1 : 0) +
            (when.In is not null ? 1 : 0) + (when.Matches is not null ? 1 : 0) +
            (when.SubsetOf is not null ? 1 : 0) + (when.Intersects is not null ? 1 : 0) +
            (when.Count is not null ? 1 : 0);
        if (operators != 1)
        {
            error = $"when on fact '{fact}' must name exactly one operator.";
            return false;
        }

        if (when.Exists is not null)
        {
            predicate = RulePredicate.Exists(fact, when.Exists.Value);
            error = null;
            return true;
        }

        if (when.Count is not null)
        {
            if (!TryConvertCountOperand(fact, when.Count, out RuleOperand? operand, out error))
                return false;
            predicate = RulePredicate.Count(fact, operand);
            error = null;
            return true;
        }

        object? raw = when.Equals ?? when.In ?? when.Matches ?? when.SubsetOf ?? when.Intersects;
        if (!TryConvertOperand(fact, raw, out RuleOperand? converted, out error))
            return false;

        predicate = when.Equals is not null ? RulePredicate.Equals(fact, converted)
            : when.In is not null ? RulePredicate.In(fact, converted)
            : when.Matches is not null ? RulePredicate.Matches(fact, converted)
            : when.SubsetOf is not null ? RulePredicate.SubsetOf(fact, converted)
            : RulePredicate.Intersects(fact, converted);
        error = null;
        return true;
    }

    private static bool TryConvertCountOperand(
        string fact,
        object count,
        [NotNullWhen(true)] out RuleOperand? operand,
        out string? error)
    {
        operand = null;
        switch (count)
        {
            case int expected:
                operand = RuleOperand.Literal(expected);
                error = null;
                return true;
            case long expectedLong when expectedLong >= int.MinValue && expectedLong <= int.MaxValue:
                operand = RuleOperand.Literal((int)expectedLong);
                error = null;
                return true;
            case string text when int.TryParse(text, out int parsed):
                operand = RuleOperand.Literal(parsed);
                error = null;
                return true;
            case string text when !string.IsNullOrWhiteSpace(text):
                // A fact reference resolving to an integer at evaluation time.
                operand = RuleOperand.Fact(text.Trim());
                error = null;
                return true;
            default:
                error = $"when on fact '{fact}' count must be an integer or a fact name.";
                return false;
        }
    }

    private static bool TryConvertOperand(
        string fact,
        object? raw,
        [NotNullWhen(true)] out RuleOperand? operand,
        out string? error)
    {
        operand = null;
        switch (raw)
        {
            case null:
                error = $"when on fact '{fact}' has no operand.";
                return false;
            case string text when IsFactOperand(text):
                operand = RuleOperand.Fact(text);
                error = null;
                return true;
            case string text:
                // YamlDotNet resolves untyped scalars to strings, so a predicate
                // written `equals: false` or `count: 0` arrives as text. Coerce the
                // unambiguous scalar shapes back; anything else stays a literal.
                operand = RuleOperand.Literal(CoerceScalar(text));
                error = null;
                return true;
            case bool or int or long or double:
                operand = RuleOperand.Literal(raw);
                error = null;
                return true;
            case System.Collections.IEnumerable sequence and not string:
                List<object?> items = [];
                foreach (object? item in sequence)
                {
                    if (item is string || item is bool || item is int || item is long || item is double)
                    {
                        items.Add(item);
                    }
                    else
                    {
                        error = $"when on fact '{fact}' lists only scalar operands.";
                        return false;
                    }
                }

                operand = RuleOperand.Literal(items);
                error = null;
                return true;
            default:
                error = $"when on fact '{fact}' has a mapping operand where a literal or fact name belongs.";
                return false;
        }
    }

    /// <summary>
    /// A string operand names another fact when it is one the triggers supply (or a
    /// step-0 answer reference); otherwise it is a literal. Dotted names that no
    /// trigger supplies stay literals so a glob such as <c>src/**</c> is never
    /// mistaken for a reference.
    /// </summary>
    private static bool IsFactOperand(string text) =>
        ArbiterTriggerCatalog.AllFacts.Contains(text) || ArbiterTriggerCatalog.IsAnswerRef(text);

    /// <summary>
    /// Coerces an untyped scalar back to its predicate shape. Only booleans and
    /// integers are unambiguous: a dotted numeric such as a version stays a string
    /// rather than risking a mistyped comparison.
    /// </summary>
    private static object CoerceScalar(string text)
    {
        if (bool.TryParse(text, out bool boolean))
            return boolean;
        if (int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int integer))
            return integer;
        if (long.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long longer))
            return longer;
        return text;
    }

    private static bool IsKnownTrigger(string trigger, out string? error)
    {
        try
        {
            ArbiterTriggerFamilies.ForTrigger(trigger);
            error = null;
            return true;
        }
        catch (ArgumentException exception)
        {
            error = $"rule trigger '{trigger}' is not known. {exception.Message}";
            return false;
        }
    }

    private static ArbiterRule ApplyOverride(ArbiterRule shipped, ArbiterRuleYaml entry)
    {
        RuleAsk? ask = shipped.Ask;
        if (ask is not null && (entry.ConfidenceAtLeast is not null || entry.ProbabilityBelow is not null))
        {
            ask = ask with
            {
                ConfidenceAtLeast = entry.ConfidenceAtLeast ?? ask.ConfidenceAtLeast,
                ProbabilityBelow = entry.ProbabilityBelow ?? ask.ProbabilityBelow,
            };
        }

        Dictionary<string, string> effects = new(shipped.Effects, StringComparer.Ordinal);
        if (entry.Effects is not null)
        {
            foreach ((string answer, string effect) in entry.Effects)
                effects[answer] = effect;
        }

        return shipped with
        {
            Enabled = entry.Enabled ?? shipped.Enabled,
            Shadow = entry.Shadow ?? shipped.Shadow,
            Ask = ask,
            Effects = effects,
        };
    }

    /// <summary>
    /// Refuses the savings-only fields on a host rule: list iteration at rule level, and the effects
    /// the savings families reserve for shipped rules. Each refusal is <c>KW-ARB-CONFIG-015</c>.
    /// </summary>
    private static void CheckHostSavingsFields(string id, ArbiterRuleYaml entry)
    {
        if (entry.ForEach is not null)
        {
            throw new YamlException(
                $"[{RuleValidator.SavingsValueInvalid}] host rule '{id}' sets for-each at rule level. List iteration belongs inside an ask, and only shipped rules may use it.");
        }

        if (entry.Effects is null)
            return;

        foreach ((string answer, string effect) in entry.Effects)
        {
            if (ShippedOnlyEffects.Contains(effect))
            {
                throw new YamlException(
                    $"[{RuleValidator.SavingsValueInvalid}] host rule '{id}' maps '{answer}' to '{effect}', an effect only shipped rules may use.");
            }
        }
    }


    private static ArbiterProviderConfig MergeProvider(ArbiterProviderConfig defaults, ArbiterProviderYaml? section)
    {
        if (section is null)
            return defaults;

        ArbiterProviderKind kind = defaults.Kind;
        if (section.Kind is not null)
            kind = ParseProviderKind(section.Kind);

        int timeoutMs = section.TimeoutMs ?? defaults.TimeoutMs;
        if (timeoutMs <= 0)
            throw new YamlException("arbiter.provider.timeout-ms must be greater than zero.");
        if (timeoutMs > 600_000)
            throw new YamlException("arbiter.provider.timeout-ms must be at most 600000 ms (ten minutes).");

        return new ArbiterProviderConfig(
            kind,
            section.Endpoint ?? defaults.Endpoint,
            section.Model ?? defaults.Model,
            timeoutMs);
    }

    private static ArbiterProviderKind ParseProviderKind(string kind) =>
        kind.Trim().ToUpperInvariant() switch
        {
            "NONE" => ArbiterProviderKind.None,
            "SYSTEMONE" => ArbiterProviderKind.Systemone,
            _ => throw new YamlException(
                $"arbiter.provider.kind '{kind}' is not supported. Use none or systemone."),
        };

    internal static IReadOnlyList<ArbiterLensPathEntry> ParseLensPaths(List<ArbiterLensPathYaml>? entries)
    {
        if (entries is null)
            return [];
        return entries.Select(entry => new ArbiterLensPathEntry(
            entry.Lens ?? string.Empty,
            entry.NotApplicableWhenAllMatch is null ? [] : [.. entry.NotApplicableWhenAllMatch])).ToList();
    }

    /// <summary>The shipped test patterns plus the folder files' patterns, in order, without repeats.</summary>
    private static IReadOnlyList<string> MergeTestFilePatterns(
        IReadOnlyList<string> defaults,
        IReadOnlyList<string> folderPatterns) =>
        folderPatterns.Count == 0
            ? defaults
            : [.. defaults.Concat(folderPatterns).Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// The shipped lens paths plus the folder files' entries. A folder entry for a lens the defaults already hold replaces
    /// that row, so a host can correct a lens's applicability where it declares the lens's rules.
    /// </summary>
    private static IReadOnlyList<ArbiterLensPathEntry> MergeLensPaths(
        IReadOnlyList<ArbiterLensPathEntry> defaults,
        IReadOnlyList<ArbiterLensPathEntry> folderPaths)
    {
        if (folderPaths.Count == 0)
            return defaults;

        List<ArbiterLensPathEntry> merged = [.. defaults];
        foreach (ArbiterLensPathEntry entry in folderPaths)
        {
            int index = merged.FindIndex(existing => string.Equals(existing.Lens, entry.Lens, StringComparison.Ordinal));
            if (index < 0)
                merged.Add(entry);
            else
                merged[index] = entry;
        }

        return merged;
    }
}

/// <summary>The per-section mergers that fold the host YAML over the shipped defaults.</summary>
internal static class ArbiterConfigMergeSupport
{
    /// <summary>The model-targeting modes the host may name.</summary>
    internal static readonly string[] ModelTargetingModes = ["off", "shadow", "enforce"];

    /// <summary>The upper bound on <c>arbiter.stores.max-item-bytes</c>: one mebibyte.</summary>
    private const int MaxStoreItemBytesLimit = 1_048_576;

    internal static ArbiterModelTargetingConfig MergeModelTargeting(
        ArbiterModelTargetingConfig defaults,
        ArbiterModelTargetingYaml? section)
    {
        if (section is null)
            return defaults;

        string mode = defaults.Mode;
        if (section.Mode is not null)
        {
            mode = section.Mode.Trim();
            if (!ModelTargetingModes.Contains(mode, StringComparer.Ordinal))
            {
                throw new YamlException(
                    $"[{RuleValidator.ModelTargetingInvalid}] arbiter.model-targeting.mode '{section.Mode}' is not a mode. " +
                    $"Use one of: {string.Join(", ", ModelTargetingModes)}.");
            }
        }

        Dictionary<string, string> difficulty = new(defaults.DifficultyProfiles, StringComparer.Ordinal);
        if (section.DifficultyProfiles is not null)
        {
            throw new YamlException(
                $"[{RuleValidator.ModelTargetingInvalid}] arbiter.model-targeting.difficulty-profiles is not read: " +
                "the shipped developer tiers fix the table. Remove the key. " +
                $"The shipped table is easy: {TierProfiles.Default.DifficultyProfiles["easy"]}, " +
                $"standard: {TierProfiles.Default.DifficultyProfiles["standard"]}, " +
                $"hard: {TierProfiles.Default.DifficultyProfiles["hard"]}.");
        }

        if (section.Ladder is not null)
        {
            throw new YamlException(
                $"[{RuleValidator.ModelTargetingInvalid}] arbiter.model-targeting.ladder is not read: " +
                "the shipped developer tiers fix the ladder. Remove the key. " +
                $"The shipped ladder is {string.Join(", ", TierProfiles.Default.Ladder)}.");
        }

        return new ArbiterModelTargetingConfig(mode, difficulty, defaults.Ladder);
    }

    internal static ArbiterStoresConfig MergeStores(ArbiterStoresConfig defaults, ArbiterStoresYaml? section)
    {
        if (section is null)
            return defaults;

        int maxItemBytes = section.MaxItemBytes ?? defaults.MaxItemBytes;
        if (maxItemBytes is < 1 or > MaxStoreItemBytesLimit)
        {
            throw new YamlException(
                $"[{RuleValidator.SavingsValueInvalid}] arbiter.stores.max-item-bytes must be between 1 and {MaxStoreItemBytesLimit} bytes.");
        }

        int retainDays = section.RetainDays ?? defaults.RetainDays;
        if (retainDays < 1)
            throw new YamlException($"[{RuleValidator.SavingsValueInvalid}] arbiter.stores.retain-days must be at least 1.");

        return new ArbiterStoresConfig(maxItemBytes, retainDays);
    }

    internal static ArbiterDispatchBudgetConfig MergeDispatchBudget(
        ArbiterDispatchBudgetConfig defaults,
        ArbiterDispatchBudgetYaml? section,
        string key)
    {
        if (section is null)
            return defaults;

        int minutes = section.Minutes ?? defaults.Minutes;
        int toolCalls = section.ToolCalls ?? defaults.ToolCalls;
        int callMinutes = section.CallMinutes ?? defaults.CallMinutes;
        if (minutes < 1 || toolCalls < 1 || callMinutes < 1)
        {
            throw new YamlException(
                $"[{RuleValidator.SavingsValueInvalid}] arbiter.{key}.minutes, tool-calls and call-minutes must each be at least 1, " +
                $"e.g. {{ minutes: {defaults.Minutes}, tool-calls: {defaults.ToolCalls}, call-minutes: {defaults.CallMinutes} }}.");
        }

        return new ArbiterDispatchBudgetConfig(minutes, toolCalls, callMinutes);
    }

    internal static ArbiterCommentTriageConfig MergeCommentTriage(
        ArbiterCommentTriageConfig defaults,
        ArbiterCommentTriageYaml? section)
    {
        if (section?.BotLogins is null)
            return defaults;

        List<string> logins = [];
        foreach (string? login in section.BotLogins)
        {
            string trimmed = login?.Trim() ?? string.Empty;
            if (trimmed.Length == 0)
            {
                throw new YamlException(
                    $"[{RuleValidator.SavingsValueInvalid}] arbiter.comment-triage.bot-logins has a blank login. Remove it or name the bot.");
            }

            logins.Add(trimmed);
        }

        // A list replaces the default rather than appending to it.
        return new ArbiterCommentTriageConfig([.. logins.Distinct(StringComparer.Ordinal)]);
    }
}


/// <summary>Reads the shipped role rules from the assembly's embedded resources.</summary>
internal static class ArbiterEmbeddedDefaultsLoader
{
    internal static ArbiterConfig Load(IReadOnlyList<string> resources)
    {
        Assembly assembly = typeof(ArbiterConfigLoader).Assembly;
        List<ArbiterRule> rules = [];
        List<string> testFilePatterns = [];
        List<ArbiterLensPathEntry> lensPaths = [];

        foreach (string resource in resources)
        {
            using Stream? stream = assembly.GetManifestResourceStream(resource);
            if (stream is null)
            {
                throw new InvalidOperationException(
                    $"Embedded resource '{resource}' is missing. " +
                    "The project must embed the three role arbiter-rules files.");
            }

            string yaml;
            using (StreamReader reader = new(stream, Encoding.UTF8))
                yaml = reader.ReadToEnd();

            ArbiterDefaultRulesYaml? document;
            try
            {
                document = MarkdownFrontmatterReader.Deserializer.Deserialize<ArbiterDefaultRulesYaml>(yaml);
            }
            catch (YamlException exception)
            {
                throw new InvalidOperationException(
                    $"Embedded resource '{resource}' is not valid YAML: {exception.Message}",
                    exception);
            }

            if (document?.Rules is not null)
            {
                foreach (ArbiterRuleYaml entry in document.Rules)
                {
                    if (!ArbiterConfigLoader.TryConvertRules(entry, out IReadOnlyList<ArbiterRule>? converted, out string? error))
                    {
                        throw new InvalidOperationException(
                            $"Embedded resource '{resource}' is invalid: {error}");
                    }

                    rules.AddRange(converted);
                }
            }

            if (document?.TestFilePatterns is not null)
                testFilePatterns.AddRange(document.TestFilePatterns);

            if (document?.LensPaths is not null)
                lensPaths.AddRange(ArbiterConfigLoader.ParseLensPaths(document.LensPaths));
        }

        if (rules.Count == 0)
        {
            throw new InvalidOperationException(
                "The embedded role arbiter-rules files declare no rules.");
        }

        return new ArbiterConfig
        {
            TestFilePatterns = testFilePatterns,
            LensPaths = lensPaths,
            Rules = rules,
        };
    }
}


/// <summary>The top-level shape of one embedded role <c>arbiter-rules.yml</c>.</summary>
internal sealed class ArbiterDefaultRulesYaml
{
    public List<ArbiterRuleYaml>? Rules { get; set; }

    public List<string>? TestFilePatterns { get; set; }

    public List<ArbiterLensPathYaml>? LensPaths { get; set; }
}

/// <summary>The one key the Arbiter reads from a scope folder's standard frontmatter.</summary>
internal sealed class StandardBuildsOnYaml
{
    public string? BuildsOn { get; set; }
}

/// <summary>One <c>lens-paths</c> row in the embedded rules.</summary>
internal sealed class ArbiterLensPathYaml
{
    public string? Lens { get; set; }

    public List<string>? NotApplicableWhenAllMatch { get; set; }
}
