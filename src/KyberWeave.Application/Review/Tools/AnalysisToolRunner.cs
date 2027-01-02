using System.ComponentModel;
using System.Globalization;
using KyberWeave.Application.Review.Skeptic;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.FileSystem;
using KyberWeave.Core.Processes;
using KyberWeave.Domain.Processes;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Tools;

/// <summary>Runs an analysis tool in a copy of the code and reads its report.</summary>
/// <param name="disk">Holds the copy and the report.</param>
/// <param name="programs">Starts the tool.</param>
/// <param name="time">Measures how long a finished report has been left alone.</param>
public sealed class AnalysisToolRunner(IWritableFileSystem disk, IProcessRunner programs, TimeProvider time)
{
    private const long MostBytes = 100 * 1024 * 1024;
    private const int MostReports = 10_000;

    private const string TooLarge = "its report is larger than 100 MB";

    private static readonly TimeSpan BetweenLooks = TimeSpan.FromSeconds(1);

    /// <summary>How long a tool may take to end once its report is complete.</summary>
    internal static readonly TimeSpan TimeToEnd = TimeSpan.FromSeconds(10);

    /// <summary>Runs the tool once.</summary>
    /// <param name="tool">The tool.</param>
    /// <param name="copy">The copy of the code. The report goes to a folder beside it.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    internal async Task<ToolRun> RunAsync(ReviewTool tool, string copy, CancellationToken cancellationToken)
    {
        string folder = $"{copy}-report";
        string report = Path.Combine(folder, "report.sarif");
        disk.CreateDirectory(folder);
        string[] command =
        [
            .. tool.Run.Select(part => part
                .Replace(ReviewTool.ReportFile, report, StringComparison.Ordinal)
                .Replace(ReviewTool.ReportFolder, folder, StringComparison.Ordinal))
        ];
        ProcessRunRequest request = new()
        {
            Program = command[0],
            Arguments = command[1..],
            WorkingDirectory = copy,
            AddedEnvironment = RepositoryCopy.Variables,
            Timeout = TimeSpan.FromSeconds(tool.TimeoutSeconds),
            MaxOutputBytes = MostBytes
        };

        // Only one file can show that a tool is done. With a folder, another report may still come.
        bool isOneFile = tool.Run.Any(part => part.Contains(ReviewTool.ReportFile, StringComparison.Ordinal));
        ProcessRunResult? result;
        try
        {
            result = isOneFile
                ? await UntilWrittenAsync(request, report, cancellationToken).ConfigureAwait(false)
                : await programs.RunAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is FileNotFoundException or Win32Exception)
        {
            return new ToolRun(null, $"the program '{command[0]}' was not found");
        }
        catch (OutputLimitExceededException)
        {
            return new ToolRun(null, "it wrote more output than a review reads");
        }

        // A tool can keep its report locked for as long as it stays open, so the last look is after its end.
        if (result is { TimedOut: true } && isOneFile && IsComplete(report))
            result = null;
        if (result is { TimedOut: true })
            return new ToolRun(null, string.Create(CultureInfo.InvariantCulture, $"it was not done after {tool.TimeoutSeconds} seconds"));
        if (result is not null && !tool.ExitCodes.Contains(result.ExitCode))
            return new ToolRun(null, string.Create(CultureInfo.InvariantCulture, $"it ended with exit code {result.ExitCode}{LastLine(result)}"));

        (string[] reports, string? unread) = Read(ReportsIn(folder));
        if (unread is not null)
            return new ToolRun(null, unread);
        if (reports.Length == 0)
            return new ToolRun(null, $"it wrote no report{(result is null ? string.Empty : LastLine(result))}");

        (ToolReading? reading, string? problem) = SarifReader.Read(reports, $"{Path.GetFileName(Path.GetDirectoryName(copy))}/{Path.GetFileName(copy)}");
        return new ToolRun(reading, problem, WasStopped: result is null);
    }

    /// <summary>The reports in a folder. A link is no report, because it can lead to any file.</summary>
    private IEnumerable<string> ReportsIn(string folder) => disk.EnumerateEntries(folder).Where(entry => !entry.IsLink).SelectMany(entry =>
        entry.IsDirectory ? ReportsIn(entry.Path)
        : entry.Path.EndsWith(".sarif", StringComparison.OrdinalIgnoreCase) ? [entry.Path]
        : []);

    /// <summary>Reads the reports, or says why not.</summary>
    private (string[] Reports, string? Problem) Read(IEnumerable<string> reports)
    {
        try
        {
            string[] paths = [.. reports.Take(MostReports + 1).Order(StringComparer.Ordinal)];
            if (paths.Length > MostReports)
                return ([], string.Create(CultureInfo.InvariantCulture, $"it wrote more than {MostReports} reports"));

            List<string> texts = [];
            long left = MostBytes;
            foreach (string path in paths)
            {
                using Stream stream = disk.OpenRead(path);
                if (stream.Length > left)
                    return ([], TooLarge);

                // The tool can still be writing, so the length from before does not limit what is read.
                texts.Add(BoundedFileReader.ReadAllText(stream, left));
                left -= stream.Position;
            }

            return ([.. texts], null);
        }
        catch (InvalidDataException)
        {
            return ([], TooLarge);
        }
        catch (Exception ex) when (FileFailure.Is(ex))
        {
            return ([], $"its report could not be read ({ex.Message})");
        }
    }

    private bool IsComplete(string report) =>
        disk.FileExists(report) && Read([report]) is { Reports: [{ } only] } && SarifReader.IsComplete(only);

    /// <summary>Waits for the tool to end, but stops one that only stays open after its report is complete.</summary>
    /// <returns>How it ended, or null when it was stopped.</returns>
    private async Task<ProcessRunResult?> UntilWrittenAsync(ProcessRunRequest request, string report, CancellationToken cancellationToken)
    {
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task<ProcessRunResult> run = programs.RunAsync(request, stop.Token);
        Task written = LeftAloneAsync(report, stop.Token);
        await Task.WhenAny(run, written).ConfigureAwait(false);
        bool isWritten = written.IsCompletedSuccessfully;
        await stop.CancelAsync().ConfigureAwait(false);
        await written.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        try
        {
            return await run.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (isWritten && !cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>Returns once the report is complete and nobody wrote to it for some time.</summary>
    private async Task LeftAloneAsync(string report, CancellationToken cancellationToken)
    {
        (long Length, DateTime Written) last = default;
        DateTimeOffset since = time.GetUtcNow();
        while (true)
        {
            await Task.Delay(BetweenLooks, time, cancellationToken).ConfigureAwait(false);
            try
            {
                if (!disk.FileExists(report))
                    continue;

                (long Length, DateTime Written) now = (disk.GetLength(report), disk.GetLastWriteTimeUtc(report));
                if (now == last && time.GetUtcNow() - since < TimeToEnd)
                    continue;
                if (now == last && IsComplete(report))
                    return;

                last = now;
                since = time.GetUtcNow();
            }
            // slopwatch-ignore: SW003 the tool can hold its report locked or replace it at this moment; the next look a second later decides
            catch (Exception ex) when (FileFailure.Is(ex))
            {
                since = time.GetUtcNow();
            }
        }
    }

    private static string LastLine(ProcessRunResult result)
    {
        ReadOnlySpan<char> output = result.Output.AsSpan().TrimEnd();
        ReadOnlySpan<char> last = output[(output.LastIndexOf('\n') + 1)..].TrimStart();
        return last.Length == 0 ? string.Empty
            : last.Length > 200 ? $" ({last[..200]}…)"
            : $" ({last})";
    }
}
