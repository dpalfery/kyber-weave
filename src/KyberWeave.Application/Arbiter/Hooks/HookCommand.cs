using System.Text.Json;
using KyberWeave.Application.Arbiter;
using KyberWeave.Arbiter.Hooks.Adapters;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.FileSystem;
using KyberWeave.Domain.Docs;

namespace KyberWeave.Arbiter.Hooks;

/// <summary>
/// The hook host: one command, two kinds of hook. It chooses between dispatch gating
/// (the harness's dispatch tool) and the planning-path Read guard (implementation
/// specialists) by tool and caller class, through the harness adapter.
/// </summary>
/// <remarks>
/// The host writes the harness's decision document on stdout, and nothing else.
/// Logging goes to the <c>log</c> writer (stderr in production). The exit code is 0:
/// a block rides the decision document, so a failing gate never needs a failing
/// process. One top-level catch turns any exception into an allow: the host logs
/// <c>KW-ARB-HOOK-001</c> with the reason and writes the harness's allow document,
/// because a host that cannot decide must not block the dispatch (ADR 0072).
/// One failure is not allowed through: a project config file that is there but does
/// not load stops a task dispatch, because the worker would otherwise start with only
/// its header lines and nobody would be told (ADR 0072, decision 3).
/// </remarks>
public sealed class HookCommand : IArbiterHookHost
{
    /// <summary>The hook error code every host failure carries.</summary>
    public const string FailClosedCode = "KW-ARB-HOOK-001";

    private const string EvaluatingUnderProjectLine =
        "Arbiter global scope: evaluating under the project configuration.";

    private readonly HarnessAdapterRegistry _registry;
    private readonly IArbiterHostConfig _hostConfig;
    private readonly IDispatchClaimStore _claims;
    private readonly IClaudeHookCoverage _coverage;
    private readonly IProjectDispatchHookProbe _projectHooks;
    private readonly IProcessEnvironment _environment;
    private readonly Func<string> _newDecisionId;
    private readonly ITaskPromptServiceFactory? _promptFactory;
    private readonly IHookRunContextResolver? _runContexts;

    /// <summary>
    /// Creates a host over an adapter registry and the ports it decides through. The configuration loader is a port so
    /// tests can prove the fast path never invokes it.
    /// </summary>
    /// <param name="registry">The harness adapters.</param>
    /// <param name="hostConfig">Loads the configuration an event is decided under.</param>
    /// <param name="claims">The one-evaluation-per-dispatch claim store.</param>
    /// <param name="coverage">Reads the hook sources a project declares, so the user-level hook can tell whether a project hook covers a dispatch.</param>
    /// <param name="projectHooks">Tells whether a project carries its own project-scope dispatch hook for a harness.</param>
    /// <param name="environment">The process directory a payload with no <c>cwd</c> falls back to.</param>
    /// <param name="ids">The identifier seam; its GUID, as 32 hex digits, is the decision id when <paramref name="newDecisionId"/> is null.</param>
    /// <param name="newDecisionId">Builds a decision id; null uses <paramref name="ids"/>.</param>
    /// <param name="prompts">Builds the task prompt a dispatch's identity line is replaced with; null installs no
    /// prompt service, so no dispatch is expanded.</param>
    /// <param name="runContexts">Resolves the repository, the active run and the worktree holding the dispatch's plan,
    /// once per invocation; null reads every dispatch from the payload's own directory.</param>
    public HookCommand(
        HarnessAdapterRegistry registry,
        IArbiterHostConfig hostConfig,
        IDispatchClaimStore claims,
        IClaudeHookCoverage coverage,
        IProjectDispatchHookProbe projectHooks,
        IProcessEnvironment environment,
        IIdGenerator ids,
        Func<string>? newDecisionId = null,
        ITaskPromptServiceFactory? prompts = null,
        IHookRunContextResolver? runContexts = null)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(hostConfig);
        ArgumentNullException.ThrowIfNull(claims);
        ArgumentNullException.ThrowIfNull(coverage);
        ArgumentNullException.ThrowIfNull(projectHooks);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(ids);
        _registry = registry;
        _hostConfig = hostConfig;
        _claims = claims;
        _coverage = coverage;
        _projectHooks = projectHooks;
        _environment = environment;
        _newDecisionId = newDecisionId ?? (() => ids.NewGuid().ToString("N"));
        _promptFactory = prompts;
        _runContexts = runContexts;
    }

    /// <summary>
    /// Runs one hook event. Returns 0 for every event: blocks ride stdout. An unknown
    /// harness token is a usage error with no harness document to write; it returns 1 with
    /// stderr diagnostics, which Claude and Copilot treat as a non-blocking hook error.
    /// </summary>
    /// <remarks>
    /// The user-level hook (<see cref="HookScope.Global"/>) evaluates a project's dispatch under that
    /// project's configuration when the project enables the Arbiter, so both hooks decide the same way
    /// and write to the same project ledger. Each event is evaluated once: whichever hook claims the
    /// dispatch first (<see cref="IDispatchClaimStore"/>) decides it, and the other defers or allows.
    /// </remarks>
    public async Task<int> RunAsync(
        string harness,
        string? caller,
        string stdin,
        TextWriter stdout,
        TextWriter log,
        HookScope scope = HookScope.Project,
        string? homeDirectory = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(harness);
        ArgumentNullException.ThrowIfNull(stdin);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(log);

        if (!_registry.TryGet(harness, out IHarnessHookAdapter? adapter) || adapter is null)
        {
            await log.WriteLineAsync(
                $"Unknown harness '{harness}'. Known harnesses: " +
                $"{string.Join(", ", _registry.Tokens.Order(StringComparer.Ordinal))}. " +
                "Usage: kyber-weave-arbiter hook --harness <token> [--caller <agent>].").ConfigureAwait(false);
            return 1;
        }

        JsonElement payload = default;
        try
        {
            payload = ParsePayload(stdin);
            if (adapter.IsPassThrough(payload, caller))
            {
                return WriteDisabledAllow(adapter, payload, stdout);
            }

            string? unconfigured = adapter.AnswerWithoutConfig(payload, caller);
            if (unconfigured is not null)
            {
                await stdout.WriteAsync(unconfigured).ConfigureAwait(false);
                return 0;
            }

            string home = _hostConfig.ResolveHomeDirectory(homeDirectory);
            HookEvent hookEvent = HarnessHookEventReader.Read(adapter.HarnessToken, payload, caller);
            HookRunContext? runContext = await ResolveRunContextAsync(
                hookEvent, home, log, cancellationToken).ConfigureAwait(false);
            string repoRoot = runContext?.RepositoryRoot ?? FallbackRoot(hookEvent);
            KyberWeaveConfig config;
            HookScope evaluationScope = scope;
            if (scope == HookScope.Global)
            {
                KyberWeaveConfig? projectConfig = _hostConfig.LoadProject(repoRoot);
                if (projectConfig is not null
                    && (projectConfig.Arbiter.ExplicitlyEnabled == false
                        || ArbiterDisabledTargets.Contains(projectConfig.Arbiter.DisabledTargets, adapter.HarnessToken)))
                {
                    await log.WriteLineAsync(
                        "Arbiter global scope: deferred-to-project (project opts out: arbiter.enabled: false or " +
                        "arbiter.disabled-targets).")
                        .ConfigureAwait(false);
                    // The Arbiter is off, but prompt insertion is not an Arbiter action: the dispatch still gets its
                    // prompt. A project hook may insert it too; a dispatch already carrying the prompt is left alone.
                    return AllowWithoutEvaluation(
                        adapter,
                        payload,
                        caller,
                        NewContext(adapter, repoRoot, runContext, home, HookScope.Project, projectConfig, log),
                        stdout);
                }

                if (projectConfig is not null && projectConfig.Arbiter.Enabled)
                {
                    if (!string.Equals(adapter.HarnessToken, ClaudeHookAdapter.Token, StringComparison.Ordinal))
                    {
                        bool projectHookCovers;
                        try
                        {
                            projectHookCovers = _projectHooks.CoversHarness(repoRoot, adapter.HarnessToken, caller);
                        }
                        catch (Exception ex) when (ex is not OutOfMemoryException && ex is not OperationCanceledException)
                        {
                            // A present file that cannot be read is not "no hook", and it must not become a bare
                            // allow: the worker would keep only the header lines. Log the failure and insert.
                            await log.WriteLineAsync(
                                $"Arbiter global scope: project {adapter.HarnessToken} hook file could not be read " +
                                $"({OneLine(ex.Message)}); inserting the task prompt without evaluation.")
                                .ConfigureAwait(false);
                            return AllowWithoutEvaluation(
                                adapter,
                                payload,
                                caller,
                                NewContext(adapter, repoRoot, runContext, home, HookScope.Project, projectConfig, log),
                                stdout);
                        }

                        if (projectHookCovers)
                        {
                            await log.WriteLineAsync(
                                $"Arbiter global scope: deferred-to-project ({adapter.HarnessToken}: no per-dispatch probe; " +
                                $"the project's own {adapter.HarnessToken} hooks decide).").ConfigureAwait(false);
                            return WriteDisabledAllow(adapter, payload, stdout);
                        }

                        // The project has no hook of its own for this harness, so deferring would leave the worker
                        // with the header lines only. Prompt insertion is not an Arbiter action: the user-level hook
                        // inserts the prompt here without evaluating the project's rules (ADR 0070 §5).
                        await log.WriteLineAsync(
                            $"Arbiter global scope: no project {adapter.HarnessToken} hook; " +
                            "inserting the task prompt without evaluation.").ConfigureAwait(false);
                        return AllowWithoutEvaluation(
                            adapter,
                            payload,
                            caller,
                            NewContext(adapter, repoRoot, runContext, home, HookScope.Project, projectConfig, log),
                            stdout);
                    }

                    if (!await TakeUserLevelDispatchAsync(
                            adapter, payload, repoRoot, home, log, cancellationToken).ConfigureAwait(false))
                    {
                        return WriteDisabledAllow(adapter, payload, stdout);
                    }

                    await log.WriteLineAsync(EvaluatingUnderProjectLine).ConfigureAwait(false);
                    config = projectConfig;
                    evaluationScope = HookScope.Project;
                }
                else
                {
                    await log.WriteLineAsync("Arbiter global scope: evaluating with the user config.").ConfigureAwait(false);
                    try
                    {
                        config = _hostConfig.Load(repoRoot, scope, home);
                    }
                    catch (InvalidOperationException ex) when (ex is not ProjectConfigLoadException)
                    {
                        // A missing or broken user config gives no rules to evaluate. It must not become a bare allow:
                        // a global install with the Arbiter off writes no user config, and the worker would keep only
                        // the header lines. Log the failure and insert.
                        await log.WriteLineAsync($"{OneLine(ex.Message)} Inserting the task prompt without evaluation.")
                            .ConfigureAwait(false);
                        return AllowWithoutEvaluation(
                            adapter,
                            payload,
                            caller,
                            NewContext(
                                adapter, repoRoot, runContext, home, HookScope.Project,
                                projectConfig ?? KyberWeaveConfigDefaults.Product, log),
                            stdout);
                    }
                }
            }
            else
            {
                config = _hostConfig.Load(repoRoot);
            }

            bool uninstalled = ArbiterDisabledTargets.Contains(config.Arbiter.DisabledTargets, adapter.HarnessToken);
            if (!config.Arbiter.Enabled || uninstalled)
            {
                await log.WriteLineAsync(
                    uninstalled
                        ? $"Arbiter is off for {adapter.HarnessToken} (arbiter.disabled-targets): allowing without evaluation."
                        : "Arbiter is disabled (arbiter.enabled: false): allowing without evaluation.").ConfigureAwait(false);
                // Prompt insertion is not an Arbiter action: a host with the Arbiter off still expands the dispatch.
                // A harness whose protocol has no silent answer (Antigravity writes {} for every event) still
                // receives its allow document here.
                return AllowWithoutEvaluation(
                    adapter,
                    payload,
                    caller,
                    NewContext(adapter, repoRoot, runContext, home, evaluationScope, config, log),
                    stdout);
            }

            if (scope == HookScope.Project && TryYieldToGlobalClaim(adapter, payload, repoRoot, log))
            {
                return WriteDisabledAllow(adapter, payload, stdout);
            }

            HookContext context = new(
                repoRoot,
                _newDecisionId,
                log,
                adapter.ObservesReturns,
                home,
                evaluationScope,
                adapter.ModelOverride,
                BuildDispatchPrompt: PromptExpander(runContext, repoRoot, config, log),
                RunContext: runContext);
            string output = await adapter.HandleAsync(payload, stdin, caller, config, context, cancellationToken)
                .ConfigureAwait(false);
            if (output.Length > 0)
            {
                await stdout.WriteAsync(output).ConfigureAwait(false);
            }

            return 0;
        }
        catch (ProjectConfigLoadException failure)
        {
            return await StopOnUnloadableProjectConfigAsync(adapter, payload, caller, failure, stdout, log)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && ex is not OperationCanceledException)
        {
            // Hook entry point: fail open so the dispatch continues, and log the failure.
            // Fail open: the host could not reach a decision, so the dispatch continues and the
            // failure is logged with its code. Only a positive finding may block (ADR 0072).
            await log.WriteLineAsync(
                $"{FailClosedCode}: hook host failed ({_newDecisionId()}) on '{harness}': {OneLine(ex.Message)}. " +
                "The dispatch continues without an Arbiter decision.").ConfigureAwait(false);
            return WriteDisabledAllow(adapter, payload, stdout);
        }
    }

    /// <summary>
    /// Stops the dispatch whose task prompt cannot be built because the project's config file does not load. The answer
    /// goes through the adapter's prompt insertion, so it is the harness's own deny document and only a dispatch that
    /// would have been given a prompt is stopped. Every other event is allowed, as for any other host failure.
    /// </summary>
    private async Task<int> StopOnUnloadableProjectConfigAsync(
        IHarnessHookAdapter adapter,
        JsonElement payload,
        string? caller,
        ProjectConfigLoadException failure,
        TextWriter stdout,
        TextWriter log)
    {
        string reason = $"{FailClosedCode}: the worker was not started, because the project config " +
            $"'{failure.ConfigPath}' could not be loaded: {failure.Error} Fix that file, then dispatch again. " +
            "Tell the user which file it is and what the error says.";
        await log.WriteLineAsync(failure.Message).ConfigureAwait(false);
        try
        {
            HookContext context = new(
                failure.RepositoryRoot,
                _newDecisionId,
                log,
                adapter.ObservesReturns,
                BuildDispatchPrompt: _ => new DispatchPromptExpansion(false, string.Empty, reason));
            string? stop = adapter.RenderPromptInsertion(payload, caller, context);
            if (stop is not null)
            {
                await stdout.WriteAsync(HookDecisionDocuments.WithUserMessage(stop, reason)).ConfigureAwait(false);
                return 0;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && ex is not OperationCanceledException)
        {
            await log.WriteLineAsync($"{FailClosedCode}: the dispatch could not be stopped ({OneLine(ex.Message)}).")
                .ConfigureAwait(false);
        }

        return WriteDisabledAllow(adapter, payload, stdout);
    }

    private static JsonElement ParsePayload(string stdin)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(stdin);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"Malformed hook event JSON: {OneLine(ex.Message)}", ex);
        }

        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            document.Dispose();
            throw new InvalidOperationException("Malformed hook event: expected a JSON object on stdin.");
        }

        // The document owns the element's buffers; cloning detaches the payload so the
        // document can be disposed before evaluation. Hook payloads are small.
        JsonElement payload = document.RootElement.Clone();
        document.Dispose();
        return payload;
    }

    /// <summary>The typed event's own directory wins: the adapter's workspace root, else its cwd, else the process directory.</summary>
    private string FallbackRoot(HookEvent hookEvent) =>
        hookEvent.WorkspaceRoot
        ?? hookEvent.Cwd
        ?? _environment.CurrentDirectory;

    /// <summary>
    /// Resolves the invocation's run context once. A resolver that cannot answer, or one that is not installed, leaves
    /// the host reading the payload's own directory, which is the behaviour of a harness with no run record.
    /// </summary>
    private async Task<HookRunContext?> ResolveRunContextAsync(
        HookEvent hookEvent,
        string home,
        TextWriter log,
        CancellationToken cancellationToken)
    {
        if (_runContexts is null)
        {
            return null;
        }

        try
        {
            HookRunContext context = await _runContexts.ResolveAsync(
                new HookRunContextRequest(
                    hookEvent.Harness,
                    hookEvent.WorkspaceRoot,
                    hookEvent.Cwd,
                    _environment.CurrentDirectory,
                    AgentWorktree: null,
                    hookEvent.Prompt,
                    home,
                    WorkerGuardRules.LeadingChangeDirectory(CommandOf(hookEvent.Arguments), home)),
                cancellationToken).ConfigureAwait(false);
            if (context.Source == HookRunContextSource.Ambiguous)
            {
                // Several runs are live and nothing chose one: say so, because every guard now reads the canonical
                // checkout and no run's plan, and the operator needs to see why a call was judged without one.
                foreach (string note in context.Notes.Where(note => note.StartsWith("the run is ambiguous", StringComparison.Ordinal)))
                {
                    await log.WriteLineAsync($"Arbiter guard: {OneLine(note)}").ConfigureAwait(false);
                }
            }

            return context;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && ex is not OperationCanceledException)
        {
            await log.WriteLineAsync(
                $"{FailClosedCode}: the run context could not be resolved ({OneLine(ex.Message)}); " +
                $"reading paths from '{FallbackRoot(hookEvent)}'.").ConfigureAwait(false);
            return null;
        }
    }

    /// <summary>The shell command a tool call carries in its arguments, or null when it carries none.</summary>
    private static string? CommandOf(JsonElement arguments) =>
        arguments.ValueKind == JsonValueKind.Object
            && arguments.TryGetProperty("command", out JsonElement command)
            && command.ValueKind == JsonValueKind.String
            ? command.GetString()
            : null;

    /// <summary>
    /// Decides whether the user-level hook evaluates a Claude dispatch for a project that enables the
    /// Arbiter. Returns false when the dispatch is covered: a project hook has claimed it, or one may
    /// still claim it and the claim window closed on it. Logs the reason either way.
    /// </summary>
    private async Task<bool> TakeUserLevelDispatchAsync(
        IHarnessHookAdapter adapter,
        JsonElement payload,
        string repoRoot,
        string home,
        TextWriter log,
        CancellationToken cancellationToken)
    {
        HookCoverageQuery? query = adapter.CoverageQuery(payload);
        IReadOnlyList<string>? candidates = query is null
            ? null
            : _coverage.CandidateSources(repoRoot, home, query.AgentType, query.EventName, query.ToolName);
        DispatchClaimKey? claim = adapter.ClaimKey(payload);

        // No project hook can fire on this event: the user-level hook is the only gate.
        if (candidates is null || candidates.Count == 0)
        {
            if (claim is null)
            {
                return true;
            }

            ClaimResult taken = TryClaimOrReport(repoRoot, claim, DispatchClaimOwners.Global, log);
            if (taken == ClaimResult.Held)
            {
                await log.WriteLineAsync(
                    $"Arbiter global scope: deferred-to-project (claimed by {OwnerOf(repoRoot, claim, log)}).")
                    .ConfigureAwait(false);
                return false;
            }

            return true;
        }

        // Without a tool use id there is no claim to wait for or to take. A candidate may be a skill that
        // was never invoked, and deferring to it would leave the dispatch with no gate at all, so this hook
        // evaluates: at worst a project hook decides it too.
        if (claim is null)
        {
            await log.WriteLineAsync(
                $"Arbiter global scope: no tool use id to coordinate on; evaluating although project hooks may cover it: {string.Join(", ", candidates)}.")
                .ConfigureAwait(false);
            return true;
        }

        // A project hook that can fire will claim within the window; a claim means it did.
        if (await _claims.WaitForClaimAsync(repoRoot, claim, cancellationToken).ConfigureAwait(false))
        {
            await log.WriteLineAsync(
                $"Arbiter global scope: deferred-to-project (claimed by {OwnerOf(repoRoot, claim, log)}; project hooks that can fire: {string.Join(", ", candidates)}).")
                .ConfigureAwait(false);
            return false;
        }

        if (TryClaimOrReport(repoRoot, claim, DispatchClaimOwners.Global, log) == ClaimResult.Held)
        {
            // A project hook claimed it after the window closed: the same deferral.
            await log.WriteLineAsync(
                $"Arbiter global scope: deferred-to-project (claimed by {OwnerOf(repoRoot, claim, log)}).")
                .ConfigureAwait(false);
            return false;
        }

        await log.WriteLineAsync(
            $"Arbiter global scope: candidate hooks did not fire: {string.Join(", ", candidates)}.")
            .ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// The project-scope half of the one-evaluation rule: when the user-level hook already claimed this
    /// dispatch, the project hook allows it without evaluating. Otherwise it takes the project claim (a
    /// re-run of a project hook still evaluates, as it always did) and returns false.
    /// </summary>
    private bool TryYieldToGlobalClaim(IHarnessHookAdapter adapter, JsonElement payload, string repoRoot, TextWriter log)
    {
        DispatchClaimKey? claim = adapter.ClaimKey(payload);
        if (claim is null || TryClaimOrReport(repoRoot, claim, DispatchClaimOwners.Project, log) != ClaimResult.Held)
        {
            return false;
        }

        if (!string.Equals(OwnerOf(repoRoot, claim, log), DispatchClaimOwners.Global, StringComparison.Ordinal))
        {
            return false;
        }

        log.WriteLine("Arbiter: dispatch already claimed by the global hook; not evaluated twice.");
        return true;
    }

    // A claim store that cannot be written must not stop the gate. The dispatch is still evaluated, so
    // at worst both hooks decide it; the log says the claim was not recorded.
    private ClaimResult TryClaimOrReport(string repoRoot, DispatchClaimKey claim, string owner, TextWriter log)
    {
        try
        {
            return _claims.TryClaim(repoRoot, claim, owner) ? ClaimResult.Created : ClaimResult.Held;
        }
        catch (Exception ex) when (FileFailure.Is(ex))
        {
            log.WriteLine($"Arbiter: could not record the dispatch claim ({OneLine(ex.Message)}); evaluating without it.");
            return ClaimResult.Unavailable;
        }
    }

    private string OwnerOf(string repoRoot, DispatchClaimKey claim, TextWriter log)
    {
        try
        {
            string? owner = _claims.ReadOwner(repoRoot, claim);
            return string.IsNullOrWhiteSpace(owner) ? "another hook" : owner;
        }
        catch (Exception ex) when (FileFailure.Is(ex))
        {
            log.WriteLine($"Arbiter: could not read the dispatch claim ({OneLine(ex.Message)}).");
            return "another hook";
        }
    }

    private enum ClaimResult
    {
        /// <summary>This hook created the claim and owns the dispatch.</summary>
        Created,

        /// <summary>Another hook holds the claim.</summary>
        Held,

        /// <summary>The claim store could not be written, so the dispatch is evaluated without a claim.</summary>
        Unavailable,
    }

    private static int WriteDisabledAllow(IHarnessHookAdapter adapter, JsonElement payload, TextWriter stdout)
    {
        string? disabledAllow = adapter.AllowDocument(payload);
        if (disabledAllow is not null)
        {
            stdout.Write(disabledAllow);
        }

        return 0;
    }

    /// <summary>The context an unevaluated event is answered under, carrying the prompt service when one is installed.</summary>
    private HookContext NewContext(
        IHarnessHookAdapter adapter,
        string repoRoot,
        HookRunContext? runContext,
        string home,
        HookScope scope,
        KyberWeaveConfig config,
        TextWriter log) =>
        new(
            repoRoot,
            _newDecisionId,
            log,
            adapter.ObservesReturns,
            home,
            scope,
            adapter.ModelOverride,
            BuildDispatchPrompt: PromptExpander(runContext, repoRoot, config, log),
            RunContext: runContext);

    /// <summary>The prompt builder this host passes to the adapters, or null when no prompt service was installed.</summary>
    /// <remarks>
    /// The service is built once per root and reads that checkout's documentation, so it is created on the first
    /// dispatch that needs it rather than for every event. The root is the worktree the invocation's run context
    /// chose — the one that holds the dispatch's plan — so a conductor run whose plan lives in its run worktree builds
    /// the prompt from that worktree rather than from the checkout the harness session started in. The configuration
    /// is that worktree's own, the same one <c>docs packet</c> reads, even when the user-level hook evaluates the
    /// event under the user config: the prompt describes the repository's work, not the hook's scope. A refusal
    /// caused by an absent or unreadable input warns and the dispatch continues; only a positive finding stops it.
    /// </remarks>
    private Func<DispatchPromptQuery, DispatchPromptExpansion>? PromptExpander(
        HookRunContext? runContext,
        string repoRoot,
        KyberWeaveConfig config,
        TextWriter log)
    {
        if (_promptFactory is null)
        {
            return null;
        }

        Dictionary<string, ITaskPromptService> services = new(StringComparer.Ordinal);
        Dictionary<string, KyberWeaveConfig> configurations = new(StringComparer.Ordinal);

        // The decision engine builds the prompt to learn whether a dispatch it allowed will be stopped, and the
        // adapter builds it again to insert it; one build per query serves both and logs its warning once.
        Dictionary<DispatchPromptQuery, DispatchPromptExpansion> built = [];
        return query =>
        {
            if (built.TryGetValue(query, out DispatchPromptExpansion? known))
            {
                return known;
            }

            DispatchPromptExpansion expansion = Build(query);
            built[query] = expansion;
            return expansion;
        };

        DispatchPromptExpansion Build(DispatchPromptQuery query)
        {
            string root = runContext is null || _runContexts is null
                ? repoRoot
                : _runContexts.SelectPlan(runContext, query.PlanFile, query.RetryText).Worktree;
            if (!configurations.TryGetValue(root, out KyberWeaveConfig? repositoryConfig))
            {
                configurations[root] = repositoryConfig = RepositoryConfigFor(root, config, log);
            }

            if (!services.TryGetValue(root, out ITaskPromptService? service))
            {
                services[root] = service = _promptFactory.ForRepository(root, repositoryConfig);
            }

            TaskPromptResult result = service.Build(
                new TaskPromptRequest(
                    root,
                    query.TaskId,
                    query.PlanFile,
                    Agent: null,
                    query.PriorResultsPath,
                    Technology: query.Technology,
                    query.FailedAttempts,
                    RetryText: query.RetryText,
                    RoleAgent: query.Target,
                    ScratchRoots: runContext?.Worktrees),
                repositoryConfig);

            bool missingInput = result.RefusalKind == TaskPromptRefusalKind.MissingInput;
            if (missingInput)
            {
                // An input the hook could not read is not a finding against the work: the dispatch continues
                // unexpanded, and the log names the reason and the path that was tried.
                log.WriteLine($"Arbiter: {OneLine(result.Refusal ?? "no task prompt could be built")} The dispatch continues unexpanded.");
            }

            return new DispatchPromptExpansion(result.Built, result.Prompt, result.Refusal, missingInput);
        }
    }

    /// <summary>
    /// The configuration of the repository whose plan the dispatch names, loaded through the same host-config port
    /// the project hook and <c>docs packet</c> use. The user config is only an evaluation scope for the Arbiter, so
    /// it is the fallback here, not the source: its host facts would describe no repository at all.
    /// </summary>
    /// <param name="root">The worktree that holds the dispatch's plan.</param>
    /// <param name="fallback">The configuration the event was evaluated under.</param>
    /// <param name="log">Receives the reason a repository config could not be read.</param>
    private KyberWeaveConfig RepositoryConfigFor(string root, KyberWeaveConfig fallback, TextWriter log)
    {
        try
        {
            return _hostConfig.LoadProject(root) ?? fallback;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && ex is not OperationCanceledException)
        {
            // The prompt still builds, so a readable dispatch is not denied for a configuration the repository
            // already failed to load elsewhere. Everything the prompt says about the repository is then unverified.
            log.WriteLine(
                $"Arbiter: the repository config for '{root}' could not be read ({OneLine(ex.Message)}); " +
                "the prompt uses the configuration the event was evaluated under.");
            return fallback;
        }
    }

    /// <summary>
    /// Answers an event this hook does not evaluate: with the dispatch expanded when it names a task, else with the
    /// harness's own allow document.
    /// </summary>
    private static int AllowWithoutEvaluation(
        IHarnessHookAdapter adapter,
        JsonElement payload,
        string? caller,
        HookContext context,
        TextWriter stdout)
    {
        string? insertion = adapter.RenderPromptInsertion(payload, caller, context);
        if (insertion is not null)
        {
            stdout.Write(insertion);
            return 0;
        }

        return WriteDisabledAllow(adapter, payload, stdout);
    }

    private static string OneLine(string message) =>
        message.Replace("\r\n", " ", StringComparison.Ordinal)
            .Replace('\n', ' ')
            .Replace('\r', ' ');
}
