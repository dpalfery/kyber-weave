using System.Diagnostics.CodeAnalysis;
using System.Text;
using JetBrains.Annotations;
using KyberWeave.Cli.Rendering;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace KyberWeave.Tests;

/// <summary>
/// Routes console and Spectre.Console output to asynchronous-local string writers without
/// process-wide locking, allowing concurrent CLI test execution without output cross-talk or width interference.
/// </summary>
internal static class ProcessConsoleCapture
{
    private static readonly Lock InitLock = new();
    private static readonly AsyncLocal<StringWriter?> CurrentWriter = new();
    private static readonly AsyncLocal<StringWriter?> CurrentErrorWriter = new();
    private static readonly AsyncLocal<TextReader?> CurrentInput = new();
    private static readonly AsyncLocal<IAnsiConsole?> CurrentAnsiConsole = new();
    private static bool _installed;

    static ProcessConsoleCapture()
    {
        EnsureInstalled();
    }

    /// <summary>
    /// Ensures the global console and Spectre router are installed once per process.
    /// </summary>
    // slopwatch-ignore: SW002 CA2000 suppressed because the console router is installed once for the process lifetime and intentionally never disposed
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "Process-lifetime console router stays active for the lifetime of the test host.")]
    public static void EnsureInstalled()
    {
        if (_installed)
        {
            return;
        }

        lock (InitLock)
        {
            if (_installed)
            {
                return;
            }

            TextWriter originalOut = Console.Out;
            TextWriter originalError = Console.Error;
            TextReader originalInput = Console.In;
            IAnsiConsole originalAnsiConsole = AnsiConsole.Console;
            Console.SetOut(new AsyncLocalTextWriter(originalOut, CurrentWriter));
            Console.SetError(new AsyncLocalTextWriter(originalError, CurrentErrorWriter));
            Console.SetIn(new AsyncLocalTextReader(originalInput, CurrentInput));
            AnsiConsole.Console = new AsyncLocalAnsiConsole(originalAnsiConsole);
            _installed = true;
        }
    }

    /// <summary>
    /// Adds the lines to the ones subsequent reads in this asynchronous context return, leaving the input of every other
    /// context, and of the process, untouched.
    /// </summary>
    /// <param name="text">The input text, one line per line break.</param>
    // slopwatch-ignore: SW002 CA2000 suppressed because the StringReader is a context-local buffer with no unmanaged resource, released with its AsyncLocal context
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "The reader is a context-local buffer with no unmanaged resource; it is released with the context.")]
    public static void FeedInput(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        EnsureInstalled();

        // Append to the lines nobody has read yet, as writing to a real standard input would: a second feed must not
        // throw away input the code under test has not asked for.
        string unread = CurrentInput.Value?.ReadToEnd() ?? string.Empty;
        CurrentInput.Value = new StringReader(unread + text);
    }

    /// <summary>
    /// Runs <paramref name="execute"/> once, before returning, with console output captured
    /// in an isolated asynchronous-local context.
    /// </summary>
    public static CapturedConsoleExecution<T> Run<T>([InstantHandle] Func<T> execute, int width = 0)
    {
        ArgumentNullException.ThrowIfNull(execute);
        EnsureInstalled();

        using StringWriter writer = new();
        using StringWriter errorWriter = new();
        IAnsiConsole capture = CreateCaptureConsole(writer, width);

        StringWriter? priorWriter = CurrentWriter.Value;
        StringWriter? priorErrorWriter = CurrentErrorWriter.Value;
        IAnsiConsole? priorAnsiConsole = CurrentAnsiConsole.Value;

        CurrentWriter.Value = writer;
        CurrentErrorWriter.Value = errorWriter;
        CurrentAnsiConsole.Value = capture;
        try
        {
            T result = execute();
            return new CapturedConsoleExecution<T>(result, writer.ToString(), errorWriter.ToString());
        }
        finally
        {
            CurrentAnsiConsole.Value = priorAnsiConsole;
            CurrentErrorWriter.Value = priorErrorWriter;
            CurrentWriter.Value = priorWriter;
        }
    }

    /// <summary>
    /// Runs <paramref name="execute"/> asynchronously with console output captured in an
    /// isolated asynchronous-local context.
    /// </summary>
    public static async Task<CapturedConsoleExecution<T>> RunAsync<T>([InstantHandle] Func<Task<T>> execute)
    {
        ArgumentNullException.ThrowIfNull(execute);
        EnsureInstalled();

        using StringWriter writer = new();
        IAnsiConsole capture = CreateCaptureConsole(writer);

        StringWriter? priorWriter = CurrentWriter.Value;
        IAnsiConsole? priorAnsiConsole = CurrentAnsiConsole.Value;

        CurrentWriter.Value = writer;
        CurrentAnsiConsole.Value = capture;
        try
        {
            T result = await execute().ConfigureAwait(false);
            return new CapturedConsoleExecution<T>(result, writer.ToString());
        }
        finally
        {
            CurrentAnsiConsole.Value = priorAnsiConsole;
            CurrentWriter.Value = priorWriter;
        }
    }

    private static IAnsiConsole CreateCaptureConsole(StringWriter writer, int width = 0)
    {
        IAnsiConsole capture = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors,
            Interactive = InteractionSupport.No,
            Out = new AnsiConsoleOutput(writer),
            Enrichment = new ProfileEnrichment { UseDefaultEnrichers = false }
        });
        ConsoleWidth.EnsureUsable(capture);
        if (width > 0)
            capture.Profile.Width = width;
        return capture;
    }

    private sealed class AsyncLocalTextWriter : TextWriter
    {
        // slopwatch-ignore: SW002 CA2213 suppressed because _fallback is the process-owned original Console.Out, which this wrapper must not close
        [SuppressMessage("Usage", "CA2213:Disposable fields should be disposed",
            Justification = "Process-lifetime fallback console is owned by the process, not this wrapper.")]
        private readonly TextWriter _fallback;

        private readonly AsyncLocal<StringWriter?> _current;

        public AsyncLocalTextWriter(TextWriter fallback, AsyncLocal<StringWriter?> current)
        {
            _fallback = fallback;
            _current = current;
        }

        private TextWriter Active => _current.Value ?? _fallback;

        public override Encoding Encoding => Active.Encoding;
        public override IFormatProvider FormatProvider => Active.FormatProvider;

        public override void Flush() => Active.Flush();
        public override Task FlushAsync() => Active.FlushAsync();

        public override void Write(char value) => Active.Write(value);
        public override void Write(char[]? buffer) => Active.Write(buffer);
        public override void Write(char[] buffer, int index, int count) => Active.Write(buffer, index, count);
        public override void Write(ReadOnlySpan<char> buffer) => Active.Write(buffer);
        public override void Write(string? value) => Active.Write(value);
        public override void Write(StringBuilder? value) => Active.Write(value);

        public override void WriteLine() => Active.WriteLine();
        public override void WriteLine(char value) => Active.WriteLine(value);
        public override void WriteLine(char[]? buffer) => Active.WriteLine(buffer);
        public override void WriteLine(char[] buffer, int index, int count) => Active.WriteLine(buffer, index, count);
        public override void WriteLine(ReadOnlySpan<char> buffer) => Active.WriteLine(buffer);
        public override void WriteLine(string? value) => Active.WriteLine(value);
        public override void WriteLine(StringBuilder? value) => Active.WriteLine(value);

        public override Task WriteAsync(char value) => Active.WriteAsync(value);
        public override Task WriteAsync(char[] buffer, int index, int count) => Active.WriteAsync(buffer, index, count);
        public override Task WriteAsync(ReadOnlyMemory<char> buffer, CancellationToken cancellationToken = default) =>
            Active.WriteAsync(buffer, cancellationToken);
        public override Task WriteAsync(string? value) => Active.WriteAsync(value);
        public override Task WriteAsync(StringBuilder? value, CancellationToken cancellationToken = default) =>
            Active.WriteAsync(value, cancellationToken);

        public override Task WriteLineAsync() => Active.WriteLineAsync();
        public override Task WriteLineAsync(char value) => Active.WriteLineAsync(value);
        public override Task WriteLineAsync(char[] buffer, int index, int count) => Active.WriteLineAsync(buffer, index, count);
        public override Task WriteLineAsync(ReadOnlyMemory<char> buffer, CancellationToken cancellationToken = default) =>
            Active.WriteLineAsync(buffer, cancellationToken);
        public override Task WriteLineAsync(string? value) => Active.WriteLineAsync(value);
        public override Task WriteLineAsync(StringBuilder? value, CancellationToken cancellationToken = default) =>
            Active.WriteLineAsync(value, cancellationToken);
    }

    // slopwatch-ignore: SW002 CA2213 suppressed because _fallback is the process-owned original Console.In, which this router must not close
    [SuppressMessage("Usage", "CA2213:Disposable fields should be disposed",
        Justification = "The fallback is the process's own standard input, which this router must not close.")]
    private sealed class AsyncLocalTextReader : TextReader
    {
        private readonly TextReader _fallback;
        private readonly AsyncLocal<TextReader?> _current;

        public AsyncLocalTextReader(TextReader fallback, AsyncLocal<TextReader?> current)
        {
            _fallback = fallback;
            _current = current;
        }

        private TextReader Active => _current.Value ?? _fallback;

        public override int Peek() => Active.Peek();
        public override int Read() => Active.Read();
        public override int Read(char[] buffer, int index, int count) => Active.Read(buffer, index, count);
        public override int Read(Span<char> buffer) => Active.Read(buffer);

        public override Task<int> ReadAsync(char[] buffer, int index, int count) =>
            Active.ReadAsync(buffer, index, count);

        public override ValueTask<int> ReadAsync(Memory<char> buffer, CancellationToken cancellationToken = default) =>
            Active.ReadAsync(buffer, cancellationToken);

        public override string? ReadLine() => Active.ReadLine();
        public override Task<string?> ReadLineAsync() => Active.ReadLineAsync();
        public override string ReadToEnd() => Active.ReadToEnd();
        public override Task<string> ReadToEndAsync() => Active.ReadToEndAsync();
    }

    private sealed class AsyncLocalAnsiConsole : IAnsiConsole
    {
        private readonly IAnsiConsole _fallback;

        public AsyncLocalAnsiConsole(IAnsiConsole fallback)
        {
            _fallback = fallback;
        }

        private IAnsiConsole Active => CurrentAnsiConsole.Value ?? _fallback;

        public Profile Profile => Active.Profile;
        public IAnsiConsoleCursor Cursor => Active.Cursor;
        public IAnsiConsoleInput Input => Active.Input;
        public IExclusivityMode ExclusivityMode => Active.ExclusivityMode;
        public RenderPipeline Pipeline => Active.Pipeline;

        public void Clear(bool home) => Active.Clear(home);
        public void Write(IRenderable renderable) => Active.Write(renderable);
        public void WriteAnsi(Action<AnsiWriter> action) => Active.WriteAnsi(action);
    }
}

internal sealed record CapturedConsoleExecution<T>(T Result, string Output, string ErrorOutput = "");
