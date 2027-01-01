using System.Text;
using KyberWeave.Contracts.Host;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Application.Review.Rules;

/// <summary>Writes the assignment that turns review guidance into rules, and saves the answer once every rule in it checks out.</summary>
/// <param name="files">Reads the guidance and writes the generated rules.</param>
/// <param name="lister">Lists the repository's files, for the folders a rule can name.</param>
/// <param name="resources">Holds the instruction and the field guide.</param>
public sealed class GuidanceRuleMaker(IWritableFileSystem files, IRepositoryFileLister lister, IEmbeddedResources resources) : IGuidanceRuleMaker
{
    private const int FolderDepth = 3;

    private static readonly string[] CodeEndings = [".cs", ".csproj", ".swift", ".ts", ".tsx", ".js", ".jsx", ".mjs", ".rs", ".sql", ".py", ".go"];

    /// <inheritdoc />
    public async Task<string?> AssignmentAsync(string root, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        if (Read(root, ReviewRuleSet.GuidanceFile) is not { } guidance)
            return null;

        IReadOnlyList<string> listed = await lister.ListAsync(root, cancellationToken).ConfigureAwait(false);
        StringBuilder text = new();
        Add(resources.ReadAllText("Skeptic.rules.md"));
        Add(resources.ReadAllText("Skeptic.rule-fields.md"));
        Add($"# The folders with code\n\n{Folders(listed)}");
        Add($"# The rules this project already has\n\n{Read(root, ReviewRuleSet.WrittenFile) ?? "None."}");
        Add($"# The project's instructions (AGENTS.md)\n\n{Read(root, "AGENTS.md") ?? "None."}");
        Add($"# The review guidance ({ReviewRuleSet.GuidanceFile})\n\n{guidance}");
        return text.ToString();

        void Add(string part) => text.Append(text.Length == 0 ? string.Empty : "\n---\n\n").Append(part.Trim()).Append('\n');
    }

    /// <inheritdoc />
    public string? Accept(string root, string answer)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(answer);
        if (Read(root, ReviewRuleSet.GuidanceFile) is not { } guidance)
            return $"{ReviewRuleSet.GuidanceFile} is gone.";

        (GeneratedReviewRules? rules, string? problem) = GeneratedRuleFile.FromAnswer(answer, guidance);
        if (rules is null)
            return problem;

        files.WriteAllTextAtomic(Path.Combine(root, ReviewRuleSet.GeneratedFile), GeneratedRuleFile.Write(rules));
        return null;
    }

    private string? Read(string root, string file)
    {
        string path = Path.Combine(root, file);
        return files.FileExists(path) ? files.ReadAllText(path) : null;
    }

    private static string Folders(IReadOnlyList<string> listed) => string.Join('\n', listed
        .Where(path => path.Contains('/', StringComparison.Ordinal) && CodeEndings.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
        .GroupBy(path => string.Join('/', path.Split('/')[..^1].Take(FolderDepth)), StringComparer.Ordinal)
        .OrderBy(folder => folder.Key, StringComparer.Ordinal)
        .Select(folder => $"- `{folder.Key}` ({folder.Count()} code files)"));
}
