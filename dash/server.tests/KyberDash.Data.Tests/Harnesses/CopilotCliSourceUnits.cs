using System.Text;
using KyberDash.Data.Collector;
using KyberDash.Data.Collector.Sources;

namespace KyberDash.Data.Tests.Harnesses;

/// <summary>Builds the Copilot CLI transcripts the mapper tests read.</summary>
internal static class CopilotCliSourceUnits
{
    /// <summary>Write time of every transcript.</summary>
    internal static readonly DateTimeOffset BaselineUtc = new(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Builds the transcript of a session at its default location.</summary>
    internal static NativeSourceUnit MakeUnit(string sessionId, string rawText) =>
        MakeNativeUnit(
            Path.Combine(
                Path.GetPathRoot(Environment.CurrentDirectory) ?? "/",
                "fake-home",
                ".copilot",
                "session-state",
                sessionId,
                "events.jsonl"),
            rawText);

    /// <summary>Builds the transcript at a path, labelled with its directory name.</summary>
    internal static NativeSourceUnit MakeNativeUnit(string path, string rawText)
    {
        SourceUnit sourceUnit = new(
            HarnessId: "copilot-cli",
            SourceKey: Path.GetFullPath(path),
            ProviderId: "copilot",
            ParserId: "copilot-cli-reader",
            ParserContractVersion: "1",
            Format: "copilot-cli-jsonl",
            SourceRootLabel: Path.GetFileName(Path.GetDirectoryName(path) ?? string.Empty),
            RevisionToken: "1-1",
            LastWriteUtc: BaselineUtc,
            SizeBytes: Encoding.UTF8.GetByteCount(rawText));

        return new NativeSourceUnit(
            Unit: sourceUnit,
            RawText: rawText,
            SizeBytes: Encoding.UTF8.GetByteCount(rawText),
            LastWriteUtc: BaselineUtc);
    }
}
