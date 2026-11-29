using KyberWeave.Core.Docs.Model;
using KyberWeave.Core.Docs.Search;
using KyberWeave.Tests;
using Xunit;

namespace KyberWeave.Application.Tests.Docs.Search;

/// <summary>
/// Confidence compares the answer document with the other documents, so a sibling section
/// of the same document no longer cancels the answer out and a query that names a
/// document's path or multi-segment id anchors to it.
/// </summary>
public sealed class ExploreConfidenceTests
{
    /// <summary>
    /// The best topic of a document is the answer document's evidence; a second section of
    /// the same document is not a rival. The old rule took the best topic of any other topic
    /// key, which is almost always a sibling section carrying the same document identity, so
    /// the margin collapsed to zero.
    /// </summary>
    [Fact]
    public void ASiblingSectionInTheAnswerDocumentDoesNotPullConfidenceDown()
    {
        using DocFixture fixture = DocFixture.CreateInMemory().WithCatalog()
            .Write("6-Docs/harvest/ledger.md", Document(
                "harvest/ledger",
                "Harvest ledger",
                ("Harvest intake", "The harvest ledger records every harvest delivery in the ledger."),
                ("Telemetry ledger", "The telemetry ledger records harvest telemetry in the same ledger.")))
            .Write("6-Docs/misc/notebook.md", Document(
                "misc/notebook",
                "Notebook",
                ("Notes", "A ledger of unrelated meetings and lunches.")));

        DocumentIndex index = DocumentIndex.Build(fixture.Load(), FakeCodeGraphResolver.WithSymbols());
        ExploreAnswer answer = index.Explore("harvest ledger");

        Assert.Equal("6-Docs/harvest/ledger.md", answer.SourceDocument?.RelativePath);
        Assert.True(answer.Confidence >= 0,
            $"confidence must never be negative; it was {answer.Confidence:0.00}.");
        Assert.True(answer.Confidence >= 0.60,
            $"a sibling section must not drag the answer down; confidence was {answer.Confidence:0.00}.");
    }

    /// <summary>
    /// A query names a document by writing its path among other words. Only a whole-query
    /// equality was checked before, so the path contributed nothing and a document about the
    /// query's other words won. The named document's own text hardly matches the question, so
    /// only the anchor can lift it over the relevance floor.
    /// </summary>
    [Fact]
    public void AQueryThatNamesADocumentPathAmongOtherWordsAnchorsToThatDocument()
    {
        using DocFixture fixture = DocFixture.CreateInMemory().WithCatalog()
            .Write("6-Docs/guide/build.md", Document(
                "blueprints/compilation",
                "Compilation handbook",
                ("Assembly", "The assembly step compiles each package and links the hammer once.")))
            .Write("6-Docs/tool/hammer.md", Document(
                "misc/notes",
                "Misc notes",
                ("Hammer", "hammer hammer hammer hammer hammer hammer hammer")));

        DocumentIndex index = DocumentIndex.Build(fixture.Load(), FakeCodeGraphResolver.WithSymbols());
        ExploreAnswer answer = index.Explore("tell me about 6-Docs/guide/build.md and the hammer");

        Assert.Equal("6-Docs/guide/build.md", answer.SourceDocument?.RelativePath);
        Assert.True(answer.Confidence >= 0,
            $"confidence must never be negative; it was {answer.Confidence:0.00}.");
        Assert.True(answer.Confidence >= 0.60,
            $"a named document path must answer confidently; confidence was {answer.Confidence:0.00}.");
    }

    /// <summary>
    /// Anchoring requires a path or an id with structure. A one-word id such as "security"
    /// is ordinary prose, so a question that happens to use the word must not be read as
    /// naming that document.
    /// </summary>
    [Fact]
    public void AOneWordDocumentIdDoesNotAnchor()
    {
        DocumentModel doc = new()
        {
            RelativePath = "6-Docs/security.md",
            FilePath = "6-Docs/security.md",
            HasFrontmatter = true,
            Frontmatter = new DocumentFrontmatter { Id = "security" }
        };

        Assert.False(DocumentIndex.NamesDocument(doc, "security review checklist"));
        Assert.Equal(0.0, DocumentIndex.ScoreExact(doc, "security review checklist"));
    }

    /// <summary>A multi-segment path under the docs root words the document, so it anchors.</summary>
    [Fact]
    public void ADocumentPathHoldsWhetherItNamesTheWholePathOrThePathUnderTheDocsRoot()
    {
        DocumentModel doc = new()
        {
            RelativePath = "6-Docs/docgraph/retrieval.md",
            FilePath = "6-Docs/docgraph/retrieval.md",
            HasFrontmatter = true,
            Frontmatter = new DocumentFrontmatter { Id = "docgraph/retrieval" }
        };

        Assert.True(DocumentIndex.NamesDocument(doc, "read 6-Docs/docgraph/retrieval.md first"));
        Assert.True(DocumentIndex.NamesDocument(doc, "read docgraph/retrieval.md first"));
        Assert.True(DocumentIndex.NamesDocument(doc, "the docgraph/retrieval page"));
        Assert.False(DocumentIndex.NamesDocument(doc, "retrieval ranking"));
    }

    private static string Document(string id, string title, params (string Heading, string Body)[] sections)
    {
        string body = string.Join(
            "\n",
            sections.Select(section => $"## {section.Heading}\n\n{section.Body}\n"));
        return $"""
            ---
            id: {id}
            title: {title}
            doc-type: architecture
            status: current
            component: MotorcycleRAG API
            owner: API maintainers
            last-reviewed: 2026-07-21
            ---

            # {title}

            """ + "\n" + body;
    }
}
