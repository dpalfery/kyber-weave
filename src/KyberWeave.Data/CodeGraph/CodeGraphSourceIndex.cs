using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Processes;
using KyberWeave.Data.Processes;
using KyberWeave.Domain.Review.Evidence;
using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Data.CodeGraph;

/// <summary>Reads the types, methods, imports and uses of every file that is not C# from a checkout's CodeGraph index.</summary>
/// <param name="files">Tells whether an index exists.</param>
/// <param name="processes">Runs <c>sqlite3</c> under a time limit.</param>
/// <remarks>
/// CodeGraph keeps a name it could not link to a definition, such as <c>fetch</c> or <c>Date.now</c>, apart from the ones it
/// could. A rule asks about both, so both are read. It also records where a type is only named, as the type of a parameter;
/// that is no use of it and stays out.
/// </remarks>
public sealed class CodeGraphSourceIndex(IFileSystem files, IProcessRunner processes) : ISourceIndex
{
    private const char FieldSeparator = '\u001f';
    private const long MostOutput = 256L * 1024 * 1024;

    // A name can hold a line break, as in a call on a closure. Edges that CodeGraph made up to follow a callback are no use in the text.
    private const string Query = """
        select 'F', path, 0, content_hash, '' from files where language <> 'csharp'
        union all
        select 'T', file_path, start_line, name, kind || case when visibility = 'public' or is_exported = 1 then ' public' else '' end
          from nodes where language <> 'csharp' and kind in ('class', 'struct', 'enum', 'interface', 'trait', 'protocol', 'type_alias')
        union all
        select 'M', file_path, start_line, replace(name, char(10), ' '), cast(end_line as text)
          from nodes where language <> 'csharp' and kind in ('function', 'method')
        union all
        select 'I', file_path, start_line, name, replace(coalesce(signature, ''), char(10), ' ')
          from nodes where language <> 'csharp' and kind = 'import'
        union all
        select distinct 'I', s.file_path, coalesce(e.line, s.start_line), t.file_path, ''
          from edges e join nodes s on s.id = e.source join nodes t on t.id = e.target
          where e.kind = 'imports' and t.kind = 'file' and s.language <> 'csharp'
        union all
        select 'U', file_path, line, replace(reference_name, char(10), ' '),
               case when reference_kind = 'instantiates' and language in ('typescript', 'tsx', 'javascript', 'jsx', 'java') then 'new' else '' end
          from unresolved_refs where language <> 'csharp' and reference_kind in ('calls', 'instantiates', 'function_ref')
        union all
        select 'U', s.file_path, coalesce(e.line, s.start_line),
               case when s.language = 'rust' then t.qualified_name else replace(t.qualified_name, '::', '.') end,
               case when e.kind = 'instantiates' and s.language in ('typescript', 'tsx', 'javascript', 'jsx', 'java') then 'new' else '' end
          from edges e join nodes s on s.id = e.source join nodes t on t.id = e.target
          where s.language <> 'csharp' and e.kind in ('calls', 'instantiates') and coalesce(e.metadata, '') not like '%synthesizedBy%';
        """;

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    /// <inheritdoc />
    public async Task<SourceIndexReading> ReadAsync(string root, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        string database = Path.Combine(root, ".codegraph", "codegraph.db");
        if (!files.FileExists(database))
            return Unreadable("there is no code index. Run `codegraph init`");

        ProcessResult result;
        try
        {
            result = await processes.RunAsync(StartInfo(database), string.Empty, Limit, MostOutput, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or TimeoutException or OutputLimitExceededException)
        {
            return Unreadable($"the code index could not be read ({ex.Message})");
        }

        if (result.ExitCode != 0)
            return Unreadable($"the code index could not be read ({result.StandardError.Trim()})");

        try
        {
            return new SourceIndexReading(Parse(result.StandardOutput), null);
        }
        catch (Exception ex) when (ex is FormatException or OverflowException)
        {
            return Unreadable($"the code index holds a row that cannot be read ({ex.Message})");
        }
    }

    private static SourceIndexReading Unreadable(string problem) => new(new Dictionary<string, IndexedSource>(StringComparer.Ordinal), problem);

    private static ProcessStartInfo StartInfo(string database)
    {
        // Not opened with '-readonly', for the reason CodeGraphResolverAdapter gives. The query only selects.
        ProcessStartInfo start = new("sqlite3")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (string argument in new[] { "-noheader", "-separator", FieldSeparator.ToString(CultureInfo.InvariantCulture), database, Query })
            start.ArgumentList.Add(argument);
        return start;
    }

    private static Dictionary<string, IndexedSource> Parse(string output)
    {
        ILookup<string, string[]> rows = output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd('\r').Split(FieldSeparator))
            .Where(row => row.Length == 5)
            .ToLookup(row => row[1], StringComparer.Ordinal);

        Dictionary<string, IndexedSource> sources = new(StringComparer.Ordinal);
        foreach (IGrouping<string, string[]> file in rows)
        {
            ILookup<string, string[]> parts = file.ToLookup(row => row[0], StringComparer.Ordinal);
            if (parts["F"].FirstOrDefault() is not { } entry)
                continue;

            sources[file.Key] = new IndexedSource(
                entry[3],
                new SourceOutline
                {
                    Types = [.. parts["T"].Select(row => TypeOf(row[3], LineOf(row), row[4].Split(' ')))],
                    Imports = [.. parts["I"].SelectMany(row => ImportsOf(file.Key, row[3], row[4]).Select(name => new SourceName(name, LineOf(row)))).Distinct()],
                    Uses = [.. parts["U"].Select(row => new SourceName(row[4].Length == 0 ? row[3] : $"{row[4]} {row[3]}", LineOf(row))).Distinct()]
                })
            {
                Methods = [.. parts["M"].Select(row => new SourceSpan(row[3], LineOf(row), int.Parse(row[4], CultureInfo.InvariantCulture)))]
            };
        }

        return sources;
    }

    private static int LineOf(string[] row) => int.Parse(row[2], CultureInfo.InvariantCulture);

    private static SourceType TypeOf(string name, int line, string[] kind) => new(kind[0], name, line, kind[1..]);

    /// <summary>The index names only the first part of a Rust import, so the paths are read from the statement it kept.</summary>
    private static IEnumerable<string> ImportsOf(string path, string name, string statement) =>
        path.EndsWith(".rs", StringComparison.Ordinal) && statement.IndexOf("use ", StringComparison.Ordinal) is var at and >= 0
            ? RustPaths(statement[(at + "use ".Length)..].TrimEnd(';', ' '))
            : [name];

    /// <summary><c>std::{env, path::PathBuf}</c> is <c>std::env</c> and <c>std::path::PathBuf</c>.</summary>
    private static IEnumerable<string> RustPaths(string tree)
    {
        int open = tree.IndexOf('{', StringComparison.Ordinal);
        if (open < 0)
        {
            string plain = tree.Split(" as ")[0].Trim();
            return plain.Length == 0 ? [] : [plain];
        }

        string before = tree[..open].Trim();
        string inside = tree[(open + 1)..Math.Max(open + 1, tree.LastIndexOf('}'))];
        return Parts(inside).SelectMany(RustPaths).Select(path => path == "self" ? before.TrimEnd(':') : before + path);
    }

    private static IEnumerable<string> Parts(string list)
    {
        int depth = 0;
        int start = 0;
        for (int at = 0; at < list.Length; at++)
        {
            depth += list[at] switch { '{' => 1, '}' => -1, _ => 0 };
            if (list[at] != ',' || depth > 0)
                continue;

            yield return list[start..at];
            start = at + 1;
        }

        yield return list[start..];
    }
}
