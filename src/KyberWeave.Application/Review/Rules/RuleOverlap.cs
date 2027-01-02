using System.Text.RegularExpressions;
using KyberWeave.Core.Review;
using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Application.Review.Rules;

/// <summary>A rule with the files it covers today, to see what of it another rule already checks.</summary>
/// <remarks>
/// Two rules are never compared by their words. One checks the same as another when it forbids the same thing in the same
/// files, and the files are the ones the repository really has.
/// </remarks>
internal sealed class RuleOverlap
{
    private readonly HashSet<string> _files;

    /// <summary>Finds the files a rule covers.</summary>
    /// <param name="rule">The rule.</param>
    /// <param name="listed">The repository's files.</param>
    /// <param name="isWritten">Whether a person wrote the rule.</param>
    internal RuleOverlap(ReviewRule rule, IReadOnlyList<string> listed, bool isWritten = false)
    {
        Regex[] inside = [.. rule.In.Select(PathGlob.Compile)];
        Regex[] outside = [.. rule.NotIn.Select(PathGlob.Compile)];
        _files = listed.AsParallel().Where(path => inside.Any(one => one.IsMatch(path)) && !outside.Any(one => one.IsMatch(path))).ToHashSet(StringComparer.Ordinal);
        Rule = rule;
        IsWritten = isWritten;
    }

    private RuleOverlap(ReviewRule rule, RuleOverlap of)
    {
        _files = of._files;
        Rule = rule;
        IsWritten = of.IsWritten;
    }

    /// <summary>The rule.</summary>
    internal ReviewRule Rule { get; }

    /// <summary>Whether a person wrote the rule.</summary>
    internal bool IsWritten { get; }

    /// <summary>Whether the repository has no file that the rule covers.</summary>
    internal bool CoversNothing => _files.Count == 0;

    /// <summary>The same rule with another text, such as one more source.</summary>
    /// <param name="rule">The rule with its new text. Its folders are the same.</param>
    internal RuleOverlap With(ReviewRule rule) => new(rule, this);

    /// <summary>What is left of this rule without the things that others already check in every file of it.</summary>
    /// <param name="others">The other rules.</param>
    /// <returns>The rest, or null when nothing is left, and the rules that check what was taken out.</returns>
    internal (RuleOverlap? Remaining, IReadOnlyList<RuleOverlap> Instead) Without(IEnumerable<RuleOverlap> others)
    {
        RuleOverlap[] near = [.. others.Where(other => other._files.Overlaps(_files))];
        List<RuleOverlap> instead = [];
        ReviewRule rest = Rule with
        {
            UsesForbidden = Left(Rule.UsesForbidden, static (rule, use) => rule.UsesForbidden?.Any(one => ReviewRuleChecker.IsUseOf(use, one)) == true),
            ImportsForbidden = Left(Rule.ImportsForbidden, static (rule, import) => rule.ImportsForbidden?.Any(one => ReviewRuleChecker.IsAtOrBelow(import, one)) == true),
            ReferencesForbidden = Left(Rule.ReferencesForbidden, static (rule, name) => rule.ReferencesForbidden?.Contains(name, StringComparer.OrdinalIgnoreCase) == true),
            ModifiersForbidden = Left(Rule.ModifiersForbidden, (rule, name) => LooksAtMyTypes(rule) && rule.ModifiersForbidden?.Contains(name, StringComparer.Ordinal) == true),
            TypesAllowed = IsChecked(Rule.TypesAllowed is not null, rule => LooksAtMyTypes(rule) && IsAsStrict(rule.TypesAllowed, Rule.TypesAllowed, StringComparer.Ordinal)) ? null : Rule.TypesAllowed,
            ReferencesAllowed = IsChecked(Rule.ReferencesAllowed is not null, rule => IsAsStrict(rule.ReferencesAllowed, Rule.ReferencesAllowed, StringComparer.OrdinalIgnoreCase)) ? null : Rule.ReferencesAllowed,
            FileNamesForbidden = IsChecked(Rule.FileNamesForbidden is not null, rule => rule.FileNamesForbidden == Rule.FileNamesForbidden) ? null : Rule.FileNamesForbidden,
            TypeNamesForbidden = IsChecked(Rule.TypeNamesForbidden is not null, rule => LooksAtMyTypes(rule) && rule.TypeNamesForbidden == Rule.TypeNamesForbidden) ? null : Rule.TypeNamesForbidden,
            TextForbidden = IsChecked(Rule.TextForbidden is not null, rule => rule.TextForbidden == Rule.TextForbidden) ? null : Rule.TextForbidden,
            OptionalServicesForbidden = Rule.OptionalServicesForbidden && !IsChecked(true, rule => rule.OptionalServicesForbidden)
        };
        return (ReviewRuleFileParser.ChecksSomething(rest) ? With(rest) : null, [.. instead.Distinct()]);

        IReadOnlyList<string>? Left(IReadOnlyList<string>? names, Func<ReviewRule, string, bool> forbids) =>
            names is null ? null : [.. names.Where(name => !IsChecked(true, rule => forbids(rule, name)))];

        bool IsChecked(bool isMine, Func<ReviewRule, bool> checksIt)
        {
            if (!isMine)
                return false;

            RuleOverlap[] checking = [.. near.Where(other => checksIt(other.Rule))];
            if (!_files.All(path => checking.Any(other => other._files.Contains(path))))
                return false;

            instead.AddRange(checking);
            return true;
        }
    }

    private static bool IsAsStrict(IReadOnlyList<string>? allowed, IReadOnlyList<string>? mine, StringComparer comparer) =>
        allowed is not null && mine is not null && allowed.All(one => mine.Contains(one, comparer));

    private bool LooksAtMyTypes(ReviewRule other) => Rule.PublicOnly || !other.PublicOnly;
}
