using System.Globalization;
using System.Text;
using KyberWeave.Arbiter.Hooks;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Agents.Roster;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Docs.KwSkills;
using KyberWeave.Core.Docs.Model;
using KyberWeave.Core.Docs.Search;
using KyberWeave.Core.FileSystem;
using KyberWeave.Core.Review;
using KyberWeave.Core.Text;
using KyberWeave.Domain.Docs;
using KyberWeave.Domain.Skills;

namespace KyberWeave.Core.Docs.Validation;

/// <summary>
/// Builds one task's prompt: the task's own text, the host facts, the shared rules, the parent
/// technology's rules and skills, then the technology's rules, skills and standard, each inside a named tag,
/// cut to the host's prompt budget.
/// </summary>
/// <param name="tasks">Reads and checks the task file the prompt comes from.</param>
/// <param name="hostFacts">Builds the host facts part, with the task's gates resolved by technology.</param>
/// <param name="files">Reads the prior-results file a retry names and writes the fallback harness's prompt file.</param>
/// <param name="standardsFor">
/// The one standards lookup the docs tool also answers from: a technology to its shared rules, parent rules and
/// skills, rules, skills and standard, or null when the host has no folder for it.
/// </param>
/// <param name="environment">Names the working directory a relative repository root is resolved against.</param>
/// <param name="skills">Lists the KW skills a technology and a role agent get, for the checkout the prompt is built for.</param>
public sealed class TaskPromptService(
    IPlanTaskService tasks,
    IPacketHostFacts hostFacts,
    IWritableFileSystem files,
    Func<string, StandardsBundle?> standardsFor,
    IProcessEnvironment environment,
    IKwSkillCatalog skills) : ITaskPromptService
{
    /// <summary>What the last part says when the budget cut nothing.</summary>
    public const string NothingLeftOut = "Nothing was left out.";

    /// <summary>The prompt file's name inside the task's scratch folder.</summary>
    public const string PromptFileName = "prompt.md";

    /// <summary>The difficulty source of a dispatch that belongs to no task and whose caller rated it.</summary>
    public const string CallerDifficultySource = "caller";

    private const string KwSkillsUnit = "kw-skills";
    private const string StandardUnitPrefix = "standard:";

    /// <summary>What the <c>kw-skills</c> part says when the budget cut the list.</summary>
    private const string KwSkillsLeftOut =
        "The KW skills list was left out: the prompt budget did not fit it. The last part names what was cut.";

    /// <summary>
    /// The developer tier for a task: <c>min(hard, rated difficulty + failed attempts)</c>. A task with no rating
    /// is a medium task, as the task file writes it, so a dispatch that belongs to no task also starts at medium.
    /// </summary>
    /// <param name="difficulty">The rating in use: <c>easy</c>, <c>medium</c> or <c>hard</c>, or null when none is recorded.</param>
    /// <param name="failedAttempts">How many attempts at this task already failed.</param>
    public static string DeveloperTier(string? difficulty, int failedAttempts) =>
        DeveloperTiers.For(difficulty, failedAttempts);

    /// <summary>
    /// The agent a tiered-roster dispatch goes to. The developer kind, which a task file written before the tier
    /// was recorded may still hold, resolves to the tier the rating and the failed attempts give. A dispatch that already names a tier never
    /// moves down: a failed attempt is never retried on a lower tier (Requirement 3.5). A name the removal phase
    /// deletes resolves to its replacement first, whatever tier the rating would choose (Requirement 13.5). Any other
    /// agent the dispatch, the plan or the pick names — <c>docs-dev</c>, <c>devops</c>, <c>platform-researcher</c> — is
    /// left as it is. A task that names neither an agent nor a technology is documentation or delivery work, so it
    /// keeps its empty agent.
    /// </summary>
    private static string? TieredAgent(
        string? requested,
        string? recorded,
        PlanTaskFileEntry? entry,
        string? difficulty,
        string? technology,
        int failedAttempts,
        RemovedAgentResolution? removed)
    {
        if (removed is not null)
            return removed.Resolved;

        int tier = TierIndexOf(DeveloperTier(difficulty, failedAttempts));
        if ((requested ?? recorded) is not { } named)
            return entry is null || technology is not null ? DeveloperTiers.All[tier] : null;

        if (string.Equals(named, DeveloperTiers.Medium, StringComparison.Ordinal))
            return DeveloperTiers.All[tier];

        if (Raised(named, tier) is { } raised)
            return raised;

        // A name that ships nowhere is a hand edit, not a worker: a tiered dispatch falls back to the tier the
        // task's rating selects rather than handing an unknown agent to the harness.
        if (ArbiterSquadCatalog.LoadEmbedded().Agents.TryGetValue(named, out ArbiterSquadAgent? known)
            && !string.Equals(known.WorkerRoster, WorkerRosters.Technology, StringComparison.Ordinal))
        {
            return named;
        }

        return entry is null || technology is not null ? DeveloperTiers.All[tier] : null;
    }

    /// <summary>The higher of a named tier and the computed one, or null when the name is not a developer tier.</summary>
    private static string? Raised(string name, int computed)
    {
        int named = TierIndexOf(name);
        return named < 0 ? null : DeveloperTiers.All[Math.Max(named, computed)];
    }

    /// <summary>
    /// The refusal for a dispatch that names a technology developer, or null when the name belongs to another role.
    /// The tier the task belongs on is named in the message, so the caller can dispatch the right agent from the
    /// refusal alone.
    /// </summary>
    private static TaskPromptResult? RefusedTechnologyDeveloper(
        string? named,
        string? technology,
        string? difficulty,
        int failedAttempts)
    {
        if (named is null || technology is null
            || !PlanTaskAgentPick.RemovedAgents.TryGetValue(named, out string? replacement)
            || !string.Equals(replacement, DeveloperTiers.Medium, StringComparison.Ordinal))
        {
            return null;
        }

        return TaskPromptResult.NotBuilt(
            "No prompt: " + PlanTaskAgentPick.TieredDeveloperRefusal(named, difficulty, failedAttempts),
            TaskPromptRefusalKind.Finding);
    }

    /// <summary>The tier's position on the ladder, or -1 when the name is not a developer tier.</summary>
    private static int TierIndexOf(string name)
    {
        for (int index = 0; index < DeveloperTiers.All.Count; index++)
        {
            if (string.Equals(DeveloperTiers.All[index], name, StringComparison.Ordinal))
                return index;
        }

        return -1;
    }

    /// <inheritdoc />
    public TaskPromptResult Build(TaskPromptRequest request, KyberWeaveConfig config)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.RepoRoot);

        string root = Path.GetFullPath(request.RepoRoot, environment.CurrentDirectory);
        string? taskId = Clean(request.TaskId);

        PlanTaskFileEntry? entry = null;
        if (taskId is not null)
        {
            EntryResolution resolved = ResolveEntry(request, config, root, taskId);
            if (resolved.Refusal is not null)
            {
                return resolved.Refusal;
            }

            entry = resolved.Entry;
        }

        return BuildFor(request, config, root, taskId, entry);
    }

    /// <inheritdoc />
    public async Task<TaskPromptResult> BuildAsync(
        TaskPromptRequest request,
        KyberWeaveConfig config,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.RepoRoot);

        string root = Path.GetFullPath(request.RepoRoot, environment.CurrentDirectory);
        string? taskId = Clean(request.TaskId);

        PlanTaskFileEntry? entry = null;
        if (taskId is not null)
        {
            EntryResolution resolved = await ResolveEntryAsync(request, config, root, taskId, cancellationToken)
                .ConfigureAwait(false);
            if (resolved.Refusal is not null)
            {
                return resolved.Refusal;
            }

            entry = resolved.Entry;
        }

        return BuildFor(request, config, root, taskId, entry);
    }

    /// <summary>The prompt once the request's task, if it names one, has been resolved to its checked task-file entry.</summary>
    private TaskPromptResult BuildFor(
        TaskPromptRequest request,
        KyberWeaveConfig config,
        string root,
        string? taskId,
        PlanTaskFileEntry? entry)
    {
        string? technology = Clean(entry?.Technology) ?? Clean(request.Technology);
        // The retry's failure report is delivered in the same dispatch, after this prompt, so the budget reserves
        // room for it: cutting the prompt to the budget alone would overshoot by the report's length.
        string retryText = request.RetryText ?? string.Empty;
        int reserve = retryText.Length == 0 ? 0 : retryText.Length + 2;
        string? roleAgent = Clean(request.RoleAgent) ?? Clean(request.Agent);
        // Ahead of the role-only return, so no path builds a prompt from a rating it does not understand.
        Rating rating = RatingOf(request, entry);
        if (rating.Refusal is not null)
        {
            return rating.Refusal;
        }

        if (entry is null && technology is null)
        {
            // A dispatch that names a role agent and no task gets the role's skills alone; the role lookup reads
            // RoleAgent first, so a dispatch that names only Agent is read the same way.
            return roleAgent is null
                ? TaskPromptResult.NotBuilt("No prompt: name a task id, or a technology for a dispatch that belongs to no task.")
                : RoleOnlyPrompt(roleAgent, rating, config, reserve);
        }

        string? difficulty = rating.Difficulty;

        string? priorResults;
        TaskPromptResult? priorRefusal = TryReadPriorResults(request, root, out priorResults, out string priorFile);
        if (priorRefusal is not null)
        {
            return priorRefusal;
        }

        string? requested = Clean(request.Agent) ?? Clean(entry?.Role);
        string? recorded = Clean(entry?.Agent);

        // Only an explicit dispatch names a worker that must be refused: a stale role in the task file is a
        // removed name, and resolves to the tier its difficulty selects rather than blocking the prompt.
        if (RefusedTechnologyDeveloper(Clean(request.Agent), technology, difficulty, request.FailedAttempts) is { } refusal)
        {
            return refusal;
        }

        RemovedAgentResolution? removed = PlanTaskAgentPick.ResolveRemovedAgent(
            requested ?? recorded, difficulty, request.FailedAttempts);
        string? agent = TieredAgent(
            requested, recorded, entry, difficulty, technology, request.FailedAttempts, removed);
        // With no task to rate, the agent the harness is about to start is the one that runs the gates.
        string? gateAgent = entry is null ? Clean(request.RoleAgent) ?? agent : agent;
        int budget = config.TaskPromptBudget > 0 ? config.TaskPromptBudget : KyberWeaveConfig.DefaultTaskPromptBudget;
        priorResults = ResultsToCarry(entry, priorResults, priorFile, budget);
        (Part? lead, string hostText) =
            RenderTaskTexts(root, config, taskId, technology, gateAgent, priorResults, entry, request.FailedAttempts);

        IReadOnlyList<KwSkillEntry> kwSkills = skills.SkillsFor(technology, roleAgent).Entries;
        // A planned task keeps its host facts whoever works it. With no task, gate commands and leave to commit belong
        // to a developer alone: a researcher or a reviewer asked about one technology gets its rules and nothing to run.
        bool forDeveloper = entry is not null || gateAgent is null || DeveloperTiers.All.Contains(gateAgent, StringComparer.Ordinal);
        PromptContent content = ContentOf(lead, forDeveloper ? hostText : null, technology, config.Ontology, root, kwSkills);
        (string prompt, IReadOnlyList<string> leftOut) = Fit(content, budget, reserve);

        // A dispatch that names only a technology gets a file too, keyed by that technology and the agent: on a fallback harness
        // it has no other way to reach the worker, and the tool's reply must not claim a hook inserts it.
        string? promptFile;
        TaskPromptResult? unwritten = WritePromptFileIfNeeded(request, root, taskId, technology, gateAgent, prompt, out promptFile);
        if (unwritten is not null)
        {
            return unwritten;
        }

        return new TaskPromptResult(
            true,
            prompt,
            agent,
            difficulty,
            rating.Source,
            technology,
            leftOut,
            null,
            promptFile,
            removed?.Report);
    }

    /// <summary>
    /// The rating in use: the task file's own for a task, else the caller's, or a refusal when the caller's word is
    /// not a difficulty.
    /// </summary>
    private static Rating RatingOf(TaskPromptRequest request, PlanTaskFileEntry? entry)
    {
        if (entry is not null)
            return new Rating(entry.Difficulty, entry.DifficultySource, null);

        if (Clean(request.Difficulty) is not { } named)
            return new Rating(null, null, null);

        return DeveloperTiers.IsDifficulty(named)
            ? new Rating(named, CallerDifficultySource, null)
            : new Rating(null, null, TaskPromptResult.NotBuilt(
                $"No prompt: '{named}' is not a difficulty. Name one of: {string.Join(", ", DeveloperTiers.Difficulties)}.",
                TaskPromptRefusalKind.Finding));
    }

    /// <summary>A dispatch's difficulty and who rated it, or the refusal that stopped the prompt.</summary>
    private sealed record Rating(string? Difficulty, string? Source, TaskPromptResult? Refusal);

    /// <summary>
    /// Resolves the request's task id to the checked task file's entry, or a refusal when the plan cannot be
    /// singled out, the task file is missing or stale, or the id names no task.
    /// </summary>
    private EntryResolution ResolveEntry(
        TaskPromptRequest request,
        KyberWeaveConfig config,
        string root,
        string taskId)
    {
        string? plan = Clean(request.Plan);
        if (plan is null)
        {
            IReadOnlyList<string> active = tasks.ActivePlans(root, config);
            if (active.Count != 1)
            {
                return new EntryResolution(null, NoSingleActivePlan(active));
            }

            plan = active[0];
        }

        // The task file is checked against its plan before anything is read from it, so a stale file never
        // becomes half a prompt. The refusal names the path it tried, because a conductor run reads the plan
        // from its worktree and a reader needs to see which one was checked.
        PlanTaskFileOutcome outcome = tasks.Run(root, config, plan, PlanTaskFileMode.Check);
        return EntryFrom(outcome, root, plan, taskId);
    }

    /// <summary>The same resolution, checking the task file without blocking a thread.</summary>
    private async Task<EntryResolution> ResolveEntryAsync(
        TaskPromptRequest request,
        KyberWeaveConfig config,
        string root,
        string taskId,
        CancellationToken cancellationToken)
    {
        string? plan = Clean(request.Plan);
        if (plan is null)
        {
            IReadOnlyList<string> active = tasks.ActivePlans(root, config);
            if (active.Count != 1)
            {
                return new EntryResolution(null, NoSingleActivePlan(active));
            }

            plan = active[0];
        }

        PlanTaskFileOutcome outcome = await tasks.RunAsync(root, config, plan, PlanTaskFileMode.Check, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return EntryFrom(outcome, root, plan, taskId);
    }

    /// <summary>What one active plan must be, when the checkout has none or several.</summary>
    private static TaskPromptResult NoSingleActivePlan(IReadOnlyList<string> active) =>
        TaskPromptResult.NotBuilt(active.Count == 0
            ? $"No prompt: no plan is {PlanStatus.ActiveWords} in this checkout. Approve a plan, or name the plan."
            : $"No prompt: {active.Count} plans are {PlanStatus.ActiveWords} ({string.Join(", ", active)}). Name one plan.");

    /// <summary>The checked task file's entry for <paramref name="taskId"/>, or the refusal that stops the prompt.</summary>
    private static EntryResolution EntryFrom(PlanTaskFileOutcome outcome, string root, string plan, string taskId)
    {
        if (outcome.File is null || outcome.Report.HasErrors)
        {
            string taskFile = Path.Combine(
                root,
                PlanTaskFileRules.TaskFilePathFor(plan, PlanTaskFileRules.IsSpecTaskListPath(plan))
                    .Replace('/', Path.DirectorySeparatorChar));
            return new EntryResolution(null, TaskPromptResult.NotBuilt(
                $"No prompt: the task file for {plan} is missing or does not match the plan; tried '{taskFile}'. Run " +
                $"'kyber-weave docs tasks {plan} --write', then build the prompt again."));
        }

        PlanTaskFileEntry? entry = PlanTaskPacket.FindTask(outcome.File, taskId);
        if (entry is null)
        {
            string ids = string.Join(", ", (outcome.File.Tasks ?? []).Select(task => task.Id));
            return new EntryResolution(null, TaskPromptResult.NotBuilt(
                $"No prompt: '{taskId}' names no one task in {plan} ('{outcome.TaskFilePath}'). Its tasks are: {ids}."));
        }

        // There is one roster, so the file's recorded value selects nothing here: the validator reports a
        // value that is not `tiered` and reads the file as tiered, and this service does the same.
        return new EntryResolution(entry, null);
    }

    /// <summary>The task's entry, or the refusal that stopped the prompt naming one.</summary>
    private sealed record EntryResolution(PlanTaskFileEntry? Entry, TaskPromptResult? Refusal);

    /// <summary>
    /// Reads the prior-results file a retry names, refusing a path outside the run's scratch area or a read that
    /// fails. Null out values when no file was named.
    /// </summary>
    private TaskPromptResult? TryReadPriorResults(
        TaskPromptRequest request,
        string root,
        out string? priorResults,
        out string priorFile)
    {
        priorResults = null;
        priorFile = string.Empty;
        if (Clean(request.PriorResultsPath) is not { } priorPath)
        {
            return null;
        }

        if (!ScratchFile(files, root, priorPath, request.ScratchRoots, out string absolute))
        {
            return TaskPromptResult.NotBuilt(
                $"No prompt: the prior-results file '{priorPath}' is outside this run's scratch area. " +
                ScratchAreaHint(root, request.ScratchRoots),
                TaskPromptRefusalKind.Finding);
        }

        try
        {
            priorResults = files.ReadAllText(absolute);
            priorFile = absolute;
        }
        catch (Exception ex) when (FileFailure.Is(ex))
        {
            return TaskPromptResult.NotBuilt(
                $"No prompt: the prior-results file '{priorPath}' could not be read ({ex.Message}). " +
                "Name a file that exists, or leave it out.");
        }

        return null;
    }

    /// <summary>
    /// The earlier results as the prompt carries them. With no task they stand in the first part, which the budget
    /// never cuts, so a long report is named for the worker to read instead of crowding out its skills and standard.
    /// </summary>
    private static string? ResultsToCarry(PlanTaskFileEntry? entry, string? priorResults, string priorFile, int budget) =>
        entry is null && Clean(priorResults) is { } results && results.Length > budget / 4
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"The earlier results are too long to include here ({results.Length} characters). Read {priorFile} before you start.")
            : priorResults;

    /// <summary>
    /// The part the prompt opens with, and the host facts for the resolved agent. A planned task opens with its own
    /// text; a dispatch with no task opens with what a retry carries, when it carries anything.
    /// </summary>
    private (Part? Lead, string HostText) RenderTaskTexts(
        string root,
        KyberWeaveConfig config,
        string? taskId,
        string? technology,
        string? agent,
        string? priorResults,
        PlanTaskFileEntry? entry,
        int failedAttempts)
    {
        // The dispatch header is routing metadata, so the count is put back where the worker reads it: a retry
        // starts knowing how many attempts already failed.
        string? attempts = failedAttempts > 0
            ? string.Create(CultureInfo.InvariantCulture, $"FAILED_ATTEMPTS: {failedAttempts}")
            : null;
        // A task's own prompt has a slot for the earlier results. With no task they stand beside the count.
        string?[] blocks = entry is null
            ? [attempts, Clean(priorResults)]
            : [attempts, PlanTaskPacket.Fill(entry, root, priorResults)];
        string text = string.Join("\n\n", blocks.Where(block => block is not null));
        Part? lead = entry is null && text.Length == 0 ? null : new Part(entry is null ? "earlier-work" : "task", text);

        return (lead, hostFacts.Render(root, config, agent, taskId, null, technology));
    }

    /// <summary>
    /// Writes the prompt to the fallback harness's one file under the run's scratch folder, and returns the
    /// write's refusal. Nothing is written on a harness that rewrites the dispatch itself.
    /// </summary>
    private TaskPromptResult? WritePromptFileIfNeeded(
        TaskPromptRequest request,
        string root,
        string? taskId,
        string? technology,
        string? agent,
        string prompt,
        out string? promptFile)
    {
        promptFile = null;
        string? harness = Clean(request.Harness);
        string? slugSource = taskId ?? (technology is null ? null : $"{technology}-{agent}");
        if (slugSource is null || harness is null || DispatchPromptInsertion.CanRewriteDispatch(harness))
        {
            return null;
        }

        return WritePromptFile(files, root, slugSource, prompt, out promptFile);
    }

    /// <summary>
    /// The role-only prompt: just the <c>kw-skills</c> part, for a dispatch that names a role agent and no task or
    /// technology. It is built and empty when the role lists no skill, and its list is cut to the budget like any part.
    /// </summary>
    private TaskPromptResult RoleOnlyPrompt(string roleAgent, Rating rating, KyberWeaveConfig config, int reserve)
    {
        IReadOnlyList<KwSkillEntry> entries = skills.SkillsFor(null, roleAgent).Entries;
        if (entries.Count == 0)
        {
            return new TaskPromptResult(true, string.Empty, roleAgent, rating.Difficulty, rating.Source, null, [], null);
        }

        int budget = config.TaskPromptBudget > 0 ? config.TaskPromptBudget : KyberWeaveConfig.DefaultTaskPromptBudget;
        string prompt = Join([new Part("kw-skills", KwSkillsText(entries))]);
        if (prompt.Length + reserve <= budget)
        {
            return new TaskPromptResult(true, prompt, roleAgent, rating.Difficulty, rating.Source, null, [], null);
        }

        return new TaskPromptResult(
            true,
            Join([new Part("kw-skills", KwSkillsLeftOut)]),
            roleAgent,
            rating.Difficulty,
            rating.Source,
            null,
            [$"KW skills ({entries.Count} listed)"],
            null);
    }

    /// <summary>
    /// Whether the path names a file inside the run's scratch area, the only place a prior-results file is read from.
    /// </summary>
    /// <param name="files">The file system the read goes through, so the check and the read see the same links.</param>
    /// <param name="root">The repository root.</param>
    /// <param name="path">The path the dispatch named, relative to the root or absolute.</param>
    public static bool IsScratchFile(IFileSystem files, string root, string path) =>
        ScratchFile(files, root, path, null, out _);

    /// <summary>
    /// What a refused prior-results path should be instead: the absolute scratch folders that were checked, and how a
    /// relative path is read.
    /// </summary>
    /// <param name="root">The repository root.</param>
    /// <param name="otherRoots">The run's other worktrees whose scratch folders were checked too, or null.</param>
    public static string ScratchAreaHint(string root, IReadOnlyList<string>? otherRoots = null)
    {
        IEnumerable<string> folders = new[] { root }
            .Concat(otherRoots ?? [])
            .Select(folder => Path.Combine(folder, ScratchLayout.Root))
            .Distinct(StringComparer.Ordinal);
        return $"Write it under {string.Join(" or ", folders.Select(folder => $"'{folder}'"))}, and name it by that " +
            $"absolute path or relative to the checkout (for example {ScratchLayout.PriorResults("T1")}), or leave it out.";
    }

    /// <summary>
    /// Resolves a prior-results path and reports whether it stays inside the run's scratch area. Only that area is
    /// readable: the dispatch header names a file, and a header must not turn any readable file into prompt text.
    /// </summary>
    /// <remarks>
    /// The area is the checkout's own scratch folder and, for the dispatch hook, the scratch folder of each other
    /// worktree of the same repository: a conductor writes its scratch files in the run worktree, while the plan a
    /// retry names may be read from a task worktree. A relative path is always read from the checkout.
    /// </remarks>
    /// <param name="files">The file system links are resolved through.</param>
    /// <param name="root">The repository root.</param>
    /// <param name="path">The path the dispatch named, relative to the root or absolute.</param>
    /// <param name="otherRoots">The run's other worktrees, validated as this repository's, or null for none.</param>
    /// <param name="absolute">The resolved path, when it is inside the scratch area.</param>
    private static bool ScratchFile(
        IFileSystem files, string root, string path, IReadOnlyList<string>? otherRoots, out string absolute)
    {
        // The check is on the resolved path: a symlink lying inside the scratch area is a window onto its target,
        // and that target is what a read would return to the worker.
        string resolved = RealPath(files, Path.GetFullPath(path, root));
        absolute = resolved;
        return new[] { root }.Concat(otherRoots ?? []).Any(folder => IsInside(
            resolved,
            Path.TrimEndingDirectorySeparator(RealPath(files, Path.GetFullPath(ScratchLayout.Root, folder)))));
    }

    private static bool IsInside(string absolute, string scratch) =>
        !string.Equals(absolute, scratch, StringComparison.Ordinal)
        && absolute.StartsWith(scratch + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    /// <summary>
    /// The path with every symlinked component resolved, so a check made on it describes the file a read returns.
    /// A component that does not exist is kept as written; the read then reports it as unreadable.
    /// </summary>
    /// <param name="files">The file system links are read from.</param>
    /// <param name="full">An absolute path.</param>
    private static string RealPath(IFileSystem files, string full)
    {
        string root = Path.GetPathRoot(full) ?? string.Empty;
        string current = root;
        foreach (string segment in full[root.Length..].Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            if (files.GetLinkTarget(current) is not { } linkTarget)
            {
                continue;
            }

            current = files.GetFinalLinkTarget(current)
                ?? Path.GetFullPath(linkTarget, Path.GetDirectoryName(current) ?? root);
        }

        return current;
    }

    /// <summary>
    /// Writes the prompt to a fallback harness's one file under the run's scratch folder, returning the path in
    /// <paramref name="relativePath"/>.
    /// </summary>
    /// <remarks>
    /// The file replaces the dispatch rewrite, so it is part of the delivery: a file that cannot be written is a
    /// refusal naming what to check, not a prompt the conductor dispatches without.
    /// </remarks>
    private static TaskPromptResult? WritePromptFile(
        IWritableFileSystem files,
        string root,
        string taskId,
        string prompt,
        out string? relativePath)
    {
        relativePath = null;
        string slug = TaskSlug.Normalise(taskId);
        if (slug.Length == 0)
        {
            return TaskPromptResult.NotBuilt(
                $"No prompt: '{taskId}' does not make a task folder under {ScratchLayout.Root}. Dispatch a task id with a " +
                "letter or digit in it.",
                TaskPromptRefusalKind.Finding);
        }

        string relative = $"{ScratchLayout.Root}/{slug}/{PromptFileName}";
        string path = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
        try
        {
            string? directory = Path.GetDirectoryName(path);
            if (directory is not null)
            {
                files.CreateDirectory(directory);
            }

            files.WriteAllText(path, prompt);
            relativePath = relative;
            return null;
        }
        catch (Exception ex) when (FileFailure.Is(ex))
        {
            // The file is the whole delivery on a harness that cannot rewrite the dispatch, so a write that fails
            // is a positive finding about the dispatch: the worker would otherwise start with only the short line.
            return TaskPromptResult.NotBuilt(
                $"No prompt: the prompt file '{relative}' could not be written ({ex.Message}). Check that " +
                $"{ScratchLayout.Root} is writable, then build the prompt again.",
                TaskPromptRefusalKind.Finding);
        }
    }

    private PromptContent ContentOf(
        Part? lead,
        string? hostText,
        string? technology,
        OntologyConfig ontology,
        string root,
        IReadOnlyList<KwSkillEntry> kwSkills)
    {
        if (technology is null)
        {
            return new PromptContent(
                lead, hostText, null, null, false, null, null, null, kwSkills, null, [], null, null);
        }

        StandardsBundle? bundle = standardsFor(technology);
        if (bundle is null)
        {
            return new PromptContent(
                lead, hostText, technology, null, false, null, null, null, kwSkills, null, [], null, null);
        }

        string? parent = Clean(bundle.Standard?.Frontmatter.BuildsOn);
        return new PromptContent(
            lead,
            hostText,
            technology,
            parent,
            true,
            BodyOf(bundle.SharedRules),
            BodyOf(bundle.ParentRules),
            BodyOf(bundle.Rules),
            kwSkills,
            StandardLeadOf(bundle.Standard),
            bundle.Standard?.Sections ?? [],
            bundle.Rules is null ? UncarriedFileNote(root, ontology, technology, "rules", parent: false) : null,
            parent is not null && bundle.ParentRules is null
                ? UncarriedFileNote(root, ontology, parent, "rules", parent: true)
                : null);
    }

    /// <summary>
    /// The part's text when a rules or skills document is missing from the bundle but its file
    /// exists on disk: it names the file and why the prompt cannot carry it. Null when the file
    /// really is absent, so the caller keeps its plain "no ... file" text.
    /// </summary>
    /// <remarks>
    /// Existence is asked of the file-system seam rather than the corpus. The corpus holds a
    /// document whose frontmatter parsed, so the file that is silently missing from a bundle is
    /// exactly the one whose frontmatter does not mark it as its folder's file.
    /// </remarks>
    /// <param name="root">The repository root.</param>
    /// <param name="ontology">The docs roots a folder's files may sit under.</param>
    /// <param name="scope">The technology whose folder holds the file.</param>
    /// <param name="kind">The file's kind: <c>rules</c> or <c>skills</c>.</param>
    /// <param name="parent">True for a parent technology's folder, so the text says whose it is.</param>
    private string? UncarriedFileNote(
        string root,
        OntologyConfig ontology,
        string scope,
        string kind,
        bool parent)
    {
        string? path = null;
        foreach (string docsRoot in ontology.DocsRoots)
        {
            string relative = kind == "rules"
                ? DocsLayout.RulesFile(docsRoot, scope)
                : DocsLayout.SkillsFile(docsRoot, scope);
            string full = Path.GetFullPath(relative.Replace('/', Path.DirectorySeparatorChar), root);
            if (!files.FileExists(full)) continue;

            path = relative;
            break;
        }

        if (path is null) return null;

        string scopeKey = DocsLayout.ScopeKey(ontology.Roles, scope);
        string docType = kind == "rules" ? "rule" : "skill";
        string subject = parent
            ? $"The parent technology '{scope}' folder"
            : "This technology's folder";
        string owner = parent ? "that technology's" : "this technology's";

        return $"{subject} has a {kind} file, {path}, but its frontmatter does not mark it as " +
               $"{owner} {kind} (doc-type {docType}, {scopeKey} {scope}), so this prompt cannot " +
               "carry it; run kyber-weave docs validate.";
    }

    /// <summary>
    /// Cuts the least relevant skills first, then the least relevant standard sections, until the prompt and the
    /// text delivered after it fit. Rules are never cut: they are the part a worker cannot recover from a topic
    /// lookup. When every cut is used and the prompt is still over the budget, the last part says so.
    /// </summary>
    /// <param name="content">Every part of the prompt before the budget is applied.</param>
    /// <param name="budget">The host's prompt budget in characters.</param>
    /// <param name="reserve">Characters delivered after the prompt, which the budget must also cover.</param>
    private static (string Prompt, IReadOnlyList<string> LeftOut) Fit(PromptContent content, int budget, int reserve)
    {
        IReadOnlyDictionary<string, double> taskTokens = TextVectorizer.Vectorize(
            string.Concat(content.Lead?.Body ?? string.Empty, " ", content.Technology ?? string.Empty));

        HashSet<string> cut = new(StringComparer.Ordinal);
        List<string> leftOut = [];
        string prompt = Compose(content, budget, cut, leftOut);

        foreach (CutUnit unit in Units(content, taskTokens))
        {
            if (prompt.Length + reserve <= budget)
                break;

            cut.Add(unit.Id);
            leftOut.Add(unit.Label);
            prompt = Compose(content, budget, cut, leftOut);
        }

        if (prompt.Length + reserve > budget)
        {
            // Every cut is used, and the parts that stay whole are the ones the worker cannot recover. The last
            // part reports the overrun rather than returning an over-budget prompt silently.
            leftOut.Add(
                "the prompt is still over the "
                + budget.ToString(CultureInfo.InvariantCulture)
                + "-character prompt budget after every cut; the task text, host facts and rules stay whole, "
                + "so they cannot be cut further");
            prompt = Compose(content, budget, cut, leftOut);
        }

        return (prompt, leftOut);
    }

    private static IReadOnlyList<CutUnit> Units(PromptContent content, IReadOnlyDictionary<string, double> taskTokens)
    {
        List<CutUnit> units = [];

        // Kind 0 is the KW skills list, so it goes before any standard section is touched.
        if (content.KwSkills.Count > 0)
            units.Add(new CutUnit(
                KwSkillsUnit,
                $"KW skills ({content.KwSkills.Count} listed)",
                0,
                0,
                KwSkillsText(content.KwSkills)));

        for (int index = 0; index < content.StandardSections.Count; index++)
        {
            DocumentSection section = content.StandardSections[index];
            units.Add(new CutUnit(
                StandardUnitPrefix + section.Heading,
                $"standard section: {section.Heading}",
                2,
                index,
                section.Heading + "\n" + section.Body));
        }

        return
        [
            .. units
                .OrderBy(unit => unit.Kind)
                .ThenBy(unit => Relevance(unit.Text, taskTokens))
                .ThenByDescending(unit => unit.Index)
        ];
    }

    private static int Relevance(string text, IReadOnlyDictionary<string, double> taskTokens) =>
        TextVectorizer.Vectorize(text).Keys.Count(taskTokens.ContainsKey);

    private static string Compose(
        PromptContent content,
        int budget,
        IReadOnlySet<string> cut,
        IReadOnlyList<string> leftOut)
    {
        List<Part> parts = [];

        if (content.Lead is not null)
            parts.Add(content.Lead);
        if (content.HostFacts is not null)
            parts.Add(new Part("host-facts", content.HostFacts));

        if (content.Technology is not null)
        {
            if (content.HasFolder)
            {
                parts.Add(new Part("shared-rules", content.SharedRules ?? NoSharedRules));
                if (content.Parent is not null)
                    parts.Add(new Part("parent-rules", ParentPart(content)));
                parts.Add(new Part(
                    "technology-rules",
                    content.TechnologyRules ?? content.RulesNote ?? NoRulesFile));
                AddKwSkills(parts, content, cut);
                parts.Add(new Part("standard", StandardPart(content, cut)));
            }
            else
            {
                string note = string.Create(
                    CultureInfo.InvariantCulture,
                    $"No standards folder for technology '{content.Technology}' is installed in this repository, so this prompt carries no rules or standard for it. Report this to the conductor rather than improvising a standard.");
                parts.Add(new Part("technology-rules", note));
                AddKwSkills(parts, content, cut);
                parts.Add(new Part("standard", note));
            }
        }
        else
        {
            AddKwSkills(parts, content, cut);
        }

        parts.Add(new Part("left-out", LeftOutPart(budget, leftOut)));
        return Join(parts);
    }

    private static void AddKwSkills(List<Part> parts, PromptContent content, IReadOnlySet<string> cut)
    {
        if (content.KwSkills.Count > 0)
            parts.Add(new Part("kw-skills", KwSkillsPart(content.KwSkills, cut)));
    }

    private static string ParentPart(PromptContent content) =>
        content.ParentRules ?? content.ParentRulesNote ?? string.Create(
            CultureInfo.InvariantCulture, $"The parent technology '{content.Parent}' has no rules file.");

    /// <summary>The <c>kw-skills</c> part's text: the cut notice when the budget cut the list, else the list.</summary>
    private static string KwSkillsPart(IReadOnlyList<KwSkillEntry> entries, IReadOnlySet<string> cut) =>
        cut.Contains(KwSkillsUnit) ? KwSkillsLeftOut : KwSkillsText(entries);

    /// <summary>The instruction line, then one <c>- name: description</c> line per skill.</summary>
    private static string KwSkillsText(IReadOnlyList<KwSkillEntry> entries) => KwSkillListText.Render(entries);

    private static string StandardPart(PromptContent content, IReadOnlySet<string> cut)
    {
        StringBuilder text = new();
        if (content.StandardLead is not null)
            text.Append(content.StandardLead);

        foreach (DocumentSection section in content.StandardSections)
        {
            if (cut.Contains(StandardUnitPrefix + section.Heading))
                continue;

            if (text.Length > 0)
                text.Append("\n\n");

            text.Append("## ").Append(section.Heading).Append('\n').Append(section.Body.Trim());
        }

        return text.Length == 0
            ? "The standard for this technology was left out: the prompt budget cut every section. The last part names what was cut."
            : text.ToString();
    }

    private static string LeftOutPart(int budget, IReadOnlyList<string> leftOut)
    {
        if (leftOut.Count == 0)
            return NothingLeftOut;

        StringBuilder text = new();
        text.Append(CultureInfo.InvariantCulture, $"Left out over the {budget}-character prompt budget:");
        foreach (string label in leftOut)
            text.Append("\n- ").Append(label);

        return text.ToString();
    }

    private static string Join(IReadOnlyList<Part> parts)
    {
        StringBuilder text = new();
        foreach (Part part in parts)
        {
            if (text.Length > 0)
                text.Append("\n\n");

            text.Append('<').Append(part.Tag).Append(">\n")
                .Append(part.Body.Trim()).Append('\n')
                .Append("</").Append(part.Tag).Append('>');
        }

        return text.ToString();
    }

    private static string? BodyOf(DocumentModel? document) =>
        string.IsNullOrWhiteSpace(document?.Body) ? null : document.Body.Trim();

    /// <summary>The standard's own text before its first <c>##</c> section, which is not a section that can be cut.</summary>
    private static string? StandardLeadOf(DocumentModel? standard)
    {
        if (string.IsNullOrWhiteSpace(standard?.Body))
            return null;

        string body = standard.Body.Trim();

        // A body that opens with '##' has no lead: the whole first section is a section, and
        // returning it as the lead would print it again from StandardSections.
        if (body.StartsWith("## ", StringComparison.Ordinal))
            return null;

        int firstSection = body.IndexOf("\n## ", StringComparison.Ordinal);
        return firstSection < 0 ? body : body[..firstSection].TrimEnd();
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private const string NoSharedRules =
        "This repository has no shared rules file (shared-rules.md), so this prompt carries none.";

    private const string NoRulesFile =
        "This technology's folder has no rules file, so this prompt carries none for it.";

    /// <summary>One part of the prompt, written between a tag that opens it and the same tag closing it.</summary>
    private sealed record Part(string Tag, string Body);

    /// <summary>One piece the budget may cut: its id, how the last part names it, and the text it would add.</summary>
    private sealed record CutUnit(string Id, string Label, int Kind, int Index, string Text);

    /// <summary>Every part of one prompt before the budget is applied, and which of them may be cut.</summary>
    /// <remarks>
    /// <c>RulesNote</c> and <c>ParentRulesNote</c> explain a folder file that exists on disk but whose frontmatter
    /// kept it out of the bundle; each is null when the file is genuinely absent, so the part keeps its plain
    /// "no ... file" text.
    /// </remarks>
    private sealed record PromptContent(
        Part? Lead,
        string? HostFacts,
        string? Technology,
        string? Parent,
        bool HasFolder,
        string? SharedRules,
        string? ParentRules,
        string? TechnologyRules,
        IReadOnlyList<KwSkillEntry> KwSkills,
        string? StandardLead,
        IReadOnlyList<DocumentSection> StandardSections,
        string? RulesNote,
        string? ParentRulesNote);
}
