using System.Text.RegularExpressions;
using System.Xml.Linq;
using KyberWeave.Tests;
using KyberWeave.Tests.Corpus;
using KyberWeave.Tests.Docs;
using Spectre.Console.Cli;
using Xunit;

namespace KyberWeave.Cli.Tests.Docs;

/// <summary>
/// Every <c>kyber-weave</c> command and option the current documents show must exist. The command line refuses an
/// unknown one, so a document that names it gives a step that fails.
/// </summary>
public sealed partial class DocumentedCommandsExistTests
{
    private const string Program = @"kyber-weave|dotnet run --project src/KyberWeave\.Cli(?:\s+(?!--\s)\S+)*\s+--";

    private static readonly ICorpusSource Corpus = CheckoutCorpusSource.Checkout;

    private static readonly CommandNode Root = ReadCommandTree();

    [Fact]
    public void EveryDocumentedCommandAndOptionExists()
    {
        int checkedCommands = 0;
        List<string> failures = [];
        foreach (string path in DocumentedCommandScanner.CurrentDocuments(Corpus))
        {
            foreach (DocumentedCommand command in DocumentedCommandScanner.Scan(Corpus.ReadText(path), Program))
            {
                checkedCommands++;
                failures.AddRange(Problems(command.Words).Select(problem => $"{path}:{command.Line} {problem} in `{command.Text}`"));
            }
        }

        Assert.True(checkedCommands > 300, $"only {checkedCommands} command lines were found, so the scan is not reading the documents");
        Assert.True(failures.Count == 0, "these documented commands do not exist:\n" + string.Join('\n', failures));
    }

    [Theory]
    [InlineData("docs validate . --merge-ready", null)]
    [InlineData("squad run claude -- --verbose", null)]
    [InlineData("update <version> --finish-update", null)]
    [InlineData("docs validate [--merge-ready]", null)]
    [InlineData("docs mcp-wire|mcp-unwire", null)]
    [InlineData("docs …", null)]
    [InlineData("docs cursor-hook", "no command 'docs cursor-hook'")]
    [InlineData("docs mcp-wire|mcp-gone", "no command 'docs mcp-gone'")]
    [InlineData("docs validate --gone", "no option '--gone' on 'docs validate'")]
    [InlineData("docs validate --gone=1", "no option '--gone' on 'docs validate'")]
    public void AnUnknownCommandOrOptionIsReported(string words, string? expected)
    {
        Assert.Equal(expected is null ? [] : [expected], Problems(words.Split(' ')));
    }

    private static IReadOnlyList<string> Problems(IReadOnlyList<string> words)
    {
        CommandNode node = Root;
        int index = 0;
        for (; index < words.Count && node.Children.Count > 0; index++)
        {
            string[] names = words[index].Trim('"', '\'', '.', ',', ':').Split('|');
            if (!names.All(name => CommandWordPattern().IsMatch(name)))
                break;

            if (names.FirstOrDefault(name => !node.Children.ContainsKey(name)) is { } unknown)
                return [$"no command '{$"{node.Path} {unknown}".Trim()}'"];

            node = node.Children[names[0]];
        }

        return
        [
            .. words.Skip(index)
                .TakeWhile(word => word != "--")
                .SelectMany(word => OptionPattern().Matches(word).Select(match => match.Value))
                .Where(option => !node.Options.Contains(option))
                .Select(option => $"no option '{option}' on '{node.Path}'")
        ];
    }

    private static CommandNode ReadCommandTree()
    {
        CapturedConsoleExecution<int> model = ProcessConsoleCapture.Run(
            () => CliApplication.Create().Run(["cli", "xmldoc"]), width: 100_000);
        Assert.Equal(0, model.Result);
        return Read(XDocument.Parse(model.Output).Root!, string.Empty);
    }

    private static CommandNode Read(XElement element, string path) => new(
        path,
        element.Elements("Command").ToDictionary(
            child => (string)child.Attribute("Name")!,
            child => Read(child, $"{path} {(string)child.Attribute("Name")!}".Trim()),
            StringComparer.Ordinal),
        OptionsOf((string?)element.Attribute("Settings")));

    /// <summary>The option names of a settings type, read from the type because the command model leaves hidden options out.</summary>
    private static HashSet<string> OptionsOf(string? settingsType)
    {
        HashSet<string> options = new(["--help", "-h", "--version", "-v"], StringComparer.Ordinal);
        Type? settings = settingsType is null ? null : typeof(CliApplication).Assembly.GetType(settingsType);
        foreach (CommandOptionAttribute option in settings?.GetProperties()
                     .SelectMany(property => property.GetCustomAttributes(typeof(CommandOptionAttribute), inherit: true))
                     .Cast<CommandOptionAttribute>() ?? [])
        {
            options.UnionWith(option.LongNames.Select(name => $"--{name}"));
            options.UnionWith(option.ShortNames.Select(name => $"-{name}"));
        }

        return options;
    }

    private sealed record CommandNode(
        string Path,
        IReadOnlyDictionary<string, CommandNode> Children,
        IReadOnlySet<string> Options);

    [GeneratedRegex("^[a-z][a-z0-9-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex CommandWordPattern();

    [GeneratedRegex(@"(?<![\w<=/.-])--?[A-Za-z][A-Za-z-]*", RegexOptions.CultureInvariant)]
    private static partial Regex OptionPattern();
}
