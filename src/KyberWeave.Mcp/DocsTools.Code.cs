using System.ComponentModel;
using KyberWeave.Core.Docs.Code;
using ModelContextProtocol.Server;

namespace KyberWeave.Mcp;

/// <summary>
/// The narrow code tools over the CodeGraph command line: find a symbol, list its callers, read its
/// source, show what a change breaks, trace a call path, and find where a member is written. Each
/// answers in a few hundred to a few thousand characters, so it replaces a whole-explore call or a
/// run of text searches rather than adding to them.
/// </summary>
public sealed partial class DocsTools
{
    /// <summary>The code lookups bound to this root's checkout, or null on an any-repo server's rootless constructor.</summary>
    private readonly CodeLookupService? _codeLookup;

    /// <summary>The bound code lookups; reached only after a <see cref="RedirectAsync"/> line, which never returns null in any-repo mode.</summary>
    private CodeLookupService CodeLookup =>
        _codeLookup ?? throw new InvalidOperationException("an any-repo server reached a root-bound code lookup");

    /// <summary>Where a class, method or property is defined, one line per match.</summary>
    [McpServerTool(Name = "code_find_symbol_definition", ReadOnly = true, OpenWorld = false)]
    [Description("""
        Where is a class, method or property defined? Returns kind, qualified name and file:line for
        each match, in a few hundred characters. Use instead of codegraph_explore or a text search
        when you need a location.
        """)]
    public async Task<string> FindCodeSymbolAsync(
        [Description("The symbol name to find, e.g. 'DocumentIndexHost'.")] string name,
        [Description("Narrows matches to one node kind: class, method, property, function and so on. Omit for every kind.")] string? kind = null,
        [Description("The most matches to return (1-100). Defaults to 20.")] int limit = CodeLookupService.DefaultLimit,
        [Description("Maximum response characters including the provenance line (1000-20000). Defaults to 4000.")] int charBudget = CodeLookupService.DefaultCharBudget,
        [Description("Absolute path of your worktree; omit for the server's checkout.")] string? projectPath = null,
        CancellationToken cancellationToken = default)
    {
        if (await RedirectAsync(projectPath, tools => tools.FindCodeSymbolAsync(name, kind, limit, charBudget, cancellationToken: cancellationToken), cancellationToken).ConfigureAwait(false) is { } redirected)
            return redirected;
        return await CodeLookup.FindSymbolAsync(name, kind, limit, charBudget, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Who calls a method or uses a type, production code before tests.</summary>
    [McpServerTool(Name = "code_list_callers_of_symbol", ReadOnly = true, OpenWorld = false)]
    [Description("""
        Who calls this method or uses this type? One line per caller with file:line, production code
        before tests, then source lines that name it and that the index did not link, such as
        service registrations, for up to 'limit' files. Use instead of codegraph_explore or repeated text searches for 'who calls X'.
        """)]
    public async Task<string> ListCallersOfCodeSymbolAsync(
        [Description("The symbol to find callers of, e.g. 'ComputeTopicConfidence'.")] string symbol,
        [Description("Narrows the definition to one file path or suffix when the name is ambiguous. Omit to use every definition.")] string? file = null,
        [Description("The most callers to return per definition (1-100). Defaults to 20.")] int limit = CodeLookupService.DefaultLimit,
        [Description("Maximum response characters including the provenance line (1000-20000). Defaults to 4000.")] int charBudget = CodeLookupService.DefaultCharBudget,
        [Description("Absolute path of your worktree; omit for the server's checkout.")] string? projectPath = null,
        CancellationToken cancellationToken = default)
    {
        if (await RedirectAsync(projectPath, tools => tools.ListCallersOfCodeSymbolAsync(symbol, file, limit, charBudget, cancellationToken: cancellationToken), cancellationToken).ConfigureAwait(false) is { } redirected)
            return redirected;
        return await CodeLookup.CallersAsync(symbol, file, limit, charBudget, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The line-numbered source of one symbol, safe to edit from.</summary>
    [McpServerTool(Name = "code_read_symbol_source", ReadOnly = true, OpenWorld = false)]
    [Description("""
        The line-numbered source of one symbol only, safe to edit from. A type whose source does not
        fit charBudget can come back as its member list. Use instead of reading a whole file or a
        codegraph_explore answer.
        """)]
    public async Task<string> ReadCodeSymbolAsync(
        [Description("The symbol to read, e.g. 'ComputeTopicConfidence'.")] string symbol,
        [Description("Disambiguates the symbol to one file path or suffix. Omit when the name is unique.")] string? file = null,
        [Description("Maximum response characters including the provenance line (1000-20000). Defaults to 4000.")] int charBudget = CodeLookupService.DefaultCharBudget,
        [Description("Absolute path of your worktree; omit for the server's checkout.")] string? projectPath = null,
        CancellationToken cancellationToken = default)
    {
        if (await RedirectAsync(projectPath, tools => tools.ReadCodeSymbolAsync(symbol, file, charBudget, cancellationToken: cancellationToken), cancellationToken).ConfigureAwait(false) is { } redirected)
            return redirected;
        return await CodeLookup.ReadSymbolAsync(symbol, file, charBudget, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>What a change to a symbol breaks: its dependents, the tests among them, and the documents that cite it.</summary>
    [McpServerTool(Name = "code_show_impact_of_changing_symbol", ReadOnly = true, OpenWorld = false)]
    [Description("""
        What breaks if I change this symbol? Dependents, the tests that cover it, the documents that
        cite it, and source lines that name it and that the index did not link (up to 20 files), in
        one short answer. Use before changing a method, type or endpoint.
        """)]
    public async Task<string> ShowImpactOfChangingCodeSymbolAsync(
        [Description("The symbol about to change, e.g. 'ComputeTopicConfidence'.")] string symbol,
        [Description("Narrows the definition to one file path or suffix when the name is ambiguous. Omit to use every definition.")] string? file = null,
        [Description("How many caller hops to follow (1-3). Defaults to 2.")] int depth = 2,
        [Description("Maximum response characters including the provenance line (1000-20000). Defaults to 4000.")] int charBudget = CodeLookupService.DefaultCharBudget,
        [Description("Absolute path of your worktree; omit for the server's checkout.")] string? projectPath = null,
        CancellationToken cancellationToken = default)
    {
        if (await RedirectAsync(projectPath, tools => tools.ShowImpactOfChangingCodeSymbolAsync(symbol, file, depth, charBudget, cancellationToken: cancellationToken), cancellationToken).ConfigureAwait(false) is { } redirected)
            return redirected;
        return await CodeLookup.ImpactAsync(symbol, file, depth, charBudget, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The call path among two to four named symbols, with no source.</summary>
    [McpServerTool(Name = "code_trace_call_path_between_symbols", ReadOnly = true, OpenWorld = false)]
    [Description("""
        How does A reach B? The call path among 2-4 named symbols with file:line for each step, no
        source. Use instead of codegraph_explore when you need the flow, not the code.
        """)]
    public async Task<string> TraceCallPathBetweenCodeSymbolsAsync(
        [Description("The 2-4 symbol names to connect, e.g. ['Explore', 'BuildFirstAnswer'].")] string[] symbols,
        [Description("Maximum response characters including the provenance line (1000-20000). Defaults to 4000.")] int charBudget = CodeLookupService.DefaultCharBudget,
        [Description("Absolute path of your worktree; omit for the server's checkout.")] string? projectPath = null,
        CancellationToken cancellationToken = default)
    {
        if (await RedirectAsync(projectPath, tools => tools.TraceCallPathBetweenCodeSymbolsAsync(symbols, charBudget, cancellationToken: cancellationToken), cancellationToken).ConfigureAwait(false) is { } redirected)
            return redirected;
        return await CodeLookup.TraceCallPathAsync(symbols, charBudget, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Where a field or property is assigned, derived by text because the index has no write record.</summary>
    [McpServerTool(Name = "code_find_writes_to_member", ReadOnly = true, OpenWorld = false)]
    [Description("""
        Where is this field or property assigned? One line per write with file:line. Use instead of a
        text search for 'where is X set'. This is a text match, not an index: a same-named member of
        another type can appear, so pass type to narrow it.
        """)]
    public async Task<string> FindWritesToCodeMemberAsync(
        [Description("The field or property name to look for, e.g. 'NetworkTimeout'.")] string member,
        [Description("Narrows the writes to a type: a write whose receiver or initialiser names this type is kept, so one through a differently named receiver is missed. Omit when the name is unique.")] string? type = null,
        [Description("Maximum response characters including the provenance line (1000-20000). Defaults to 4000.")] int charBudget = CodeLookupService.DefaultCharBudget,
        [Description("Absolute path of your worktree; omit for the server's checkout.")] string? projectPath = null,
        CancellationToken cancellationToken = default)
    {
        if (await RedirectAsync(projectPath, tools => tools.FindWritesToCodeMemberAsync(member, type, charBudget, cancellationToken: cancellationToken), cancellationToken).ConfigureAwait(false) is { } redirected)
            return redirected;
        return await CodeLookup.WritesAsync(member, type, charBudget, cancellationToken).ConfigureAwait(false);
    }
}
