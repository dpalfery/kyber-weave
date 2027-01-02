using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.FileSystem;
using KyberWeave.Core.Review;
using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Application.Review.Rules;

/// <summary>Checks the files of a repository against the project's own structure rules, without a model.</summary>
/// <param name="files">Reads the files.</param>
/// <param name="outliners">One parser for each kind of source file this product parses itself.</param>
/// <param name="index">What the code index knows about source files in the other languages.</param>
public sealed class ReviewRuleChecker(IFileSystem files, IEnumerable<ISourceOutliner> outliners, ISourceIndex index) : IReviewRuleChecker
{
    // Source files that hold types and calls. One of these that could not be read is a gap to report, not a pass.
    private static readonly HashSet<string> CodeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".swift", ".ts", ".tsx", ".mts", ".cts", ".js", ".jsx", ".mjs", ".cjs", ".rs", ".py", ".go", ".java", ".kt"
    };

    private readonly ISourceOutliner[] _outliners = [.. outliners];

    /// <inheritdoc />
    public async Task<ReviewRuleResult> CheckAsync(
        string root,
        IReadOnlyList<string> files,
        IReadOnlyList<ReviewRule> rules,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(rules);

        Run run = new([.. rules.Select(rule => new CompiledRule(rule))]);
        ParallelOptions options = new() { CancellationToken = cancellationToken };
        _ = Parallel.ForEach(files, options, path => CheckFile(root, path, run));
        if (!run.ForTheIndex.IsEmpty)
        {
            SourceIndexReading reading = await index.ReadAsync(root, cancellationToken).ConfigureAwait(false);
            _ = Parallel.ForEach(run.ForTheIndex, options, one => CheckIndexedFile(root, one.Path, one.Inside, reading, run));
        }

        return run.Result();
    }

    /// <summary>
    /// <c>File.*</c> covers each member of <c>File</c> and nothing below it, <c>*.unwrap</c> covers that member of anything,
    /// and any other name covers itself.
    /// </summary>
    /// <param name="use">The use in the code.</param>
    /// <param name="forbidden">The name in the rule.</param>
    internal static bool IsUseOf(string use, string forbidden)
    {
        if (forbidden.EndsWith(".*", StringComparison.Ordinal))
            return use.StartsWith(forbidden[..^1], StringComparison.Ordinal) && use.IndexOf('.', forbidden.Length - 1) < 0;

        // What a chain such as a.b().c() starts with is not always known, so the bare name counts as well.
        return forbidden.StartsWith("*.", StringComparison.Ordinal)
            ? use.EndsWith(forbidden[1..], StringComparison.Ordinal) || string.Equals(use, forbidden[2..], StringComparison.Ordinal)
            : string.Equals(use, forbidden, StringComparison.Ordinal);
    }

    /// <summary>Whether an import is a forbidden one, or something inside it.</summary>
    /// <param name="import">The import.</param>
    /// <param name="forbidden">The name in the rule.</param>
    internal static bool IsAtOrBelow(string import, string forbidden) =>
        string.Equals(import, forbidden, StringComparison.Ordinal)
        || import.StartsWith($"{forbidden}.", StringComparison.Ordinal)
        || import.StartsWith($"{forbidden}/", StringComparison.Ordinal)
        || import.StartsWith($"{forbidden}::", StringComparison.Ordinal);

    /// <summary>Whether a rule covers a path.</summary>
    /// <param name="rule">The rule.</param>
    /// <param name="path">The repository-relative path.</param>
    internal static bool Covers(ReviewRule rule, string path) =>
        rule.In.Any(one => PathGlob.IsMatch(one, path)) && !rule.NotIn.Any(one => PathGlob.IsMatch(one, path));

    /// <summary>Two rules can forbid one name in folders that only overlap. The rule that stands first then says it for both.</summary>
    private static bool ForbidsName(ReviewRule rule, string name) =>
        rule.UsesForbidden?.Any(one => IsUseOf(name, one)) == true || rule.ImportsForbidden?.Any(one => IsAtOrBelow(name, one)) == true;

    private void CheckFile(string root, string path, Run run)
    {
        CompiledRule[] covering = [.. run.Rules.Where(rule => rule.Covers(path))];
        foreach (CompiledRule rule in covering)
            rule.CheckName(path, run);

        CompiledRule[] inside = [.. covering.Where(rule => rule.LooksInside(path))];
        if (inside.Length == 0)
            return;

        ISourceOutliner? outliner = _outliners.FirstOrDefault(one => one.Reads(path));
        if (outliner is null)
        {
            if (CodeExtensions.Contains(Path.GetExtension(path)))
                run.ForTheIndex.Add((path, inside));
            return;
        }

        SourceOutline outline;
        try
        {
            outline = outliner.Outline(files.ReadAllText(Path.Combine(root, path)));
        }
        catch (Exception ex) when (ex is InvalidDataException || FileFailure.Is(ex))
        {
            run.Unread(path, ex.Message);
            return;
        }

        run.CountFile();
        foreach (CompiledRule rule in inside)
            rule.CheckOutline(path, outline, run);
    }

    private void CheckIndexedFile(string root, string path, CompiledRule[] inside, SourceIndexReading reading, Run run)
    {
        byte[] content;
        try
        {
            content = files.ReadAllBytes(Path.Combine(root, path));
        }
        catch (Exception ex) when (FileFailure.Is(ex))
        {
            run.Unread(path, ex.Message);
            return;
        }

        if (!reading.Files.TryGetValue(path, out IndexedSource? indexed) || !IndexedOutline.IsCurrent(content, indexed))
        {
            run.NotIndexed(path, reading.Problem ?? "the code index has not seen them as they are now. Run `codegraph sync`");
            return;
        }

        run.CountFile();
        SourceOutline outline = IndexedOutline.Complete(path, Encoding.UTF8.GetString(content), indexed.Outline);
        foreach (CompiledRule rule in inside)
            rule.CheckOutline(path, outline, run);
        run.CannotSeeServices(inside.Where(rule => rule.Rule.OptionalServicesForbidden), Path.GetExtension(path));
    }

    /// <summary>What one run has found so far. Files are checked side by side, so everything here takes that.</summary>
    private sealed class Run(CompiledRule[] rules)
    {
        private readonly ConcurrentBag<(int Rule, ReviewRuleBreach Breach)> _breaches = [];
        private readonly ConcurrentDictionary<(int Rule, string Name), bool> _usedExceptions = new();
        private readonly ConcurrentDictionary<(int Rule, string Extension), bool> _withoutServices = new();
        private readonly ConcurrentBag<(string Path, string Problem)> _notIndexed = [];
        private readonly ConcurrentBag<string> _unread = [];
        private int _filesRead;

        internal CompiledRule[] Rules { get; } = rules;

        internal ConcurrentBag<(string Path, CompiledRule[] Inside)> ForTheIndex { get; } = [];

        internal void CountFile() => Interlocked.Increment(ref _filesRead);

        internal void Unread(string path, string reason) => _unread.Add($"`{path}` was not checked. {reason}");

        internal void NotIndexed(string path, string problem) => _notIndexed.Add((path, problem));

        internal void CannotSeeServices(IEnumerable<CompiledRule> inside, string extension)
        {
            foreach (CompiledRule rule in inside)
                _withoutServices[(Array.IndexOf(Rules, rule), extension)] = true;
        }

        internal void Add(CompiledRule rule, string path, int line, string subject, bool isWholeFile = false)
        {
            int index = Array.IndexOf(Rules, rule);
            ReviewRuleExemption? accepted = rule.Rule.Except.FirstOrDefault(one =>
                string.Equals(one.Name, subject, StringComparison.Ordinal) || string.Equals(one.Name, path, StringComparison.Ordinal));
            if (accepted is null)
                _breaches.Add((index, new ReviewRuleBreach(rule.Rule, path, line, subject, isWholeFile)));
            else
                _usedExceptions[(index, accepted.Name)] = true;
        }

        internal ReviewRuleResult Result()
        {
            ReviewRuleBreach[] breaches =
            [
                .. _breaches
                    .OrderBy(one => one.Rule)
                    .ThenBy(one => one.Breach.Path, StringComparer.Ordinal)
                    .ThenBy(one => one.Breach.Line)
                    .ThenBy(one => one.Breach.Subject, StringComparer.Ordinal)
                    .Select(one => one.Breach)
                    .Distinct()
                    .DistinctBy(one => (one.Path, one.Line, one.Subject, ForbidsName(one.Rule, one.Subject) ? null : one.Rule.Id))
            ];
            return new ReviewRuleResult(breaches, [.. Remarks()], _filesRead);
        }

        private IEnumerable<string> Remarks()
        {
            for (int index = 0; index < Rules.Length; index++)
            {
                ReviewRule rule = Rules[index].Rule;
                if (!Rules[index].CoveredAny)
                    yield return $"Rule `{rule.Id}` covers no file. Check the paths in it.";

                foreach (ReviewRuleExemption unused in rule.Except.Where(one => !_usedExceptions.ContainsKey((index, one.Name))))
                    yield return $"Rule `{rule.Id}` has an exception for `{unused.Name}` that nothing needs any more.";
            }

            foreach (IGrouping<int, string> rule in _withoutServices.Keys.GroupBy(one => one.Rule, one => one.Extension).OrderBy(one => one.Key))
                yield return $"Rule `{Rules[rule.Key].Rule.Id}` did not look for optional services in {string.Join(", ", rule.Order(StringComparer.Ordinal))} files: they can be seen only in C#.";

            foreach (IGrouping<string, string> problem in _notIndexed.GroupBy(one => one.Problem, one => one.Path))
            {
                string first = problem.Order(StringComparer.Ordinal).First();
                yield return string.Create(CultureInfo.InvariantCulture, $"What {problem.Count()} file(s) declare and use was not checked, such as `{first}`: {problem.Key}.");
            }

            foreach (string unread in _unread.Order(StringComparer.Ordinal))
                yield return unread;
        }
    }

    /// <summary>A rule with its patterns ready to use.</summary>
    private sealed class CompiledRule(ReviewRule rule)
    {
        private readonly Regex[] _in = [.. rule.In.Select(PathGlob.Compile)];
        private readonly Regex[] _notIn = [.. rule.NotIn.Select(PathGlob.Compile)];
        private readonly Regex? _fileNames = Pattern(rule.FileNamesForbidden);
        private readonly Regex? _typeNames = Pattern(rule.TypeNamesForbidden);
        private readonly Regex? _text = Pattern(rule.TextForbidden);
        private volatile bool _coveredAny;

        internal ReviewRule Rule { get; } = rule;

        internal bool CoveredAny => _coveredAny;

        private bool LooksAtReferences => Rule.ReferencesAllowed is not null || Rule.ReferencesForbidden is not null;

        private bool LooksAtCode =>
            Rule.TypesAllowed is not null || _typeNames is not null || Rule.ModifiersForbidden is not null || Rule.UsesForbidden is not null
            || Rule.ImportsForbidden is not null || _text is not null || Rule.OptionalServicesForbidden;

        private static Regex? Pattern(string? pattern) => string.IsNullOrEmpty(pattern) ? null : ReviewRuleFileParser.Pattern(pattern);

        internal bool Covers(string path)
        {
            if (!_in.Any(one => one.IsMatch(path)) || _notIn.Any(one => one.IsMatch(path)))
                return false;

            _coveredAny = true;
            return true;
        }

        internal bool LooksInside(string path) =>
            CodeExtensions.Contains(Path.GetExtension(path)) ? LooksAtCode : LooksAtReferences;

        internal void CheckName(string path, Run run)
        {
            string name = path[(path.LastIndexOf('/') + 1)..];
            if (_fileNames?.IsMatch(name) == true)
                run.Add(this, path, 1, name, isWholeFile: true);
        }

        internal void CheckOutline(string path, SourceOutline outline, Run run)
        {
            foreach (SourceType type in outline.Types.Where(BreaksATypeRule))
                run.Add(this, path, type.Line, type.Name);

            foreach (SourceName use in outline.Uses.Where(use => Rule.UsesForbidden?.Any(one => IsUseOf(use.Text, one)) == true))
                run.Add(this, path, use.Line, use.Text);

            foreach (SourceName import in outline.Imports.Where(import => Rule.ImportsForbidden?.Any(one => IsAtOrBelow(import.Text, one)) == true))
                run.Add(this, path, import.Line, import.Text);

            foreach (SourceName text in outline.Texts.Where(text => _text?.IsMatch(text.Text) == true))
                run.Add(this, path, text.Line, _text!.Match(text.Text).Value);

            if (Rule.OptionalServicesForbidden)
            {
                foreach (SourceName service in outline.OptionalServices)
                    run.Add(this, path, service.Line, service.Text);
            }

            foreach (SourceName project in outline.Projects.Where(one => Rule.ReferencesAllowed?.Contains(one.Text, StringComparer.OrdinalIgnoreCase) == false))
                run.Add(this, path, project.Line, project.Text);

            foreach (SourceName reference in outline.Projects.Concat(outline.Packages)
                         .Where(one => Rule.ReferencesForbidden?.Contains(one.Text, StringComparer.OrdinalIgnoreCase) == true))
                run.Add(this, path, reference.Line, reference.Text);
        }

        private bool BreaksATypeRule(SourceType type)
        {
            if (Rule.PublicOnly && !type.Modifiers.Contains("public", StringComparer.Ordinal))
                return false;

            return Rule.TypesAllowed?.Contains(type.Kind, StringComparer.Ordinal) == false
                || _typeNames?.IsMatch(type.Name) == true
                || Rule.ModifiersForbidden?.Any(modifier => type.Modifiers.Contains(modifier, StringComparer.Ordinal)) == true;
        }
    }
}
