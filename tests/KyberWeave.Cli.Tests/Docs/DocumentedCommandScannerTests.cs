using KyberWeave.Tests.Docs;
using Xunit;

namespace KyberWeave.Cli.Tests.Docs;

/// <summary>Which text in a document counts as a command line.</summary>
public sealed class DocumentedCommandScannerTests
{
    [Theory]
    [InlineData("Run `tool docs check .` now.", "docs check .")]
    [InlineData("```bash\n$ tool docs check\n```", "docs check")]
    [InlineData("```yaml\n- run: tool docs check\n```", "docs check")]
    [InlineData("```bash\nHOME=/x tool docs check > out.txt\n```", "docs check")]
    [InlineData("```bash\ncat x | tool docs check | head\n```", "docs check")]
    [InlineData("```bash\ntool docs \\\n  check --all\n```", "docs check --all")]
    [InlineData("A span that `tool docs\ncheck` wraps.", "docs check")]
    [InlineData("```bash\ntool docs check # why\n```", "docs check")]
    [InlineData("`tool docs check --on|--off`", "docs check --on|--off")]
    public void ACommandInCodeIsFound(string markdown, string expected)
    {
        DocumentedCommand command = Assert.Single(DocumentedCommandScanner.Scan(markdown, "tool"));

        Assert.Equal(expected, string.Join(' ', command.Words));
    }

    [Theory]
    [InlineData("The tool docs check is prose.")]
    [InlineData("`warning: the hook is missing its tool block`")]
    [InlineData("`tool`")]
    [InlineData("```sh\n# >>> tool block >>>\n```")]
    [InlineData("`tool-other docs check`")]
    [InlineData("An open ` tick\n\ntool docs check ` in another paragraph")]
    public void ANameThatIsNotACommandLineIsIgnored(string markdown)
    {
        Assert.Empty(DocumentedCommandScanner.Scan(markdown, "tool"));
    }

    [Fact]
    public void TheLineIsTheOneTheCodeStartsOn()
    {
        IReadOnlyList<DocumentedCommand> commands = DocumentedCommandScanner.Scan(
            "intro\n\n```bash\ntool a\n```\n\nthen `tool b`\n", "tool");

        Assert.Equal([4, 7], commands.Select(command => command.Line));
    }

    [Fact]
    public void AnUnclosedFenceStillYieldsItsCommands()
    {
        Assert.Single(DocumentedCommandScanner.Scan("```bash\ntool a\n", "tool"));
    }
}
