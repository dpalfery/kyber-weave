using System.Text;
using KyberDash.Data.Collector;
using KyberDash.Data.Collector.Sources;

namespace KyberDash.Data.Tests.Harnesses;

/// <summary>Builds the Codex rollout files the mapper tests read.</summary>
internal static class CodexSourceUnits
{
    /// <summary>Write and import time of every rollout file.</summary>
    internal static readonly DateTimeOffset ImportedAtUtc = new(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Builds a rollout file in the Codex sessions folder.</summary>
    internal static NativeSourceUnit CreateUnit(string fileName, string rawText)
    {
        string sourceKey = Path.Combine(Path.GetPathRoot(Environment.CurrentDirectory) ?? "/", "codex-sessions", fileName);
        SourceUnit unit = new(
            HarnessId: "codex-cli",
            SourceKey: sourceKey,
            ProviderId: "codex",
            ParserId: "codex-transcript-reader",
            ParserContractVersion: "1",
            Format: "codex-jsonl",
            SourceRootLabel: "~/.codex/sessions",
            RevisionToken: "rev-1",
            LastWriteUtc: ImportedAtUtc,
            SizeBytes: Encoding.UTF8.GetByteCount(rawText),
            Kind: SourceKind.File);

        return new NativeSourceUnit(
            Unit: unit,
            RawText: rawText,
            SizeBytes: Encoding.UTF8.GetByteCount(rawText),
            LastWriteUtc: ImportedAtUtc);
    }
}
