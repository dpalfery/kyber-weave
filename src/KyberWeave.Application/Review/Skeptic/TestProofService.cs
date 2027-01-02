using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using KyberWeave.Application.Review.Rules;
using KyberWeave.Contracts.Paths;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Diagnostics;
using KyberWeave.Core.FileSystem;
using KyberWeave.Core.Review;
using KyberWeave.Domain.Processes;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Runs the tests and keeps the receipt under <c>.kyber-weave/cache</c>, which git ignores.</summary>
/// <param name="fingerprints">Names the exact code before and after the run.</param>
/// <param name="configs">Loads the configured test command.</param>
/// <param name="programs">Runs the command.</param>
/// <param name="mistakes">Breaks the change on purpose once the tests have passed.</param>
/// <param name="files">Keeps the receipt and the output.</param>
/// <param name="paths">Resolves the path the caller spelled.</param>
/// <param name="environment">Names the working directory a relative path resolves against.</param>
/// <param name="clock">Times the run.</param>
public sealed class TestProofService(
    ICodeFingerprinter fingerprints,
    IConfigLoadService configs,
    IProcessRunner programs,
    MistakeProofs mistakes,
    IWritableFileSystem files,
    IPathResolver paths,
    IProcessEnvironment environment,
    TimeProvider clock) : ITestProofService
{
    private const int FilesNamed = 5;

    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(60);

    /// <inheritdoc />
    public async Task<ReviewCommandResult> RunAsync(TestProofRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!ReviewRequestRoot.TryResolve(request.Path, files, paths, environment, out string root, out ReviewCommandResult? refused))
            return refused;

        string baseRef = request.BaseRef ?? ConfigRegConfig.DefaultBaseBranch;
        if (GitChangeParsing.ValidateBase(baseRef) is { } wrong)
            return ReviewCommandResultFactory.Refused($"{ReviewDiagnosticCodes.InvalidInput}: {wrong}");

        if (!TryLoad(root, request, out ReviewSkeptic? settings, out refused) || !TryFindCommand(request, settings, out IReadOnlyList<string> command, out refused))
            return refused;

        return await ProveAsync(root, baseRef, command, request.SkipMistakes ? settings with { DeliberateMistakes = false } : settings, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public TestProofState Read(string root, CodeFingerprint code)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(code);
        if (!code.Files.Keys.Any(TestFiles.Holds))
            return new TestProofState(false, null, null);

        TestProof? saved = null;
        try
        {
            string path = Path.Combine(root, UserStatePaths.TestProofRelativePath);
            if (files.FileExists(path))
                saved = JsonSerializer.Deserialize<TestProof>(files.ReadAllText(path));
        }
        catch (Exception ex) when (ex is JsonException || FileFailure.Is(ex))
        {
            return new TestProofState(true, null, "The record of the last test run cannot be read.");
        }

        return saved is null ? new TestProofState(true, null, "No test run is on record.")
            : saved.Code != code.Id ? new TestProofState(true, null, "The code changed since the tests passed.")
            : new TestProofState(true, saved, null);
    }

    private async Task<ReviewCommandResult> ProveAsync(
        string root, string baseRef, IReadOnlyList<string> command, ReviewSkeptic settings, CancellationToken cancellationToken)
    {
        DateTimeOffset started = clock.GetUtcNow();
        CodeFingerprint before = await fingerprints.ReadAsync(root, cancellationToken).ConfigureAwait(false);
        ProcessRunResult? run = await StartAsync(root, command, cancellationToken).ConfigureAwait(false);
        if (run is null)
            return ReviewCommandResultFactory.Refused($"{ReviewDiagnosticCodes.InvalidInput}: the program '{command[0]}' was not found.");

        string log = Path.Combine(root, UserStatePaths.TestProofLogRelativePath);
        files.WriteAllTextAtomic(log, run.Output);
        TestRunSummary? tests = RedLanguages.All.Select(language => language.ReadTests(run.Output)).OfType<TestRunSummary>().MaxBy(summary => summary.Total);
        CodeFingerprint after = await fingerprints.ReadAsync(root, cancellationToken).ConfigureAwait(false);

        string text = string.Join(' ', command);
        if (WhyNot(run, tests, before, after) is { } reason)
        {
            files.DeleteFile(Path.Combine(root, UserStatePaths.TestProofRelativePath));
            return new ReviewCommandResult(1, Epilogue:
            [
                $"NO PROOF — {ReviewSkepticOutcome.NoTestProof}: {reason}",
                .. TaskTestDigest.Lines("tests", run.ExitCode == 0, run.Output, log)
            ]);
        }

        TestProof proof = new(before.Id, text, tests!.Total, started);
        Save(root, proof);
        List<string> lines = [string.Create(CultureInfo.InvariantCulture, $"PROVEN — none of {proof.Tests} tests failed on exactly this code, with: {text}")];
        if (settings.DeliberateMistakes)
        {
            (MistakeProof? broken, string line) = await mistakes.RunAsync(root, baseRef, settings, started, cancellationToken).ConfigureAwait(false);
            Save(root, proof with { Mistakes = broken });
            lines.Add(line);
        }

        return new ReviewCommandResult(0, Epilogue: lines);
    }

    private void Save(string root, TestProof proof) =>
        files.WriteAllTextAtomic(Path.Combine(root, UserStatePaths.TestProofRelativePath), JsonSerializer.Serialize(proof));

    private bool TryLoad(
        string root, TestProofRequest request, [NotNullWhen(true)] out ReviewSkeptic? settings, [NotNullWhen(false)] out ReviewCommandResult? refused)
    {
        DiagnosticReport loading = new();
        bool isLoaded = configs.TryLoad(root, request.Config, loading, out KyberWeaveConfig config, out _);
        settings = isLoaded ? config.Review.Skeptic : null;
        refused = isLoaded ? null : ReviewCommandResultFactory.Reported(1, loading);
        return isLoaded;
    }

    private static bool TryFindCommand(
        TestProofRequest request, ReviewSkeptic settings, out IReadOnlyList<string> command, [NotNullWhen(false)] out ReviewCommandResult? refused)
    {
        command = request.Command.Count > 0 ? request.Command : settings.TestCommand;
        refused = command.Count > 0
            ? null
            : ReviewCommandResultFactory.Refused(
                $"{ReviewDiagnosticCodes.InvalidInput}: name the test command after '--', such as 'review test-proof . -- dotnet test -c Release', " +
                "or set review.skeptic.test-command.");
        return refused is null && CanProve(command, out refused);
    }

    /// <summary>Tests of an old build say nothing about the code as it is.</summary>
    private static bool CanProve(IReadOnlyList<string> command, [NotNullWhen(false)] out ReviewCommandResult? refused)
    {
        refused = command.Contains("--no-build", StringComparer.Ordinal)
            ? ReviewCommandResultFactory.Refused($"{ReviewDiagnosticCodes.InvalidInput}: leave out '--no-build', or the tests may run an older build than this code.")
            : null;
        return refused is null;
    }

    private async Task<ProcessRunResult?> StartAsync(string root, IReadOnlyList<string> command, CancellationToken cancellationToken)
    {
        try
        {
            return await programs.RunAsync(
                new ProcessRunRequest { Program = command[0], Arguments = [.. command.Skip(1)], WorkingDirectory = root, Timeout = Limit },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is FileNotFoundException or Win32Exception)
        {
            return null;
        }
    }

    private static string? WhyNot(ProcessRunResult run, TestRunSummary? tests, CodeFingerprint before, CodeFingerprint after)
    {
        if (run.TimedOut)
            return string.Create(CultureInfo.InvariantCulture, $"the tests did not finish within {Limit.TotalMinutes} minutes.");
        if (run.ExitCode != 0 || tests is { Failed: > 0 })
            return "the tests did not pass.";
        if (tests is null)
            return "the command passed, but printed no test count, so nothing shows that a test ran.";
        if (tests.Total == 0)
            return "the command ran no tests.";
        if (before.Id == after.Id)
            return null;

        string[] changed =
        [
            .. after.Files.Where(one => before.Files.GetValueOrDefault(one.Key) != one.Value).Select(one => one.Key)
                .Concat(before.Files.Keys.Where(path => !after.Files.ContainsKey(path)))
                .Order(StringComparer.Ordinal)
        ];
        return $"files changed while the tests ran: {string.Join(", ", changed.Take(FilesNamed))}{(changed.Length > FilesNamed ? " and more" : string.Empty)}. " +
               "When the tests write them, let git ignore them.";
    }
}
