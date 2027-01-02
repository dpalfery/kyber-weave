using KyberWeave.Application.Review.Rules;
using KyberWeave.Domain.Review.Rules;
using Xunit;

namespace KyberWeave.Application.Tests.Review.Rules;

/// <summary>A rule file is used whole or refused whole, and a refusal names the rule.</summary>
public sealed class ReviewRuleFileParserTests
{
    [Fact]
    public void AFileWithCommentsAndATrailingCommaIsRead()
    {
        ReviewRuleFile file = ReviewRuleFileParser.Parse(
            """
            {
              // The one rule we have.
              "rules": [
                { "id": "only-interfaces", "why": "Contracts", "in": ["src/Contracts/**"], "typesAllowed": ["interface"], },
              ],
            }
            """);

        Assert.Null(file.Problem);
        ReviewRule rule = Assert.Single(file.Rules);
        Assert.Equal("only-interfaces", rule.Id);
        Assert.Equal("major", rule.Severity);
    }

    [Theory]
    [InlineData("""{ "rules": [{ "id": "a", "why": "w", "in": ["**"], "typesAlowed": ["interface"] }] }""", "typesAlowed")]
    [InlineData("""{ "rules": [{ "id": "a", "why": "w", "typesAllowed": ["interface"] }] }""", "'in'")]
    [InlineData("""{ "rules": [{ "id": "a", "why": "w", "in": [], "typesAllowed": ["interface"] }] }""", "'a'")]
    [InlineData("""{ "rules": [{ "id": "a", "why": " ", "in": ["**"], "typesAllowed": ["interface"] }] }""", "why")]
    [InlineData("""{ "rules": [{ "id": "a", "why": "w", "in": ["**"] }] }""", "forbids nothing")]
    [InlineData("""{ "rules": [{ "id": "a", "why": "w", "in": ["**"], "usesForbidden": [] }] }""", "forbids nothing")]
    [InlineData("""{ "rules": [{ "id": "a", "why": "w", "in": ["**"], "typesAllowed": ["interfaces"] }] }""", "interfaces")]
    [InlineData("""{ "rules": [{ "id": "a", "why": "w", "in": ["**"], "severity": "high", "typesAllowed": ["interface"] }] }""", "high")]
    [InlineData("""{ "rules": [{ "id": "a", "why": "w", "in": ["**"], "typesAllowed": ["interface"], "except": [{ "name": "X", "why": "" }] }] }""", "no reason")]
    [InlineData("""{ "rules": [{ "id": "a", "why": "w", "in": ["**"], "typeNamesForbidden": "(" }] }""", "'('")]
    [InlineData("""{ "rules": [{ "id": "a", "why": "w", "in": ["**"], "typeNamesForbidden": "(?=x)y" }] }""", "(?=x)y")]
    [InlineData("""{ "rules": [{ "id": "a", "why": "w", "in": null, "typesAllowed": ["interface"] }] }""", "'in'")]
    [InlineData("""{ "rules": [{ "id": "a", "why": "w", "in": ["**"], "typesAllowed": ["enum"] }, { "id": "A", "why": "w", "in": ["**"], "typesAllowed": ["enum"] }] }""", "'A'")]
    [InlineData("""{ "rulez": [] }""", "rulez")]
    [InlineData("null", "empty")]
    [InlineData("{", "JSON")]
    public void AFileWithARuleThatCannotBeUsedIsRefusedWithTheReason(string json, string named)
    {
        ReviewRuleFile file = ReviewRuleFileParser.Parse(json);

        Assert.Empty(file.Rules);
        Assert.NotNull(file.Problem);
        Assert.Contains(named, file.Problem, StringComparison.Ordinal);
    }
}
