using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.FileSystem;
using KyberWeave.Domain.Files;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Reads Cobertura and lcov reports line by line, and keeps the changed product lines that no test ran.</summary>
/// <param name="files">Finds and reads the reports.</param>
/// <remarks>.NET, TypeScript and Rust tools write Cobertura, Swift and Rust tools write lcov.</remarks>
public sealed class UntestedLineFinder(IFileSystem files) : IUntestedLineFinder
{
    private static readonly string[] Folders = ["artifacts", "TestResults", "coverage"];

    /// <inheritdoc />
    public UntestedLines Find(string root, ReviewedChange change, DateTimeOffset since)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(change);

        Dictionary<string, HashSet<int>> changed = change.Files
            .Where(file => file.Kind != ReviewChangeKind.Deleted && !TestFiles.Holds(file.Path))
            .ToDictionary(file => file.Path, file => file.AddedLines.ToHashSet(), StringComparer.Ordinal);
        Dictionary<(string Path, int Line), bool> ran = [];
        bool hasReport = false;
        foreach (string report in Folders.SelectMany(folder => Reports(Path.Combine(root, folder), since.UtcDateTime.AddSeconds(-1))))
        {
            foreach ((string file, int line, bool wasRun) in Read(report))
            {
                hasReport = true;
                if (Changed(file, changed) is { } path && changed[path].Contains(line))
                    ran[(path, line)] = wasRun || ran.GetValueOrDefault((path, line));
            }
        }

        return new UntestedLines(hasReport, ran.Count, [.. Ranges(ran.Where(one => !one.Value).Select(one => one.Key))]);
    }

    /// <summary>The changed file a report means. Reports name a file in full, from a source folder, or from a made-up root.</summary>
    private static string? Changed(string file, Dictionary<string, HashSet<int>> changed)
    {
        string plain = file.Replace('\\', '/');
        return changed.Keys
            .Where(path => plain == path || plain.EndsWith($"/{path}", StringComparison.Ordinal))
            .MaxBy(path => path.Length);
    }

    private static IEnumerable<LineRange> Ranges(IEnumerable<(string Path, int Line)> lines)
    {
        LineRange? open = null;
        foreach ((string path, int line) in lines.OrderBy(one => one.Path, StringComparer.Ordinal).ThenBy(one => one.Line))
        {
            if (open is not null && open.Path == path && line == open.Last + 1)
            {
                open = open with { Last = line };
                continue;
            }

            if (open is not null)
                yield return open;
            open = new LineRange(path, line, line);
        }

        if (open is not null)
            yield return open;
    }

    private IEnumerable<string> Reports(string folder, DateTime notBefore)
    {
        if (!files.DirectoryExists(folder))
            yield break;

        foreach (FileSystemEntry entry in files.EnumerateEntries(folder).Where(entry => !entry.IsLink))
        {
            if (entry.IsDirectory)
            {
                foreach (string nested in Reports(entry.Path, notBefore))
                    yield return nested;
            }
            else if (Path.GetExtension(entry.Path) is ".xml" or ".info" or ".lcov" && files.GetLastWriteTimeUtc(entry.Path) >= notBefore)
            {
                yield return entry.Path;
            }
        }
    }

    private List<(string File, int Line, bool WasRun)> Read(string report)
    {
        try
        {
            return Path.GetExtension(report) == ".xml" ? ReadCobertura(report) : ReadLcov(report);
        }
        catch (Exception ex) when (ex is XmlException || FileFailure.Is(ex))
        {
            return [];
        }
    }

    private List<(string File, int Line, bool WasRun)> ReadCobertura(string report)
    {
        using Stream stream = files.OpenRead(report);
        using XmlReader reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
        XElement? coverage = XDocument.Load(reader).Root;
        if (coverage?.Name.LocalName != "coverage")
            return [];

        // A report of one package names its files from that package's folder, which only the source list tells.
        string[] sources = [.. coverage.Descendants("source").Select(one => one.Value.Replace('\\', '/').TrimEnd('/')).Where(one => one.Length > 0)];
        List<(string, int, bool)> lines = [];
        foreach (XElement type in coverage.Descendants("class"))
        {
            string name = (type.Attribute("filename")?.Value ?? string.Empty).Replace('\\', '/');
            string[] names = Path.IsPathRooted(name) || sources.Length == 0 ? [name] : [name, .. sources.Select(source => $"{source}/{name}")];
            foreach (XElement line in type.Descendants("line"))
            {
                if (Number(line.Attribute("number")?.Value) is { } number && Number(line.Attribute("hits")?.Value) is { } hits)
                    lines.AddRange(names.Select(one => (one, (int)number, hits > 0)));
            }
        }

        return lines;
    }

    private List<(string File, int Line, bool WasRun)> ReadLcov(string report)
    {
        List<(string, int, bool)> lines = [];
        string file = string.Empty;
        foreach (string row in files.ReadLines(report))
        {
            if (row.StartsWith("SF:", StringComparison.Ordinal))
                file = row[3..].Trim();
            else if (row.StartsWith("DA:", StringComparison.Ordinal) && row[3..].Split(',') is [{ } line, { } hits, ..]
                && Number(line) is { } number && Number(hits) is { } count)
                lines.Add((file, (int)number, count > 0));
        }

        return lines;
    }

    private static long? Number(string? text) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long number) ? number : null;
}
