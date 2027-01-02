using System.Xml;
using System.Xml.Linq;
using KyberWeave.Contracts.Services;
using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Application.Review.Rules;

/// <summary>Outlines a .NET project file: the projects and packages it references.</summary>
public sealed class ProjectFileOutliner : ISourceOutliner
{
    private static readonly string[] Extensions = [".csproj", ".props", ".targets"];

    /// <inheritdoc />
    public bool Reads(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Extensions.Any(extension => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase));
    }

    /// <inheritdoc />
    public SourceOutline Outline(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        XDocument document = Load(text);
        return new SourceOutline
        {
            Projects = [.. References(document, "ProjectReference").Select(one => one with { Text = ProjectName(one.Text) })],
            Packages = [.. References(document, "PackageReference")]
        };
    }

    /// <summary>The projects that a project file references, as it writes them: a path from its own folder.</summary>
    /// <param name="text">The text of the project file.</param>
    /// <exception cref="InvalidDataException">The text is no project file.</exception>
    internal static IReadOnlyList<string> ProjectPaths(string text) => [.. References(Load(text), "ProjectReference").Select(one => one.Text)];

    /// <inheritdoc />
    public IReadOnlyList<SourceMethod> Methods(string text) => [];

    private static XDocument Load(string text)
    {
        try
        {
            using StringReader source = new(text);
            using XmlReader reader = XmlReader.Create(source, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            return XDocument.Load(reader, LoadOptions.SetLineInfo);
        }
        catch (XmlException ex)
        {
            throw new InvalidDataException($"It is not a readable project file: {ex.Message}", ex);
        }
    }

    private static IEnumerable<SourceName> References(XDocument document, string element) =>
        from reference in document.Descendants()
        where reference.Name.LocalName == element
        let target = reference.Attribute("Include")?.Value
        where !string.IsNullOrWhiteSpace(target)
        select new SourceName(target, ((IXmlLineInfo)reference).LineNumber);

    private static string ProjectName(string path)
    {
        string name = path[(path.LastIndexOfAny(['/', '\\']) + 1)..];
        int extension = name.LastIndexOf('.');
        return extension > 0 ? name[..extension] : name;
    }
}
