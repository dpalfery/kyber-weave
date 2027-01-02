using System.Text.RegularExpressions;
using KyberWeave.Tests.Corpus;
using KyberWeave.Tests.Docs;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>
/// Every <c>kyberdash</c> command and option, and every environment setting, that the current documents name must
/// exist in the source.
/// </summary>
/// <remarks>
/// <c>kyberdash</c> has no command model to ask, so its commands come from the help and usage texts in its entry
/// point. This lives here and not in the dashboard's own tests because those do not run for a documents-only change.
/// </remarks>
public sealed partial class DocumentedDashCommandsAndSettingsExistTests
{
    private const string EntryPoint = "dash/server/KyberDash.Cli/Program.cs";

    private static readonly ICorpusSource Corpus = CheckoutCorpusSource.Checkout;

    /// <summary>
    /// The programs and install scripts a user can run. The dashboard's own scripts and tests are left out: they set or
    /// clear settings for the program they start, so a name there does not show that anything reads it.
    /// </summary>
    private static readonly string[] ProductRoots = ["src", "dash/server", "dash/tray/src-tauri/src", "products", "scripts", "npm"];

    /// <summary>The prefix of the settings this repository's own tests read.</summary>
    private const string TestSettingPrefix = "KW_";

    private static readonly string[] SourceExtensions = [".cs", ".ts", ".tsx", ".js", ".mjs", ".sh", ".ps1", ".py", ".rs", ".yml", ".yaml"];

    /// <summary>Settings a document may name although the product does not read them, and why.</summary>
    private static readonly Dictionary<string, string> AllowedSettings = new(StringComparer.Ordinal)
    {
        ["KYBERDASH_OPENCODE_CONTEXT"] = "read by the OpenCode capture plugin, which the documents say is not in the current program",
        ["KYBERDASH_FACTORY_CONTEXT"] = "read by the Factory capture plugin, which the documents say is not in the current program",
        ["KYBERDASH_VERSION"] = "named only to say that it is gone",
    };

    /// <summary>Commands a document names only to say that they are gone.</summary>
    private static readonly string[] AllowedCommands = ["kyber cursor-hook"];

    [Fact]
    public void EveryDocumentedDashCommandAndOptionExists()
    {
        DashCommands commands = ReadDashCommands();
        int checkedCommands = 0;
        HashSet<string> allowancesUsed = [];
        List<string> failures = [];
        foreach (string path in DocumentedCommandScanner.CurrentDocuments(Corpus))
        {
            foreach (DocumentedCommand command in DocumentedCommandScanner.Scan(Corpus.ReadText(path), "kyberdash"))
            {
                checkedCommands++;
                foreach (string problem in commands.Problems(command.Words))
                {
                    if (AllowedCommands.FirstOrDefault(allowed => problem == $"no command '{allowed}'") is { } used)
                        allowancesUsed.Add(used);
                    else
                        failures.Add($"{path}:{command.Line} {problem} in `{command.Text}`");
                }
            }
        }

        Assert.True(checkedCommands > 100, $"only {checkedCommands} command lines were found, so the scan is not reading the documents");
        Assert.True(failures.Count == 0, "these documented commands do not exist:\n" + string.Join('\n', failures));
        Assert.Equal(AllowedCommands, allowancesUsed.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("kyber refresh", null)]
    [InlineData("kyber <refresh|build>", null)]
    [InlineData("engine verify --version 1.2.3", null)]
    [InlineData("kyber gone", "no command 'kyber gone'")]
    [InlineData("gone", "no command 'gone'")]
    [InlineData("engine gone", "no command 'engine gone'")]
    [InlineData("report --gone", "no option '--gone'")]
    public void AnUnknownDashCommandOrOptionIsReported(string words, string? expected)
    {
        Assert.Equal(expected is null ? [] : [expected], ReadDashCommands().Problems(words.Split(' ')));
    }

    [Fact]
    public void EveryDocumentedEnvironmentSettingExists()
    {
        HashSet<string> defined =
        [
            .. SettingsIn(ProductRoots),
            .. SettingsIn(["tests"]).Where(name => name.StartsWith(TestSettingPrefix, StringComparison.Ordinal))
        ];
        Dictionary<string, string> documented = new(StringComparer.Ordinal);
        foreach (string path in DocumentedCommandScanner.CurrentDocuments(Corpus))
        {
            string[] lines = Corpus.ReadText(path).ReplaceLineEndings("\n").Split('\n');
            for (int index = 0; index < lines.Length; index++)
            {
                foreach (Match setting in SettingPattern().Matches(lines[index]))
                    documented.TryAdd(setting.Value, $"{path}:{index + 1}");
            }
        }

        Assert.True(documented.Count > 15, $"only {documented.Count} settings were found, so the scan is not reading the documents");
        string[] missing = [.. documented.Keys.Where(name => !defined.Contains(name)).Order(StringComparer.Ordinal)];
        string[] failures = [.. missing.Where(name => !AllowedSettings.ContainsKey(name)).Select(name => $"{documented[name]} {name}")];
        Assert.True(failures.Length == 0, "nothing reads these documented settings:\n" + string.Join('\n', failures));
        string[] stale = [.. AllowedSettings.Keys.Except(missing)];
        Assert.True(stale.Length == 0, "remove these allowances, which no document needs any more: " + string.Join(", ", stale));
    }

    [Theory]
    [InlineData("KYBERDASH_STATE_DIR", true)]
    [InlineData("KYBERDASH_CACHE_DIR", false)]
    [InlineData("KYBERDASH_VERBOSE", false)]
    public void ASettingOnlyATestOrADashboardScriptNamesIsNotRead(string name, bool expected)
    {
        Assert.Equal(expected, SettingsIn(ProductRoots).Contains(name, StringComparer.Ordinal));
    }

    private static IEnumerable<string> SettingsIn(IEnumerable<string> roots) => roots
        .SelectMany(root => Corpus.EnumerateFiles(root))
        .Where(path => SourceExtensions.Contains(Path.GetExtension(path), StringComparer.Ordinal))
        .Where(path => !path.Contains("/vendor/", StringComparison.Ordinal))
        .SelectMany(path => SettingPattern().Matches(Corpus.ReadText(path)).Select(match => match.Value));

    private static DashCommands ReadDashCommands()
    {
        string source = Corpus.ReadText(EntryPoint);
        HashSet<string> top = [.. HelpCommandPattern().Matches(source).Select(match => match.Groups["name"].Value)];
        Dictionary<string, string[]> groups = new(StringComparer.Ordinal)
        {
            ["engine"] = Group(EngineHelpPattern().Match(source)),
            ["kyber"] = Group(KyberUsagePattern().Match(source)),
        };
        Assert.True(top.Count > 5 && groups.Keys.All(top.Contains), $"the command list in {EntryPoint} could not be read");

        HashSet<string> options = [.. Corpus.EnumerateFiles("dash/server", "*.cs")
            .SelectMany(path => OptionLiteralPattern().Matches(Corpus.ReadText(path)).Select(match => match.Groups["option"].Value))];
        return new DashCommands(top, groups, options);
    }

    private static string[] Group(Match match)
    {
        Assert.True(match.Success, $"a subcommand list in {EntryPoint} could not be read");
        return match.Groups["names"].Value.Split('|');
    }

    private sealed record DashCommands(
        IReadOnlySet<string> Top,
        IReadOnlyDictionary<string, string[]> Groups,
        IReadOnlySet<string> Options)
    {
        public IReadOnlyList<string> Problems(IReadOnlyList<string> words)
        {
            string[] names = NamesIn(words[0]);
            if (names.FirstOrDefault(name => !Top.Contains(name)) is { } unknown)
                return [$"no command '{unknown}'"];

            if (names.Length == 1 && words.Count > 1 && Groups.TryGetValue(names[0], out string[]? group)
                && NamesIn(words[1]).FirstOrDefault(name => !group.Contains(name)) is { } missing)
                return [$"no command '{names[0]} {missing}'"];

            return
            [
                .. words.SelectMany(word => OptionPattern().Matches(word).Select(match => match.Value))
                    .Where(option => !Options.Contains(option))
                    .Select(option => $"no option '{option}'")
            ];
        }

        private static string[] NamesIn(string word)
        {
            string[] names = word.Trim('"', '\'', '.', ',', ':', '<', '>').Split('|');
            return word.StartsWith('<') && names.Length == 1 || !names.All(name => CommandWordPattern().IsMatch(name)) ? [] : names;
        }
    }

    [GeneratedRegex("^[a-z][a-z0-9-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex CommandWordPattern();

    [GeneratedRegex(@"(?<![\w<=/.-])--[a-z][a-z-]*", RegexOptions.CultureInvariant)]
    private static partial Regex OptionPattern();

    [GeneratedRegex(@"""(?<option>--[a-z][a-z-]*)""", RegexOptions.CultureInvariant)]
    private static partial Regex OptionLiteralPattern();

    [GeneratedRegex(@"^\s*\+ ""  (?<name>[a-z][a-z0-9-]*) ", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex HelpCommandPattern();

    [GeneratedRegex(@"""  engine (?<names>[a-z|]+) ", RegexOptions.CultureInvariant)]
    private static partial Regex EngineHelpPattern();

    [GeneratedRegex("Usage: kyberdash kyber <(?<names>[a-z|-]+)>", RegexOptions.CultureInvariant)]
    private static partial Regex KyberUsagePattern();

    // A name that ends in an underscore or a star is a family of settings, not one setting.
    [GeneratedRegex(@"(?<![A-Za-z0-9_])(?:KYBER|KYBERDASH|KW|TYPESAFE)_[A-Z0-9_]*[A-Z0-9](?![A-Za-z0-9_*])", RegexOptions.CultureInvariant)]
    private static partial Regex SettingPattern();
}
