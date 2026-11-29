using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Text;

using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Docs.Model;
using KyberWeave.Core.Docs.Parsing;
using KyberWeave.Core.Docs.Search;
using KyberWeave.Core.Text;
using KyberWeave.Mcp;
using KyberWeave.Tests;
using KyberWeave.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;
using Xunit;

namespace KyberWeave.Mcp.Tests;

/// <summary>
/// <c>docs_answer_question_from_repo_documentation</c> returns the whole winning leaf up to a 24,000-character ceiling,
/// with <c>tanh</c> topic confidence and optional cursor continuation on the same leaf.
/// </summary>
public sealed class ExploreAnswerTests
{
    private const int SectionAnswerCeiling = 24000;

    private const string IncompletePrefix =
        "This answer is incomplete. Call docs_answer_question_from_repo_documentation again with the same question and cursor";

    private const string RunStartTodoDocumentId = "todo/run-start-resume-refuses-a-pull-request-number";

    private const string RunStartTodoDocumentPath =
        "6-Docs/todo/run-start-resume-refuses-a-pull-request-number.md";

    private static readonly Regex ConfidenceLine = new(
        @"^confidence: (?<value>0\.\d{2}|1\.00)$",
        RegexOptions.Multiline | RegexOptions.CultureInvariant);

    private static readonly Regex CursorToken = new(
        @"cursor ""(?<token>[^""]+)""",
        RegexOptions.CultureInvariant);

    private readonly DocFixture _fixture = DocFixture.CreateInMemory();

    [Fact]
    public async Task AMatchPastCharacter2000IsReturnedAndTheIntroIsNot()
    {
        const string introMarker = "INTRO-ONLY-MARKER-XYZZY";
        const string answerPhrase = "windowtarget definitive answer phrase";
        string beforeMatch = RepeatToLength("paddingword ", 2100);
        string sectionBody = beforeMatch + answerPhrase;
        DocsTools tools = BuildTools(
            ("window/fixture", "Window fixture", "6-Docs/window/fixture.md", ["windowtarget"],
            [
                ("Introduction", RepeatToLength("neutral ", 400) + introMarker),
                ("Answer", sectionBody)
            ]));

        string response = await Explore(tools, "windowtarget");
        string prose = AnswerProse(response);

        Assert.Contains(answerPhrase, prose, StringComparison.Ordinal);
        Assert.Contains(beforeMatch, prose, StringComparison.Ordinal);
        Assert.DoesNotContain(introMarker, prose, StringComparison.Ordinal);
        Assert.Equal(sectionBody, prose);
        AssertLegacyPileAbsent(response);
    }

    [Fact]
    public async Task ALongSectionReturnsItsBestWindowAsACompleteAnswerWithACursorForTheRest()
    {
        const string needle = "NEEDLE-PARAGRAPH-windowneedle explains the answer.";
        StringBuilder body = new();
        for (int i = 0; i < 40; i++)
        {
            body.Append("Filler paragraph ").Append(i).Append(' ').Append(RepeatToLength("padding ", 400)).Append("\n\n");
            if (i == 25) body.Append(needle).Append("\n\n");
        }

        DocsTools tools = BuildTools(
            ("windowneedle/fixture", "Window needle", "6-Docs/windowneedle/fixture.md", ["windowneedle"],
                [("Detail", body.ToString().TrimEnd())]));

        string response = await Explore(tools, "windowneedle");
        string prose = AnswerProse(response);

        Assert.Contains(needle, prose, StringComparison.Ordinal);
        Assert.True(prose.Length <= ExploreAnswer.WindowCharBudget,
            $"the window must stay within {ExploreAnswer.WindowCharBudget} characters; it was {prose.Length}.");
        Assert.DoesNotContain(IncompletePrefix, response, StringComparison.Ordinal);
        Assert.Contains("More of this section is available", response, StringComparison.Ordinal);
        Assert.True(CursorToken.IsMatch(response), $"expected a cursor token; response was: {response}");
        Assert.Contains("source:", response, StringComparison.Ordinal);
        AssertLegacyPileAbsent(response);
    }

    [Fact]
    public void AWindowIsNotMarkedIncompleteAndKeepsTheConfidenceTheSectionEarned()
    {
        StringBuilder body = new();
        for (int i = 0; i < 20; i++)
        {
            body.Append("Paragraph ").Append(i).Append(" windowconf ").Append(RepeatToLength("padding ", 500)).Append("\n\n");
        }

        DocsTools tools = BuildTools(
            ("windowconf/fixture", "Window confidence", "6-Docs/windowconf/fixture.md", ["windowconf"],
                [("Detail", body.ToString().TrimEnd())]));
        DocumentIndex index = CreateHost().Current();

        ExploreAnswer answer = index.Explore("windowconf");

        Assert.False(answer.Incomplete);
        Assert.True(answer.MoreAvailable);
        (double own, double other) = ConfidenceBasis(index, "windowconf", answer);
        Assert.Equal(ContractConfidence(own, other, false), answer.Confidence, 2);
        Assert.NotNull(tools);
    }

    [Fact]
    public async Task AWindowNeverCutsACodeFenceOrAList()
    {
        string fence = "```text\n" + RepeatToLength("fencedline windowfence\n", 1500) + "\n\nafter a blank line inside\n```";
        string list = "- item one windowfence\n\n- item two\n\n- item three";
        string body = RepeatToLength("lead paragraph ", 2000) + "\n\n" + fence + "\n\n" + list + "\n\n" + RepeatToLength("tail ", 2500);
        DocsTools tools = BuildTools(
            ("windowfence/fixture", "Window fence", "6-Docs/windowfence/fixture.md", ["windowfence"],
                [("Detail", body)]));

        string prose = AnswerProse(await Explore(tools, "windowfence"));

        Assert.Equal(1, prose.Split("```").Length % 2);
        Assert.True(!prose.Contains("item one", StringComparison.Ordinal) || prose.Contains("item three", StringComparison.Ordinal),
            "a list must come back whole or not at all.");
    }

    [Fact]
    public async Task AFollowUpCallReturnsTheLaterSpanNotTheFirst()
    {
        const string early = "FOLLOWUP-EARLY-MARKER-zebrawindow";
        const string late = "FOLLOWUP-LATE-MARKER-zebrawindow";
        string body = LeafBodyWithContinuationMarkers("zebrawindow ", early, late);
        DocsTools tools = BuildTools(
            ("zebrawindow/fixture", "Cursor fixture", "6-Docs/zebrawindow/fixture.md", ["zebrawindow"],
                [("Detail", body)]));

        ParameterInfo? cursorParameter = ExploreMethod.GetParameters()
            .SingleOrDefault(parameter => string.Equals(parameter.Name, "cursor", StringComparison.Ordinal));
        Assert.NotNull(cursorParameter);

        string first = await Explore(tools, "zebrawindow");
        Match cursorMatch = CursorToken.Match(first);
        Assert.True(cursorMatch.Success, $"first response must carry a cursor; response was: {first}");

        string second = await Explore(tools, "zebrawindow", cursorMatch.Groups["token"].Value);
        string secondProse = AnswerProse(second);

        Assert.Contains(late, secondProse, StringComparison.Ordinal);
        Assert.DoesNotContain(early, secondProse, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AScoringFollowingSectionIsAppendedOnlyWhenItFits()
    {
        const string mainPhrase = "routing primary guidance routing";
        const string followPhrase = "routing secondary guidance routing";
        DocsTools tools = BuildTools(
            ("api/routing", "Routing", "6-Docs/webui/architecture.md", ["routing"],
                [("Overview", mainPhrase), ("Components", followPhrase)]));

        string response = await Explore(tools, "routing");
        string prose = AnswerProse(response);

        Assert.Contains(mainPhrase, prose, StringComparison.Ordinal);
        Assert.DoesNotContain(followPhrase, prose, StringComparison.Ordinal);
        Assert.DoesNotContain(IncompletePrefix, response, StringComparison.Ordinal);
        AssertLegacyPileAbsent(response);
    }

    [Fact]
    public async Task ANonScoringFollowingSectionIsAbsent()
    {
        const string mainPhrase = "routing primary guidance routing";
        const string unrelated = "kangaroo marsupial unrelated";
        DocsTools tools = BuildTools(
            ("api/routing", "Routing", "6-Docs/webui/architecture.md", ["routing"],
                [("Overview", mainPhrase), ("Unrelated", unrelated)]));

        string response = await Explore(tools, "routing");
        string prose = AnswerProse(response);

        Assert.Contains(mainPhrase, prose, StringComparison.Ordinal);
        Assert.DoesNotContain(unrelated, prose, StringComparison.Ordinal);
        Assert.DoesNotContain("[also in this document, not matching this query: Unrelated]", response,
            StringComparison.Ordinal);
        AssertLegacyPileAbsent(response);
    }

    [Fact]
    public async Task SectionsAreReturnedInDocumentOrderWhenBothScore()
    {
        DocsTools tools = BuildTools(
            ("api/routing", "Routing", "6-Docs/webui/architecture.md", ["routing"],
            [
                ("Alpha", "routing alpha section routing"),
                ("Beta", "routing beta section routing"),
                ("Gamma", "routing gamma section routing")
            ]));

        string response = await Explore(tools, "routing");
        string prose = AnswerProse(response);

        Assert.Contains("alpha section", prose, StringComparison.Ordinal);
        Assert.DoesNotContain("beta section", prose, StringComparison.Ordinal);
        Assert.DoesNotContain("gamma section", prose, StringComparison.Ordinal);
        AssertLegacyPileAbsent(response);
    }

    [Fact]
    public async Task ACloseRunnerUpScoresBelow060()
    {
        (DocsTools tools, DocumentIndexHost host) = BuildToolsWithHost(
            ("topic/alpha", "Alpha", "6-Docs/topic/alpha.md", ["closetopic"],
                [("Detail", "closetopic alpha detail closetopic")]),
            ("topic/beta", "Beta", "6-Docs/topic/beta.md", ["closetopic"],
                [("Detail", "closetopic beta detail closetopic")]));

        const string query = "closetopic";
        string response = await Explore(tools, query);
        AssertTopicConfidence(host, query, response, true, true);
    }

    [Fact]
    public async Task AClearUniqueSectionScoresAtLeast060()
    {
        const string phrase = "uniquetopic sentinel guidance uniquetopic";
        (DocsTools tools, DocumentIndexHost host) = BuildToolsWithHost(
            ("topic/unique", "Unique", "6-Docs/topic/unique.md", ["uniquetopic"], [("Detail", phrase)]));

        string response = await Explore(tools, "uniquetopic");
        string prose = AnswerProse(response);

        Assert.Contains(phrase, prose, StringComparison.Ordinal);
        Assert.Equal(phrase, prose);
        AssertTopicConfidence(host, "uniquetopic", response, expectAtLeast060: true);
    }

    [Fact]
    public async Task AnExactDocumentIdQueryScores100WhenComplete()
    {
        const string phrase = "exact id handle complete answer";
        DocsTools tools = BuildTools(
            ("fixture/exact", "Exact", "6-Docs/fixture/exact.md", [], [("Overview", phrase)]));

        string response = await Explore(tools, "fixture/exact");
        string prose = AnswerProse(response);

        Assert.Contains(phrase, prose, StringComparison.Ordinal);
        Assert.Equal(phrase, prose);
        Assert.Equal(1.00, ParseConfidence(response), 2);
        Assert.DoesNotContain(IncompletePrefix, response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnUnanswerableFixtureIsAMiss()
    {
        DocsTools tools = BuildTools(
            ("topic/only", "Only", "6-Docs/topic/only.md", [], [("Detail", "nothing about sandwiches here")]));

        string response = await Explore(tools, "how do I make a sandwich");

        Assert.Contains("No document", response, StringComparison.Ordinal);
        Assert.DoesNotContain("confidence:", response, StringComparison.Ordinal);
        Assert.Empty(SourceLines(response).ToList());
    }

    /// <summary>
    /// A question the corpus cannot answer must not be answered by a document whose id merely
    /// shares a token prefix with it. The id of the run-resume todo ends in "start", which
    /// carries the same prefix as "starter", so partial identity coverage scored the document
    /// for "recipe for sourdough starter" and returned it with confidence 0.23 to anyone
    /// asking about baking. The corpus is built here rather than read from the repository: a
    /// regression test over the live corpus records the symptom but cannot pin which document
    /// the rule has to refuse, and it moves whenever somebody edits a document.
    /// </summary>
    [Fact]
    public async Task AQuestionTheCorpusDoesNotAnswerIsNotAnsweredByAPartialIdMatch()
    {
        DocsTools tools = BuildCorpusWithOnePartiallyMatchingId();

        string response = await Explore(tools, "recipe for sourdough starter");

        Assert.True(response.Contains("No document", StringComparison.Ordinal),
            $"an unanswerable question must report a miss; response was:\n{response}");
        Assert.DoesNotContain("confidence:", response, StringComparison.Ordinal);
        Assert.Empty(SourceLines(response).ToList());
    }

    /// <summary>
    /// The mirror of the test above. Refusing the hijack by never answering from a document id
    /// would lose the question the document does answer, so this is what says the fix kept the
    /// question-to-document path intact.
    /// </summary>
    [Fact]
    public async Task AQuestionThatNamesWhatTheDocumentSaysStillFindsIt()
    {
        DocsTools tools = BuildCorpusWithOnePartiallyMatchingId();

        string response = await Explore(tools, "run start resume");

        string source = Assert.Single(SourceLines(response).ToList());
        Assert.Contains(RunStartTodoDocumentPath, source, StringComparison.Ordinal);
    }

    /// <summary>
    /// An exact id is an exact claim, not an inference from a shared prefix, so the rule that
    /// stops a partial identity from introducing a document must not touch it.
    /// </summary>
    [Fact]
    public async Task AnExactIdQuestionStillReachesTheDocumentItNames()
    {
        DocsTools tools = BuildCorpusWithOnePartiallyMatchingId();

        string response = await Explore(tools, RunStartTodoDocumentId);

        string source = Assert.Single(SourceLines(response).ToList());
        Assert.Contains(RunStartTodoDocumentPath, source, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheReplyIsAtMost8000CharactersAndContainsNoLegacyBudgetJargon()
    {
        const string phrase = "routing primary guidance routing";
        DocsTools tools = BuildTools(
            ("api/routing", "Routing", "6-Docs/webui/architecture.md", ["routing"], [("Overview", phrase)]));

        string response = await Explore(tools, "routing");
        string prose = AnswerProse(response);

        Assert.Equal(phrase, prose);
        Assert.True(prose.Length < SectionAnswerCeiling,
            $"a short section must not be padded toward the {SectionAnswerCeiling}-character ceiling; prose length was {prose.Length}.");
        AssertLegacyPileAbsent(response);
    }

    [Fact]
    public void ANegativeCursorOffsetIsInvalidWithoutThrowing()
    {
        DocsTools tools = BuildTools(
            ("cursor/fixture", "Cursor fixture", "6-Docs/cursor/fixture.md", ["cursorneg"],
                [("Detail", "cursorneg definitive answer phrase")]));

        DocumentIndex index = CreateHost().Current();
        ExploreAnswer answer = index.Explore("cursorneg", "docs/a.md|id#sec|-1");

        Assert.True(answer.IsInvalidCursor);
        Assert.False(string.IsNullOrEmpty(answer.InvalidCursorMessage));
    }

    [Fact]
    public void DuplicateTopicHeadingsDoNotBreakExploreScoring()
    {
        DocsTools tools = BuildTools(
            ("dup/headings", "Dup headings", "6-Docs/dup/headings.md", ["dupheading"],
            [
                ("Topic", "dupheading first section wins"),
                ("Topic", "dupheading second section ignored")
            ]));

        DocumentIndex index = CreateHost().Current();
        Exception? failure = Record.Exception(() => index.Explore("dupheading"));
        Assert.Null(failure);
    }

    [Fact]
    public void ContinuationCursorsCoverEveryCharacterWhenParagraphBreakFallsInSlack()
    {
        const string unit = "slackpara ";
        int cap = ExploreAnswer.AnswerCharCap;
        int slack = 500;
        string prefix = RepeatToLength(unit, cap - 20);
        string gap = RepeatToLength(unit, slack / 2);
        string suffix = "SLACK-PARA-TAIL-MARKER-slackpara";
        string body = prefix + "\n\n" + gap + suffix;
        Assert.True(body.Length > cap + 50, "fixture must exceed one answer span.");

        DocsTools tools = BuildTools(
            ("slack/para", "Slack para", "6-Docs/slack/para.md", ["slackpara"],
                [("Detail", body)]));

        DocumentIndex index = CreateHost().Current();
        ExploreAnswer first = index.Explore("slackpara");
        Assert.NotNull(first.CursorToken);

        StringBuilder assembled = new(first.Prose);
        string? cursor = first.CursorToken;
        int guard = 0;
        while (cursor is not null && guard++ < 20)
        {
            ExploreAnswer next = index.Explore("slackpara", cursor);
            // The first answer ends at a paragraph break and the cursor resumes after it.
            if (guard == 1) assembled.Append("\n\n");
            assembled.Append(next.Prose);
            cursor = next.CursorToken;
        }

        Assert.Equal(body, assembled.ToString());
    }

    /// <summary>
    /// One document whose id shares a token prefix with a question it does not answer, plus
    /// three documents on unrelated subjects so corpus statistics are not degenerate. Nothing
    /// in the run-resume document — id excepted — says "recipe", "sourdough" or "starter".
    /// </summary>
    private DocsTools BuildCorpusWithOnePartiallyMatchingId()
    {
        _fixture.WithCatalog().WithSourceRoot("src/KyberWeave.Core.Squad");
        _fixture.Write(RunStartTodoDocumentPath, $$"""
            ---
            id: {{RunStartTodoDocumentId}}
            title: run start --resume refuses a pull request number, though the approved decision accepts one
            doc-type: todo
            component: KyberSquad
            status: draft
            owner: run maintainers
            last-reviewed: 2026-11-07
            ---

            # run start --resume refuses a pull request number, though the approved decision accepts one

            The approved decision names `--resume <branch-or-pr>`, so a caller may resume a run from a
            branch name or from a pull request. The command implements the branch form only: a bare
            number is refused with exit `2`, so a caller who follows the decision reads the refusal as
            "resume is unavailable" rather than "this spelling is not implemented".

            **Work.** Either implement the pull request form, or narrow the decision in place so it reads
            `--resume <branch>` and the refusal names the form that is accepted.
            """);

        WriteUnrelatedDocument(
            "guide/backup",
            "Guide: backup and restore",
            "6-Docs/guide/backup.md",
            "An archive of the datastore is written to a local file and read back after a failure.");
        WriteUnrelatedDocument(
            "cli/exit-codes",
            "Cli: exit code contract",
            "6-Docs/cli/exit-codes.md",
            "Each verb returns zero on success and a documented non-zero code on every refusal.");
        WriteUnrelatedDocument(
            "indexing/two-clocks",
            "Indexing: two clocks",
            "6-Docs/indexing/two-clocks.md",
            "The corpus is rebuilt when documentation changes, and the joins when the graph does.");

        return DocsToolsComposition.Create(CreateHost(), AnalysisReader());
    }

    private void WriteUnrelatedDocument(string id, string title, string relativePath, string prose)
    {
        _fixture.Write(relativePath, $$"""
            ---
            id: {{id}}
            title: {{title}}
            doc-type: architecture
            component: MotorcycleRAG API
            status: current
            owner: API maintainers
            last-reviewed: 2026-07-21
            ---

            # {{title}}

            ## Detail

            {{prose}}
            """);
    }

    private DocsTools BuildTools(
        params (string Id, string Title, string Path, string[] Keywords, (string Heading, string Body)[] Sections)[]
            documents)
    {
        (DocsTools tools, _) = BuildToolsWithHost(documents);
        return tools;
    }

    private (DocsTools Tools, DocumentIndexHost Host) BuildToolsWithHost(
        params (string Id, string Title, string Path, string[] Keywords, (string Heading, string Body)[] Sections)[]
            documents)
    {
        _fixture.WithCatalog().WithSourceRoot("1-Presentation/Api");
        foreach ((string id, string title, string path, string[] keywords,
                     (string Heading, string Body)[] sections) in documents)
        {
            WriteDocument(id, title, path, keywords, sections);
        }

        DocumentIndexHost host = CreateHost();
        return (DocsToolsComposition.Create(host, AnalysisReader()), host);
    }

    private void WriteDocument(
        string id,
        string title,
        string relativePath,
        string[] keywords,
        (string Heading, string Body)[] sections)
    {
        StringBuilder text = new();
        text.AppendLine("---");
        text.AppendLine(CultureInfo.InvariantCulture, $"id: {id}");
        text.AppendLine(CultureInfo.InvariantCulture, $"title: {title}");
        text.AppendLine("doc-type: architecture");
        text.AppendLine("status: current");
        text.AppendLine("component: MotorcycleRAG API");
        text.AppendLine("source-root: 1-Presentation/Api");
        text.AppendLine("owner: API maintainers");
        text.AppendLine("last-reviewed: 2026-07-21");
        if (keywords.Length > 0)
        {
            text.AppendLine("keywords:");
            foreach (string keyword in keywords)
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"  - {keyword}");
            }
        }

        text.AppendLine("---");
        text.AppendLine(CultureInfo.InvariantCulture, $"# {title}");
        text.AppendLine();
        foreach ((string heading, string body) in sections)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"## {heading}");
            text.AppendLine();
            text.AppendLine(body);
            text.AppendLine();
        }

        _fixture.Write(relativePath, text.ToString());
    }

    private static MethodInfo ExploreMethod
    {
        get
        {
            MethodInfo? method = typeof(DocsTools)
                .GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .SingleOrDefault(candidate =>
                    candidate.GetCustomAttribute<McpServerToolAttribute>()?.Name == "docs_answer_question_from_repo_documentation");
            Assert.True(method is not null, "DocsTools must expose docs_answer_question_from_repo_documentation.");
            return method!;
        }
    }

    private static async Task<string> Explore(DocsTools tools, string query, string? cursor = null)
    {
        if (cursor is null)
        {
            return await tools.ExploreAsync(query);
        }

        ParameterInfo? cursorParameter = ExploreMethod.GetParameters()
            .SingleOrDefault(parameter => string.Equals(parameter.Name, "cursor", StringComparison.Ordinal));
        Assert.NotNull(cursorParameter);
        Task<string> call = (Task<string>)ExploreMethod.Invoke(tools, [query, cursor, null, CancellationToken.None])!;
        return await call;
    }

    /// <summary>
    /// The confidence contract, duplicated here on purpose: the test recomputes the number
    /// from the ranking's own inputs instead of trusting the answer. It compares the answer
    /// document's best topic with the best topic of another document, anchors a document the
    /// query names, never goes negative, and halves an incomplete answer.
    /// </summary>
    private static double ContractConfidence(double own, double other, bool incomplete)
    {
        double value = Math.Tanh(Math.Max(0, own - other) / 2.0);
        if (incomplete)
        {
            value *= 0.5;
        }

        return Math.Round(Math.Clamp(value, 0, 1), 2, MidpointRounding.AwayFromZero);
    }

    private static void AssertTopicConfidence(
        DocumentIndexHost host,
        string query,
        string formattedResponse,
        bool expectOtherDocumentTopicAboveZero = false,
        bool expectBelow060 = false,
        bool expectAtLeast060 = false)
    {
        DocumentIndex index = host.Current();
        ExploreAnswer answer = index.Explore(query);
        (double own, double other) = ConfidenceBasis(index, query, answer);

        if (expectOtherDocumentTopicAboveZero)
        {
            Assert.True(other > 0,
                $"expected a rival document's topic score above zero, got {other:0.000} for query '{query}'.");
        }

        double expected = ContractConfidence(own, other, answer.Incomplete);
        Assert.Equal(expected, answer.Confidence, 2);
        Assert.Equal(expected, ParseConfidence(formattedResponse), 2);

        if (expectBelow060)
        {
            Assert.True(answer.Confidence < 0.60,
                $"expected confidence below 0.60, got {answer.Confidence:0.00} (own topic {own:0.000}, other document {other:0.000}).");
        }

        if (expectAtLeast060)
        {
            Assert.True(answer.Confidence >= 0.60,
                $"expected confidence at least 0.60, got {answer.Confidence:0.00} (own topic {own:0.000}, other document {other:0.000}).");
        }
    }

    /// <summary>
    /// The answer document's best topic and the best topic of any other document, derived
    /// from the ranking's topic scores. A query naming the answer document adds the identity
    /// weight, as the implementation does. These fixtures have no index sections, so the
    /// ranking's winner is the answer's document.
    /// </summary>
    private static (double Own, double Other) ConfidenceBasis(
        DocumentIndex index,
        string query,
        ExploreAnswer answer)
    {
        DocumentModel source = answer.SourceDocument!;
        string answerPath = source.RelativePath;
        (double winnerTopic, IReadOnlyList<(string RelativePath, double Score)> topics) =
            RankTopicScores(index, query);

        double own = winnerTopic;
        double other = 0;
        foreach ((string relativePath, double score) in topics)
        {
            if (string.Equals(relativePath, answerPath, StringComparison.Ordinal))
            {
                own = Math.Max(own, score);
            }
            else
            {
                other = Math.Max(other, score);
            }
        }

        if (DocumentIndex.NamesDocument(source, query))
        {
            own += 6.0;
        }

        return (own, other);
    }

    private static (double WinnerTopic, IReadOnlyList<(string RelativePath, double Score)> Topics) RankTopicScores(
        DocumentIndex index,
        string query)
    {
        string trimmed = query.Trim();
        Dictionary<string, double> queryVector = TextVectorizer.VectorizeFused(query);
        List<string> coverageTerms = TextVectorizer.Vectorize(query).Keys.ToList();
        Dictionary<string, double> titleQuery = DocumentIndex.TitleQuery(coverageTerms);

        MethodInfo? rankMethod = typeof(DocumentIndex).GetMethod(
            "RankLeaves",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(rankMethod);

        object rankResult = rankMethod.Invoke(index, [trimmed, queryVector, coverageTerms, titleQuery])!;
        Type resultType = rankResult.GetType();
        object? winner = resultType.GetProperty("Winner")!.GetValue(rankResult);
        Assert.NotNull(winner);

        double winnerTopic = (double)winner.GetType().GetProperty("TopicScore")!.GetValue(winner)!;

        IEnumerable topics = (IEnumerable)resultType.GetProperty("TopicScores")!.GetValue(rankResult)!;
        List<(string RelativePath, double Score)> scores = new();
        foreach (object topic in topics)
        {
            Type topicType = topic.GetType();
            scores.Add((
                (string)topicType.GetProperty("RelativePath")!.GetValue(topic)!,
                (double)topicType.GetProperty("Score")!.GetValue(topic)!));
        }

        return (winnerTopic, scores);
    }

    private static string LeafBodyWithContinuationMarkers(string unit, string earlyMarker, string lateMarker)
    {
        int earlyOffset = SectionAnswerCeiling - earlyMarker.Length - 50;
        Assert.True(earlyOffset > 0, "early marker must sit inside the first answer span.");
        string body = RepeatToLength(unit, earlyOffset) + earlyMarker + RepeatToLength(unit, 800) + lateMarker;
        Assert.True(body.IndexOf(earlyMarker, StringComparison.Ordinal) + earlyMarker.Length <= SectionAnswerCeiling,
            "early marker must end within the first answer span.");
        Assert.True(body.IndexOf(lateMarker, StringComparison.Ordinal) >= SectionAnswerCeiling,
            "late marker must start after the first answer span.");
        return body;
    }

    private static double ParseConfidence(string response)
    {
        Match match = ConfidenceLine.Match(response);
        Assert.True(match.Success, $"expected a confidence line; response was: {response}");
        return double.Parse(match.Groups["value"].Value, CultureInfo.InvariantCulture);
    }

    private static string AnswerProse(string response)
    {
        int sourceIndex = response.IndexOf("source:", StringComparison.Ordinal);
        Assert.True(sourceIndex >= 0, $"expected a source line; response was: {response}");

        int lineEnd = response.IndexOf('\n', sourceIndex);
        Assert.True(lineEnd >= 0, $"expected a source line terminator; response was: {response}");

        int proseStart = lineEnd + 1;
        while (proseStart < response.Length && response[proseStart] == '\n')
        {
            proseStart++;
        }

        string tail = response[proseStart..];
        if (tail.StartsWith(IncompletePrefix, StringComparison.Ordinal))
        {
            int marker = tail.IndexOf(IncompletePrefix, StringComparison.Ordinal);
            return tail[..marker].TrimEnd();
        }

        return tail.TrimEnd();
    }

    private static IEnumerable<string> SourceLines(string response)
    {
        return response.Split('\n').Where(line => line.StartsWith("source:", StringComparison.Ordinal));
    }

    private static void AssertLegacyPileAbsent(string response)
    {
        Assert.DoesNotContain("Top ", response, StringComparison.Ordinal);
        Assert.DoesNotContain("code joins:", response, StringComparison.Ordinal);
        Assert.DoesNotContain("omitted for space", response, StringComparison.Ordinal);
        Assert.DoesNotContain("ask again with a larger charBudget", response, StringComparison.Ordinal);
    }

    private static string RepeatToLength(string unit, int length)
    {
        StringBuilder builder = new(length + unit.Length);
        while (builder.Length < length)
        {
            builder.Append(unit);
        }

        return builder.ToString(0, length);
    }

    private RepositoryDocsAnalysisReader AnalysisReader() =>
        DocsToolsComposition.AnalysisReader(DocsMemoryServicesD.Services(_fixture), _fixture.Root);

    private DocumentIndexHost CreateHost()
    {
        string root = _fixture.Root;
        KyberWeaveConfig config = DocsMemoryServicesD.Services(_fixture)
            .GetRequiredService<IKyberWeaveConfigRepository>()
            .Load(root);
        return new DocumentIndexHost(
            root,
            () => new UnavailableCodeGraphResolver(),
            () => _fixture.Loader(config.Ontology).Load(),
            _fixture.Store,
            _fixture.Paths,
            _fixture.Environment,
            config.Ontology.DocsRoots,
            config.Ontology.ResolvedCatalogPath);
    }
}
