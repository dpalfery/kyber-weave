using System.Text.Json;
using KyberWeave.Contracts.Paths;
using KyberWeave.Contracts.Repositories;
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
    public static bool PassClaimTrusted(IRepositoryFileStore store, string reportPath)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (string.IsNullOrWhiteSpace(reportPath))
            return true;

        return ReadMarker(store, reportPath) == MarkerState.Absent;
    }

    /// <summary>Strips untrusted gate rows from a <c>--gates</c> report before verdict rules read them.</summary>
    public static GateReport? ApplyForVerdict(
        IWritableFileSystem files,
        IPathResolver paths,
        IProcessEnvironment environment,
        string gatesPath,
        GateReport? gates)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(environment);
        if (gates is null || string.IsNullOrWhiteSpace(gatesPath))
            return gates;

        try
        {
            string full = paths.GetFullPath(gatesPath, environment.CurrentDirectory);
            if (ReadMarker(files, full) == MarkerState.Absent)
                return gates;

            if (ReadMarker(files, full) == MarkerState.Unreadable)
            {
                return gates with
                {
                    Gates = [.. gates.Gates.Where(gate => !gate.Passed)],
                };
            }

            IReadOnlyList<string> pending = PendingInvalidatedGateIds(files, paths, environment, gatesPath);
            return pending.Count == 0 ? gates : ReviewGateReporting.WithoutGateIds(gates, pending);
        }
        catch (Exception ex) when (FileFailure.Is(ex) || ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return gates with { Gates = [.. gates.Gates.Where(gate => !gate.Passed)] };
        }
    }

    /// <summary>Gate ids the sidecar still treats as untrusted until a verified report rewrite clears them.</summary>
    public static IReadOnlyList<string> PendingInvalidatedGateIds(IRepositoryFileStore store, string reportPath)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (string.IsNullOrWhiteSpace(reportPath))
            return [];

        return ReadMarker(store, reportPath) is MarkerState.Refused refused ? refused.InvalidatedGateIds : [];
    }

    /// <summary>Pending invalidated ids for a report path resolved through the writer's file system.</summary>
    public static IReadOnlyList<string> PendingInvalidatedGateIds(
        IWritableFileSystem files,
        IPathResolver paths,
        IProcessEnvironment environment,
        string reportPath)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(environment);
        if (string.IsNullOrWhiteSpace(reportPath))
            return [];

        try
        {
            string full = paths.GetFullPath(reportPath, environment.CurrentDirectory);
            return ReadMarker(files, full) is MarkerState.Refused refused ? refused.InvalidatedGateIds : [];
        }
        catch (Exception ex) when (FileFailure.Is(ex) || ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return [];
        }
    }

    /// <summary>Marks a report path as refused for explicit scope before replacing its file.</summary>
    public static bool TryRecordExplicitScopeRefusal(
        IWritableFileSystem files,
        IPathResolver paths,
        IProcessEnvironment environment,
        string reportPath,
        IReadOnlyList<string> invalidatedGateIds)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(invalidatedGateIds);

        if (string.IsNullOrWhiteSpace(reportPath))
            return false;

        try
        {
            string full = paths.GetFullPath(reportPath, environment.CurrentDirectory);
            string sidecar = SidecarPath(full);
            IReadOnlyList<string> merged = MergeInvalidatedGateIds(ReadMarker(files, full), invalidatedGateIds);
            TrustState state = new(TrustState.CurrentSchema, true, merged);
            string? directory = Path.GetDirectoryName(sidecar);
            if (!string.IsNullOrEmpty(directory))
                files.CreateDirectory(directory);

            files.WriteAllText(sidecar, JsonSerializer.Serialize(state, JsonOptions));
            return true;
        }
        catch (Exception ex) when (FileFailure.Is(ex) || ex is JsonException or ArgumentException or NotSupportedException
                                       or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>
    ///     Clears the refusal marker only after an explicit successful report write left no stale passes for every
    ///     pending invalidated gate id.
    /// </summary>
    public static void TryClearAfterVerifiedWrite(
        IWritableFileSystem files,
        IPathResolver paths,
        IProcessEnvironment environment,
        string reportPath,
        bool reportWriteSucceeded)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(environment);
        if (!reportWriteSucceeded || string.IsNullOrWhiteSpace(reportPath))
            return;

        try
        {
            string full = paths.GetFullPath(reportPath, environment.CurrentDirectory);
            if (ReadMarker(files, full) is not MarkerState.Refused refused)
                return;

            if (!TryReadGateReport(files, paths, environment, reportPath, out GateReport report))
                return;

            bool stale = report.Gates.Any(
                gate => gate.Passed && refused.InvalidatedGateIds.Contains(gate.Id, StringComparer.Ordinal));
            if (stale)
                return;

            string sidecar = SidecarPath(full);
            if (files.FileExists(sidecar))
                files.DeleteFile(sidecar);
        }
        // slopwatch-ignore: SW003 the marker stays when it cannot be removed, and every reader then distrusts the report
        catch (Exception ex) when (FileFailure.Is(ex))
        {
            // Best-effort; an uncleared marker keeps consumers fail-closed.
        }
    }

    internal static string SidecarPath(string resolvedReportPath) => resolvedReportPath + SidecarSuffix;

    private static MarkerState ReadMarker(IRepositoryFileStore store, string reportPath) => ReadMarkerCore(
        sidecarExists: () => store.FileExists(SidecarPath(reportPath)),
        readSidecar: () => store.ReadAllTextBounded(SidecarPath(reportPath)));

    private static MarkerState ReadMarker(IWritableFileSystem files, string resolvedReportPath) => ReadMarkerCore(
        sidecarExists: () => files.FileExists(SidecarPath(resolvedReportPath)),
        readSidecar: () => files.ReadAllText(SidecarPath(resolvedReportPath)));

    private static MarkerState ReadMarkerCore(Func<bool> sidecarExists, Func<string> readSidecar)
    {
        if (!sidecarExists())
            return MarkerState.Absent;

        try
        {
            TrustState? state = JsonSerializer.Deserialize<TrustState>(readSidecar(), JsonOptions);
            if (state is null || state.Schema != TrustState.CurrentSchema)
                return MarkerState.Unreadable;

            return state.ExplicitScopeRefusal
                ? new MarkerState.Refused(state.InvalidatedGateIds)
                : MarkerState.Absent;
        }
        catch (Exception ex) when (FileFailure.Is(ex) || ex is JsonException)
        {
            return MarkerState.Unreadable;
        }
    }

    private static IReadOnlyList<string> MergeInvalidatedGateIds(MarkerState existing, IReadOnlyList<string> added)
    {
        if (existing is not MarkerState.Refused refused)
            return [.. added];

        return [.. refused.InvalidatedGateIds.Concat(added).Distinct(StringComparer.Ordinal)];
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

        internal sealed record Refused(IReadOnlyList<string> InvalidatedGateIds) : MarkerState;

        internal sealed record UnreadableState : MarkerState;

        internal static readonly MarkerState Absent = new AbsentState();

        internal static readonly MarkerState Unreadable = new UnreadableState();
    }

    private sealed record TrustState(int Schema, bool ExplicitScopeRefusal, IReadOnlyList<string> InvalidatedGateIds)
    {
        public const int CurrentSchema = 1;
    }
}
