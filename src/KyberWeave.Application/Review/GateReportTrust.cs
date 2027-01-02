using System.Text.Json;
using KyberWeave.Contracts.Paths;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Docs.Closeout;
using KyberWeave.Core.FileSystem;
using KyberWeave.Core.Review;

namespace KyberWeave.Application.Review;

/// <summary>
///     Sidecar state beside a gate report: records an explicit-scope refusal before the report file is trusted again.
///     Consumers read this when corroborating a <c>TASK_GATE: PASS</c> claim, delivery evidence, or <c>review verdict --gates</c>.
/// </summary>
internal static class GateReportTrust
{
    /// <summary>File name suffix for the trust sidecar next to a report path.</summary>
    public const string SidecarSuffix = ".trust.json";

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>Whether a <c>PASS</c> claim may be corroborated from the report at <paramref name="reportPath"/>.</summary>
    /// <param name="store">Reads the sidecar.</param>
    /// <param name="paths">Finds the report a linked path leads to.</param>
    /// <param name="reportPath">The fully qualified path of the report.</param>
    public static bool PassClaimTrusted(IRepositoryFileStore store, IPathResolver paths, string reportPath)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(paths);
        if (string.IsNullOrWhiteSpace(reportPath))
            return true;

        try
        {
            return ReadMarker(store, SidecarPath(paths.Canonicalize(reportPath)), out _) == MarkerState.Absent;
        }
        catch (Exception ex) when (IsPathFailure(ex))
        {
            return false;
        }
    }

    /// <summary>Strips untrusted passes from a <c>--gates</c> report before verdict rules read them. A failure stays, because it blocks.</summary>
    public static GateReport? ApplyForVerdict(
        IWritableFileSystem files,
        IPathResolver paths,
        IProcessEnvironment environment,
        string gatesPath,
        GateReport? gates)
    {
        if (gates is null || Pending(files, paths, environment, gatesPath) is not { } invalidated)
            return gates;

        return gates with { Gates = [.. gates.Gates.Where(gate => !gate.Passed || !invalidated.Covers(gate.Id))] };
    }

    /// <summary>
    ///     An earlier cycle's report as a later cycle may use it. A result that a refusal covers counts as not passed, so its
    ///     gate runs again. Left out, it would look as if the gate never ran, and a gate that never ran can be skipped.
    /// </summary>
    public static GateReport? ApplyForLaterCycle(
        IWritableFileSystem files,
        IPathResolver paths,
        IProcessEnvironment environment,
        string gatesPath,
        GateReport? gates)
    {
        if (gates is null || Pending(files, paths, environment, gatesPath) is not { } invalidated)
            return gates;

        return gates with
        {
            Gates =
            [
                .. gates.Gates.Select(gate => invalidated.Covers(gate.Id) && (gate.Passed || gate.NotApplicable)
                    ? gate with { ExitCode = 1, NotApplicableReason = null, Summary = "A later run of this gate was refused, so its earlier result does not count." }
                    : gate)
            ]
        };
    }

    /// <summary>
    ///     The results the sidecar still treats as untrusted until a verified report rewrite clears them, or null without
    ///     a sidecar. One that cannot be read says nothing about which results it meant, so it covers every one.
    /// </summary>
    public static InvalidatedGates? Pending(
        IWritableFileSystem files,
        IPathResolver paths,
        IProcessEnvironment environment,
        string reportPath)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(environment);
        if (string.IsNullOrWhiteSpace(reportPath))
            return null;

        try
        {
            return PendingOf(ReadMarker(files, Locate(paths, environment, reportPath), out _));
        }
        catch (Exception ex) when (IsPathFailure(ex))
        {
            return InvalidatedGates.All;
        }
    }

    /// <summary>Marks a report path as refused for explicit scope before replacing its file.</summary>
    public static bool TryRecordExplicitScopeRefusal(
        IWritableFileSystem files,
        IPathResolver paths,
        IProcessEnvironment environment,
        string reportPath,
        InvalidatedGates invalidated)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(invalidated);

        if (string.IsNullOrWhiteSpace(reportPath))
            return false;

        try
        {
            string sidecar = Locate(paths, environment, reportPath);
            InvalidatedGates merged = PendingOf(ReadMarker(files, sidecar, out _))?.With(invalidated) ?? invalidated;
            string? directory = Path.GetDirectoryName(sidecar);
            if (!string.IsNullOrEmpty(directory))
                files.CreateDirectory(directory);

            files.WriteAllText(sidecar, JsonSerializer.Serialize(new TrustState(TrustState.CurrentSchema, true, merged.Ids ?? []), JsonOptions));
            return true;
        }
        catch (Exception ex) when (IsPathFailure(ex) || ex is JsonException)
        {
            return false;
        }
    }

    /// <summary>
    ///     Clears the refusal marker after a successful report write, unless the report still shows a pass the marker
    ///     covers and this run did not produce.
    /// </summary>
    /// <param name="files">Reads the report and removes the sidecar.</param>
    /// <param name="paths">Finds the report a linked path leads to.</param>
    /// <param name="environment">Names the working directory a relative path resolves against.</param>
    /// <param name="reportPath">The report.</param>
    /// <param name="reportWriteSucceeded">Whether the report was written.</param>
    /// <param name="fresh">The results this run produced.</param>
    public static void TryClearAfterVerifiedWrite(
        IWritableFileSystem files,
        IPathResolver paths,
        IProcessEnvironment environment,
        string reportPath,
        bool reportWriteSucceeded,
        IReadOnlyList<GateResult> fresh)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(fresh);
        if (!reportWriteSucceeded || string.IsNullOrWhiteSpace(reportPath))
            return;

        try
        {
            string sidecar = Locate(paths, environment, reportPath);
            if (ReadMarker(files, sidecar, out string? judged) is not MarkerState.Refused refused
                || !TryReadGateReport(files, paths, environment, reportPath, out GateReport report))
            {
                return;
            }

            if (report.Gates.Any(gate => gate.Passed && refused.Gates.Covers(gate.Id) && !fresh.Contains(gate)))
                return;

            // Another run may have refused more gates since the marker was read, and its refusal must stand.
            _ = ReadMarker(files, sidecar, out string? current);
            if (string.Equals(current, judged, StringComparison.Ordinal))
                files.DeleteFile(sidecar);
        }
        // slopwatch-ignore: SW003 the marker stays when it cannot be removed, and every reader then distrusts the report
        catch (Exception ex) when (IsPathFailure(ex))
        {
            // Best-effort; an uncleared marker keeps consumers fail-closed.
        }
    }

    internal static string SidecarPath(string resolvedReportPath) => resolvedReportPath + SidecarSuffix;

    /// <summary>
    ///     The one sidecar of a report, however the report's path is spelled and whichever symbolic links it goes through.
    ///     A hard link is a file of its own here.
    /// </summary>
    private static string Locate(IPathResolver paths, IProcessEnvironment environment, string reportPath) =>
        SidecarPath(paths.Canonicalize(paths.GetFullPath(reportPath, environment.CurrentDirectory)));

    private static bool IsPathFailure(Exception ex) =>
        FileFailure.Is(ex) || ex is ArgumentException or NotSupportedException or PathTooLongException;

    private static InvalidatedGates? PendingOf(MarkerState marker) => marker switch
    {
        MarkerState.Refused refused => refused.Gates,
        MarkerState.AbsentState => null,
        _ => InvalidatedGates.All
    };

    private static MarkerState ReadMarker(IWritableFileSystem files, string sidecar, out string? text)
    {
        text = null;
        if (!files.FileExists(sidecar))
        {
            // A folder, or a link that leads nowhere, is no marker that can be read, but it is not a missing one either.
            return files.PathExists(sidecar) || files.GetLinkTarget(sidecar) is not null ? MarkerState.Unreadable : MarkerState.Absent;
        }

        try
        {
            using Stream stream = files.OpenRead(sidecar);
            text = BoundedFileReader.ReadAllText(stream, BoundedFile.MaxBytes);
            TrustState? state = JsonSerializer.Deserialize<TrustState>(text, JsonOptions);
            if (state is not { Schema: TrustState.CurrentSchema, ExplicitScopeRefusal: true, InvalidatedGateIds: { } ids }
                || ids.Any(string.IsNullOrWhiteSpace))
            {
                return MarkerState.Unreadable;
            }

            return new MarkerState.Refused(ids.Count == 0 ? InvalidatedGates.All : InvalidatedGates.Of(ids));
        }
        catch (Exception ex) when (FileFailure.Is(ex) || ex is JsonException or InvalidDataException)
        {
            return MarkerState.Unreadable;
        }
    }

    private static bool TryReadGateReport(
        IWritableFileSystem files,
        IPathResolver paths,
        IProcessEnvironment environment,
        string path,
        out GateReport report)
    {
        report = new GateReport(GateReport.CurrentSchema, []);
        try
        {
            string full = paths.GetFullPath(path, environment.CurrentDirectory);
            if (!files.FileExists(full))
                return false;

            report = ReviewJson.ReadGates(files.ReadAllText(full));
            return true;
        }
        catch (Exception ex) when (FileFailure.Is(ex) || ex is JsonException or InvalidOperationException
                                       or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private abstract record MarkerState
    {
        internal sealed record AbsentState : MarkerState;

        internal sealed record Refused(InvalidatedGates Gates) : MarkerState;

        internal sealed record UnreadableState : MarkerState;

        internal static readonly MarkerState Absent = new AbsentState();

        internal static readonly MarkerState Unreadable = new UnreadableState();
    }

    /// <summary>The sidecar's document. An empty list of ids stands for every gate.</summary>
    private sealed record TrustState(int Schema, bool ExplicitScopeRefusal, IReadOnlyList<string>? InvalidatedGateIds)
    {
        public const int CurrentSchema = 1;
    }
}
