using System.ComponentModel;
using KyberWeave.Core.Docs.Code;
using ModelContextProtocol.Server;

namespace KyberWeave.Mcp;

/// <summary>
/// The code tools that hold code against something else: what its comment promises, what was recorded
/// from the real program, and what the caller list leaves out. Reviewers asked for each of them.
/// </summary>
public sealed partial class DocsTools
{
    /// <summary>Every place where a method can end, next to what its comment promises.</summary>
    [McpServerTool(Name = "code_list_ways_out_of_method", ReadOnly = true, OpenWorld = false)]
    [Description("""
        Does this method keep what its comment promises, whichever way it ends? Lists every return and
        throw with the conditions around it, next to the comment above the method. Use to check a
        documented guarantee, or to find the empty, null or failed answer that a caller must handle.
        """)]
    public async Task<string> ListWaysOutOfMethodAsync(
        [Description("The method, e.g. 'CodeLookupService.CallersAsync'.")] string symbol,
        [Description("The file it is in. Omit to look the name up in the code index.")] string? file = null,
        [Description("Maximum response characters including the provenance line (1000-20000). Defaults to 4000.")] int charBudget = CodeLookupService.DefaultCharBudget,
        [Description("Absolute path of your worktree; omit for the server's checkout.")] string? projectPath = null,
        CancellationToken cancellationToken = default)
    {
        if (await RedirectAsync(projectPath, tools => tools.ListWaysOutOfMethodAsync(symbol, file, charBudget, cancellationToken: cancellationToken), cancellationToken).ConfigureAwait(false) is { } redirected)
            return redirected;
        return await CodeLookup.WaysOutAsync(symbol, file, charBudget, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The JSON fields a file reads that no recorded JSON holds.</summary>
    [McpServerTool(Name = "code_compare_json_fields_with_recordings", ReadOnly = true, OpenWorld = false)]
    [Description("""
        Does the real program send the JSON fields this code reads? Compares the field names a source
        file reads with the JSON its tests keep, and lists the ones no recording holds and the recorded
        ones it never reads. Use for any parser of another program's output.
        """)]
    public async Task<string> CompareJsonFieldsWithRecordingsAsync(
        [Description("The source file that reads the JSON.")] string file,
        [Description("The folder or file with the recorded JSON. Omit to find the recordings that fit.")] string? recordings = null,
        [Description("Maximum response characters including the provenance line (1000-20000). Defaults to 4000.")] int charBudget = CodeLookupService.DefaultCharBudget,
        [Description("Absolute path of your worktree; omit for the server's checkout.")] string? projectPath = null,
        CancellationToken cancellationToken = default)
    {
        if (await RedirectAsync(projectPath, tools => tools.CompareJsonFieldsWithRecordingsAsync(file, recordings, charBudget, cancellationToken: cancellationToken), cancellationToken).ConfigureAwait(false) is { } redirected)
            return redirected;
        return await CodeLookup.RecordedFieldsAsync(file, recordings, charBudget, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Every line with a name, also the ones the caller list leaves out.</summary>
    [McpServerTool(Name = "code_list_every_mention_of_name", ReadOnly = true, OpenWorld = false)]
    [Description("""
        Which lines hold this name, and which of them does the caller list leave out? Every line in code,
        comments, documents and settings, each marked as linked by the index or not. Use before you say
        that nothing uses a name, and for a setting, a route or an environment variable.
        """)]
    public async Task<string> ListEveryMentionOfNameAsync(
        [Description("A symbol, or any text on one line such as 'KYBER_WEAVE_REPO_ROOT'.")] string name,
        [Description("Maximum response characters including the provenance line (1000-20000). Defaults to 4000.")] int charBudget = CodeLookupService.DefaultCharBudget,
        [Description("Absolute path of your worktree; omit for the server's checkout.")] string? projectPath = null,
        CancellationToken cancellationToken = default)
    {
        if (await RedirectAsync(projectPath, tools => tools.ListEveryMentionOfNameAsync(name, charBudget, cancellationToken: cancellationToken), cancellationToken).ConfigureAwait(false) is { } redirected)
            return redirected;
        return await CodeLookup.MentionsAsync(name, charBudget, cancellationToken).ConfigureAwait(false);
    }
}
