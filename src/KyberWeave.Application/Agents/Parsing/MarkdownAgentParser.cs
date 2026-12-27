using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using KyberWeave.Contracts.Paths;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Agents.Model;
using KyberWeave.Core.Parsing;
using YamlDotNet.Core;

namespace KyberWeave.Core.Agents.Parsing;

/// <summary>
/// Parser for Markdown frontmatter agent definition files (.agent.md, .md).
/// </summary>
/// <remarks>
/// Frontmatter is read through the shared <see cref="MarkdownFrontmatterReader"/> so that
/// skills, agent definitions and documentation all resolve a frontmatter block the same
/// way. A second pipeline here would drift from the shared one silently.
/// </remarks>
public sealed partial class MarkdownAgentParser(IPathResolver paths, IProcessEnvironment environment) : IAgentParser
{
    // Top-level scalar keys used for identity, routing, and provenance. Applied as a
    // line-based overlay so an otherwise-invalid YAML block (unquoted colon in description,
    // free-form tools lists) still surfaces author/version/license and description.
    private static readonly Regex TopLevelScalarRegex = MyRegex();

    public bool CanParse(string filePath)
    {
        ArgumentNullException.ThrowIfNull(filePath);
        return filePath.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ||
            filePath.EndsWith(".agent.md", StringComparison.OrdinalIgnoreCase);
    }

    public AgentModel Parse(string content, string filePath, HarnessKind harness)
    {
        string raw = content;
        string dirName = Path.GetDirectoryName(paths.GetFullPath(filePath, environment.CurrentDirectory))
            ?? throw new InvalidOperationException($"The path '{filePath}' has no directory.");
        string fileName = Path.GetFileName(filePath);

        // Standardize role name from file name (e.g. architect.agent.md -> architect, dev-medium.md -> dev-medium)
        string roleName = fileName.Replace(".agent.md", "", StringComparison.OrdinalIgnoreCase)
                                 .Replace(".md", "", StringComparison.OrdinalIgnoreCase);

        FrontmatterReadResult read = MarkdownFrontmatterReader.Read(raw);

        string description = string.Empty;
        string model = string.Empty;
        string body = read.HasFrontmatter ? read.Body : raw;
        Collection<string> tools = new Collection<string>();
        Dictionary<string, string> metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (read.HasFrontmatter)
        {
            try
            {
                Dictionary<string, object>? dict = MarkdownFrontmatterReader.Deserializer
                    .Deserialize<Dictionary<string, object>?>(read.Yaml);
                if (dict is not null)
                {
                    foreach ((string? k, object? v) in dict)
                    {
                        string valStr = v?.ToString() ?? string.Empty;
                        metadata[k] = valStr;

                        if (k.Equals("name", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(valStr))
                            roleName = valStr;
                        else if (k.Equals("description", StringComparison.OrdinalIgnoreCase))
                            description = valStr;
                        else if (k.Equals("model", StringComparison.OrdinalIgnoreCase))
                            model = valStr;
                    }
                }
            }
            // slopwatch-ignore: SW003 invalid YAML is recovered by the scalar overlay parsing below
            catch (YamlException)
            {
                // Best-effort yaml parsing — scalar overlay below still recovers provenance.
            }

            OverlayTopLevelScalars(read.Yaml, metadata, ref roleName, ref description, ref model);
        }

        return new AgentModel
        {
            RoleName = roleName,
            Harness = harness,
            FilePath = paths.GetFullPath(filePath, environment.CurrentDirectory),
            DirectoryPath = dirName,
            Description = description,
            InstructionsBody = body,
            ModelPreference = model,
            Tools = tools,
            FrontmatterOrMetadata = metadata
        };
    }

    private static void OverlayTopLevelScalars(
        string yaml,
        Dictionary<string, string> metadata,
        ref string roleName,
        ref string description,
        ref string model)
    {
        foreach (Match match in TopLevelScalarRegex.Matches(yaml))
        {
            string key = match.Groups["key"].Value;
            string val = Unquote(match.Groups["val"].Value.Trim());
            if (string.IsNullOrWhiteSpace(val))
                continue;

            metadata[key] = val;

            if (key.Equals("name", StringComparison.OrdinalIgnoreCase))
                roleName = val;
            else if (key.Equals("description", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(description))
                description = val;
            else if (key.Equals("model", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(model))
                model = val;
        }
    }

    private static string Unquote(string value)
    {
        if (value.Length >= 2)
        {
            if ((value[0] == '"' && value[^1] == '"') || (value[0] == '\'' && value[^1] == '\''))
                return value[1..^1];
        }

        return value;
    }

    [GeneratedRegex(@"^(?<key>name|description|model|author|version|license)\s*:\s*(?<val>.+?)\s*$", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Compiled, "en-US")]
    private static partial Regex MyRegex();
}
