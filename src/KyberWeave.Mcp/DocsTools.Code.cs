using System.ComponentModel;
using KyberWeave.Core.Docs.Code;
using ModelContextProtocol.Server;

namespace KyberWeave.Mcp;

/// <summary>
/// The three narrow code-location tools over the CodeGraph command line: find a symbol, list its
/// callers, and read its source. Each answers in a few hundred to a few thousand characters, so it
/// replaces a whole-explore call or a run of text searches rather than adding to them.
/// </summary>
public sealed partial class DocsTools
{
    /// <summary>The code lookups bound to this root's checkout, or null on an any-repo server's rootless constructor.</summary>
    private readonly CodeLookupService? _codeLookup;

    /// <summary>The bound code lookups; reached only after a <see cref="RedirectAsync"/> line, which never returns null in any-repo mode.</summary>
    private CodeLookupService CodeLookup =>
        _codeLookup ?? throw new InvalidOperationException("an any-repo server reached a root-bound code lookup");

    /// <summary>Where a class, method or property is defined, one line per match.</summary>
    [McpServerTool(Name = "docs_find_code_symbol", ReadOnly = true, OpenWorld = false)]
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
    [McpServerTool(Name = "docs_list_callers_of_code_symbol", ReadOnly = true, OpenWorld = false)]
    [Description("""
        Who calls this method or uses this type? One line per caller with file:line, production code
        before tests. Use instead of codegraph_explore or repeated text searches for 'who calls X'.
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
    [McpServerTool(Name = "docs_read_code_symbol", ReadOnly = true, OpenWorld = false)]
    [Description("""
        The line-numbered source of one symbol only, safe to edit from. Use instead of reading a
        whole file or a codegraph_explore answer.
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
}
