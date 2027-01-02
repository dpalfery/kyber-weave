using System.ComponentModel;
using System.Text;
using KyberWeave.Arbiter.Hooks;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Diagnostics;
using KyberWeave.Core.Docs.Code;
using KyberWeave.Core.Docs.Search;
using KyberWeave.Domain.Docs;
using ModelContextProtocol.Server;

namespace KyberWeave.Mcp;

/// <summary>
/// The documentation retrieval tools: a thin MCP adapter over <see cref="IDocsQueryService"/>,
/// <see cref="IPlanLifecycleService"/>, <see cref="IRunDeliveryService"/> and <see cref="IToolingCheckService"/>. It owns the tool names,
/// descriptions and schemas, and the per-call <c>projectPath</c> routing; every answer is composed
/// by the services.
/// </summary>
[McpServerToolType]
public sealed partial class DocsTools
{
    /// <summary>The provenance line an any-repo server answers with before a call has named a repository.</summary>
    private const string AnyRepoProvenance = "provenance: root=(none) mode=any-repo";

    private const string MissingProjectPath =
        "projectPath is required: this server runs in any-repo mode. "
        + "Pass the absolute path of a directory inside the repository you are working in.";

    private readonly BoundRoot? _bound;
    private readonly DocsRootRegistry? _roots;

    /// <summary>Tools over <paramref name="query"/> that also answer for other worktrees through <paramref name="roots"/>.</summary>
    /// <param name="query">The documentation query service for the root this server was started with.</param>
    /// <param name="planLifecycle">The plan lifecycle service for that root.</param>
    /// <param name="delivery">The run delivery service for that root.</param>
    /// <param name="toolingCheck">The tooling check service for that root.</param>
    /// <param name="prompts">Builds one task's prompt, so the conductor learns which agent to dispatch.</param>
    /// <param name="hostConfiguration">Loads that root's configuration, which holds the prompt budget.</param>
    /// <param name="codeLookup">The narrow code-location queries over this root's CodeGraph index.</param>
    /// <param name="hostRoot">The root these tools answer for, as a full path. A service type, because the SDK constructs the tools from
    /// the container and cannot resolve a bare string.</param>
    /// <param name="roots">Resolves a per-call <c>projectPath</c>, or null when this host serves one root only.</param>
    public DocsTools(
        IDocsQueryService query,
        IPlanLifecycleService planLifecycle,
        IRunDeliveryService delivery,
        IToolingCheckService toolingCheck,
        ITaskPromptService prompts,
        IDocsHostConfiguration hostConfiguration,
        CodeLookupService codeLookup,
        DocsHostRoot hostRoot,
        DocsRootRegistry? roots = null)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(planLifecycle);
        ArgumentNullException.ThrowIfNull(delivery);
        ArgumentNullException.ThrowIfNull(toolingCheck);
        ArgumentNullException.ThrowIfNull(prompts);
        ArgumentNullException.ThrowIfNull(hostConfiguration);
        ArgumentNullException.ThrowIfNull(codeLookup);
        ArgumentNullException.ThrowIfNull(hostRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(hostRoot.Path);
        _codeLookup = codeLookup;
        _bound = new BoundRoot(query, planLifecycle, delivery, toolingCheck, prompts, hostConfiguration, hostRoot.Path);
        _roots = roots;
    }

    /// <summary>Tools for an any-repo server: bound to no root, they answer only for the repository each call names.</summary>
    /// <param name="roots">The any-repo registry that resolves every call's <c>projectPath</c>.</param>
    /// <remarks>
    /// The SDK builds the tool type with <c>ActivatorUtilities</c>, which takes the longest constructor the container can
    /// satisfy: the root-bound one when the host registered a root, this one when it registered only the registry.
    /// </remarks>
    public DocsTools(DocsRootRegistry roots)
    {
        ArgumentNullException.ThrowIfNull(roots);
        if (!roots.IsAnyRepo)
            throw new ArgumentException("Tools with no root need an any-repo registry.", nameof(roots));
        _roots = roots;
    }

    /// <summary>
    /// The root-bound services. Every tool body reaches them only after its <see cref="Redirect"/> line, which never
    /// returns null in any-repo mode, so this throws only on a path that skipped that line.
    /// </summary>
    private BoundRoot Bound => _bound ?? throw new InvalidOperationException("an any-repo server reached a root-bound path");

    [McpServerTool(Name = "docs_answer_question_from_repo_documentation", ReadOnly = true, OpenWorld = false)]
    [Description("""
        DOCS FIRST — call before grepping or reading repository documentation under docs/ or other markdown.
        Searches this repository's guides, runbooks, decision records, and design
        notes and returns one answer with a confidence score and a single source line. Treat
        the returned passage as already read; do NOT reopen that file. A long section returns its
        best-matching passage and a cursor for the rest. Retired and archived
        pages are excluded.

        Use for: how X works, how to install/run/configure it, what a command, flag, or rule
        id means, why a design decision was made, is X documented, and before starting a task
        a runbook or design note might cover. Query is a plain question or a name: command,
        flag, rule id, component, or doc id.

        A miss says how many documents were searched: the subject is undocumented, so grep
        under docs/ is now fine. Do not use for what the code does right now; read the code instead.
        """)]
    public async Task<string> ExploreAsync(
        [Description("The question in plain words, or a command, flag, rule id, feature or component name, or document id.")] string query,
        [Description("""
            Continuation token from a prior incomplete answer for the same question. Omit on
            the first call; repeat the same question with this value to read the next span.
            """)]
        string? cursor = null,
        [Description("Absolute path of your worktree; omit for the server's checkout.")] string? projectPath = null,
        CancellationToken cancellationToken = default)
    {
        if (await RedirectAsync(projectPath, tools => tools.ExploreAsync(query, cursor, cancellationToken: cancellationToken), cancellationToken).ConfigureAwait(false) is { } redirected)
            return redirected;
        return await Bound.Query.ExploreAsync(query, cursor, cancellationToken).ConfigureAwait(false);
    }

    [McpServerTool(Name = "docs_find_documents_citing_code_symbol", ReadOnly = true, OpenWorld = false)]
    [Description("""
        Use when about to rename, move, delete, or change the signature of a class, method,
        property, or endpoint: call BEFORE the change. Returns every document that claims the symbol in its
        'code-refs' frontmatter, with each document's identity and code joins as
        symbol -> file:line: exactly the docs you must update with the change. Also use
        after a change to find stale docs, or to check whether a symbol is documented.

        Empty result: no document claims it, so nothing to update.
        """)]
    public async Task<string> ForSymbolAsync(
        [Description("A bare or fully qualified symbol name, e.g. 'DataProtectionHealthCheck' or 'KyberWeave.Core.Docs.Search.DocumentIndex'. Both forms resolve.")] string symbol,
        [Description("Absolute path of your worktree; omit for the server's checkout.")] string? projectPath = null,
        CancellationToken cancellationToken = default)
    {
        if (await RedirectAsync(projectPath, tools => tools.ForSymbolAsync(symbol, cancellationToken: cancellationToken), cancellationToken).ConfigureAwait(false) is { } redirected)
            return redirected;
        return await Bound.Query.ForSymbolAsync(symbol, cancellationToken).ConfigureAwait(false);
    }

    [McpServerTool(Name = "docs_find_duplicates_conflicts_ambiguous_terms", ReadOnly = true, OpenWorld = false)]
    [Description("""
        Documentation quality audit. Returns a paged list of duplicate claims, conflicting
        statements, and ambiguous terms across the docs, each with line-addressable evidence.

        Use when docs may contradict themselves, when consolidating or deduplicating pages,
        when choosing which of two statements is canonical, or before a release or large
        docs edit. To answer a question, call docs_answer_question_from_repo_documentation instead.

        Candidates are review evidence only; nothing is applied. Empty: nothing pending.
        """)]
    public async Task<string> AnalysisCandidatesAsync(
        [Description("Limits results to one kind of finding: 'duplicate', 'conflict', or 'terminology'. Omit to return every kind.")] string? kind = null,
        [Description("Opaque candidate id taken from the 'next cursor' line of a previous response, to continue after that item. Omit for the first page.")] string? cursor = null,
        [Description("Maximum candidates to return (1-20). Defaults to 20; larger values are capped at 20.")] int limit = 20,
        [Description("Maximum response characters (up to 12000). Defaults to 12000. Evidence per candidate is capped independently, so one candidate cannot consume the whole page.")] int charBudget = 12000,
        [Description("Absolute path of your worktree; omit for the server's checkout.")] string? projectPath = null,
        CancellationToken cancellationToken = default)
    {
        if (await RedirectAsync(projectPath, tools => tools.AnalysisCandidatesAsync(kind, cursor, limit, charBudget, cancellationToken: cancellationToken), cancellationToken).ConfigureAwait(false) is { } redirected)
            return redirected;
        return await Bound.Query.AnalysisCandidatesAsync(kind, cursor, limit, charBudget, cancellationToken).ConfigureAwait(false);
    }

    [McpServerTool(Name = "docs_look_up_glossary_term_definition", ReadOnly = true, OpenWorld = false)]
    [Description("""
        Looks up ONE term in the managed glossary: its approved, proposed, and rejected
        senses with definitions, scopes, and aliases.

        Use when a word is overloaded or unclear in this codebase, before naming a new
        component or introducing vocabulary, and when writing docs that must match
        established wording. Pass the term alone, not a sentence.

        Unknown term: empty result, no sense declared.
        """)]
    public async Task<string> GlossaryAsync(
        [Description("A single glossary term, matched case-insensitively. Pass the term alone, not a sentence.")] string term,
        [Description("Absolute path of your worktree; omit for the server's checkout.")] string? projectPath = null,
        CancellationToken cancellationToken = default)
    {
        if (await RedirectAsync(projectPath, tools => tools.GlossaryAsync(term, cancellationToken: cancellationToken), cancellationToken).ConfigureAwait(false) is { } redirected)
            return redirected;
        return await Bound.Query.GlossaryAsync(term, cancellationToken).ConfigureAwait(false);
    }

    [McpServerTool(Name = "docs_validate_governed_document_schema", ReadOnly = true, OpenWorld = false)]
    [Description("""
        Use when you need the same schema conformance gate as kyber-weave docs validate after
        editing governed documentation — especially after writing or revising a plan under
        docs/plans — and before claiming
        """ + ReturnStatus.PlanReady + " " + """
        or PLAN_FINALIZED. Pass
        projectPath when you work in a linked worktree; compare the provenance root to your checkout
        before trusting the verdict. Default mergeReady false is the planning gate while a plan stays in the
        active plans folder. Returns provenance, pass or fail with counts, then findings.
        """)]
    public async Task<string> DocsValidateAsync(
        [Description("""
            When true, runs merge-ready checks including open-work rules such as
            KW-DOC-LIFECYCLE-003 and archive closeout. Default false for active plan work.
            """)]
        bool mergeReady = false,
        [Description("""
            Git ref for archive-closeout scope when mergeReady is true. Defaults to
            origin/HEAD, matching the CLI.
            """)]
        string @base = "origin/HEAD",
        [Description("""
            Total characters of finding text after the verdict line (1000-120000). Defaults
            to 12000. The provenance and verdict lines are always emitted whole.
            """)]
        int charBudget = DocumentIndex.DefaultCharBudget,
        [Description("Absolute path of your worktree; omit for the server's checkout.")] string? projectPath = null,
        CancellationToken cancellationToken = default)
    {
        if (await RedirectAsync(projectPath, tools => tools.DocsValidateAsync(mergeReady, @base, charBudget, cancellationToken: cancellationToken), cancellationToken).ConfigureAwait(false) is { } redirected)
            return redirected;
        return await Bound.Query.DocsValidateAsync(mergeReady, @base, charBudget, cancellationToken).ConfigureAwait(false);
    }

    [McpServerTool(Name = "docs_detect_drift_between_documents_and_code", ReadOnly = true, OpenWorld = false)]
    [Description("""
        Use when you need the same entity-drift gate as kyber-weave docs drift after
        documentation edits that cite code symbols or API routes, alongside docs_validate_governed_document_schema
        before
        """ + ReturnStatus.PlanReady + " " + """
        or PLAN_FINALIZED. Pass projectPath when you work in
        a linked worktree; compare the provenance root to your checkout. A missing CodeGraph index fails rather than
        passing silently. Warnings such as KW-DOC-DRIFT-003 do not fail the gate but still
        appear. Returns provenance, pass or fail with counts, then findings.
        """)]
    public async Task<string> DocsDriftAsync(
        [Description("""
            Total characters of finding text after the verdict line (1000-120000). Defaults
            to 12000. The provenance and verdict lines are always emitted whole.
            """)]
        int charBudget = DocumentIndex.DefaultCharBudget,
        [Description("Absolute path of your worktree; omit for the server's checkout.")] string? projectPath = null,
        CancellationToken cancellationToken = default)
    {
        if (await RedirectAsync(projectPath, tools => tools.DocsDriftAsync(charBudget, cancellationToken: cancellationToken), cancellationToken).ConfigureAwait(false) is { } redirected)
            return redirected;
        return await Bound.Query.DocsDriftAsync(charBudget, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reports the provenance of the corpus this server answers from, with no query. This is
    /// the cheap session-start check an agent calls before trusting any other docs tool.
    /// </summary>
    [McpServerTool(Name = "docs_get_source_repository_and_revision", ReadOnly = true, OpenWorld = false)]
    [Description("""
        Which repository is this server answering from? Returns one line: absolute repo
        root, short HEAD revision (with dirty marker), and document count. Pass projectPath to ask about a linked worktree.

        Use when a docs answer names a file missing from your checkout, or when several
        servers may be bound to different repositories. Not needed otherwise: every docs
        tool already leads with this line.

        Zero documents is not an error; the line still reports the root.
        """)]
    public async Task<string> DocsStatusAsync(
        [Description("Absolute path of your worktree; omit for the server's checkout.")] string? projectPath = null,
        CancellationToken cancellationToken = default)
    {
        if (await RedirectAsync(projectPath, tools => tools.DocsStatusAsync(cancellationToken: cancellationToken), cancellationToken).ConfigureAwait(false) is { } redirected)
            return redirected;
        return await Bound.Query.DocsStatusAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Answers for one stack: which of this repository's written standards is the local answer
    /// for that technology, and what it says.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The caller is an agent that ships with its own idea of how C# or tests are written. A
    /// confident answer that turns out to be another repository's standard is worse than a
    /// plain miss, because nothing in the response looks wrong — so the identity block names
    /// the corpus's own declared technology and the status is named in a warning rather than
    /// left for the reader to infer.
    /// </para>
    /// <para>
    /// The rule-id index is emitted ahead of the prose on purpose. Follow-up work hangs off
    /// the ids a standard states, and an index that depends on how much prose fitted into the
    /// caller's budget is an index nobody can rely on.
    /// </para>
    /// </remarks>
    [McpServerTool(Name = "docs_get_coding_standard_for_technology", ReadOnly = true, OpenWorld = false)]
    [Description("""
        Use when you are about to write or review code in one of this repository's stacks and
        need the local answer rather than the one you shipped with: how C# is written here, how
        a test is written here, what a rule id in this repository means for the code in front of
        you. Returns one bundle for the technology: the rule ids it states, the KW skill names,
        then — when you name a topic — the standard's sections that match it, then the shared
        rules, the parent technology's rules when the standard names a parent, and the
        technology's rules. With no topic the rules come before the standard's sections. The ids
        and skill names come first, so a budget never cuts them away; a named topic keeps its
        matching sections ahead of the general rules, so the budget cuts those rules first. The
        remaining prose is fitted to the budget and shortened or dropped, and one closing line
        names what was left out and says a larger charBudget returns it.

        Pass the technology ('csharp', 'test') or the property name the repository instructions
        use for it ('csharp-coding-standard'). A technology this repository declares no standard
        for is an explicit miss that names the ones it does declare, and a standard whose status
        is not current still answers and says so. A topic that matches no section still returns
        the standard, with a one-line note that the topic selected nothing, so the prose is
        there rather than a list of headings to go and read.
        """)]
    public async Task<string> AgentCodingStandardsAsync(
        [Description("""
            The technology to answer for — 'csharp', 'test' — or the property name the repository
            instructions use for it, where 'csharp-coding-standard' and '<csharp-coding-standard>'
            are the same request as 'csharp'. Matched case-insensitively.
            """)] string technology,
        [Description("""
            What you are doing in that stack ('naming', 'error handling', 'pull request review'),
            to bring back the sections that answer it. Omit it for the standard itself.
            """)] string? topic = null,
        [Description("""
            Total characters of the whole response, provenance header included (1000-120000).
            Defaults to 12000. A value outside the range is clamped to the nearer bound, so a
            budget below the floor behaves as the floor rather than as an empty answer.
            """)] int charBudget = DocumentIndex.DefaultCharBudget,
        [Description("Absolute path of your worktree; omit for the server's checkout.")] string? projectPath = null,
        CancellationToken cancellationToken = default)
    {
        if (await RedirectAsync(projectPath, tools => tools.AgentCodingStandardsAsync(technology, topic, charBudget, cancellationToken: cancellationToken), cancellationToken).ConfigureAwait(false) is { } redirected)
            return redirected;
        return await Bound.Query.AgentCodingStandardsAsync(technology, topic, charBudget, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Loads one KW skill by name: its instructions, its folder and the paths of its reference files.</summary>
    /// <param name="name">The skill's name.</param>
    /// <param name="projectPath">The worktree whose skills answer, or null for this server's checkout.</param>
    [McpServerTool(Name = "load_skill", ReadOnly = false, OpenWorld = false)]
    [Description("""
        Use when a task prompt's KW skills list, or a coding standard's, names a skill whose description
        fits your work, to read that skill's instructions before you start. Pass the skill's name. The
        reply names the skill's folder and the paths of its reference files, which you open when you need
        them; their contents are not returned. A name that is not a skill is answered with the skills that
        exist, not an error. It may copy a shipped skill into your home folder so its reference files can be read.
        """)]
    public async Task<string> LoadSkillAsync(
        [Description("The skill's name, as the KW skills list gives it.")] string name,
        [Description("Absolute path of your worktree; omit for the server's checkout.")] string? projectPath = null,
        CancellationToken cancellationToken = default)
    {
        if (await RedirectAsync(projectPath, tools => tools.LoadSkillAsync(name, cancellationToken: cancellationToken), cancellationToken).ConfigureAwait(false) is { } redirected)
            return redirected;
        return await Bound.Query.LoadSkillAsync(name, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Tells the conductor which agent to dispatch for one task, without returning the prompt text.
    /// </summary>
    /// <remarks>
    /// The conductor dispatches a task id and a few header lines; a hook on that dispatch replaces the
    /// task-id line with the whole prompt before the worker starts. The conductor therefore needs the
    /// agent's name, not the prompt, and this tool answers with exactly that: who to dispatch, the
    /// difficulty in use and who rated it, the technology, and anything the prompt budget left out.
    /// The harness is the calling client's own name, so the caller never names it and cannot get it wrong.
    /// On a harness whose hook cannot rewrite the dispatch, and on a client name no probe, log or source has verified, it
    /// also writes the prompt file and answers with its path, so this tool is not read-only.
    /// </remarks>
    [McpServerTool(Name = "docs_build_task_prompt_for_agent_dispatch", ReadOnly = false, OpenWorld = false)]
    [Description("""
        Use when you are the conductor about to dispatch a worker for a task: call it with the task id
        and it names the agent to dispatch. Answers with the agent, the difficulty in use and its
        source, the technology the task is written in, and anything the prompt budget left out. It
        never returns the prompt text: dispatch the task id, and the dispatch hook expands it into the
        full prompt for the worker. A prompt that cannot be built is refused with the command that
        repairs its task file, so no worker starts with only a task id.

        Name a technology instead of a task id for a dispatch that belongs to no task. Rate a coding
        dispatch with a difficulty and the reply names the matching developer agent; a failed attempt
        steps it up. For any other agent, such as a researcher, name it: its prompt then leaves out
        the developer's gates and leave to commit.

        Do not name your harness: the tool reads it from the MCP client you are running in. Where that
        harness's hook cannot rewrite the dispatch, or the client is one this tool has not verified, the
        prompt is written to one file under the run's scratch folder and this reply carries the path;
        name that path in the dispatch and tell the worker to read it first.
        """)]
    public async Task<string> BuildTaskPromptAsync(
        McpServer server,
        [Description("""
            The task id from the plan or specification, written any natural way: T1, t1, task 1, 1.
            Omit it only when you name a technology for a dispatch that belongs to no task.
            """)] string? taskId = null,
        [Description("The technology a dispatch with no task names, such as 'csharp'. Ignored when a task id is given.")] string? technology = null,
        [Description("The plan or specification the task is in, when the checkout has more than one active plan.")] string? plan = null,
        [Description("A file holding the results earlier tasks reported, when this is a retry.")] string? priorResults = null,
        [Description("How many attempts at this task already failed; the retry's step-up reads it.")] int failedAttempts = 0,
        [Description("Your rating of a dispatch with no task: 'easy', 'medium' or 'hard'. Omit it for medium. Ignored when a task id is given.")] string? difficulty = null,
        [Description("The agent a dispatch with no task goes to when it is not a developer, such as 'platform-researcher'. Ignored when a task id is given.")] string? agent = null,
        [Description("Absolute path of your worktree; omit for the server's checkout.")] string? projectPath = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);
        return await BuildTaskPromptForClientAsync(
            server.ClientInfo?.Name,
            taskId,
            technology,
            plan,
            priorResults,
            failedAttempts,
            difficulty,
            agent,
            projectPath,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Builds the dispatch answer for the MCP client named <paramref name="clientName"/>, as its
    /// <c>initialize</c> request named it.
    /// </summary>
    /// <param name="clientName">The <c>clientInfo.name</c> the calling client sent, or null when it sent none.</param>
    /// <param name="taskId">The task to build a prompt for, or null when the dispatch names a technology.</param>
    /// <param name="technology">The technology of a dispatch that belongs to no task.</param>
    /// <param name="plan">The plan or specification the task is in, when more than one is active.</param>
    /// <param name="priorResults">The file holding earlier tasks' reported results, when this is a retry.</param>
    /// <param name="failedAttempts">How many attempts at this task already failed; the retry's step-up reads it.</param>
    /// <param name="difficulty">The caller's rating of a dispatch that belongs to no task, or null for medium.</param>
    /// <param name="agent">The non-developer agent a dispatch that belongs to no task goes to, or null for a developer.</param>
    /// <param name="projectPath">Another worktree of this repository to answer for, or null for the server's root.</param>
    internal async Task<string> BuildTaskPromptForClientAsync(
        string? clientName,
        string? taskId = null,
        string? technology = null,
        string? plan = null,
        string? priorResults = null,
        int failedAttempts = 0,
        string? difficulty = null,
        string? agent = null,
        string? projectPath = null,
        CancellationToken cancellationToken = default)
    {
        if (await RedirectAsync(
                projectPath,
                tools => tools.BuildTaskPromptForClientAsync(
                    clientName,
                    taskId,
                    technology,
                    plan,
                    priorResults,
                    failedAttempts,
                    difficulty,
                    agent,
                    cancellationToken: cancellationToken),
                cancellationToken).ConfigureAwait(false) is { } redirected)
        {
            return redirected;
        }

        string? harness = McpClientHarness.TokenFor(clientName);

        DiagnosticReport report = new();
        if (!Bound.HostConfiguration.TryLoad(Bound.RepositoryRoot, report, out KyberWeaveConfig config))
        {
            return await Bound.Query.ProvenanceAsync(cancellationToken).ConfigureAwait(false)
                   + "\nprompt: none\nreason: this checkout's configuration could not be loaded. Run 'kyber-weave docs validate .' in it.";
        }

        TaskPromptResult prompt = await Bound.Prompts.BuildAsync(
            new TaskPromptRequest(
                Bound.RepositoryRoot,
                taskId,
                plan,
                // An agent alone would build a role-only prompt that no file or hook delivers, so it needs a technology.
                Agent: string.IsNullOrWhiteSpace(taskId) && !string.IsNullOrWhiteSpace(technology) ? agent : null,
                PriorResultsPath: priorResults,
                Technology: technology,
                FailedAttempts: failedAttempts,
                // A client no probe, log or source has verified is built for no rewriting harness, so the prompt goes to the file
                // the reply names instead of being read as a dispatch some hook already carries.
                Harness: harness ?? McpClientHarness.UnverifiedToken,
                Difficulty: difficulty),
            config,
            cancellationToken).ConfigureAwait(false);

        return await FormatTaskPromptAsync(prompt, taskId, clientName, harness, cancellationToken).ConfigureAwait(false);
    }

    private async Task<string> FormatTaskPromptAsync(
        TaskPromptResult prompt,
        string? taskId,
        string? clientName,
        string? harness,
        CancellationToken cancellationToken)
    {
        StringBuilder text = new();
        text.Append(await ProvenanceLineAsync(cancellationToken).ConfigureAwait(false)).Append('\n');
        if (!prompt.Built)
        {
            text.Append("prompt: none\nreason: ").Append(prompt.Refusal);
            return text.ToString();
        }

        text.Append("prompt: built\n");
        text.Append("agent: ").Append(prompt.Agent ?? "none").Append('\n');
        if (prompt.Substitution is not null)
            text.Append("substituted: ").Append(prompt.Substitution).Append('\n');
        text.Append("difficulty: ").Append(prompt.Difficulty ?? "none");
        if (prompt.DifficultySource is not null)
            text.Append(" (source: ").Append(prompt.DifficultySource).Append(')');
        text.Append('\n');
        text.Append("technology: ").Append(prompt.Technology ?? "none").Append('\n');
        text.Append("left out: ").Append(prompt.LeftOut.Count == 0 ? "none" : string.Join("; ", prompt.LeftOut)).Append('\n');
        text.Append("harness: ");
        if (harness is not null)
        {
            text.Append(harness).Append(" (from MCP client '").Append(clientName).Append("')\n");
        }
        else
        {
            text.Append("unknown MCP client '").Append(clientName ?? "(none)")
                .Append("'; the prompt file was written\n");
        }

        if (prompt.PromptFile is not null)
        {
            text.Append("prompt file: ").Append(prompt.PromptFile).Append('\n');
            text.Append("\nThe prompt text is not returned. This harness's hook cannot rewrite the dispatch, so the prompt is in the file above: name that path in the dispatch and tell the worker to read it first.");
            text.Append(string.IsNullOrWhiteSpace(taskId)
                ? " The file holds no task: write your own <task> part in the dispatch, with a short slug for the task gate."
                : " A worker that starts without it runs 'kyber-weave docs packet <task id>'.");
            return text.ToString();
        }

        text.Append("prompt file: none\n");
        text.Append(string.IsNullOrWhiteSpace(taskId)
            ? $"\nThe prompt text is not returned. Dispatch the agent above with `TECHNOLOGY: {prompt.Technology}` in the header block at the top (after `KYBER-ARBITER: true` when you send that line) and your own <task> part below it, with a short slug for the task gate; the dispatch hook replaces the header block with the prompt."
            : "\nThe prompt text is not returned. Dispatch the agent above with the task id and the dispatch hook inserts it; a worker that starts without it runs 'kyber-weave docs packet <task id>'.");
        return text.ToString();
    }

    /// <summary>
    /// Routes a per-call <c>projectPath</c> to the tools bound to that worktree, or refuses it. Null only in bound mode, when
    /// the call is for this server's own root, so the caller answers it; an any-repo server always answers here.
    /// </summary>
    private async Task<string?> RedirectAsync(
        string? projectPath,
        Func<DocsTools, Task<string>> call,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(projectPath))
            return _bound is null
                ? await ProvenanceLineAsync(cancellationToken).ConfigureAwait(false) + "\n" + MissingProjectPath
                : null;

        if (_roots is null)
        {
            return await ProvenanceLineAsync(cancellationToken).ConfigureAwait(false)
                + "\nprojectPath was refused: this server answers for one checkout only.";
        }

        DocsRootRegistry.DocsRootResolution resolution =
            await _roots.TryResolveAsync(projectPath, cancellationToken).ConfigureAwait(false);
        if (!resolution.Resolved)
        {
            return await ProvenanceLineAsync(cancellationToken).ConfigureAwait(false)
                + "\nprojectPath was refused: " + resolution.Refusal;
        }

        if (resolution.Tools is not null) return await call(resolution.Tools).ConfigureAwait(false);
        return _bound is null
            ? await ProvenanceLineAsync(cancellationToken).ConfigureAwait(false)
                + "\nprojectPath was refused: no tools were built for it."
            : null;
    }

    /// <summary>The provenance line of this server's own root, or the any-repo line when it holds none.</summary>
    private async Task<string> ProvenanceLineAsync(CancellationToken cancellationToken) =>
        _bound is null
            ? AnyRepoProvenance
            : await _bound.Query.ProvenanceAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>The services bound to one root, held together so an any-repo server holds none of them.</summary>
    private sealed record BoundRoot(
        IDocsQueryService Query,
        IPlanLifecycleService PlanLifecycle,
        IRunDeliveryService Delivery,
        IToolingCheckService ToolingCheck,
        ITaskPromptService Prompts,
        IDocsHostConfiguration HostConfiguration,
        string RepositoryRoot);
}
