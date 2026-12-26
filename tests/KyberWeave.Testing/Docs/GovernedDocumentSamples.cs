namespace KyberWeave.Tests;

/// <summary>Complete governed documents, front matter included, that validation tests write into a fixture tree.</summary>
internal static class GovernedDocumentSamples
{
    /// <summary>The headings a complete coding standard carries.</summary>
    internal const string SixHeadings = """
        ## Naming and layout

        ## Coding standards

        ## Testing

        ## Commands

        ## Security and data handling

        ## Done checklist
        """;

    /// <summary>An inventory index document with no entries.</summary>
    /// <param name="id">The document id, also its title.</param>
    /// <returns>The document's text.</returns>
    internal static string Index(string id) =>
        $"""
        ---
        id: {id}
        title: {id}
        doc-type: index
        status: current
        owner: Maintainers
        last-reviewed: 2026-09-24
        ---

        # {id}

        None.
        """;

    /// <summary>A draft work document, the state a plan or specification has while it is being built.</summary>
    /// <param name="id">The document id, also its title.</param>
    /// <param name="docType">The document type.</param>
    /// <returns>The document's text.</returns>
    internal static string DraftWork(string id, string docType) =>
        $"""
        ---
        id: {id}
        title: {id}
        doc-type: {docType}
        status: draft
        component: MotorcycleRAG API
        owner: API maintainers
        last-reviewed: 2026-09-24
        ---

        # {id}
        """;

    /// <summary>A technology's coding standard.</summary>
    /// <param name="scope">The technology.</param>
    /// <param name="headings">The body's headings.</param>
    /// <returns>The document's text.</returns>
    internal static string TechnologyStandard(string scope, string headings = SixHeadings) =>
        $"""
        ---
        id: standards/{scope}
        title: {scope} standard
        doc-type: coding-standard
        status: current
        technology: {scope}
        owner: Maintainers
        last-reviewed: 2026-07-21
        ---

        # {scope}

        {headings}
        """;

    /// <summary>A technology's rules document, with no rules in it.</summary>
    /// <param name="scope">The technology.</param>
    /// <returns>The document's text.</returns>
    internal static string TechnologyRules(string scope) =>
        $"""
        ---
        id: standards/{scope}/rules
        title: {scope} rules
        doc-type: rule
        status: current
        technology: {scope}
        owner: Maintainers
        last-reviewed: 2026-07-21
        ---

        # {scope} rules
        """;
}
