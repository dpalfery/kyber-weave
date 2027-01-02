using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using KyberWeave.Contracts.Docs;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Diagnostics;
using KyberWeave.Core.Docs.Analysis.Claims;
using KyberWeave.Core.Docs.Analysis.Glossary;
using KyberWeave.Core.Docs.Analysis.Model;
using KyberWeave.Core.Docs.KwSkills;
using KyberWeave.Core.Docs.Model;
using KyberWeave.Core.Docs.Search;
using KyberWeave.Domain.Docs;
using KyberWeave.Domain.Skills;

namespace KyberWeave.Mcp;

/// <summary>
/// The documentation retrieval answers behind the docs MCP tools, for one repository root. Output is
/// capped the way <c>codegraph_explore</c> caps its own: a retrieval tool that returns a whole corpus
/// is a slower grep.
/// </summary>
public sealed partial class DocsQueryService : IDocsQueryService
{
    /// <summary>Hard ceiling on any single section, so one huge section cannot crowd out
    /// every other document in the response.</summary>
    private const int SectionCharCap = 6000;

    /// <summary>The range a caller's <c>charBudget</c> is clamped to on the coding-standard
    /// surface. Below the floor the answer would be an identity block with no prose, and
    /// above the ceiling one call could pull the corpus.</summary>
    private const int MinCharBudget = 1000;
    private const int MaxCharBudget = 120_000;

    /// <summary>Rule ids listed in one standard's index. A standard that cites more than this
    /// is summarized rather than dumped: a hundred ids is a slower grep, not an answer.</summary>
    private const int RuleIdCap = 50;

    /// <summary>What a citation of an id the index did not list is replaced with, so the cap
    /// the response states is a cap it keeps, and the omission is visible rather than silent.</summary>
    private const string WithheldRuleId = "[rule id withheld]";

    /// <summary>
    /// The reply to a call that named no technology: a caller error rather than a lookup miss,
    /// which is why it names both forms a caller may have in hand — the technology itself, and
    /// the configuration registry's property name for it that the repository instructions use.
    /// </summary>
    private const string StandardUsage = """
        Name the technology to answer for, or the property name this repository's instructions
        use for it. Both forms work: 'csharp' and 'csharp-coding-standard' are the same request,
        as is '<csharp-coding-standard>'.
        """;

    /// <summary>The reply to a load that named no skill: the usage, so a blank call is a caller error with an answer.</summary>
    private const string LoadSkillUsage = """
        Pass the name of a KW skill: the name a task prompt's KW skills list, or a coding standard's,
        gives it, such as 'plan-craft'.
        """;

    /// <summary>Code joins listed per document.</summary>
    private const int JoinCap = 20;

    /// <summary>Skills named in the unknown-skill reply before the remainder is counted.</summary>
    private const int SkillNameCap = 20;

    /// <summary>Longest echoed unknown skill name, so a caller's text can neither forge nor blow the reply.</summary>
    private const int UnknownNameEchoCap = 80;

    /// <summary>Skills-list problems named in one answer before the remainder is counted.</summary>
    private const int SkillProblemCap = 10;

    /// <summary>Skills listed in one answer's KW skills section before the remainder is counted.</summary>
    private const int SkillEntryCap = 20;

    /// <summary>
    /// Characters held back from a coding-standard answer's body for the closing left-out line,
    /// so naming what did not fit cannot itself push the answer past the caller's budget. The
    /// budget covers the whole response, header included. The excerpt markers are not paid from
    /// this reserve: they are part of the fitted body, so this is the closing line's own upper
    /// bound (five names of up to twenty-eight characters, a remainder count, and the sentence).
    /// </summary>
    private const int LeftOutReserve = 300;

    /// <summary>Names the closing left-out line lists before it counts the rest.</summary>
    private const int LeftOutNameCap = 5;

    /// <summary>Longest one named omitted part, so a heading cannot blow the closing line.</summary>
    private const int LeftOutNameCharCap = 28;

    /// <summary>Hard caps for the conversational analysis surface.</summary>
    private const int AnalysisCandidateCap = 20;
    private const int AnalysisCharCap = 12000;
    private const int AnalysisEvidenceCap = 8;

    private static readonly HashSet<string> AnalysisKindNames = new(StringComparer.OrdinalIgnoreCase)
    {
        nameof(AnalysisRuleKind.Duplicate),
        nameof(AnalysisRuleKind.Conflict),
        nameof(AnalysisRuleKind.Terminology)
    };

    private readonly DocumentIndexHost _host;
    private readonly IDocsAnalysisReader? _analysisReader;
    private readonly ICodeGraphFreshnessGate _freshness;
    private readonly IDocsGateRunner _gates;
    private readonly ICorpusProvenance _provenance;
    private readonly IKwSkillCatalog _skills;

    /// <summary>Answers over <paramref name="host"/>, with the analysis and gate collaborators the composition root chose.</summary>
    /// <param name="host">The corpus this service answers from.</param>
    /// <param name="analysisReader">The analysis port, or null when this host has no analysis surface.</param>
    /// <param name="freshness">The CodeGraph refresh schedule, or null to answer from the documents on disk with no CodeGraph check at all.</param>
    /// <param name="gates">Runs the schema and drift gates.</param>
    /// <param name="provenance">Formats the provenance header.</param>
    /// <param name="skills">Lists and loads the KW skills of this checkout.</param>
    /// <remarks>
    /// The schedule is opt-in, and null means no schedule, because it is a gate as much as a refresh:
    /// where the repository declares CodeGraph and the index is unreadable, a scheduled tool returns
    /// <c>STATUS: TOOL_FAILURE</c> in place of its answer. A caller that passes nothing is asking a
    /// document question and has not asked for a tool-availability gate — a CI runner has no index to
    /// satisfy one — so a default schedule would withhold answers those callers can have. Keeping an
    /// index fresh is a decision for the process, made once at the composition root.
    /// </remarks>
    public DocsQueryService(
        DocumentIndexHost host,
        IDocsAnalysisReader? analysisReader,
        ICodeGraphFreshnessGate? freshness,
        IDocsGateRunner gates,
        ICorpusProvenance provenance,
        IKwSkillCatalog skills)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _analysisReader = analysisReader;
        _freshness = freshness ?? NoCodeGraphRefresh.Instance;
        _gates = gates ?? throw new ArgumentNullException(nameof(gates));
        _provenance = provenance ?? throw new ArgumentNullException(nameof(provenance));
        _skills = skills ?? throw new ArgumentNullException(nameof(skills));
    }

    public async Task<string> ExploreAsync(
        string query,
        string? cursor,
        CancellationToken cancellationToken = default)
    {
        CodeGraphGate gate = await CheckCodeGraphAsync(cancellationToken).ConfigureAwait(false);
        if (gate.Failure is { } failure) return Blocked(await ProvenanceAsync(null, cancellationToken).ConfigureAwait(false), failure);
        DocumentIndex index = _host.Current();
        string provenance = await ProvenanceAsync(index, cancellationToken).ConfigureAwait(false);

        ExploreAnswer answer = index.Explore(query, cursor);

        if (answer.IsInvalidCursor)
        {
            return Lead(gate, provenance, answer.InvalidCursorMessage ?? string.Empty);
        }

        if (answer.IsMiss)
        {
            string docsIndex = Path.Combine(_host.DocsRelativeRoot, "README.md").Replace('\\', '/');
            return Lead(gate, provenance, $"""
                No document in the documentation tree scored above the relevance threshold for '{query}'.
                {answer.DocumentsConsidered} documents were considered.

                This is a real miss, not an empty corpus. Either the subject is undocumented, or the
                question uses vocabulary the documentation does not. Try naming a component, a doc-id
                ("webui/architecture"), or a code symbol; or fall back to reading {docsIndex}.
                """);
        }

        return Lead(gate, provenance, FormatExploreAnswer(answer));
    }

    private const string ExploreReadingRule =
        "Confidence compares this answer with the best answer from any other document. At 0.60 or higher, and not marked incomplete, use it. Below 0.60, read the passage first: if it answers the question, use it; if it stops mid-section, call docs_answer_question_from_repo_documentation again with the cursor; only when it does not answer, ask one narrower question.";

    private static string FormatExploreAnswer(ExploreAnswer answer)
    {
        StringBuilder sb = new();
        sb.Append("confidence: ")
          .Append(answer.Confidence.ToString("0.00", CultureInfo.InvariantCulture))
          .AppendLine();
        sb.AppendLine(ExploreReadingRule);

        if (answer.Incomplete && answer.CursorToken is not null)
        {
            sb.Append("This answer is incomplete. Call docs_answer_question_from_repo_documentation again with the same question and cursor \"")
              .Append(answer.CursorToken)
              .AppendLine("\".");
            sb.AppendLine();
        }

        if (!answer.Incomplete && answer.MoreAvailable && answer.CursorToken is not null)
        {
            sb.Append("More of this section is available; ask again with the same question and cursor \"")
              .Append(answer.CursorToken)
              .AppendLine("\" only if the passage below does not answer it.");
            sb.AppendLine();
        }

        DocumentModel source = answer.SourceDocument
            ?? throw new InvalidOperationException("An answer that is not a miss must name its source document.");
        string path = source.RelativePath.Replace('\\', '/');
        if (string.IsNullOrEmpty(answer.SourceHeading))
        {
            sb.Append("source: ").AppendLine(path);
        }
        else
        {
            sb.Append("source: ").Append(path).Append(" — ").AppendLine(answer.SourceHeading);
        }

        sb.AppendLine();
        sb.Append(answer.Prose);

        return sb.ToString();
    }

    public async Task<string> ForSymbolAsync(
        string symbol,
        CancellationToken cancellationToken = default)
    {
        CodeGraphGate gate = await CheckCodeGraphAsync(cancellationToken).ConfigureAwait(false);
        if (gate.Failure is { } failure) return Blocked(await ProvenanceAsync(null, cancellationToken).ConfigureAwait(false), failure);
        DocumentIndex index = _host.Current();
        string provenance = await ProvenanceAsync(index, cancellationToken).ConfigureAwait(false);

        IReadOnlyList<DocumentHit> hits = index.ForSymbol(symbol);

        if (hits.Count == 0)
        {
            return Lead(
                gate,
                provenance,
                $"No document declares '{symbol}' in its code-refs frontmatter. " +
                "It may be undocumented, or documented only in prose.");
        }

        StringBuilder sb = new();
        sb.Append(hits.Count).Append(hits.Count == 1 ? " document declares '" : " documents declare '")
          .Append(symbol).AppendLine("' in code-refs.");

        foreach (DocumentHit hit in hits)
        {
            sb.AppendLine();
            AppendIdentity(sb, hit, WithheldRuleIds.None);
            AppendJoins(sb, hit);
        }

        return Lead(gate, provenance, sb.ToString());
    }

    public async Task<string> AnalysisCandidatesAsync(
        string? kind,
        string? cursor,
        int limit,
        int charBudget,
        CancellationToken cancellationToken = default)
    {
        CodeGraphGate gate = await CheckCodeGraphAsync(cancellationToken).ConfigureAwait(false);
        if (gate.Failure is { } failure) return Blocked(await ProvenanceAsync(null, cancellationToken).ConfigureAwait(false), failure);
        DocumentIndex index = _host.Current();
        string provenance = await ProvenanceAsync(index, cancellationToken).ConfigureAwait(false);

        int effectiveBudget = Math.Max(0, Math.Clamp(charBudget, 0, AnalysisCharCap) - provenance.Length - 1);

        if (_analysisReader is null)
            return Lead(gate, provenance, "Documentation analysis is unavailable in this host.");

        if (!TryParseKind(kind, out AnalysisRuleKind? parsedKind))
        {
            return Lead(
                gate,
                provenance,
                CapToBudget(
                    $"Unknown documentation-analysis kind '{kind}'. Use duplicate, conflict, or terminology.",
                    effectiveBudget));
        }

        DocumentationAnalysisResult result;
        try
        {
            result = await _analysisReader.AnalyzeAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (DocsToolSupport.IsExpectedReadFailure(exception))
        {
            return Lead(
                gate,
                provenance,
                CapToBudget(
                    $"Documentation analysis is unavailable: {exception.Message}",
                    effectiveBudget));
        }

        AnalysisCandidate[] ordered =
        [
            .. result.Candidates
                .Where(candidate => parsedKind is null || candidate.Kind == parsedKind)
                .OrderBy(candidate => candidate.Kind)
                .ThenBy(candidate => candidate.Term, StringComparer.Ordinal)
                .ThenBy(candidate => candidate.Id, StringComparer.Ordinal)
        ];
        int start = ResolveCursor(ordered, cursor);
        if (start < 0)
        {
            return Lead(
                gate,
                provenance,
                CapToBudget(
                    $"The analysis cursor '{cursor}' is no longer present. Start again without a cursor.",
                    effectiveBudget));
        }

        int effectiveLimit = Math.Clamp(limit, 1, AnalysisCandidateCap);
        StringBuilder sb = new(Math.Min(effectiveBudget, 4096));
        AppendAnalysisMetrics(sb, result);

        if (start >= ordered.Length)
        {
            sb.AppendLine(parsedKind is null
                ? "No documentation-analysis candidates are pending."
                : $"No {parsedKind.Value.ToString().ToUpperInvariant()} candidates are pending.");
            return Lead(gate, provenance, CapToBudget(sb.ToString(), effectiveBudget));
        }

        int emitted = 0;
        string? lastCursor = null;
        while (emitted < effectiveLimit && start + emitted < ordered.Length)
        {
            AnalysisCandidate candidate = ordered[start + emitted];
            bool moreAfter = start + emitted + 1 < ordered.Length;
            string cursorFooter = moreAfter ? $"next cursor: {candidate.Id}{Environment.NewLine}" : string.Empty;
            int available = effectiveBudget - sb.Length - cursorFooter.Length;
            if (available <= 0) break;

            string block = FormatCandidate(candidate);
            sb.Append(CapToBudget(block, available));
            emitted++;
            lastCursor = candidate.Id;

            if (block.Length > available) break;
        }

        if (emitted == 0)
            return Lead(
                gate,
                provenance,
                CapToBudget(
                    sb.AppendLine("The response budget is too small for a candidate.").ToString(),
                    effectiveBudget));

        if (start + emitted < ordered.Length && lastCursor is not null)
        {
            string footer = $"next cursor: {lastCursor}{Environment.NewLine}";
            if (sb.Length + footer.Length <= effectiveBudget) sb.Append(footer);
        }

        return Lead(gate, provenance, CapToBudget(sb.ToString(), effectiveBudget));
    }

    public async Task<string> GlossaryAsync(
        string term,
        CancellationToken cancellationToken = default)
    {
        CodeGraphGate gate = await CheckCodeGraphAsync(cancellationToken).ConfigureAwait(false);
        if (gate.Failure is { } failure) return Blocked(await ProvenanceAsync(null, cancellationToken).ConfigureAwait(false), failure);
        DocumentIndex index = _host.Current();
        string provenance = await ProvenanceAsync(index, cancellationToken).ConfigureAwait(false);

        int effectiveBudget = Math.Max(0, AnalysisCharCap - provenance.Length - 1);

        if (_analysisReader is null)
            return Lead(gate, provenance, "The managed documentation glossary is unavailable in this host.");
        if (string.IsNullOrWhiteSpace(term))
            return Lead(gate, provenance, "Provide a glossary term to look up.");

        GlossaryLookupResult result;
        try
        {
            result = _analysisReader.LookupGlossary(term);
        }
        catch (Exception exception) when (DocsToolSupport.IsExpectedReadFailure(exception))
        {
            return Lead(
                gate,
                provenance,
                CapToBudget(
                    $"The managed documentation glossary is unavailable: {exception.Message}",
                    effectiveBudget));
        }

        if (result.Senses.Count == 0)
        {
            return Lead(
                gate,
                provenance,
                CapToBudget(
                    $"No glossary senses are declared for '{result.Term.ReplaceLineEndings(" ")}'.",
                    effectiveBudget));
        }

        StringBuilder sb = new();
        sb.Append(result.Senses.Count)
          .Append(result.Senses.Count == 1 ? " glossary sense for '" : " glossary senses for '")
          .Append(result.Term.ReplaceLineEndings(" "))
          .AppendLine("'.");
        foreach (GlossarySense sense in result.Senses
                     .OrderBy(sense => sense.Status)
                     .ThenBy(sense => sense.Id, StringComparer.Ordinal)
                     .Take(AnalysisCandidateCap))
        {
            sb.AppendLine();
            sb.Append("sense: ").AppendLine(sense.Id);
            sb.Append("status: ").AppendLine(sense.Status.ToString().ToUpperInvariant());
            sb.Append("definition: ").AppendLine(
                string.IsNullOrWhiteSpace(sense.Definition)
                    ? "(not yet defined)"
                    : CapToBudget(sense.Definition.ReplaceLineEndings(" "), 1000));
            sb.Append("scope: ").AppendLine(
                sense.Scopes.Count == 0
                    ? "(none)"
                    : CapToBudget(
                        string.Join("; ", sense.Scopes.Take(AnalysisEvidenceCap).Select(scope => CapToBudget(scope, 240))),
                        1000));
            sb.Append("aliases: ").AppendLine(
                sense.Aliases.Count == 0
                    ? "(none)"
                    : CapToBudget(
                        string.Join("; ", sense.Aliases.Take(AnalysisEvidenceCap).Select(alias => CapToBudget(alias, 240))),
                        1000));
        }

        if (result.Senses.Count > AnalysisCandidateCap)
            sb.AppendLine(CultureInfo.InvariantCulture, $"… {result.Senses.Count - AnalysisCandidateCap} more senses omitted by the hard cap.");
        return Lead(gate, provenance, CapToBudget(sb.ToString(), effectiveBudget));
    }

    public async Task<string> DocsValidateAsync(
        bool mergeReady,
        string baseRef,
        int charBudget,
        CancellationToken cancellationToken = default)
    {
        CodeGraphGate gate = await CheckCodeGraphAsync(cancellationToken).ConfigureAwait(false);
        if (gate.Failure is { } failure) return Blocked(await ProvenanceAsync(null, cancellationToken).ConfigureAwait(false), failure);
        DocumentIndex index = _host.Current();
        string provenance = await ProvenanceAsync(index, cancellationToken).ConfigureAwait(false);

        DiagnosticReport report = new();
        _gates.ValidateSchema(
            _host.RepositoryRoot,
            _host.LoadDocumentSet,
            mergeReady,
            mergeReady ? baseRef : null,
            report);

        return FormatGateResponse(gate, provenance, report, charBudget);
    }

    public async Task<string> DocsDriftAsync(
        int charBudget,
        CancellationToken cancellationToken = default)
    {
        CodeGraphGate gate = await CheckCodeGraphAsync(cancellationToken).ConfigureAwait(false);
        DocumentIndex index = _host.Current();
        string provenance = await ProvenanceAsync(index, cancellationToken).ConfigureAwait(false);

        // This tool answers even when the gate reports a failure, and that is deliberate: its
        // verdict is the CodeGraph failure report the caller came for — the linter emits a
        // critical diagnostic naming the unreadable index and its remedy, and its result line is
        // the documented second line of the response. Replacing that with the generic block would
        // throw away the findings. The gate's one-line note still rides above the verdict.
        DiagnosticReport report = new();
        await _gates.CheckDriftAsync(
            _host.RepositoryRoot,
            _host.LoadDocumentSet,
            _host.CreateCodeGraphResolver,
            report,
            cancellationToken).ConfigureAwait(false);

        return FormatGateResponse(gate, provenance, report, charBudget);
    }

    /// <summary>
    /// Reports the provenance of the corpus this server answers from, with no query. This is
    /// the cheap session-start check an agent calls before trusting any other docs tool.
    /// </summary>
    public async Task<string> DocsStatusAsync(CancellationToken cancellationToken = default)
    {
        DocumentIndex index = _host.Current();
        return await ProvenanceAsync(index, cancellationToken).ConfigureAwait(false);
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
    /// caller's budget is an index nobody can rely on. The same goes for the skill names: the
    /// budget bounds the whole response, header included, so everything else is cut before them
    /// and one closing line names what did not fit.
    /// </para>
    /// <para>
    /// When the caller names a topic, the matching sections of the standard are emitted before
    /// the shared and technology rules. Those rules are the general part of the bundle; putting
    /// them first spent the budget on them and cut the section the caller asked for.
    /// </para>
    /// </remarks>
    public async Task<string> AgentCodingStandardsAsync(
        string technology,
        string? topic,
        int charBudget,
        CancellationToken cancellationToken = default)
    {
        CodeGraphGate gate = await CheckCodeGraphAsync(cancellationToken).ConfigureAwait(false);
        if (gate.Failure is { } failure) return Blocked(await ProvenanceAsync(null, cancellationToken).ConfigureAwait(false), failure);
        DocumentIndex index = _host.Current();
        string provenance = await ProvenanceAsync(index, cancellationToken).ConfigureAwait(false);

        // The index folds an unnamed technology into an empty result, so a caller error would
        // otherwise be answered with "no standard for ''". Usage prose is the honest reply to
        // a call that named nothing.
        if (string.IsNullOrWhiteSpace(technology))
            return Lead(gate, provenance, StandardUsage);

        string requested = technology.Trim().ReplaceLineEndings(" ");
        int budget = Math.Clamp(charBudget, MinCharBudget, MaxCharBudget);
        StandardsBundle? bundle = index.StandardsFor(requested);

        if (bundle?.Standard is null)
            return Lead(gate, provenance, StandardMiss(index, requested));

        // The budget covers the whole response, header included. The provenance line, the gate
        // note and each standard's identity block are emitted whole, so they are subtracted
        // before any prose is fitted; the left-out reserve is what the closing line may spend
        // without overrunning it, and the excerpt markers are fitted inside the content budget.
        int headerLength = provenance.Length
            + (gate.Note is { } headerNote ? headerNote.Length + 1 : 0)
            + 1;
        int bodyCap = Math.Max(0, budget - headerLength);

        StringBuilder sb = new();
        List<string> leftOut = [];
        IReadOnlyList<string> ruleIds = RuleIds(bundle.Standard);
        WithheldRuleIds withheld = WithheldRuleIds.For(ruleIds);

        // The identity block of every standard that will answer is fixed text, so it is paid for
        // before the skills, rule bodies and prose get their share. Counting it afterwards let a
        // long root path and a large bundle each spend the budget and then add the identity on
        // top, which is how a 1000-character request answered past its allowance.
        IReadOnlyList<DocumentHit> indexed = index.CodingStandards(requested, topic, 0);
        int identityLength = ReservedIdentityLength(requested, indexed, withheld);
        int contentCap = Math.Max(0, bodyCap - LeftOutReserve - identityLength);

        sb.Append("bundle: ").AppendLine(requested);
        AppendRuleIdIndex(sb, ruleIds);

        int remaining = Math.Max(0, contentCap - sb.Length);

        // The ids above and the skills here are what a worker acts on, so they are kept before
        // any prose. A named topic then spends the budget on the matching sections, so a cut
        // takes the general rules rather than the part the caller asked for. With no topic the
        // rules files still come before the standard's sections.
        remaining = AppendKwSkills(sb, bundle.Standard, requested, remaining, leftOut);

        bool topicNamed = !string.IsNullOrWhiteSpace(topic);
        if (topicNamed)
        {
            remaining = AppendStandardsProse(
                sb, index, requested, topic, withheld, remaining, leftOut);
        }

        remaining = AppendWholePart(sb, "Shared rules", bundle.SharedRules, remaining, leftOut);

        string? parent = bundle.Standard.Frontmatter.BuildsOn?.Trim();
        if (!string.IsNullOrWhiteSpace(parent))
        {
            remaining = AppendWholePart(sb, $"Parent rules ({parent})", bundle.ParentRules, remaining, leftOut);
        }

        remaining = AppendWholePart(sb, $"{requested} rules", bundle.Rules, remaining, leftOut);
        if (!topicNamed)
        {
            remaining = AppendStandardsProse(
                sb, index, requested, topic, withheld, remaining, leftOut);
        }

        AppendLeftOutLine(sb, leftOut);
        return Lead(gate, provenance, sb.ToString());
    }

    /// <summary>
    /// Appends every standard that answers the technology, each identity block whole and its
    /// prose fitted to what the response has left. A standard whose prose no longer fits is named
    /// in <paramref name="leftOut"/> rather than silently dropped.
    /// </summary>
    /// <param name="sb">The response being built.</param>
    /// <param name="index">The corpus index the excerpts come from.</param>
    /// <param name="requested">The technology the caller named.</param>
    /// <param name="topic">The caller's topic, when it named one.</param>
    /// <param name="withheld">The rule ids this response may not print.</param>
    /// <param name="remaining">The characters the body has left.</param>
    /// <param name="leftOut">The parts the closing line names.</param>
    private static int AppendStandardsProse(
        StringBuilder sb,
        DocumentIndex index,
        string requested,
        string? topic,
        WithheldRuleIds withheld,
        int remaining,
        List<string> leftOut)
    {
        int standardBudget = Math.Max(0, remaining);
        IReadOnlyList<DocumentHit> hits = index.CodingStandards(requested, topic, standardBudget);

        // A topic that matched nothing still returns the standard, which means the same call
        // made without a topic.
        IReadOnlyDictionary<string, DocumentExcerpt>? withoutTopic = null;

        foreach (DocumentHit hit in hits)
        {
            // The identity block is fixed text already paid for out of the budget, so it is
            // emitted whole without spending what the prose has left.
            sb.Append("## ").Append(requested).AppendLine(" standard");
            AppendStandardIdentity(sb, hit, withheld);
            int start = sb.Length;

            if (hit.Excerpt.Sections.Count == 0)
            {
                if (hit.Document.Sections.Count == 0)
                {
                    AppendBodyWithNoSections(sb);
                    remaining = Math.Max(0, remaining - (sb.Length - start));
                    continue;
                }

                withoutTopic ??= index
                    .CodingStandards(requested, charBudget: standardBudget)
                    .ToDictionary(
                        whole => whole.Document.RelativePath,
                        whole => whole.Excerpt,
                        StringComparer.Ordinal);

                // A blank topic cannot reach here — it selects the whole standard rather than
                // ranking sections — but the note names a topic, so it is only written for one.
                int beforeNote = sb.Length;
                if (!string.IsNullOrWhiteSpace(topic)) AppendTopicMiss(sb, topic);
                remaining = Math.Max(0, remaining - (sb.Length - beforeNote));

                DocumentExcerpt standard = withoutTopic.TryGetValue(
                    hit.Document.RelativePath, out DocumentExcerpt? wholeExcerpt)
                    ? wholeExcerpt
                    : DocumentExcerpt.Empty;

                remaining = AppendExcerptWithinBudget(sb, withheld.Elide(standard), remaining, "topic", leftOut);
                continue;
            }

            remaining = AppendExcerptWithinBudget(sb, withheld.Elide(hit.Excerpt), remaining, "topic", leftOut);
        }

        return remaining;
    }

    /// <summary>
    /// Appends one bundle part whole when it fits, or as much of it as fits with the rest named
    /// in the closing line. A rule body is document text like any other, so the budget has to
    /// bound it: left unbounded it is what made a 1000-character request answer with tens of
    /// thousands of characters.
    /// </summary>
    /// <param name="sb">The response being built.</param>
    /// <param name="heading">The part's heading.</param>
    /// <param name="document">The document holding the part, or null when this corpus has none.</param>
    /// <param name="remaining">The characters the body has left.</param>
    /// <param name="leftOut">The parts the closing line names.</param>
    private static int AppendWholePart(
        StringBuilder sb,
        string heading,
        DocumentModel? document,
        int remaining,
        List<string> leftOut)
    {
        if (document is null) return remaining;

        string body = document.Body.Trim();
        int headingCost = heading.Length + 4;
        int cost = headingCost + body.Length + 1;

        if (cost <= remaining)
        {
            sb.Append("## ").AppendLine(heading);
            sb.AppendLine(body);
            return remaining - cost;
        }

        if (remaining <= headingCost + 20)
        {
            leftOut.Add(heading);
            return remaining;
        }

        int room = Math.Max(0, remaining - headingCost - 3);
        sb.Append("## ").AppendLine(heading);
        sb.AppendLine(body[..Math.Min(body.Length, room)] + " …");
        leftOut.Add("part of " + heading);
        return 0;
    }

    /// <summary>
    /// Appends an excerpt's sections in document order, spending no more than
    /// <paramref name="remaining"/> on them and on the markers that name what the cut dropped.
    /// The first section survives in part even when it alone is over the budget, so the answer
    /// never degrades to a path and a heading; a marker too long for what is left is named in the
    /// closing line instead.
    /// </summary>
    /// <remarks>
    /// The markers are rendered before the section text is committed, because their length is
    /// what the old fixed reserve could not see: naming twenty omitted headings can cost more
    /// than the whole remaining budget, and adding that on top of the fitted prose was how a
    /// response overran by hundreds of characters.
    /// </remarks>
    /// <param name="sb">The response being built.</param>
    /// <param name="excerpt">The sections this document's share of the budget selected.</param>
    /// <param name="remaining">The characters the body has left.</param>
    /// <param name="requestLabel">What the caller asked with, so the marker names it.</param>
    /// <param name="leftOut">The parts the closing line names.</param>
    private static int AppendExcerptWithinBudget(
        StringBuilder sb,
        DocumentExcerpt excerpt,
        int remaining,
        string requestLabel,
        List<string> leftOut)
    {
        if (excerpt.Sections.Count == 0) return remaining;

        List<string> alreadyOmitted = [.. excerpt.OmittedHeadings.Where(heading => heading.Length > 0)];
        List<DocumentSection> chosen = [];
        bool partial = false;
        int consumed = 0;

        for (int index = 0; index < excerpt.Sections.Count; index++)
        {
            DocumentSection section = excerpt.Sections[index];
            List<string> omittedIfStopping = [
                .. HeadingsFrom(excerpt.Sections, index + 1),
                .. alreadyOmitted];

            List<DocumentSection> whole = [.. chosen, section];
            if (RenderedExcerpt(whole, omittedIfStopping, partial: false).Length <= remaining)
            {
                chosen = whole;
                consumed = index + 1;
                continue;
            }

            // Keep the heading and as much of the body as fits. The body length is searched
            // rather than estimated, because the marker names every heading the cut drops and
            // that list changes what "fits" means.
            int low = 0;
            int high = section.Body.Length;
            int best = -1;
            while (low <= high)
            {
                int middle = low + ((high - low) / 2);
                List<DocumentSection> attempt = [.. chosen, section with { Body = section.Body[..middle] }];
                if (RenderedExcerpt(attempt, omittedIfStopping, partial: true).Length <= remaining)
                {
                    best = middle;
                    low = middle + 1;
                }
                else
                {
                    high = middle - 1;
                }
            }

            if (best >= 0)
            {
                chosen.Add(section with { Body = section.Body[..best] });
                partial = true;
                consumed = index + 1;
            }

            break;
        }

        List<string> dropped = [.. HeadingsFrom(excerpt.Sections, consumed)];
        List<string> omitted = [.. dropped, .. alreadyOmitted.Where(heading => !dropped.Contains(heading))];
        if (partial && chosen[0].Heading.Length > 0)
        {
            leftOut.Add("the rest of section '" + chosen[0].Heading + "'");
        }

        leftOut.AddRange(dropped);

        bool budgetCut = dropped.Count > 0 || partial || excerpt.BudgetExhausted;
        DocumentExcerpt reduced = new(
            chosen,
            omitted,
            excerpt.IsComplete && !partial && dropped.Count == 0 && !budgetCut,
            budgetCut);

        StringBuilder rendered = new();
        AppendExcerpt(rendered, reduced, requestLabel);
        if (rendered.Length > remaining)
        {
            // Even the marker alone no longer fits. The closing line names the parts instead, so
            // the response says what it left out without spending characters it does not have.
            leftOut.AddRange(chosen.Select(section => section.Heading).Where(heading => heading.Length > 0));
            leftOut.AddRange(omitted);
            return remaining;
        }

        sb.Append(rendered);
        return Math.Max(0, remaining - rendered.Length);
    }

    /// <summary>The non-empty headings of <paramref name="sections"/> from <paramref name="from"/> on.</summary>
    private static IEnumerable<string> HeadingsFrom(IReadOnlyList<DocumentSection> sections, int from)
    {
        for (int index = from; index < sections.Count; index++)
        {
            if (sections[index].Heading.Length > 0) yield return sections[index].Heading;
        }
    }

    /// <summary>
    /// Renders a candidate excerpt for a length check. Any omission is measured with the
    /// budget-cut marker, the longest of the markers, so a candidate that fits here also fits
    /// when the final render names an off-topic heading more briefly.
    /// </summary>
    private static string RenderedExcerpt(
        IReadOnlyList<DocumentSection> chosen,
        IReadOnlyList<string> omitted,
        bool partial)
    {
        StringBuilder rendered = new();
        AppendExcerpt(
            rendered,
            new DocumentExcerpt(
                chosen,
                omitted,
                IsComplete: omitted.Count == 0 && !partial,
                BudgetExhausted: omitted.Count > 0),
            "topic");
        return rendered.ToString();
    }

    /// <summary>
    /// The one line that closes an answer something did not fit into: what was left out, and that
    /// a larger <c>charBudget</c> returns it. Nothing is emitted when everything fitted.
    /// </summary>
    /// <param name="sb">The response being built.</param>
    /// <param name="leftOut">The parts that did not fit.</param>
    private static void AppendLeftOutLine(StringBuilder sb, IReadOnlyList<string> leftOut)
    {
        if (leftOut.Count == 0) return;

        List<string> distinct = [.. leftOut.Distinct(StringComparer.Ordinal)];
        List<string> listed = [];
        foreach (string name in distinct.Take(LeftOutNameCap))
        {
            listed.Add(name.Length <= LeftOutNameCharCap ? name : name[..LeftOutNameCharCap] + "…");
        }

        if (distinct.Count > LeftOutNameCap)
        {
            listed.Add("(+"
                + (distinct.Count - LeftOutNameCap).ToString(CultureInfo.InvariantCulture)
                + " more)");
        }

        sb.Append("[left out for the charBudget: ").Append(string.Join(", ", listed))
          .Append("; ask again with a larger charBudget to get it]").Append('\n');
    }

    /// <summary>
    /// Appends the KW skills a technology gets, listed the way the task prompt lists them (D25). The
    /// entries and the problems are each capped with the remainder counted, so an oversized pool
    /// cannot blow the section. A problem the catalog reported while reading the lists is named
    /// under the list — also when no skill survived it, so a bad list answers with the reason
    /// instead of silently dropping the section.
    /// </summary>
    /// <param name="sb">The answer being built.</param>
    /// <param name="standard">The technology's standard; the technology it declares scopes the skills.</param>
    /// <param name="requested">The technology the caller named, used when the standard declares none.</param>
    /// <param name="remaining">The characters the answer has left.</param>
    /// <param name="leftOut">The parts the closing line names.</param>
    private int AppendKwSkills(
        StringBuilder sb,
        DocumentModel standard,
        string requested,
        int remaining,
        List<string> leftOut)
    {
        string scope = standard.Frontmatter.Technology?.Trim() ?? requested;
        KwSkillList skills = _skills.SkillsFor(scope, null);
        if (skills.Entries.Count == 0 && skills.Problems.Count == 0) return remaining;

        StringBuilder section = new("## KW skills\n");
        if (skills.Entries.Count > 0)
        {
            section.Append(KwSkillListText.Render([.. skills.Entries.Take(SkillEntryCap)])).Append('\n');
            if (skills.Entries.Count > SkillEntryCap)
            {
                section.Append(CultureInfo.InvariantCulture,
                    $"… {skills.Entries.Count - SkillEntryCap} more skills omitted by the hard cap.\n");
            }
        }

        if (skills.Problems.Count > 0)
        {
            section.Append("Problems in the skills lists:\n");
            foreach (KwSkillProblem problem in skills.Problems.Take(SkillProblemCap))
            {
                section.Append("- ").Append(problem.Path).Append(": ").AppendLine(problem.Message);
            }

            if (skills.Problems.Count > SkillProblemCap)
            {
                section.Append(CultureInfo.InvariantCulture,
                    $"… {skills.Problems.Count - SkillProblemCap} more problems omitted by the hard cap.\n");
            }
        }

        section.Append('\n');

        if (section.Length <= remaining)
        {
            sb.Append(section);
            return remaining - section.Length;
        }

        // The names come first and the problems after them, so cutting whole lines from the end
        // keeps the skill names a worker needs and drops the diagnostics and the tail of the
        // pool rather than the list itself.
        string kept = TakeWholeLines(section.ToString(), remaining);
        if (kept.Length == 0)
        {
            leftOut.Add("the KW skills list");
            return remaining;
        }

        sb.Append(kept);
        if (!kept.EndsWith('\n')) sb.Append('\n');
        leftOut.Add("some KW skill names");
        return 0;
    }

    /// <summary>
    /// The longest prefix of whole lines in <paramref name="text"/> that fits
    /// <paramref name="cap"/> characters. A partial line is dropped rather than cut, so a name or
    /// a path in the kept text is never truncated into something else.
    /// </summary>
    private static string TakeWholeLines(string text, int cap)
    {
        if (cap <= 0) return string.Empty;

        int end = text.LastIndexOf('\n', Math.Min(cap - 1, text.Length - 1));
        return end < 0 ? string.Empty : text[..(end + 1)];
    }

    /// <inheritdoc />
    public async Task<string> LoadSkillAsync(string name, CancellationToken cancellationToken = default)
    {
        string provenance = await ProvenanceAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(name)) return provenance + "\n" + LoadSkillUsage;

        KwSkillLoadResult result = _skills.Load(name);
        string body = result.Outcome switch
        {
            KwSkillLoadOutcome.Found => FormatSkill(result),
            KwSkillLoadOutcome.Unknown => UnknownSkillReply(result),
            _ =>
                result.Reason is not null
                    ? $"The KW skill '{result.Name}' in {result.Folder} cannot be loaded: {result.Reason}."
                    : $"The KW skill '{result.Name}' in {result.Folder} cannot be loaded: its SKILL.md has no "
                        + string.Join("/", result.MissingFields) + ".",
        };
        return provenance + "\n" + body;
    }

    /// <summary>
    /// The reply for a name no skill has: the names that do exist, capped with the remainder
    /// counted so a large pool cannot blow the reply, and a pool with no names at all said so
    /// rather than rendered as an empty list. The name itself is a caller's argument echoed
    /// back, so it is flattened to one line and capped before it is quoted.
    /// </summary>
    private static string UnknownSkillReply(KwSkillLoadResult result)
    {
        string name = result.Name.ReplaceLineEndings(" ");
        if (name.Length > UnknownNameEchoCap)
        {
            name = name[..UnknownNameEchoCap] + "…";
        }

        if (result.ExistingNames.Count == 0)
        {
            return $"No KW skill is named '{name}', and this checkout has no KW skills.";
        }

        string names = string.Join(", ", result.ExistingNames.Take(SkillNameCap));
        return result.ExistingNames.Count > SkillNameCap
            ? $"No KW skill is named '{name}'. Skills that exist: {names} (+{result.ExistingNames.Count - SkillNameCap} more)."
            : $"No KW skill is named '{name}'. Skills that exist: {names}.";
    }

    /// <summary>
    /// The reply for a loaded skill: the <c>skill:</c> header a worker reads, the pool and folder it came from, the paths
    /// of its reference files (never their contents), then the body of its <c>SKILL.md</c> below the frontmatter. The
    /// body is capped like every other section, and a skill whose file ends at its frontmatter says so rather than
    /// answering with blank space.
    /// </summary>
    private static string FormatSkill(KwSkillLoadResult skill)
    {
        StringBuilder sb = new();
        sb.Append("skill: ").Append(skill.Name).Append('\n');
        sb.Append("source: ").Append(skill.Source == KwSkillSource.Shipped ? "shipped" : "repository").Append('\n');
        sb.Append("folder: ").Append(skill.Folder).Append('\n');
        sb.Append("references:\n");
        if (skill.References.Count == 0) sb.Append("(none)\n");
        foreach (string reference in skill.References) sb.Append("- ").Append(reference).Append('\n');
        sb.Append('\n');
        string body = skill.Body.Trim();
        sb.AppendLine(body.Length == 0
            ? "(this SKILL.md carries no text below its frontmatter)"
            : Truncate(body, SectionCharCap));
        return sb.ToString();
    }

    /// <summary>
    /// The gate every tool but the status line passes first: refresh the index on the server's own schedule, then
    /// decide whether this call may answer at all.
    /// </summary>
    /// <remarks>
    /// One gate rather than a check per tool, because the question is the same for all of them:
    /// the joins these tools report come from CodeGraph, and an answer with the joins silently
    /// missing reads exactly like a complete one. <see cref="DocsStatusAsync"/> is exempt because it is
    /// the tool a caller reaches for once something else has failed, and it has to answer.
    /// </remarks>
    private async Task<CodeGraphGate> CheckCodeGraphAsync(CancellationToken cancellationToken) =>
        await _freshness.EvaluateAsync(_host.CreateCodeGraphResolver, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// The provenance header for a response answered from <paramref name="index"/>. Every
    /// user-visible return leads with this so a caller can tell which corpus answered.
    /// </summary>
    private async Task<string> ProvenanceAsync(DocumentIndex? index = null, CancellationToken cancellationToken = default) =>
        await _provenance.LineAsync(
            _host.RepositoryRoot,
            index?.DocumentCount ?? _host.DocumentCount,
            _host.CorpusBuilds,
            cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    Task<string> IDocsQueryService.ProvenanceAsync(CancellationToken cancellationToken) =>
        ProvenanceAsync(cancellationToken: cancellationToken);

    /// <summary>
    /// Puts the provenance line first, then the gate's one-line note when it has one, then the
    /// body. The header is emitted whole and the body is what gets clipped, so the tell is never
    /// the part truncated away.
    /// </summary>
    private static string Lead(CodeGraphGate gate, string provenance, string body) =>
        gate.Note is { } note ? provenance + "\n" + note + "\n" + body : provenance + "\n" + body;

    /// <summary>
    /// The response of a tool the gate stopped: the provenance line, so the failure names the
    /// corpus it is about, then the failure itself and nothing else.
    /// </summary>
    private static string Blocked(string provenance, string failure) => provenance + "\n" + failure;

    private static string FormatGateResponse(
        CodeGraphGate gate,
        string provenance,
        DiagnosticReport report,
        int charBudget)
    {
        int effectiveBudget = Math.Clamp(charBudget, MinCharBudget, MaxCharBudget);
        string verdict = report.HasErrors ? "fail" : "pass";
        string resultLine = string.Create(
            CultureInfo.InvariantCulture,
            $"result: {verdict} ({report.Errors} errors, {report.Warnings} warnings)");

        List<Diagnostic> errors =
        [
            .. report.Items
                .Where(item => item.Severity >= Severity.Error)
                .OrderByDescending(item => item.Severity)
                .ThenBy(item => item.Code, StringComparer.Ordinal)
                .ThenBy(item => item.FilePath ?? string.Empty, StringComparer.Ordinal)
        ];
        List<Diagnostic> warnings =
        [
            .. report.Items
                .Where(item => item.Severity == Severity.Warning)
                .OrderBy(item => item.Code, StringComparer.Ordinal)
                .ThenBy(item => item.FilePath ?? string.Empty, StringComparer.Ordinal)
        ];

        int reserveForWarning = 0;
        if (warnings.Count > 0)
            reserveForWarning = Math.Min(
                effectiveBudget / 3,
                DocsToolSupport.FormatGateFinding(warnings[0]).Length + Environment.NewLine.Length);

        StringBuilder findingsText = new();
        int emitted = 0;
        int errorBudget = Math.Max(0, effectiveBudget - reserveForWarning);

        foreach (Diagnostic diagnostic in errors)
        {
            string line = DocsToolSupport.FormatGateFinding(diagnostic) + Environment.NewLine;
            if (findingsText.Length + line.Length > errorBudget)
            {
                if (emitted > 0)
                    break;

                int remaining = errorBudget - findingsText.Length;
                if (remaining > 0)
                {
                    string finding = DocsToolSupport.FormatGateFinding(diagnostic);
                    int maxFindingChars = remaining - Environment.NewLine.Length;
                    if (maxFindingChars > 0 && finding.Length > maxFindingChars)
                        finding = finding[..maxFindingChars];

                    if (finding.Length > 0)
                    {
                        findingsText.AppendLine(finding);
                        emitted++;
                    }
                }

                break;
            }

            findingsText.Append(line);
            emitted++;
        }

        foreach (Diagnostic diagnostic in warnings)
        {
            string line = DocsToolSupport.FormatGateFinding(diagnostic) + Environment.NewLine;
            if (findingsText.Length + line.Length > effectiveBudget)
                break;

            findingsText.Append(line);
            emitted++;
        }

        int totalFindings = errors.Count + warnings.Count;
        int omitted = totalFindings - emitted;
        if (omitted > 0)
        {
            findingsText.Append(CultureInfo.InvariantCulture, $"{omitted} findings omitted.");
            findingsText.AppendLine();
        }

        string body = findingsText.Length == 0
            ? resultLine
            : resultLine + "\n" + findingsText.ToString().TrimEnd('\r', '\n');

        return Lead(gate, provenance, body);
    }

    private static bool TryParseKind(string? kind, out AnalysisRuleKind? parsedKind)
    {
        if (string.IsNullOrWhiteSpace(kind))
        {
            parsedKind = null;
            return true;
        }

        string trimmed = kind.Trim();
        if (AnalysisKindNames.Contains(trimmed)
            && Enum.TryParse(trimmed, ignoreCase: true, out AnalysisRuleKind parsed))
        {
            parsedKind = parsed;
            return true;
        }

        parsedKind = null;
        return false;
    }

    private static int ResolveCursor(IReadOnlyList<AnalysisCandidate> candidates, string? cursor)
    {
        if (string.IsNullOrWhiteSpace(cursor)) return 0;

        for (int index = 0; index < candidates.Count; index++)
        {
            if (StringComparer.Ordinal.Equals(candidates[index].Id, cursor)) return index + 1;
        }

        return -1;
    }

    private static void AppendAnalysisMetrics(StringBuilder sb, DocumentationAnalysisResult result)
    {
        AnalysisMetrics metrics = result.Metrics;
        sb.AppendLine("metrics:");
        sb.Append("  extracted claims: ").AppendLine(metrics.ExtractedClaims.ToString(CultureInfo.InvariantCulture));
        sb.Append("  graph comparisons: ").AppendLine(metrics.GraphComparisons.ToString(CultureInfo.InvariantCulture));
        sb.Append("  lexical comparisons: ").AppendLine(metrics.LexicalComparisons.ToString(CultureInfo.InvariantCulture));
        sb.Append("  embedding comparisons: ").AppendLine(metrics.EmbeddingComparisons.ToString(CultureInfo.InvariantCulture));
        sb.Append("  candidates: graph ").Append(metrics.GraphCandidates.ToString(CultureInfo.InvariantCulture))
          .Append(", lexical ").Append(metrics.LexicalCandidates.ToString(CultureInfo.InvariantCulture))
          .Append(", embedding ").AppendLine(metrics.EmbeddingCandidates.ToString(CultureInfo.InvariantCulture));
        sb.Append("  truncated: ").AppendLine(metrics.Truncated ? "yes" : "no");
        AppendOptionalMetric(sb, result, "embeddingCacheHits", "embedding cache hits");
        AppendOptionalMetric(sb, result, "embeddingCacheMisses", "embedding cache misses");
        AppendOptionalMetric(sb, result, "embeddingPromptTokens", "embedding prompt tokens");
        AppendOptionalMetric(sb, result, "embeddingTotalTokens", "embedding total tokens");
        sb.Append("  diagnostics: ")
          .Append(result.Diagnostics.Errors.ToString(CultureInfo.InvariantCulture)).Append(" errors, ")
          .Append(result.Diagnostics.Warnings.ToString(CultureInfo.InvariantCulture)).Append(" warnings, ")
          .Append(result.Diagnostics.Infos.ToString(CultureInfo.InvariantCulture)).AppendLine(" info");
        foreach (Diagnostic diagnostic in result.Diagnostics.Items
                     .Where(item => item.Severity is Severity.Warning or Severity.Error or Severity.Critical)
                     .Take(3))
        {
            sb.Append("  ").Append(diagnostic.Code).Append(" [")
              .Append(diagnostic.Severity.ToString().ToUpperInvariant()).Append("]: ")
              .AppendLine(CapToBudget(diagnostic.Message.ReplaceLineEndings(" "), 240));
        }
        sb.AppendLine();
    }

    private static void AppendOptionalMetric(
        StringBuilder sb,
        DocumentationAnalysisResult result,
        string key,
        string label)
    {
        if (!result.Diagnostics.Metrics.TryGetValue(key, out object? value)) return;
        sb.Append("  ").Append(label).Append(": ").AppendLine(
            Convert.ToString(value, CultureInfo.InvariantCulture));
    }

    private static string FormatCandidate(AnalysisCandidate candidate)
    {
        StringBuilder sb = new();
        sb.Append("candidate: ").AppendLine(candidate.Id);
        sb.Append("kind: ").AppendLine(candidate.Kind.ToString().ToUpperInvariant());
        if (!string.IsNullOrWhiteSpace(candidate.Term))
            sb.Append("term: ").AppendLine(Truncate(candidate.Term.ReplaceLineEndings(" "), 240));
        sb.Append("evidence: ").AppendLine(string.Join(
            "; ",
            candidate.Claims
                .OrderBy(claim => claim.FilePath, StringComparer.Ordinal)
                .ThenBy(claim => claim.StartLine)
                .Take(AnalysisEvidenceCap)
                .Select(claim => $"{claim.FilePath}:{claim.StartLine}-{claim.EndLine}")));
        sb.Append("scores: lexical ")
          .Append(candidate.Score.Lexical.ToString("0.000", CultureInfo.InvariantCulture))
          .Append(", semantic ")
          .Append(candidate.Score.Semantic?.ToString("0.000", CultureInfo.InvariantCulture) ?? "n/a")
          .Append(", graph ")
          .AppendLine(candidate.Score.Graph.ToString("0.000", CultureInfo.InvariantCulture));
        if (candidate.Sources.Count > 0)
        {
            sb.Append("sources: ").AppendLine(string.Join(
                ", ",
                candidate.Sources
                    .OrderBy(source => source)
                    .Select(source => source.ToString().ToUpperInvariant())));
        }
        if (candidate.Verdict is not null)
        {
            sb.Append("verdict: ").Append(candidate.Verdict.Label.ToString().ToUpperInvariant())
              .Append(" at ")
              .AppendLine(candidate.Verdict.Confidence.ToString("0.00", CultureInfo.InvariantCulture));
        }

        foreach (Claim claim in candidate.Claims
                     .OrderBy(claim => claim.FilePath, StringComparer.Ordinal)
                     .ThenBy(claim => claim.StartLine)
                     .Take(AnalysisEvidenceCap))
        {
            sb.Append("  - ").Append(claim.FilePath).Append(':')
              .Append(claim.StartLine.ToString(CultureInfo.InvariantCulture)).Append('-')
              .Append(claim.EndLine.ToString(CultureInfo.InvariantCulture))
              .Append(" [").Append(claim.DocumentIdentity).AppendLine("]");
            sb.Append("    ").AppendLine(Truncate(claim.Text.ReplaceLineEndings(" "), 240));
        }
        if (candidate.Claims.Count > AnalysisEvidenceCap)
            sb.Append("  … ").Append(candidate.Claims.Count - AnalysisEvidenceCap).AppendLine(" more evidence locations.");
        sb.AppendLine();
        return sb.ToString();
    }

    private static string CapToBudget(string text, int cap) =>
        text.Length <= cap ? text : text[..cap];

    /// <summary>The shape a rule id is written in — <c>KW-DOC-SPEC-007</c> — which is what a
    /// coding standard cites and what suppressions and code-scanning alerts key on.</summary>
    [GeneratedRegex(@"\bKW-[A-Z0-9]+(?:-[A-Z0-9]+)*\b", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2000)]
    private static partial Regex RuleIdPattern();

    /// <summary>
    /// A status in the spelling the ontology authors it in, so a caller can look the word up.
    /// </summary>
    /// <remarks>
    /// Every other member is one word and uppercases to its declared spelling, but
    /// <see cref="DocStatus.NeedsReview"/> is declared as <c>needs-review</c> in frontmatter,
    /// written that way by the scaffold, and reported that way by validation — so it would
    /// otherwise come back as <c>NEEDSREVIEW</c>, a state no document, rule id, or
    /// configuration key uses, and one a reader cannot look up.
    /// </remarks>
    private static string StatusName(DocStatus status) => status switch
    {
        DocStatus.NeedsReview => "NEEDS-REVIEW",
        _ => status.ToString().ToUpperInvariant()
    };

    /// <summary>
    /// The identity of the standard that answered, with a warning when it is not current and
    /// the technology key it answers for.
    /// </summary>
    /// <remarks>
    /// The technology is printed as the corpus declares it rather than as the caller spelled
    /// it: that declared value is what a later lookup is defined against, and echoing the
    /// caller's spelling would hide a standard that answers under a different one. The status
    /// is named in a warning as well as in the identity line, because a caller about to follow
    /// a draft has to know it is not the settled answer, and a status field two lines down is
    /// the part of a response a reader skims past.
    /// </remarks>
    /// <param name="sb">The response being built; the identity block is appended to it.</param>
    /// <param name="hit">The standard that answered.</param>
    /// <param name="withheld">
    /// The ids this response may not print, applied to the echoed title — the frontmatter title
    /// is document text, and a standard that states more ids than the index lists can state one
    /// of them in its own title.
    /// </param>
    private static void AppendStandardIdentity(
        StringBuilder sb,
        DocumentHit hit,
        WithheldRuleIds withheld)
    {
        DocumentModel doc = hit.Document;
        if (doc.Status is not DocStatus.Current)
        {
            sb.Append("Warning: this standard's status is ").Append(StatusName(doc.Status))
              .AppendLine(", so it is not settled guidance for the stack yet — use it as the best available guidance and name it in your report.");
        }

        AppendIdentity(sb, hit, withheld);

        string declared = doc.Frontmatter.Technology?.Trim() ?? string.Empty;
        sb.Append("technology: ").AppendLine(
            declared.Length == 0 ? "(undeclared)" : declared.ReplaceLineEndings(" "));
    }

    /// <summary>
    /// The ids the standard states, ahead of the prose that cites them, capped at
    /// <see cref="RuleIdCap"/> with the remainder counted rather than listed.
    /// </summary>
    /// <remarks>
    /// Ahead of the prose because the ids are the part of a standard a caller acts on: they
    /// are what a finding cites, what a suppression names, and what the repository's own
    /// documentation indexes. Clipping the standard's text is recoverable by asking again with
    /// a larger budget; losing the ids is not, because the caller does not know they existed.
    /// </remarks>
    private static void AppendRuleIdIndex(StringBuilder sb, IReadOnlyList<string> ruleIds)
    {
        if (ruleIds.Count == 0)
        {
            // Naming the absence is the honest answer: an empty index line would read as a
            // standard that states ids the tool failed to find.
            sb.AppendLine("rule ids: (this standard states no rule ids)");
            return;
        }

        sb.Append("rule ids: ").AppendLine(string.Join(" · ", ruleIds.Take(RuleIdCap)));
        if (ruleIds.Count > RuleIdCap)
        {
            sb.Append("… ").Append(ruleIds.Count - RuleIdCap)
              .AppendLine(" more rule ids are stated in this standard and are not listed above.");
        }
    }

    /// <summary>
    /// The rule ids a standard states, deduped, in the order the document cites them.
    /// </summary>
    /// <remarks>
    /// Document order rather than a sort: the index is meant to read the way the standard
    /// reads, so a caller can find the cited id where the prose cites it. An id written twice
    /// is one entry, because the index answers "which ids does this standard state", not "how
    /// often does it say so".
    /// <para>
    /// The frontmatter title is scanned too, because the identity block echoes it and a standard
    /// can state an id there — an index built from the body alone would then omit an id the same
    /// response prints, and a caller keying a suppression from the index would miss it. Its ids
    /// are appended after the sections' rather than prepended, even though the title precedes
    /// the body in the file: the fifty-id listing window the cap opens is a window over the body
    /// the cap exists to summarize, and a title id taking a slot at the front would let
    /// frontmatter displace a section id from what the caller actually reads. An id the title
    /// repeats keeps its section position, so a title adds only ids nothing else states.
    /// </para>
    /// </remarks>
    private static List<string> RuleIds(DocumentModel document)
    {
        List<string> ids = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (DocumentSection section in document.Sections.OrderBy(section => section.LineNumber))
        {
            foreach (Match match in RuleIdPattern().Matches(section.Heading + "\n" + section.Body))
            {
                if (seen.Add(match.Value)) ids.Add(match.Value);
            }
        }

        foreach (Match match in RuleIdPattern().Matches(document.Frontmatter.Title ?? string.Empty))
        {
            if (seen.Add(match.Value)) ids.Add(match.Value);
        }

        return ids;
    }

    /// <summary>
    /// The explicit miss: no standard here answers for that technology, the caller learns what
    /// this repository does declare, and how many documents were considered — so the response
    /// is a real miss rather than a lookup that failed quietly.
    /// </summary>
    private static string StandardMiss(DocumentIndex index, string requested)
    {
        IReadOnlyList<string> declared = index.CodingStandardTechnologies();
        string offer = declared.Count == 0
            ? "This repository declares no coding standard for any technology."
            : "This repository declares a standard for: " + string.Join(", ", declared) + ".";

        return "No coding standard for '" + requested + "' is declared here. " + offer + "\n"
               + index.DocumentCount.ToString(CultureInfo.InvariantCulture)
               + " documents were considered, so this is a real miss rather than a lookup that "
               + "failed: that technology is not standardised in this repository, and the answer "
               + "for it is not written down here.";
    }

    /// <summary>The document's identity block. Every value it prints comes from the document.</summary>
    /// <param name="sb">The response being built; the identity block is appended to it.</param>
    /// <param name="hit">The document being identified.</param>
    /// <param name="withheld">
    /// The ids this response may not print, applied to the title. The title is document text
    /// like any other, so a response that states a cap on ids owes it the same elision — and
    /// the pass-through for a surface that caps nothing says so here rather than by omission.
    /// </param>
    private static void AppendIdentity(StringBuilder sb, DocumentHit hit, WithheldRuleIds withheld)
    {
        DocumentModel doc = hit.Document;
        sb.Append("### ").AppendLine(withheld.Elide(doc.Frontmatter.Title ?? doc.RelativePath));
        sb.Append("path: ").AppendLine(doc.RelativePath);
        sb.Append("id: ").AppendLine(doc.Frontmatter.Id ?? "(none)");
        sb.Append("doc-type: ").Append(DocTypeLabel(doc.DocType))
          .Append("  status: ").Append(StatusName(doc.Status))
          .Append("  component: ").AppendLine(doc.Frontmatter.Component ?? "(none)");
    }

    /// <summary>
    /// The characters every standard that will answer spends on its heading and identity block,
    /// so the fixed text is taken out of the caller's budget before any prose is fitted.
    /// </summary>
    /// <param name="requested">The technology the caller named, used in the heading.</param>
    /// <param name="hits">The standards the corpus will return for the request.</param>
    /// <param name="withheld">
    /// The ids this response may not print; the identity block echoes the title through it, so
    /// the reservation has to measure the elided title the response will actually print.
    /// </param>
    private static int ReservedIdentityLength(
        string requested,
        IReadOnlyList<DocumentHit> hits,
        WithheldRuleIds withheld)
    {
        int total = 0;
        foreach (DocumentHit hit in hits)
        {
            StringBuilder scratch = new();
            scratch.Append("## ").Append(requested).AppendLine(" standard");
            AppendStandardIdentity(scratch, hit, withheld);
            total += scratch.Length;
        }

        return total;
    }

    /// <summary>
    /// The document type in the spelling the ontology authors it in, so the identity block
    /// quotes the type rather than the enum member's name.
    /// </summary>
    /// <remarks>
    /// Every other member is one word and uppercases to its declared spelling, but a
    /// <see cref="DocType.CodingStandard"/> declared as <c>coding-standard</c> in frontmatter,
    /// written that way by the scaffold, and reported that way by validation would otherwise
    /// come back as <c>CODINGSTANDARD</c> — a type no document, rule id, or configuration key
    /// uses, and one a reader cannot look up.
    /// </remarks>
    private static string DocTypeLabel(DocType docType) => docType switch
    {
        DocType.CodingStandard => "CODING-STANDARD",
        _ => docType.ToString().ToUpperInvariant()
    };

    /// <summary>
    /// Why a standard contributed no prose when its body has no <c>##</c> headings at all:
    /// there was nothing to excerpt.
    /// </summary>
    /// <remarks>
    /// Saying so beats an identity block followed by nothing, which reads as an empty document.
    /// The other reason an excerpt comes back empty — a topic no section matched — is not a
    /// statement about the document and is answered by <see cref="AppendTopicMiss"/>.
    /// </remarks>
    /// <param name="sb">The response being built; the explanation is appended to it.</param>
    private static void AppendBodyWithNoSections(StringBuilder sb) =>
        sb.AppendLine(
            "no sections: this standard's body carries no ## headings, so there is "
            + "nothing to excerpt from it.");

    /// <summary>
    /// The one line that says the topic matched nothing in this standard, printed before the
    /// prose it introduces.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The note stands on its own and says the standard follows without it, because that is
    /// what happens: the caller gets the standard's prose up to its budget rather than an
    /// identity block and a list of headings to go and read. A caller with no shell cannot act
    /// on that list, so withholding the prose made the miss expensive only for the callers the
    /// tool exists for.
    /// </para>
    /// <para>
    /// It is stated before the prose rather than after, because a reader who meets the sections
    /// first reads the miss note as a contradiction.
    /// </para>
    /// </remarks>
    /// <param name="sb">The response being built; the note is appended to it.</param>
    /// <param name="topic">The topic the caller named, when it named one.</param>
    private static void AppendTopicMiss(StringBuilder sb, string? topic)
    {
        string requested = topic?.Trim().ReplaceLineEndings(" ") ?? string.Empty;
        sb.Append("no section matches the topic '").Append(requested)
          .AppendLine("', so the standard follows without it.");
    }

    /// <summary>
    /// Names headings the document holds that were not returned, so a caller learns what else
    /// is there without opening the file.
    /// </summary>
    /// <param name="sb">The response being built; the marker line is appended to it.</param>
    /// <param name="headings">
    /// The heading names to list, in document order. Eliding them is the caller's job: a heading
    /// is document text, and the place this response echoes a heading — the excerpt's omitted
    /// list — does not pass through a section.
    /// </param>
    /// <param name="requestLabel">
    /// What the caller asked with — <c>query</c> from <see cref="ExploreAsync"/>, <c>topic</c> from
    /// <see cref="AgentCodingStandardsAsync"/> — so the marker names the thing the caller actually
    /// passed.
    /// </param>
    private static void AppendOmittedHeadingsMarker(
        StringBuilder sb,
        IEnumerable<string> headings,
        string requestLabel)
    {
        sb.Append("[also in this document, not matching this ").Append(requestLabel)
          .Append(": ").Append(string.Join(" · ", headings))
          .AppendLine("]");
    }

    /// <summary>
    /// Writes the prose, then names whatever did not fit. Naming the omissions is what
    /// lets a caller decide to ask for more instead of giving up and opening the file.
    /// </summary>
    /// <param name="sb">
    /// The response being built; the prose and any omission marker are appended to it.
    /// </param>
    /// <param name="excerpt">
    /// The sections this document's share of the caller's budget allowed, together with
    /// whatever was left out and why. A surface that caps rule ids hands over an excerpt already
    /// put through <see cref="WithheldRuleIds"/>, which is what keeps the headings named below —
    /// carried by the excerpt rather than by its sections — from printing an id the index
    /// declined to name.
    /// </param>
    /// <param name="requestLabel">
    /// What the caller asked with — <c>query</c> from <see cref="ExploreAsync"/>, <c>topic</c> from
    /// <see cref="AgentCodingStandardsAsync"/> — so the marker for an off-topic section names the
    /// thing the caller actually passed.
    /// </param>
    private static void AppendExcerpt(
        StringBuilder sb,
        DocumentExcerpt excerpt,
        string requestLabel = "query")
    {
        foreach (DocumentSection section in excerpt.Sections)
        {
            if (section.Heading.Length > 0) sb.Append("## ").AppendLine(section.Heading);
            sb.AppendLine(Truncate(section.Body, SectionCharCap));
        }

        if (excerpt.Sections.Count == 0) return;

        if (excerpt.IsComplete)
        {
            sb.AppendLine("[complete document]");
        }
        else if (excerpt.OmittedHeadings.Count > 0)
        {
            // Only suggest a bigger budget when the budget is what actually bit. A section
            // dropped for irrelevance will not come back however much budget is offered.
            if (excerpt.BudgetExhausted)
            {
                sb.Append("[omitted for space, ask again with a larger charBudget: ")
                  .Append(string.Join(" · ", excerpt.OmittedHeadings))
                  .AppendLine("]");

                // Naming what is missing tells a reader that something exists; it does not tell
                // them the omission is a size cut rather than a gap in the answer. Without this a
                // reader who has not been told opens the file to see what is missing, which is
                // the cost this whole response exists to avoid.
                sb.AppendLine(
                    "[this cut is expected: the document is longer than the charBudget, so what "
                    + "did not fit is left out rather than missing]");
            }
            else
            {
                AppendOmittedHeadingsMarker(sb, excerpt.OmittedHeadings, requestLabel);
            }
        }
    }

    private static void AppendJoins(StringBuilder sb, DocumentHit hit)
    {
        if (hit.CodeJoins.Count == 0) return;

        sb.AppendLine("code joins:");
        foreach (CodeJoin join in hit.CodeJoins.Take(JoinCap))
        {
            sb.Append("  ").Append(join.Reference).Append(" -> ");

            if (join.Location.Length == 0)
            {
                sb.AppendLine("(unresolved)");
                continue;
            }

            sb.Append(join.Location).Append(" [").Append(join.Kind).Append(']');

            // A bare symbol name can name several symbols. Say when the choice was a
            // guess, so the reader verifies instead of trusting it.
            if (!join.InSourceRoot) sb.Append(" (outside this document's source-root)");
            if (join.OtherCandidates > 0) sb.Append(" (+").Append(join.OtherCandidates).Append(" other same-named)");

            sb.AppendLine();
        }

        if (hit.CodeJoins.Count > JoinCap)
        {
            sb.Append("  … ").Append(hit.CodeJoins.Count - JoinCap).AppendLine(" more.");
        }
    }

    private static string Truncate(string text, int cap) =>
        text.Length <= cap ? text : text[..cap] + $"\n… truncated at {cap} characters.";

    /// <summary>
    /// The ids a standard states that its own index declined to name, and the one place the rule
    /// for what the response may print is applied.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The index names <see cref="RuleIdCap"/> ids and counts the remainder rather than listing
    /// it, and the "… N more rule ids … are not listed above" line is a claim about the whole
    /// response. A standard that cites more ids than the cap is unusual, but a response repeats
    /// the document's own words in several places and only one of them is a section: the
    /// frontmatter title, the heading of a section the budget cut, and the headings of the
    /// sections a topic did not match are all document text. Left alone, any of them can print,
    /// a few hundred characters below that line, exactly the ids it says were not named — the
    /// omission would then be a claim the same response contradicts.
    /// </para>
    /// <para>
    /// So the elision is carried as one value through the standard's whole response rather than
    /// applied at the one site where a leak was noticed. Every member that echoes document text
    /// takes it, which is what makes the invariant hold rather than merely hold today: a new
    /// echo site has to hold this value to emit anything. The marker keeps the omission visible,
    /// so a reader sees that an id was cited rather than that a sentence lost a word.
    /// </para>
    /// <para>
    /// The frontmatter <c>id</c>, <c>path</c> and <c>technology</c> are emitted as they stand,
    /// deliberately: each is a key the caller reuses in a later call — a doc id to look up, a
    /// path to open, a technology to ask for again — and a key rewritten to
    /// <see cref="WithheldRuleId"/> would not resolve. None of the three can hold a rule id;
    /// they carry a document id, a filesystem path, and a stack name.
    /// </para>
    /// </remarks>
    private sealed class WithheldRuleIds
    {
        private readonly IReadOnlySet<string> _ids;

        private WithheldRuleIds(IReadOnlySet<string> ids) => _ids = ids;

        /// <summary>
        /// Nothing is withheld, so a citation prints as the document wrote it. The surfaces with
        /// no rule-id index — <see cref="ExploreAsync"/> and <see cref="ForSymbolAsync"/> — name every id
        /// they echo and so have nothing to withhold; passing this says so at the call site
        /// instead of leaving it to a default the next echo site could inherit by accident.
        /// </summary>
        public static WithheldRuleIds None { get; } = new(new HashSet<string>(StringComparer.Ordinal));

        /// <summary>
        /// The ids <paramref name="ruleIds"/> states past <see cref="RuleIdCap"/> — the ones the
        /// index counted rather than listed — or nothing when it states no more than the cap.
        /// </summary>
        /// <remarks>
        /// Derived from the same deduped, document-ordered list the index was built from, so the
        /// ids withheld here and the ids counted by the "… N more" line are the same ids by
        /// construction rather than by two extractions that happen to agree.
        /// </remarks>
        public static WithheldRuleIds For(IReadOnlyList<string> ruleIds) =>
            ruleIds.Count <= RuleIdCap
                ? None
                : new WithheldRuleIds(new HashSet<string>(ruleIds.Skip(RuleIdCap), StringComparer.Ordinal));

        /// <summary>
        /// <paramref name="text"/> with every citation of a withheld id replaced by
        /// <see cref="WithheldRuleId"/>, so an id the index did not name is printed nowhere.
        /// </summary>
        public string Elide(string text) =>
            _ids.Count == 0
                ? text
                : RuleIdPattern().Replace(
                    text,
                    match => _ids.Contains(match.Value) ? WithheldRuleId : match.Value);

        /// <summary>
        /// The excerpt with the same rule applied to what it carries and to what it only names:
        /// the headings and prose of its sections, and the headings it reports as omitted.
        /// </summary>
        public DocumentExcerpt Elide(DocumentExcerpt excerpt) =>
            _ids.Count == 0
                ? excerpt
                : excerpt with
                {
                    Sections =
                    [
                        .. excerpt.Sections.Select(section => section with
                        {
                            Heading = Elide(section.Heading),
                            Body = Elide(section.Body)
                        })
                    ],
                    OmittedHeadings = [.. excerpt.OmittedHeadings.Select(heading => Elide(heading))]
                };
    }
}
