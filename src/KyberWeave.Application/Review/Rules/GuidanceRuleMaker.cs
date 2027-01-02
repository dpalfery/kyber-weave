using System.Text;
using System.Text.Json;
using KyberWeave.Contracts.Host;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Application.Review.Rules;

/// <summary>Writes the assignments that turn a project's guidance into rules, and saves an answer once every rule in it checks out.</summary>
/// <param name="files">Reads the rule files and writes the generated one.</param>
/// <param name="lister">Lists the repository's files, for the folders a rule can name.</param>
/// <param name="resources">Holds the instruction and the field guide.</param>
/// <param name="guidance">Reads what the project wrote down.</param>
public sealed class GuidanceRuleMaker(
    IWritableFileSystem files, IRepositoryFileLister lister, IEmbeddedResources resources, RuleGuidance guidance) : IGuidanceRuleMaker
{
    private const int FolderDepth = 3;

    // One worker with all the text sees a repeated statement best, and a very long text is read less well.
    private const int LongestGuidance = 120_000;

    private static readonly string[] CodeEndings = [".cs", ".csproj", ".swift", ".ts", ".tsx", ".js", ".jsx", ".mjs", ".rs", ".sql", ".py", ".go"];

    /// <inheritdoc />
    public async Task<IReadOnlyList<RuleAssignment>> AssignmentsAsync(string root, string? config, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        GeneratedReviewRules saved = Saved(root);
        GuidanceReading read = await guidance.ReadAsync(root, config, commit: null, [], cancellationToken).ConfigureAwait(false);
        GuidanceText[] changed = [.. read.Files.Where(file => IsNew(saved, file))];
        if (changed.Length == 0)
            return [];

        HashSet<string> settled = read.Files.Except(changed).Select(file => file.Path).ToHashSet(StringComparer.Ordinal);
        IReadOnlyList<string> listed = await lister.ListAsync(root, cancellationToken).ConfigureAwait(false);
        string folders = Folders(listed);
        return [.. Parts(changed).Select(part => new RuleAssignment([.. part.Select(file => file.Path)], Write(root, saved, settled, part, folders)))];
    }

    /// <inheritdoc />
    public async Task<string?> AcceptAsync(
        string root, string? config, IReadOnlyList<string> about, string answer, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(about);
        ArgumentNullException.ThrowIfNull(answer);

        GuidanceReading read = await guidance.ReadAsync(root, config, commit: null, [], cancellationToken).ConfigureAwait(false);
        if (read.Problem is { } unread)
            return $"{unread.File} cannot be read: {unread.Reason}";

        GuidanceText[] asked = [.. read.Files.Where(file => about.Contains(file.Path, StringComparer.Ordinal))];
        if (about.Except(asked.Select(file => file.Path), StringComparer.Ordinal).FirstOrDefault() is { } gone)
            return $"{gone} is gone.";

        (RuleAnswer? made, string? problem) = GeneratedRuleFile.FromAnswer(answer, asked);
        if (made is null)
            return problem;

        IReadOnlyList<ReviewRule> written = Read(root, ReviewRuleSet.WrittenFile) is { } own ? ReviewRuleFileParser.Parse(own).Rules : [];
        IReadOnlyList<string> listed = await lister.ListAsync(root, cancellationToken).ConfigureAwait(false);
        (GeneratedReviewRules? rules, problem) = RuleMerger.Merge(OnlyFrom(Saved(root), read.Files), written, made, asked, listed);
        if (rules is null)
            return problem;

        files.WriteAllTextAtomic(Path.Combine(root, ReviewRuleSet.GeneratedFile), GeneratedRuleFile.Write(rules));
        return null;
    }

    /// <summary>Whether a file is not the text that rules were made from.</summary>
    /// <param name="saved">The saved rules.</param>
    /// <param name="file">The file.</param>
    internal static bool IsNew(GeneratedReviewRules saved, GuidanceText file) =>
        !saved.Sources.TryGetValue(file.Path, out string? known) || known != GeneratedRuleFile.Fingerprint(file.Text);

    /// <summary>The saved rules without the ones whose guidance is gone.</summary>
    /// <param name="saved">The saved rules.</param>
    /// <param name="there">The guidance there is.</param>
    internal static GeneratedReviewRules OnlyFrom(GeneratedReviewRules saved, IReadOnlyList<GuidanceText> there)
    {
        HashSet<string> paths = there.Select(file => file.Path).ToHashSet(StringComparer.Ordinal);
        return new GeneratedReviewRules(
            saved.Sources.Where(source => paths.Contains(source.Key)).ToDictionary(StringComparer.Ordinal),
            [
                .. saved.Rules
                    .Select(rule => rule with { From = [.. rule.From.Where(origin => paths.Contains(origin.File))] })
                    .Where(rule => rule.From.Count > 0)
            ],
            [.. saved.Judgment.Where(one => paths.Contains(one.File))]);
    }

    private string Write(string root, GeneratedReviewRules saved, HashSet<string> settled, GuidanceText[] part, string folders)
    {
        HashSet<string> mine = part.Select(file => file.Path).ToHashSet(StringComparer.Ordinal);
        StringBuilder text = new();
        Add(resources.ReadAllText("Skeptic.rules.md"));
        Add(resources.ReadAllText("Skeptic.rule-fields.md"));
        Add($"# The folders with code\n\n{folders}");
        Add($"# The rules a person wrote\n\n{Read(root, ReviewRuleSet.WrittenFile) ?? "None."}");
        Add($"# The rules made from other files\n\n{Show(rule => rule.From.Any(origin => settled.Contains(origin.File)))}");
        Add($"# The rules made from an earlier text of the files below\n\n{Show(rule => rule.From.All(origin => !settled.Contains(origin.File)) && rule.From.Any(origin => mine.Contains(origin.File)))}");
        Add($"# The project's instructions (AGENTS.md)\n\n{Read(root, "AGENTS.md") ?? "None."}");
        foreach (GuidanceText file in part)
            Add($"# Guidance: {file.Path}\n\n{file.Text}");
        return text.ToString();

        void Add(string one) => text.Append(text.Length == 0 ? string.Empty : "\n---\n\n").Append(one.Trim()).Append('\n');

        string Show(Func<ReviewRule, bool> isMeant) =>
            saved.Rules.Where(isMeant).ToArray() is { Length: > 0 } meant ? JsonSerializer.Serialize(meant, ReviewRuleFileParser.Options) : "None.";
    }

    private GeneratedReviewRules Saved(string root) =>
        (Read(root, ReviewRuleSet.GeneratedFile) is { } text ? GeneratedRuleFile.Parse(text).Rules : null) ?? GeneratedReviewRules.None;

    private string? Read(string root, string file)
    {
        string path = Path.Combine(root, file);
        return files.FileExists(path) ? files.ReadAllText(path) : null;
    }

    private static IEnumerable<GuidanceText[]> Parts(IReadOnlyList<GuidanceText> changed)
    {
        List<GuidanceText> part = [];
        foreach (GuidanceText file in changed)
        {
            if (part.Count > 0 && part.Sum(one => one.Text.Length) + file.Text.Length > LongestGuidance)
            {
                yield return [.. part];
                part.Clear();
            }

            part.Add(file);
        }

        yield return [.. part];
    }

    private static string Folders(IReadOnlyList<string> listed) => string.Join('\n', listed
        .Where(path => path.Contains('/', StringComparison.Ordinal) && CodeEndings.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
        .GroupBy(path => string.Join('/', path.Split('/')[..^1].Take(FolderDepth)), StringComparer.Ordinal)
        .OrderBy(folder => folder.Key, StringComparer.Ordinal)
        .Select(folder => $"- `{folder.Key}` ({folder.Count()} code files)"));
}
