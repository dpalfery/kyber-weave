using System.Text.RegularExpressions;
using KyberWeave.Core.Configuration;
using KyberWeave.Tests.Corpus;
using KyberWeave.Tests.Docs;
using Xunit;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace KyberWeave.Tests;

/// <summary>
/// Every configuration key a documented <c>kyber-weave.yml</c> example shows must exist. The product loads a file with
/// an unknown key and ignores the key, so a wrong example looks like it works and does nothing.
/// </summary>
public sealed partial class DocumentedConfigurationKeysExistTests
{
    /// <summary>Every section the product reads, taken from the type it loads the file into, so a new one is checked too.</summary>
    private static readonly HashSet<string> Sections = new(
        typeof(KyberWeaveYamlDocument).GetProperties().Select(property => HyphenatedNamingConvention.Instance.Apply(property.Name)),
        StringComparer.Ordinal);

    [Fact]
    public void EveryDocumentedConfigurationKeyExists()
    {
        ICorpusSource corpus = CheckoutCorpusSource.Checkout;
        int checkedExamples = 0;
        List<string> failures = [];
        foreach (string path in DocumentedCommandScanner.CurrentDocuments(corpus))
        {
            foreach (Match fence in YamlFencePattern().Matches(corpus.ReadText(path).ReplaceLineEndings("\n")))
            {
                string yaml = Dedent(fence.Groups["yaml"].Value, fence.Groups["indent"].Value);
                if (!NamesASection(yaml))
                    continue;

                checkedExamples++;
                if (UnknownKey(yaml) is { } problem)
                    failures.Add($"{path} example starting '{yaml.Split('\n')[0]}': {problem}");
            }
        }

        Assert.True(checkedExamples > 10, $"only {checkedExamples} configuration examples were found");
        Assert.True(failures.Count == 0, "these documented configuration keys do not exist:\n" + string.Join('\n', failures));
    }

    [Theory]
    [InlineData("docs-analysis:\n  search:\n    max-candidates: 5", false)]
    [InlineData("docs-analysis:\n  search:\n    max-gone: 5", true)]
    public void AnUnknownConfigurationKeyIsReported(string yaml, bool reported)
    {
        Assert.Equal(reported, UnknownKey(yaml) is not null);
    }

    [Theory]
    [InlineData("run:\n  base-brunch: main")]
    [InlineData("stop-on-tool-failure: true")]
    [InlineData("# a comment\ndocs-analysis:\n  search: {}")]
    public void AnExampleOfAnySectionIsChecked(string yaml)
    {
        Assert.True(NamesASection(yaml));
    }

    private static bool NamesASection(string yaml) =>
        TopLevelKeyPattern().Matches(yaml).Any(key => Sections.Contains(key.Groups["key"].Value));

    private static string? UnknownKey(string yaml)
    {
        try
        {
            _ = new DeserializerBuilder()
                .WithNamingConvention(HyphenatedNamingConvention.Instance)
                .Build()
                .Deserialize<KyberWeaveYamlDocument?>(yaml);
            return null;
        }
        catch (YamlException exception)
        {
            return exception.InnerException?.Message ?? exception.Message;
        }
    }

    private static string Dedent(string text, string indent) => string.Join(
        '\n',
        text.Split('\n').Select(line => line.StartsWith(indent, StringComparison.Ordinal) ? line[indent.Length..] : line));

    [GeneratedRegex(@"^(?<indent>[ ]*)```ya?ml\n(?<yaml>.*?)^\k<indent>```", RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex YamlFencePattern();

    [GeneratedRegex("^(?<key>[a-z][a-z-]*):", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex TopLevelKeyPattern();
}
