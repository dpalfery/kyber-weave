using System.Globalization;
using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Application.Review.Rules;

/// <summary>Adds the rules a worker made to the ones that are there, so that one thing is forbidden by one rule.</summary>
internal static class RuleMerger
{
    /// <summary>Puts the answer in the place of everything that came from the files it is about.</summary>
    /// <param name="saved">What was made so far.</param>
    /// <param name="written">The rules a person wrote. They are never changed, and nothing repeats them.</param>
    /// <param name="answer">The checked answer.</param>
    /// <param name="asked">The files the answer is about.</param>
    /// <param name="listed">The repository's files.</param>
    /// <returns>The rules to save, or why the answer cannot be used.</returns>
    internal static (GeneratedReviewRules? Rules, string? Problem) Merge(
        GeneratedReviewRules saved, IReadOnlyList<ReviewRule> written, RuleAnswer answer, IReadOnlyList<GuidanceText> asked, IReadOnlyList<string> listed)
    {
        HashSet<string> again = asked.Select(one => one.Path).ToHashSet(StringComparer.Ordinal);
        List<RuleOverlap> rules = [];
        foreach (ReviewRule rule in saved.Rules)
        {
            RuleOrigin[] left = [.. rule.From.Where(origin => !again.Contains(origin.File))];
            if (left.Length > 0)
                rules.Add(new RuleOverlap(rule with { From = left }, listed));
        }

        RuleOverlap[] own = [.. written.Select(rule => new RuleOverlap(rule, listed, isWritten: true))];
        List<ReviewJudgment> judgment = [.. saved.Judgment.Where(one => !again.Contains(one.File)), .. answer.Judgment];
        foreach (ReviewRule rule in answer.Rules)
        {
            RuleOverlap made = new(rule, listed);
            if (made.CoversNothing)
                return (null, $"Rule '{rule.Id}' covers no file of this repository: {string.Join(", ", rule.In)}.");

            (RuleOverlap? remaining, IReadOnlyList<RuleOverlap> instead) = made.Without([.. own, .. AsSeriousAs(made)]);
            Join(made, instead, isWhole: remaining is null);
            if (remaining is not null)
                rules.Add(remaining.With(remaining.Rule with { Id = FreeId(remaining.Rule.Id) }));
        }

        // A rule that came later can check all that an older one does. One that checks only a part of it changes nothing there:
        // what a person accepted stays as it is, and the checker reports a place once.
        foreach (string id in rules.ConvertAll(rule => rule.Rule.Id))
        {
            RuleOverlap rule = Called(id)!;
            (RuleOverlap? remaining, IReadOnlyList<RuleOverlap> instead) = rule.Without([.. own, .. AsSeriousAs(rule)]);
            if (remaining is not null)
                continue;

            _ = rules.Remove(rule);
            Join(rule, instead, isWhole: true);
        }

        foreach (CoveredStatement covered in answer.Covered)
        {
            if (Called(covered.Id) is { } there)
                Replace(there, there.Rule with { From = Joined(there.Rule.From, covered.From) });
            else if (Array.Exists(own, rule => IsCalled(rule, covered.Id)))
                judgment.AddRange(covered.From.Select(origin => LeftTo(origin, covered.Id)));
            else
                return (null, $"The answer says that rule '{covered.Id}' covers a sentence, and there is no such rule.");
        }

        SortedDictionary<string, string> sources = new(StringComparer.Ordinal);
        foreach ((string file, string fingerprint) in saved.Sources)
            sources[file] = fingerprint;
        foreach (GuidanceText file in asked)
            sources[file.Path] = GeneratedRuleFile.Fingerprint(file.Text);
        return (new GeneratedReviewRules(sources, [.. rules.Select(rule => rule.Rule)], [.. judgment.DistinctBy(one => (one.File, one.Quote))]), null);

        IEnumerable<RuleOverlap> AsSeriousAs(RuleOverlap rule) => rules.Where(other => other != rule && ReviewRuleFileParser.Rank(other.Rule) <= ReviewRuleFileParser.Rank(rule.Rule));

        // A rule that stands in for another one also stands for its sentences, so it stays when its own sentence goes.
        void Join(RuleOverlap same, IReadOnlyList<RuleOverlap> instead, bool isWhole)
        {
            foreach (RuleOverlap one in instead)
            {
                if (one.IsWritten)
                {
                    judgment.AddRange(same.Rule.From.Select(origin => LeftTo(origin, one.Rule.Id)));
                    continue;
                }

                // What one source accepts is not forbidden by another that says the same.
                IReadOnlyList<ReviewRuleExemption> accepted = isWhole
                    ? [.. one.Rule.Except.UnionBy(same.Rule.Except, exemption => exemption.Name, StringComparer.Ordinal)]
                    : one.Rule.Except;
                Replace(one, one.Rule with { From = Joined(one.Rule.From, same.Rule.From), Except = accepted });
            }
        }

        RuleOverlap? Called(string id) => rules.Find(rule => IsCalled(rule, id));

        void Replace(RuleOverlap old, ReviewRule rule) => rules[rules.IndexOf(old)] = old.With(rule);

        string FreeId(string id)
        {
            string free = id;
            for (int number = 2; Called(free) is not null; number++)
                free = string.Create(CultureInfo.InvariantCulture, $"{id}-{number}");
            return free;
        }
    }

    private static bool IsCalled(RuleOverlap rule, string id) => string.Equals(rule.Rule.Id, id, StringComparison.OrdinalIgnoreCase);

    private static RuleOrigin[] Joined(IReadOnlyList<RuleOrigin> some, IReadOnlyList<RuleOrigin> more) => [.. some.Union(more)];

    private static ReviewJudgment LeftTo(RuleOrigin origin, string id) => new(origin.Quote, $"already checked by the written rule '{id}'") { File = origin.File };
}
