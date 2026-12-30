using System.Text;
using System.Text.RegularExpressions;
using KyberWeave.Core.Configuration;
using KyberWeave.Domain.FileSystem;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace KyberWeave.Core.Docs.Scaffolding;

/// <summary>
/// Sets <c>ontology.docs-root</c> in an existing host configuration, leaving every other
/// byte of the file where it was.
/// </summary>
/// <remarks>
/// <para>
/// A round trip through the deserializer and a YAML emitter would be shorter, but it
/// rewrites the whole document: comments vanish, key order becomes the emitter's, and any
/// key the typed model does not know about is dropped on the floor. A host config is
/// hand-maintained and carries the operator's harness profiles, catalog column overrides
/// and vocabularies, so the edit is done as text — one line changes and the rest of the
/// file is returned verbatim.
/// </para>
/// <para>
/// Line endings are the file's own, line by line. A configuration written with lone CR
/// endings is a document YAML reads perfectly well, so it has to be a document this type
/// reads perfectly well too: split on <c>'\n'</c> alone it is one long line, the
/// <c>ontology:</c> key is not where the block starts, and the append that follows writes a
/// second <c>ontology</c> key — a file YAML refuses to load at all. Each line therefore
/// keeps the break that ended it, and only the lines this type adds take a new one, in the
/// style the file uses most.
/// </para>
/// </remarks>
public static partial class HostConfigYaml
{
    /// <summary>Indentation used for keys this type inserts, matching the emitted template.</summary>
    private const string DefaultIndent = "  ";

    /// <summary>
    /// Returns <paramref name="yaml"/> with <c>ontology.docs-root</c> set to
    /// <paramref name="docsRoot"/>. The key is added, with an <c>ontology:</c> block if
    /// needed, when the file does not already declare it. Returns the input unchanged when
    /// it already says exactly this.
    /// </summary>
    public static string WithDocsRoot(string yaml, string docsRoot)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        ArgumentException.ThrowIfNullOrWhiteSpace(docsRoot);

        HostConfigLines lines = HostConfigLines.Read(yaml);

        int ontology = IndexOfOntologyKey(lines);
        if (ontology < 0)
            return AppendOntologyBlock(lines, docsRoot).ToText();

        int blockEnd = EndOfBlock(lines, ontology);
        string blockIndent = BlockIndent(lines, ontology, blockEnd);
        for (int i = ontology + 1; i < blockEnd; i++)
        {
            Match match = DocsRootKey().Match(lines[i]);
            if (!match.Success || !string.Equals(
                    match.Groups["indent"].Value,
                    blockIndent,
                    StringComparison.Ordinal))
                continue;

            (string? value, string? suffix) = SplitScalarAndSuffix(match.Groups["rest"].Value);

            if (TryReadSequence(lines, i, value, blockIndent, out IReadOnlyList<string> roots))
                return WithDocsRootAmong(yaml, roots, docsRoot);

            if (ScalarEquals(value, docsRoot))
                return yaml;

            // A key written with no value at all ends at its colon, so the separating space
            // has to be added back — 'docs-root:' + a scalar is not YAML.
            string prefix = match.Groups["prefix"].Value;
            if (prefix.EndsWith(':')) prefix += " ";

            lines[i] = prefix + QuoteScalar(docsRoot) + suffix;
            return lines.ToText();
        }

        lines.Insert(ontology + 1, blockIndent + "docs-root: " + QuoteScalar(docsRoot));
        return lines.ToText();
    }

    /// <summary>
    /// Resolves a multi-root <c>docs-root</c> against the root being scaffolded into. A
    /// listed root leaves the file alone; anything else stops the scaffold.
    /// </summary>
    /// <remarks>
    /// The single-root path rewrites the key's value, which against a list would leave the
    /// <c>- item</c> lines orphaned below a scalar — the config would still parse, and would
    /// mean something the operator never wrote. Ordering a host's roots is a decision this
    /// command does not get to make on their behalf, so the unlisted case reports rather
    /// than guesses. Everything else <c>docs init</c> writes is unaffected: only the config
    /// is operator state.
    /// </remarks>
    private static string WithDocsRootAmong(string yaml, IReadOnlyList<string> roots, string docsRoot)
    {
        string requested = DocsRootPath.NormalizeRoots([docsRoot], "docs-root")[0];
        if (DocsRootPath.NormalizeRoots(roots, "ontology.docs-root").Contains(requested, DocsRootPath.PathComparer))
            return yaml;

        throw new InvalidDataException(
            $"ontology.docs-root lists {roots.Count} documentation roots and none of them is " +
            $"'{docsRoot}': {string.Join(", ", roots)}. Add it to that list by hand — the " +
            "order of the roots is yours, and the first is the one this command scaffolds into.");
    }

    /// <summary>
    /// Reads the entries of a <c>docs-root</c> written as a sequence, in either block or
    /// flow style. False when the key carries a scalar, which the caller rewrites in place.
    /// </summary>
    /// <remarks>
    /// A value that opens with <c>[</c> is always a flow sequence, never a scalar. Failing
    /// to collect it — including a multi-line form — must not fall through to the scalar
    /// rewrite, which would orphan the continuation lines below a new scalar value.
    /// </remarks>
    private static bool TryReadSequence(
        HostConfigLines lines,
        int keyIndex,
        string value,
        string blockIndent,
        out IReadOnlyList<string> roots)
    {
        roots = [];

        if (value.StartsWith('['))
        {
            if (!TryCollectFlowSequence(lines, keyIndex, value, out string flow))
            {
                throw new InvalidDataException(
                    "ontology.docs-root looks like a flow sequence but its brackets do not " +
                    "balance. Fix the list by hand — rewriting the key would leave orphaned " +
                    "continuation lines below a scalar.");
            }

            if (!TryParseSequence("value: " + flow, out roots))
            {
                throw new InvalidDataException(
                    "ontology.docs-root looks like a flow sequence but could not be read. " +
                    "Fix the list by hand — rewriting the key would leave orphaned " +
                    "continuation lines below a scalar.");
            }

            return true;
        }

        if (value.Length > 0)
            return false;

        // A block sequence lives on the lines below the key. Its items may be indented past
        // the key or sit at the key's own indent — both are valid YAML — so an item is
        // recognised by its '-', and the first line that is not one ends the sequence.
        List<string> items = new();
        for (int i = keyIndex + 1; i < lines.Count; i++)
        {
            string trimmed = lines[i].TrimStart();
            if (trimmed.Length == 0 || trimmed[0] == '#') continue;

            int indent = lines[i].Length - trimmed.Length;
            if (trimmed[0] != '-' || indent < blockIndent.Length) break;

            items.Add(lines[i]);
        }

        return items.Count > 0 && TryParseSequence("value:\n" + string.Join('\n', items), out roots);
    }

    /// <summary>
    /// Collects a flow sequence that may span several lines, stopping when brackets balance.
    /// </summary>
    private static bool TryCollectFlowSequence(
        HostConfigLines lines,
        int keyIndex,
        string value,
        out string flow)
    {
        int depth = FlowBracketDepth(value);
        if (depth == 0)
        {
            flow = value;
            return true;
        }

        if (depth < 0)
        {
            flow = string.Empty;
            return false;
        }

        List<string> parts = [value];
        for (int i = keyIndex + 1; i < lines.Count && depth > 0; i++)
        {
            parts.Add(lines[i]);
            depth += FlowBracketDepth(lines[i]);
            if (depth < 0)
            {
                flow = string.Empty;
                return false;
            }
        }

        if (depth != 0)
        {
            flow = string.Empty;
            return false;
        }

        flow = string.Join('\n', parts);
        return true;
    }

    /// <summary>
    /// Net change in <c>[]</c> nesting across <paramref name="text"/>, ignoring brackets
    /// inside quoted scalars so a path like <c>"a[b]"</c> does not skew the depth, and inside a comment.
    /// </summary>
    private static int FlowBracketDepth(string text) => FlowBracketDepth(text, out _);

    // As above, also answering where the line's comment starts, or -1.
    private static int FlowBracketDepth(string text, out int comment)
    {
        comment = -1;
        int depth = 0;
        char quote = '\0';
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quote == '\'')
            {
                if (c == '\'')
                {
                    if (i + 1 < text.Length && text[i + 1] == '\'')
                    {
                        i++;
                        continue;
                    }

                    quote = '\0';
                }

                continue;
            }

            if (quote == '"')
            {
                if (c == '\\')
                {
                    i++;
                    continue;
                }

                if (c == '"') quote = '\0';
                continue;
            }

            if (c == '#' && (i == 0 || char.IsWhiteSpace(text[i - 1])))
            {
                comment = i;
                break;
            }

            if (c is '\'' or '"')
            {
                quote = c;
                continue;
            }

            if (c == '[') depth++;
            else if (c == ']') depth--;
        }

        return depth;
    }

    private static bool TryParseSequence(string document, out IReadOnlyList<string> roots)
    {
        roots = [];
        try
        {
            YamlStream stream = new();
            using StringReader reader = new(document);
            stream.Load(reader);
            YamlMappingNode root = (YamlMappingNode)stream.Documents[0].RootNode;
            if (!root.Children.TryGetValue(new YamlScalarNode("value"), out YamlNode? node) ||
                node is not YamlSequenceNode sequence)
            {
                return false;
            }

            List<string> values = new();
            foreach (YamlNode child in sequence.Children)
            {
                if (child is not YamlScalarNode { Value: { } scalar }) return false;
                values.Add(scalar);
            }

            roots = values;
            return values.Count > 0;
        }
        catch (YamlException)
        {
            return false;
        }
    }

    /// <summary>Quotes a single-line string as a YAML scalar without changing its value.</summary>
    internal static string QuoteScalar(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Any(char.IsControl))
            throw new ArgumentException("YAML scalar values may not contain control characters.", nameof(value));

        return $"'{value.Replace("'", "''", StringComparison.Ordinal)}'";
    }

    /// <summary>Compares a YAML scalar token by parsed value, preserving its original style.</summary>
    private static bool ScalarEquals(string token, string expected)
    {
        try
        {
            YamlStream stream = new();
            using StringReader reader = new("value: " + token);
            stream.Load(reader);
            YamlMappingNode root = (YamlMappingNode)stream.Documents[0].RootNode;
            return root.Children.TryGetValue(new YamlScalarNode("value"), out YamlNode? node)
                   && node is YamlScalarNode scalar
                   && string.Equals(scalar.Value, expected, StringComparison.Ordinal);
        }
        catch (YamlException)
        {
            return false;
        }
    }

    /// <summary>
    /// Separates a scalar token from trailing whitespace or an inline comment without
    /// treating a hash inside a quoted scalar as the start of that comment.
    /// </summary>
    /// <remarks>
    /// The key patterns take the whitespace after the colon, so a comment with no value ahead of
    /// it arrives bare. Its suffix gets a space back, because callers write a value against it.
    /// </remarks>
    private static (string Value, string Suffix) SplitScalarAndSuffix(string rest)
    {
        if (rest.Length > 0 && rest[0] == '#')
            return (string.Empty, " " + rest);

        char quote = rest.Length > 0 && rest[0] is '\'' or '"' ? rest[0] : '\0';
        int start = quote == '\0' ? 0 : 1;
        for (int i = start; i < rest.Length; i++)
        {
            if (quote == '\'' && rest[i] == '\'')
            {
                if (i + 1 < rest.Length && rest[i + 1] == '\'')
                {
                    i++;
                    continue;
                }

                quote = '\0';
                continue;
            }

            if (quote == '"')
            {
                if (rest[i] == '\\')
                {
                    i++;
                    continue;
                }

                if (rest[i] == '"')
                    quote = '\0';
                continue;
            }

            if (quote != '\0')
                continue;

            if (rest[i] == '#' && i > 0 && char.IsWhiteSpace(rest[i - 1]))
            {
                int suffixStart = i - 1;
                while (suffixStart > 0 && char.IsWhiteSpace(rest[suffixStart - 1]))
                    suffixStart--;

                return (rest[..suffixStart], rest[suffixStart..]);
            }
        }

        int valueEnd = rest.Length;
        while (valueEnd > 0 && char.IsWhiteSpace(rest[valueEnd - 1]))
            valueEnd--;

        return (rest[..valueEnd], rest[valueEnd..]);
    }

    /// <summary>Index of the top-level <c>ontology:</c> key, or -1.</summary>
    private static int IndexOfOntologyKey(HostConfigLines lines)
    {
        for (int i = 0; i < lines.Count; i++)
        {
            if (OntologyKey().IsMatch(lines[i]))
                return i;
        }

        return -1;
    }

    /// <summary>
    /// The line at which the block opened by <paramref name="blockStart"/> ends: the next
    /// line starting in column zero with something other than a comment. Blank lines and
    /// full-line comments belong to the block, so a key sitting below one is still found.
    /// </summary>
    private static int EndOfBlock(HostConfigLines lines, int blockStart)
    {
        for (int i = blockStart + 1; i < lines.Count; i++)
        {
            string line = lines[i];
            if (line.Length == 0 || char.IsWhiteSpace(line[0]) || line[0] == '#')
                continue;

            return i;
        }

        return lines.Count;
    }

    /// <summary>The indentation the block's own keys use, falling back to the template's.</summary>
    private static string BlockIndent(HostConfigLines lines, int blockStart, int blockEnd)
    {
        string? shallowest = null;
        for (int i = blockStart + 1; i < blockEnd; i++)
        {
            string trimmed = lines[i].TrimStart();
            if (trimmed.Length == 0 || trimmed[0] == '#')
                continue;

            int indent = lines[i].Length - trimmed.Length;
            if (indent > 0 && (shallowest is null || indent < shallowest.Length))
                shallowest = lines[i][..indent];
        }

        return shallowest ?? DefaultIndent;
    }

    private static HostConfigLines AppendOntologyBlock(HostConfigLines lines, string docsRoot)
    {
        if (lines.Count > 0 && lines[^1].Trim().Length > 0)
            lines.Add(string.Empty);

        lines.Add("ontology:");
        lines.Add(DefaultIndent + "docs-root: " + QuoteScalar(docsRoot));
        return lines;
    }

    /// <summary>
    /// Returns <paramref name="yaml"/> with <c>arbiter.enabled</c> set to <c>true</c>.
    /// An existing <c>enabled: false</c> is flipped in place; a missing <c>arbiter:</c>
    /// block is appended. Returns the input unchanged when it already enables the arbiter.
    /// </summary>
    /// <remarks>
    /// Like the other editors on this type, the change is done as text: one line changes
    /// and the rest of the file is returned verbatim, so comments, key order, and line
    /// endings survive.
    /// </remarks>
    public static string WithArbiterEnabled(string yaml)
    {
        ArgumentNullException.ThrowIfNull(yaml);

        HostConfigLines lines = HostConfigLines.Read(yaml);

        int arbiter = IndexOfArbiterKey(lines);
        if (arbiter < 0)
            return AppendArbiterBlock(lines).ToText();

        int blockEnd = EndOfBlock(lines, arbiter);
        string blockIndent = BlockIndent(lines, arbiter, blockEnd);
        for (int i = arbiter + 1; i < blockEnd; i++)
        {
            Match match = ArbiterEnabledKey().Match(lines[i]);
            if (!match.Success || !string.Equals(
                    match.Groups["indent"].Value,
                    blockIndent,
                    StringComparison.Ordinal))
                continue;

            (string? value, string? suffix) = SplitScalarAndSuffix(match.Groups["rest"].Value);

            if (ScalarEquals(value, "true"))
                return yaml;

            // Any other value — 'false', an empty key, or a differently-cased scalar —
            // means the arbiter is not enabled: enabling means the key reads 'true'.
            // Only the value changes, so an inline comment in the suffix survives.
            string enabledPrefix = match.Groups["prefix"].Value;
            if (enabledPrefix.EndsWith(':')) enabledPrefix += " ";

            lines[i] = enabledPrefix + "true" + suffix;
            return lines.ToText();
        }

        lines.Insert(arbiter + 1, blockIndent + "enabled: true");
        return lines.ToText();
    }

    /// <summary>Index of the top-level <c>arbiter:</c> key, or -1.</summary>
    private static int IndexOfArbiterKey(HostConfigLines lines)
    {
        for (int i = 0; i < lines.Count; i++)
        {
            if (ArbiterKey().IsMatch(lines[i]))
                return i;
        }

        return -1;
    }

    private static HostConfigLines AppendArbiterBlock(HostConfigLines lines)
    {
        if (lines.Count > 0 && lines[^1].Trim().Length > 0)
            lines.Add(string.Empty);

        lines.Add("arbiter:");
        lines.Add(DefaultIndent + "enabled: true");
        return lines;
    }

    /// <summary>
    /// Returns <paramref name="yaml"/> with the top-level <c>onboarding:</c> answer set to
    /// <paramref name="answer"/>. A key the file already declares has only its value
    /// rewritten, and an inline comment on that line survives; a key it does not have is
    /// appended.
    /// </summary>
    /// <param name="yaml">The host configuration as the operator wrote it.</param>
    /// <param name="answer">
    /// The value to record. This editor does not judge it: the vocabulary is
    /// <see cref="ConfigRegConfig.OnboardingAnswers"/>, and the caller refuses anything else
    /// before the file is touched, so a rejected answer is a file left alone rather than one
    /// written and repaired.
    /// </param>
    /// <remarks>
    /// Like the other editors on this type the change is done as text, so comments, key
    /// order, and line endings are returned verbatim — this is the file an operator explains
    /// their choices in.
    /// </remarks>
    public static string WithOnboarding(string yaml, string answer)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        ArgumentException.ThrowIfNullOrWhiteSpace(answer);
        if (answer.Contains('\n', StringComparison.Ordinal) || answer.Contains('\r', StringComparison.Ordinal))
            throw new ArgumentException("An onboarding answer must not contain newline characters.", nameof(answer));

        HostConfigLines lines = HostConfigLines.Read(yaml);
        string recorded = answer.Trim();

        int existing = IndexOfTopLevelSetting(lines, ConfigRegConfig.OnboardingProperty);
        if (existing < 0)
        {
            if (lines.Count > 0 && lines[^1].Trim().Length > 0)
                lines.Add(string.Empty);

            lines.Add(ConfigRegConfig.OnboardingProperty + ": " + recorded);
            return lines.ToText();
        }

        for (int i = existing + 1; i < lines.Count; i++)
        {
            string l = lines[i];
            if (l.Length == 0 || l.TrimStart().StartsWith('#'))
                continue;

            if (char.IsWhiteSpace(l[0]))
            {
                throw new InvalidDataException(
                    "onboarding holds a block mapping or sequence, not a scalar. " +
                    "Replace it with a scalar before setting onboarding.");
            }

            break;
        }

        // The byte-order mark is a character of the line, not of the key: take it off, split
        // the key, and put it back, so a file saved with one keeps it.
        string line = lines[existing];
        bool hasBom = line.Length > 0 && line[0] == '\uFEFF';
        string text = hasBom ? line[1..] : line;

        if (!TrySplitKeyedLine(text, ConfigRegConfig.OnboardingProperty, out _, out string prefix, out string rest))
            return yaml;

        (string? current, string? suffix) = SplitScalarAndSuffix(rest);
        if (ScalarEquals(current, recorded))
            return yaml;

        if (prefix.EndsWith(':'))
            prefix += " ";

        if (suffix.Length > 0 && !suffix.StartsWith(' ') && !suffix.StartsWith('\t'))
            suffix = " " + suffix;

        lines[existing] = (hasBom ? "\uFEFF" : string.Empty) + prefix + recorded + suffix;
        return lines.ToText();
    }

    /// <summary>
    /// Index of a top-level key that carries a value, or -1.
    /// </summary>
    /// <remarks>
    /// <see cref="IsTopLevelKey"/> answers a different question — whether a line opens a block,
    /// which it does only when the key has no value — so it cannot find the setting this type
    /// rewrites in place. Writing a key beside one that already holds a value gives the file a
    /// duplicate, which is a document YAML refuses to load.
    /// </remarks>
    private static int IndexOfTopLevelSetting(HostConfigLines lines, string name)
    {
        for (int i = 0; i < lines.Count; i++)
        {
            string line = lines[i];
            string text = line.Length > 0 && line[0] == '\uFEFF' ? line[1..] : line;
            if (text.Length == 0 || text[0] == ' ' || text[0] == '\t' || text[0] == '#')
                continue;

            if (TrySplitKeyedLine(text, name, out string indent, out _, out _) && indent.Length == 0)
                return i;
        }

        return -1;
    }

    /// <summary>Returns <paramref name="yaml"/> with <c>arbiter.global.targets</c> merged in without duplicates.</summary>
    public static string WithArbiterGlobalTargets(string yaml, IReadOnlyList<string> targets)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        ArgumentNullException.ThrowIfNull(targets);

        if (targets.Count == 0)
            return yaml;

        foreach (string target in targets)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(target);
            if (target.Any(char.IsControl))
                throw new ArgumentException("Target tokens may not contain control characters.", nameof(targets));
        }

        HostConfigLines lines = HostConfigLines.Read(yaml);
        int arbiter = IndexOfTopLevelKey(lines, "arbiter");
        if (arbiter < 0)
        {
            if (lines.Count > 0 && lines[^1].Trim().Length > 0)
                lines.Add(string.Empty);

            lines.Add("arbiter:");
            lines.Add(DefaultIndent + "enabled: true");
            lines.Add(DefaultIndent + "global:");
            lines.Add(DefaultIndent + DefaultIndent + "targets:");

            foreach (string target in targets.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                lines.Add(DefaultIndent + DefaultIndent + DefaultIndent + "- " + QuoteScalar(target));
            }

            return lines.ToText();
        }

        int blockEnd = EndOfBlock(lines, arbiter);
        string blockIndent = BlockIndent(lines, arbiter, blockEnd);

        for (int i = arbiter + 1; i < blockEnd; i++)
        {
            if (!TrySplitKeyedLine(lines[i], "global", out string lineIndent, out _, out _) ||
                !string.Equals(lineIndent, blockIndent, StringComparison.Ordinal))
            {
                continue;
            }

            int globalIndex = i;
            int globalEnd = EndOfBlock(lines, globalIndex);
            string globalIndent = BlockIndent(lines, globalIndex, globalEnd);

            for (int j = globalIndex + 1; j < globalEnd; j++)
            {
                if (!TrySplitKeyedLine(lines[j], "targets", out string targetsIndent, out _, out string rest) ||
                    !string.Equals(targetsIndent, globalIndent, StringComparison.Ordinal))
                {
                    continue;
                }

                (string value, _) = SplitScalarAndSuffix(rest);
                if (value.StartsWith('['))
                {
                    return MergeTargetFlowSequence(yaml, lines, j, value, targets);
                }

                if (value.Length > 0)
                {
                    throw new InvalidDataException(
                        "arbiter.global.targets is a scalar, not a sequence. Replace the scalar with a YAML sequence before adding targets.");
                }

                return MergeTargetBlockSequence(yaml, lines, j, globalIndent, globalEnd, targets);
            }

            return InsertTargetBlock(lines, globalIndex, globalIndent, globalEnd, targets);
        }

        return InsertGlobalBlock(lines, arbiter, blockIndent, blockEnd, targets);
    }

    /// <summary>
    /// Returns <paramref name="yaml"/> with <c>arbiter.disabled-targets</c> set to <paramref name="targets"/>, written as
    /// one line; an empty list removes the key. The rest of the file is kept verbatim, with the list's own comment lines
    /// and the comments on its key line and closing bracket, each on a line of its own when the key line cannot hold it;
    /// a comment after one item goes with the item.
    /// </summary>
    /// <exception cref="InvalidDataException">The <c>arbiter:</c> key holds an inline value, which cannot be edited as text.</exception>
    public static string WithArbiterDisabledTargets(string yaml, IReadOnlyList<string> targets)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        ArgumentNullException.ThrowIfNull(targets);
        foreach (string target in targets)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(target);
            if (target.Any(char.IsControl))
                throw new ArgumentException("Target tokens may not contain control characters.", nameof(targets));
        }

        HostConfigLines lines = HostConfigLines.Read(yaml);
        string? written = targets.Count == 0
            ? null
            : "disabled-targets: [" + string.Join(", ", targets.Select(QuoteScalar)) + "]";

        // Found however the key is written, quoted included; only a block mapping under it can be edited as text.
        int arbiter = IndexOfTopLevelSetting(lines, "arbiter");
        if (arbiter >= 0 && !OpensBlock(lines[arbiter], "arbiter"))
            throw new InvalidDataException("arbiter holds an inline value. Write it as a block mapping first.");

        if (arbiter < 0)
        {
            if (written is null)
                return yaml;

            if (lines.Count > 0 && lines[^1].Trim().Length > 0)
                lines.Add(string.Empty);

            lines.Add("arbiter:");
            lines.Add(DefaultIndent + written);
            return lines.ToText();
        }

        int blockEnd = EndOfBlock(lines, arbiter);
        string blockIndent = BlockIndent(lines, arbiter, blockEnd);
        for (int i = arbiter + 1; i < blockEnd; i++)
        {
            if (!TrySplitKeyedLine(lines[i], "disabled-targets", out string indent, out _, out string rest)
                || !string.Equals(indent, blockIndent, StringComparison.Ordinal))
            {
                continue;
            }

            ReplaceSequence(lines, i, LastLineOfSequence(lines, i, blockEnd, blockIndent, rest), rest, blockIndent, written);
            return lines.ToText();
        }

        if (written is null)
            return yaml;

        lines.Insert(arbiter + 1, blockIndent + written);
        return lines.ToText();
    }

    // Writes the list over the lines its sequence took, or just takes them out, keeping their comments.
    private static void ReplaceSequence(
        HostConfigLines lines, int key, int last, string rest, string blockIndent, string? written)
    {
        string keyComment = CommentOf(rest);
        string closingComment = last > key && rest.StartsWith('[') ? CommentOf(lines[last]) : string.Empty;

        List<string> commentLines = [];
        for (int remove = last; remove >= key; remove--)
        {
            if (remove > key && lines[remove].TrimStart().StartsWith('#'))
                commentLines.Insert(0, lines[remove]);
            lines.RemoveAt(remove);
        }

        // The key line takes one comment; any other, and both when the key goes, stays on a line of its own.
        string inline = written is null ? string.Empty : keyComment.Length > 0 ? keyComment : closingComment;
        if (keyComment.Length > 0 && inline.Length == 0)
            commentLines.Insert(0, blockIndent + keyComment.TrimStart());
        if (closingComment.Length > 0 && (written is null || keyComment.Length > 0))
            commentLines.Add(blockIndent + closingComment.TrimStart());
        if (written is not null)
            commentLines.Insert(0, blockIndent + written + inline);
        for (int insert = 0; insert < commentLines.Count; insert++)
            lines.Insert(key + insert, commentLines[insert]);
    }

    private static bool OpensBlock(string line, string name) =>
        TrySplitKeyedLine(line.TrimStart('\uFEFF'), name, out _, out _, out string rest)
        && (rest.Length == 0 || rest[0] == '#');

    // The line's trailing comment with the space ahead of it, or empty.
    private static string CommentOf(string text)
    {
        _ = FlowBracketDepth(text, out int comment);
        if (comment < 0)
            return string.Empty;

        int start = comment;
        while (start > 0 && char.IsWhiteSpace(text[start - 1]))
            start--;

        return start == 0 ? " " + text[comment..] : text[start..];
    }

    // The last line of the sequence that starts on the key line: the closing bracket of a flow list, or the last item
    // of a block list.
    private static int LastLineOfSequence(HostConfigLines lines, int key, int blockEnd, string keyIndent, string value)
    {
        if (value.StartsWith('['))
        {
            int depth = 0;
            for (int i = key; i < blockEnd; i++)
            {
                depth += FlowBracketDepth(i == key ? value : lines[i]);
                if (depth == 0)
                    return i;
            }

            throw new InvalidDataException("arbiter.disabled-targets has unbalanced brackets. Fix the list by hand.");
        }

        int last = key;
        for (int i = key + 1; i < blockEnd; i++)
        {
            string trimmed = lines[i].TrimStart();
            if (trimmed.Length == 0 || trimmed[0] == '#')
                continue;

            int indent = lines[i].Length - trimmed.Length;
            if (indent < keyIndent.Length || (indent == keyIndent.Length && trimmed[0] != '-'))
                break;

            last = i;
        }

        return last;
    }

    /// <summary>Returns <paramref name="yaml"/> with <paramref name="target"/> removed from <c>arbiter.global.targets</c>.</summary>
    public static string WithoutArbiterGlobalTarget(string yaml, string target)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        ArgumentException.ThrowIfNullOrWhiteSpace(target);

        HostConfigLines lines = HostConfigLines.Read(yaml);
        int arbiter = IndexOfTopLevelKey(lines, "arbiter");
        if (arbiter < 0)
            return yaml;

        int blockEnd = EndOfBlock(lines, arbiter);
        string blockIndent = BlockIndent(lines, arbiter, blockEnd);

        for (int i = arbiter + 1; i < blockEnd; i++)
        {
            if (!TrySplitKeyedLine(lines[i], "global", out string lineIndent, out _, out _) ||
                !string.Equals(lineIndent, blockIndent, StringComparison.Ordinal))
            {
                continue;
            }

            int globalIndex = i;
            int globalEnd = EndOfBlock(lines, globalIndex);
            string globalIndent = BlockIndent(lines, globalIndex, globalEnd);

            for (int j = globalIndex + 1; j < globalEnd; j++)
            {
                if (!TrySplitKeyedLine(lines[j], "targets", out string targetsIndent, out _, out string rest) ||
                    !string.Equals(targetsIndent, globalIndent, StringComparison.Ordinal))
                {
                    continue;
                }

                (string value, _) = SplitScalarAndSuffix(rest);
                if (value.StartsWith('['))
                {
                    return RemoveTargetFromFlowSequence(yaml, lines, j, value, target);
                }

                if (value.Length > 0)
                {
                    throw new InvalidDataException(
                        "arbiter.global.targets is a scalar, not a sequence.");
                }

                return RemoveTargetFromBlockSequence(yaml, lines, j, globalIndent, globalEnd, target);
            }

            return yaml;
        }

        return yaml;
    }

    private static string RemoveTargetFromFlowSequence(
        string originalYaml,
        HostConfigLines lines,
        int keyIndex,
        string value,
        string target)
    {
        if (!TryCollectFlowSequence(lines, keyIndex, value, out string flow))
        {
            throw new InvalidDataException(
                "arbiter.global.targets looks like a flow sequence but its brackets do not balance. Fix the list by hand.");
        }

        if (!TryParseSequenceAllowEmpty("value: " + flow, out IReadOnlyList<string> existingTargets))
        {
            throw new InvalidDataException(
                "arbiter.global.targets looks like a flow sequence but could not be read. Fix the list by hand.");
        }

        if (!existingTargets.Any(t => string.Equals(t, target, StringComparison.OrdinalIgnoreCase)))
            return originalYaml;

        List<string> remaining = existingTargets
            .Where(t => !string.Equals(t, target, StringComparison.OrdinalIgnoreCase))
            .ToList();

        int depth = 0;
        int closeLineIndex = keyIndex;
        for (int i = keyIndex; i < lines.Count; i++)
        {
            string lineText = i == keyIndex ? value : lines[i];
            int prevDepth = depth;
            depth += FlowBracketDepth(lineText);
            if ((depth == 0 && prevDepth != 0) || (i == keyIndex && depth == 0))
            {
                closeLineIndex = i;
                break;
            }
        }

        int closeBracketCol = lines[closeLineIndex].LastIndexOf(']');
        string suffix = closeBracketCol >= 0 ? lines[closeLineIndex][(closeBracketCol + 1)..] : string.Empty;

        TrySplitKeyedLine(lines[keyIndex], "targets", out _, out string prefix, out _);

        for (int i = closeLineIndex; i > keyIndex; i--)
        {
            lines.RemoveAt(i);
        }

        string formatted = remaining.Count == 0
            ? "[]"
            : "[" + string.Join(", ", remaining.Select(QuoteScalar)) + "]";

        string separator = prefix.EndsWith(':') ? " " : string.Empty;
        lines[keyIndex] = prefix + separator + formatted + suffix;
        return lines.ToText();
    }

    private static string RemoveTargetFromBlockSequence(
        string originalYaml,
        HostConfigLines lines,
        int keyIndex,
        string blockIndent,
        int blockEnd,
        string target)
    {
        bool changed = false;
        for (int i = keyIndex + 1; i < blockEnd; i++)
        {
            string trimmed = lines[i].TrimStart();
            if (trimmed.Length == 0 || trimmed[0] == '#')
                continue;

            int indent = lines[i].Length - trimmed.Length;
            if (indent < blockIndent.Length)
                break;

            if (trimmed[0] == '-')
            {
                string afterDash = trimmed[1..].TrimStart();
                (string itemValue, _) = SplitScalarAndSuffix(afterDash);
                itemValue = UnquoteScalar(itemValue);
                if (string.Equals(itemValue, target, StringComparison.OrdinalIgnoreCase))
                {
                    lines.RemoveAt(i);
                    changed = true;
                    i--;
                    blockEnd--;
                }
            }
            else if (indent <= blockIndent.Length)
            {
                break;
            }
        }

        return changed ? lines.ToText() : originalYaml;
    }

    private static string MergeTargetFlowSequence(
        string originalYaml,
        HostConfigLines lines,
        int keyIndex,
        string value,
        IReadOnlyList<string> targets)
    {
        if (!TryCollectFlowSequence(lines, keyIndex, value, out string flow))
        {
            throw new InvalidDataException(
                "arbiter.global.targets looks like a flow sequence but its brackets do not balance. Fix the list by hand.");
        }

        if (!TryParseSequenceAllowEmpty("value: " + flow, out IReadOnlyList<string> existingTargets))
        {
            throw new InvalidDataException(
                "arbiter.global.targets looks like a flow sequence but could not be read. Fix the list by hand.");
        }

        List<string> toAdd = targets
            .Where(target => !existingTargets.Contains(target, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (toAdd.Count == 0)
            return originalYaml;

        int depth = 0;
        int closeLineIndex = keyIndex;
        int closeBracketCol = -1;

        for (int i = keyIndex; i < lines.Count; i++)
        {
            string lineText = i == keyIndex ? value : lines[i];
            int prevDepth = depth;
            depth += FlowBracketDepth(lineText);
            if ((depth == 0 && prevDepth != 0) || (i == keyIndex && depth == 0))
            {
                closeLineIndex = i;
                closeBracketCol = lines[i].LastIndexOf(']');
                break;
            }
        }

        if (closeBracketCol < 0)
        {
            closeLineIndex = keyIndex;
            closeBracketCol = lines[keyIndex].LastIndexOf(']');
        }

        string targetLine = lines[closeLineIndex];
        string beforeBracket = targetLine[..closeBracketCol];
        string afterBracket = targetLine[closeBracketCol..];

        string addition = existingTargets.Count > 0
            ? ", " + string.Join(", ", toAdd.Select(QuoteScalar))
            : string.Join(", ", toAdd.Select(QuoteScalar));

        lines[closeLineIndex] = beforeBracket + addition + afterBracket;
        return lines.ToText();
    }

    private static string MergeTargetBlockSequence(
        string originalYaml,
        HostConfigLines lines,
        int keyIndex,
        string blockIndent,
        int blockEnd,
        IReadOnlyList<string> targets)
    {
        List<string> existing = new();
        int lastItemIndex = keyIndex;
        string itemIndent = blockIndent + DefaultIndent;

        for (int i = keyIndex + 1; i < blockEnd; i++)
        {
            string trimmed = lines[i].TrimStart();
            if (trimmed.Length == 0 || trimmed[0] == '#')
                continue;

            int indent = lines[i].Length - trimmed.Length;
            if (indent < blockIndent.Length)
                break;

            if (trimmed[0] == '-')
            {
                lastItemIndex = i;
                int dashIndex = lines[i].IndexOf('-', StringComparison.Ordinal);
                itemIndent = lines[i][..dashIndex];

                string afterDash = trimmed[1..].TrimStart();
                (string itemValue, _) = SplitScalarAndSuffix(afterDash);
                itemValue = UnquoteScalar(itemValue);
                if (!string.IsNullOrEmpty(itemValue))
                    existing.Add(itemValue);
            }
            else if (indent <= blockIndent.Length)
            {
                break;
            }
        }

        List<string> toAdd = targets
            .Where(target => !existing.Contains(target, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (toAdd.Count == 0)
            return originalYaml;

        List<string> newLines = new();
        foreach (string target in toAdd)
        {
            newLines.Add(itemIndent + "- " + QuoteScalar(target));
        }

        lines.InsertRange(lastItemIndex + 1, newLines);
        return lines.ToText();
    }

    private static string InsertTargetBlock(
        HostConfigLines lines,
        int globalIndex,
        string blockIndent,
        int blockEnd,
        IReadOnlyList<string> targets)
    {
        List<string> toInsert =
        [
            blockIndent + "targets:"
        ];

        foreach (string target in targets.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            toInsert.Add(blockIndent + DefaultIndent + "- " + QuoteScalar(target));
        }

        lines.InsertRange(globalIndex + 1, toInsert);
        return lines.ToText();
    }

    private static string InsertGlobalBlock(
        HostConfigLines lines,
        int arbiterIndex,
        string blockIndent,
        int blockEnd,
        IReadOnlyList<string> targets)
    {
        List<string> toInsert =
        [
            blockIndent + "global:",
            blockIndent + DefaultIndent + "targets:"
        ];

        foreach (string target in targets.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            toInsert.Add(blockIndent + DefaultIndent + DefaultIndent + "- " + QuoteScalar(target));
        }

        lines.InsertRange(blockEnd, toInsert);
        return lines.ToText();
    }

    /// <summary>
    /// Returns <paramref name="yaml"/> with <paramref name="technologies"/> merged into
    /// <c>ontology.technologies</c>. If <c>ontology:</c> does not exist, an ontology block
    /// is created. If <c>ontology.technologies</c> does not exist, it is inserted with proper
    /// block indentation. Existing technologies and comments are preserved without duplicates.
    /// </summary>
    /// <remarks>
    /// A scalar <c>technologies: csharp</c> is valid YAML, but inserting <c>- item</c> lines
    /// beneath it leaves a scalar followed by a sequence — the file would still parse as a
    /// scalar and the new items would be orphaned. Only a flow sequence (value starting with
    /// <c>[</c>) is merged in place; a non-empty scalar is rejected so the operator can
    /// replace it with a sequence rather than this command guessing a conversion.
    /// </remarks>
    public static string WithTechnologies(string yaml, IReadOnlyList<string> technologies) =>
        WithOntologyList(yaml, "technologies", technologies, "Technology");

    /// <summary>
    /// Returns <paramref name="yaml"/> with <paramref name="roles"/> merged into
    /// <c>ontology.roles</c>, creating the block or the ontology section when absent.
    /// </summary>
    public static string WithRoles(string yaml, IReadOnlyList<string> roles) =>
        WithOntologyList(yaml, "roles", roles, "Role");

    private static string WithOntologyList(
        string yaml,
        string key,
        IReadOnlyList<string> values,
        string noun)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        ArgumentNullException.ThrowIfNull(values);

        if (values.Count == 0)
        {
            return yaml;
        }

        foreach (string value in values)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
            if (value.Any(char.IsControl))
            {
                throw new ArgumentException($"{noun} names may not contain control characters.",
                    nameof(values));
            }
        }

        HostConfigLines lines = HostConfigLines.Read(yaml);

        int ontology = IndexOfOntologyKey(lines);
        if (ontology < 0)
        {
            return AppendOntologyWithList(lines, key, values).ToText();
        }

        int blockEnd = EndOfBlock(lines, ontology);
        string blockIndent = BlockIndent(lines, ontology, blockEnd);

        for (int i = ontology + 1; i < blockEnd; i++)
        {
            Match match = OntologyKeyRegex(key).Match(lines[i]);
            if (!match.Success || !string.Equals(
                    match.Groups["indent"].Value,
                    blockIndent,
                    StringComparison.Ordinal))
            {
                continue;
            }

            (string? value, _) = SplitScalarAndSuffix(match.Groups["rest"].Value);

            if (value.StartsWith('['))
            {
                return MergeFlowSequence(yaml, lines, i, value, key, values);
            }

            if (value.Length > 0)
            {
                throw new InvalidDataException(
                    $"ontology.{key} is a scalar, not a sequence. Replace the scalar " +
                    "with a YAML sequence (a block list or a [...] flow list) before adding " +
                    $"{key} — merging would otherwise leave a scalar followed by " +
                    "orphaned list items.");
            }

            return MergeBlockSequence(yaml, lines, i, blockIndent, blockEnd, key, values);
        }

        return InsertOntologyListBlock(lines, ontology, blockIndent, blockEnd, key, values);
    }

    private static string MergeFlowSequence(
        string originalYaml,
        HostConfigLines lines,
        int keyIndex,
        string value,
        string key,
        IReadOnlyList<string> values)
    {
        if (!TryCollectFlowSequence(lines, keyIndex, value, out string flow))
        {
            throw new InvalidDataException(
                $"ontology.{key} looks like a flow sequence but its brackets do not " +
                "balance. Fix the list by hand.");
        }

        if (!TryParseSequenceAllowEmpty("value: " + flow, out IReadOnlyList<string> existingTechs))
        {
            throw new InvalidDataException(
                $"ontology.{key} looks like a flow sequence but could not be read. " +
                "Fix the list by hand.");
        }

        List<string> toAdd = values
            .Where(t => !existingTechs.Contains(t, StringComparer.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (toAdd.Count == 0)
        {
            return originalYaml;
        }

        int depth = 0;
        int closeLineIndex = keyIndex;
        int closeBracketCol = -1;

        for (int i = keyIndex; i < lines.Count; i++)
        {
            string lineText = i == keyIndex ? value : lines[i];
            int prevDepth = depth;
            depth += FlowBracketDepth(lineText);
            if ((depth == 0 && prevDepth != 0) || (i == keyIndex && depth == 0))
            {
                closeLineIndex = i;
                closeBracketCol = lines[i].LastIndexOf(']');
                break;
            }
        }

        if (closeBracketCol < 0)
        {
            closeLineIndex = keyIndex;
            closeBracketCol = lines[keyIndex].LastIndexOf(']');
        }

        string targetLine = lines[closeLineIndex];
        string beforeBracket = targetLine[..closeBracketCol];
        string afterBracket = targetLine[closeBracketCol..];

        int openBracketIndex = beforeBracket.LastIndexOf('[');
        if (existingTechs.Count == 0 && openBracketIndex >= 0)
        {
            string prefix = beforeBracket[..(openBracketIndex + 1)];
            string middle = beforeBracket[(openBracketIndex + 1)..];
            if (string.IsNullOrWhiteSpace(middle))
            {
                lines[closeLineIndex] = prefix + string.Join(", ", toAdd.Select(QuoteScalar)) + afterBracket;
                return lines.ToText();
            }
        }

        string addition = existingTechs.Count > 0
            ? ", " + string.Join(", ", toAdd.Select(QuoteScalar))
            : string.Join(", ", toAdd.Select(QuoteScalar));

        lines[closeLineIndex] = beforeBracket + addition + afterBracket;
        return lines.ToText();
    }

    private static string MergeBlockSequence(
        string originalYaml,
        HostConfigLines lines,
        int keyIndex,
        string blockIndent,
        int blockEnd,
        string key,
        IReadOnlyList<string> values)
    {
        List<string> existingTechs = new();
        int lastItemIndex = keyIndex;
        string itemIndent = blockIndent + DefaultIndent;

        for (int j = keyIndex + 1; j < blockEnd; j++)
        {
            string trimmed = lines[j].TrimStart();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (trimmed[0] == '#')
            {
                continue;
            }

            int lineIndent = lines[j].Length - trimmed.Length;
            if (lineIndent < blockIndent.Length)
            {
                break;
            }

            if (trimmed[0] == '-')
            {
                lastItemIndex = j;
                int dashIndex = lines[j].IndexOf('-', StringComparison.Ordinal);
                itemIndent = lines[j][..dashIndex];

                string afterDash = trimmed[1..].TrimStart();
                (string itemVal, _) = SplitScalarAndSuffix(afterDash);
                itemVal = itemVal.Trim('\'', '"');
                if (!string.IsNullOrEmpty(itemVal))
                {
                    existingTechs.Add(itemVal);
                }
            }
            else if (lineIndent <= blockIndent.Length)
            {
                break;
            }
        }

        List<string> toAdd = values
            .Where(t => !existingTechs.Contains(t, StringComparer.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (toAdd.Count == 0)
        {
            return originalYaml;
        }

        List<string> newLines = new();
        foreach (string tech in toAdd)
        {
            newLines.Add(itemIndent + "- " + QuoteScalar(tech));
        }

        lines.InsertRange(lastItemIndex + 1, newLines);
        return lines.ToText();
    }

    private static string InsertOntologyListBlock(
        HostConfigLines lines,
        int ontologyIndex,
        string blockIndent,
        int blockEnd,
        string key,
        IReadOnlyList<string> values)
    {
        int insertIndex = blockEnd;
        while (insertIndex > ontologyIndex + 1 && string.IsNullOrWhiteSpace(lines[insertIndex - 1]))
        {
            insertIndex--;
        }

        List<string> toInsert =
        [
            blockIndent + key + ":"
        ];

        string itemIndent = blockIndent + DefaultIndent;
        foreach (string value in values.Distinct(StringComparer.Ordinal))
        {
            toInsert.Add(itemIndent + "- " + QuoteScalar(value));
        }

        lines.InsertRange(insertIndex, toInsert);
        return lines.ToText();
    }

    private static HostConfigLines AppendOntologyWithList(
        HostConfigLines lines,
        string key,
        IReadOnlyList<string> values)
    {
        if (lines.Count > 0 && lines[^1].Trim().Length > 0)
        {
            lines.Add(string.Empty);
        }

        lines.Add("ontology:");
        lines.Add(DefaultIndent + key + ":");
        foreach (string value in values.Distinct(StringComparer.Ordinal))
        {
            lines.Add(DefaultIndent + DefaultIndent + "- " + QuoteScalar(value));
        }

        return lines;
    }

    private static bool TryParseSequenceAllowEmpty(string document, out IReadOnlyList<string> items)
    {
        items = [];
        try
        {
            YamlStream stream = new();
            using StringReader reader = new(document);
            stream.Load(reader);
            if (stream.Documents.Count == 0)
            {
                return false;
            }

            YamlMappingNode root = (YamlMappingNode)stream.Documents[0].RootNode;
            if (!root.Children.TryGetValue(new YamlScalarNode("value"), out YamlNode? node) ||
                node is not YamlSequenceNode sequence)
            {
                return false;
            }

            List<string> values = new();
            foreach (YamlNode child in sequence.Children)
            {
                if (child is not YamlScalarNode { Value: { } scalar })
                {
                    return false;
                }

                values.Add(scalar);
            }

            items = values;
            return true;
        }
        catch (YamlException)
        {
            return false;
        }
    }

    /// <summary>
    /// The line ending the file itself uses: whichever of CRLF, LF or a lone CR it holds most
    /// of, with the one that appears first settling a tie.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Asking whether the file contains a CRLF is not the same question. A file written almost
    /// entirely with LF but holding one CRLF — a pasted line, an edited hunk — would then be
    /// edited in CRLF, and a file written with lone CR would get LF and end up mixed. What this
    /// tool appends is the only part of the file it chooses, so it is the part that has to match
    /// what the operator's editor will keep writing; a majority settles it, and the tie-break is
    /// the first ending the file shows, because that is the one its first line already uses.
    /// </para>
    /// <para>
    /// <c>McpDeclarationBlockWriter</c> appends its section to the same file and answers
    /// the same question through this method rather than a copy, so a configuration cannot end
    /// up carrying two appended sections written in two different styles.
    /// </para>
    /// </remarks>
    internal static string DetectNewline(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        int crlf = 0;
        int lf = 0;
        int cr = 0;
        int firstCrlf = -1;
        int firstLf = -1;
        int firstCr = -1;

        for (int index = 0; index < text.Length; index++)
        {
            char current = text[index];

            if (current == '\r' && index + 1 < text.Length && text[index + 1] == '\n')
            {
                crlf++;
                firstCrlf = firstCrlf < 0 ? index : firstCrlf;
                index++;
                continue;
            }

            if (current == '\n')
            {
                lf++;
                firstLf = firstLf < 0 ? index : firstLf;
                continue;
            }

            if (current == '\r')
            {
                cr++;
                firstCr = firstCr < 0 ? index : firstCr;
            }
        }

        // A file with no line break at all gets LF, the style this repository writes.
        int most = Math.Max(crlf, Math.Max(lf, cr));
        if (most == 0)
            return "\n";

        int earliest = int.MaxValue;
        string newline = "\n";

        if (crlf == most && firstCrlf < earliest)
        {
            earliest = firstCrlf;
            newline = "\r\n";
        }

        if (lf == most && firstLf < earliest)
        {
            earliest = firstLf;
            newline = "\n";
        }

        if (cr == most && firstCr < earliest)
            newline = "\r";

        return newline;
    }

    /// <summary>
    /// The top-level <c>ontology:</c> key, tolerating a byte-order mark ahead of it.
    /// </summary>
    /// <remarks>
    /// A byte-order mark is a character, not a line break: a configuration saved with one and
    /// opening on <c>ontology:</c> would otherwise read as having no <c>ontology:</c> block at
    /// all, and the append that follows writes a second key — a file YAML refuses to load.
    /// <c>McpDeclarationBlockWriter</c> tolerates the same character for the same reason,
    /// and the two writers edit the same file.
    /// </remarks>
    [GeneratedRegex(@"^\uFEFF?ontology[ \t]*:[ \t]*(#.*)?$")]
    private static partial Regex OntologyKey();

    /// <summary>
    /// Splits a <c>docs-root</c> line into the part before its value and the remaining text,
    /// which is then parsed without confusing a quoted hash for a trailing comment.
    /// </summary>
    [GeneratedRegex(@"^(?<prefix>(?<indent>[ \t]+)docs-root[ \t]*:[ \t]*)(?<rest>.*)$")]
    private static partial Regex DocsRootKey();

    /// <summary>
    /// Splits an ontology list key's line into the part before its value and the remaining text.
    /// </summary>
    private static Regex OntologyKeyRegex(string key) => new(
        $@"^(?<prefix>(?<indent>[ \t]+){Regex.Escape(key)}[ \t]*:[ \t]*)(?<rest>.*)$",
        RegexOptions.Compiled);

    /// <summary>
    /// Splits a <c>technologies</c> line into the part before its value and the remaining text.
    /// </summary>
    [GeneratedRegex(@"^(?<prefix>(?<indent>[ \t]+)technologies[ \t]*:[ \t]*)(?<rest>.*)$")]
    private static partial Regex TechnologiesKey();

    /// <summary>
    /// The top-level <c>arbiter:</c> key, tolerating a byte-order mark ahead of it.
    /// </summary>
    [GeneratedRegex(@"^\uFEFF?arbiter[ \t]*:[ \t]*(#.*)?$")]
    private static partial Regex ArbiterKey();

    /// <summary>
    /// Splits an <c>enabled</c> line into the part before its value and the remaining text.
    /// </summary>
    [GeneratedRegex(@"^(?<prefix>(?<indent>[ \t]+)enabled[ \t]*:[ \t]*)(?<rest>.*)$")]
    private static partial Regex ArbiterEnabledKey();

    /// <summary>
    /// Sets <c>arbiter.provider.kind</c> without disturbing the rest of the document. When the
    /// arbiter block or the provider key is absent, they are inserted in place; an existing
    /// matching kind leaves the input unchanged.
    /// </summary>
    /// <remarks>
    /// A scalar or flow <c>provider:</c> value is refused rather than rewritten: replacing it
    /// with a block would silently drop whatever the operator wrote there, the same hazard
    /// <see cref="WithTechnologies"/> rejects for a scalar <c>technologies</c>.
    /// </remarks>
    public static string WithArbiterProviderKind(string yaml, string kind)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        ArgumentNullException.ThrowIfNull(yaml);

        HostConfigLines lines = HostConfigLines.Read(yaml);
        int arbiter = IndexOfTopLevelKey(lines, "arbiter");
        if (arbiter < 0)
        {
            if (lines.Count > 0 && lines[^1].Trim().Length > 0)
                lines.Add(string.Empty);

            lines.Add("arbiter:");
            lines.Add(DefaultIndent + "enabled: true");
            lines.Add(DefaultIndent + "provider:");
            lines.Add(DefaultIndent + DefaultIndent + "kind: " + kind);
            return lines.ToText();
        }

        int blockEnd = EndOfBlock(lines, arbiter);
        string blockIndent = BlockIndent(lines, arbiter, blockEnd);
        (int provider, string providerIndent) = FindProviderKey(lines, arbiter, blockEnd, blockIndent);

        if (provider < 0)
        {
            int anchor = FindArbiterAnchor(lines, arbiter, blockEnd, blockIndent);
            lines.Insert(anchor + 1, blockIndent + "provider:");
            lines.Insert(anchor + 2, blockIndent + DefaultIndent + "kind: " + kind);
            return lines.ToText();
        }

        (string providerValue, _) = SplitScalarAndSuffix(ProviderRest(lines[provider]));

        // A hash where the value would start is a comment, not a value: 'provider: # note'
        // is an empty block key and the kind can be inserted beneath it.
        if (HoldsScalarValue(providerValue))
        {
            throw new InvalidDataException(
                "arbiter.provider holds a scalar or flow mapping, not a block mapping. " +
                "Replace it with a block mapping (provider: followed by indented keys) before " +
                "setting the provider kind — rewriting it as a block would silently drop the " +
                "existing value.");
        }

        int providerEnd = EndOfProviderBlock(lines, provider, providerIndent);
        string subIndent = ProviderChildIndent(lines, provider, providerEnd, providerIndent);

        for (int i = provider + 1; i < providerEnd; i++)
        {
            if (!TrySplitKeyedLine(lines[i], "kind", out string lineIndent, out string prefix, out string rest))
                continue;

            // Only a direct child of the provider block uses its computed sub-indent.
            // A deeper 'kind:' belongs to a nested mapping (options.kind) and must not be
            // mistaken for provider.kind.
            if (!string.Equals(lineIndent, subIndent, StringComparison.Ordinal))
                continue;

            (string value, string suffix) = SplitScalarAndSuffix(rest);
            if (string.Equals(UnquoteScalar(value), kind, StringComparison.Ordinal))
                return yaml;

            string separator = prefix.EndsWith(':') ? " " : string.Empty;
            lines[i] = prefix + separator + kind + suffix;
            return lines.ToText();
        }

        lines.Insert(provider + 1, subIndent + "kind: " + kind);
        return lines.ToText();
    }

    /// <summary>
    /// The <c>provider:</c> key of the arbiter block, or a negative index with the block's own
    /// indent when the block holds none.
    /// </summary>
    private static (int Index, string Indent) FindProviderKey(
        HostConfigLines lines,
        int arbiter,
        int blockEnd,
        string blockIndent)
    {
        for (int i = arbiter + 1; i < blockEnd; i++)
        {
            if (!TrySplitKeyedLine(lines[i], "provider", out string lineIndent, out _, out _)
                || !string.Equals(lineIndent, blockIndent, StringComparison.Ordinal))
                continue;

            return (i, lineIndent);
        }

        return (-1, blockIndent);
    }

    /// <summary>
    /// The line a new <c>provider:</c> key is inserted after: the block's <c>enabled:</c> key when
    /// it has one, else the <c>arbiter:</c> key itself.
    /// </summary>
    private static int FindArbiterAnchor(
        HostConfigLines lines,
        int arbiter,
        int blockEnd,
        string blockIndent)
    {
        int anchor = arbiter;
        for (int i = arbiter + 1; i < blockEnd; i++)
        {
            if (TrySplitKeyedLine(lines[i], "enabled", out string lineIndent, out _, out _)
                && string.Equals(lineIndent, blockIndent, StringComparison.Ordinal))
            {
                anchor = i;
                break;
            }
        }

        return anchor;
    }

    /// <summary>
    /// True when a <c>provider:</c> value carries something this type cannot keep — a scalar or a
    /// flow mapping — so the edit is refused rather than silently dropped.
    /// </summary>
    private static bool HoldsScalarValue(string value) =>
        value.Trim().Length > 0 && value.TrimStart()[0] != '#';

    /// <summary>
    /// The first line after the provider block ends, or the end of the file: the block runs until
    /// a line that is not indented deeper than the provider key.
    /// </summary>
    private static int EndOfProviderBlock(
        HostConfigLines lines,
        int provider,
        string providerIndent)
    {
        int providerEnd = lines.Count;
        for (int i = provider + 1; i < lines.Count; i++)
        {
            string line = lines[i];
            if (line.Trim().Length == 0 || line.TrimStart()[0] == '#')
                continue;

            if (LeadingWhitespace(line).Length <= providerIndent.Length)
            {
                providerEnd = i;
                break;
            }
        }

        return providerEnd;
    }

    /// <summary>
    /// The indent the provider's children actually use, from the shallowest real line, falling
    /// back to the provider indent plus two spaces for a block that still holds none.
    /// </summary>
    private static string ProviderChildIndent(
        HostConfigLines lines,
        int provider,
        int providerEnd,
        string providerIndent)
    {
        int shallowest = int.MaxValue;
        for (int i = provider + 1; i < providerEnd; i++)
        {
            string line = lines[i];
            if (line.Trim().Length == 0 || line.TrimStart()[0] == '#')
                continue;

            int length = LeadingWhitespace(line).Length;
            if (length > providerIndent.Length && length < shallowest)
                shallowest = length;
        }

        return shallowest == int.MaxValue ? providerIndent + "  " : new string(' ', shallowest);
    }

    private static string ProviderRest(string providerLine)
    {
        if (TrySplitKeyedLine(providerLine, "provider", out _, out _, out string rest))
            return rest;

        return string.Empty;
    }

    private static int IndexOfTopLevelKey(HostConfigLines lines, string name)
    {
        for (int i = 0; i < lines.Count; i++)
        {
            if (IsTopLevelKey(lines[i], name))
                return i;
        }

        return -1;
    }

    private static bool IsTopLevelKey(string line, string name)
    {
        string text = line.Length > 0 && line[0] == '\uFEFF' ? line[1..] : line;
        if (text.Length == 0 || text[0] == ' ' || text[0] == '\t' || text[0] == '#')
            return false;

        if (!text.StartsWith(name, StringComparison.Ordinal))
            return false;

        int i = name.Length;
        if (i < text.Length && text[i] != ' ' && text[i] != '\t' && text[i] != ':' && text[i] != '#')
            return false;

        while (i < text.Length && (text[i] == ' ' || text[i] == '\t'))
            i++;

        if (i >= text.Length || text[i] != ':')
            return false;

        i++;
        while (i < text.Length && (text[i] == ' ' || text[i] == '\t'))
            i++;

        return i >= text.Length || text[i] == '#';
    }

    private static string LeadingWhitespace(string line)
    {
        int i = 0;
        while (i < line.Length && (line[i] == ' ' || line[i] == '\t'))
            i++;

        return line[..i];
    }

    private static bool TrySplitKeyedLine(
        string line,
        string name,
        out string indent,
        out string prefix,
        out string rest)
    {
        indent = string.Empty;
        prefix = string.Empty;
        rest = string.Empty;

        string trimmed = line.TrimStart(' ', '\t');
        if (trimmed.StartsWith('#'))
            return false;

        indent = line[..(line.Length - trimmed.Length)];
        int keyLength;
        if (trimmed.StartsWith("\"" + name + "\"", StringComparison.Ordinal) ||
            trimmed.StartsWith("'" + name + "'", StringComparison.Ordinal))
        {
            keyLength = name.Length + 2;
        }
        else if (trimmed.StartsWith(name, StringComparison.Ordinal))
        {
            keyLength = name.Length;
        }
        else
        {
            return false;
        }

        int i = keyLength;
        if (i < trimmed.Length && trimmed[i] != ' ' && trimmed[i] != '\t' && trimmed[i] != ':')
            return false;

        while (i < trimmed.Length && (trimmed[i] == ' ' || trimmed[i] == '\t'))
            i++;

        if (i >= trimmed.Length || trimmed[i] != ':')
            return false;

        i++;
        int valueStart = i;
        while (valueStart < trimmed.Length && (trimmed[valueStart] == ' ' || trimmed[valueStart] == '\t'))
            valueStart++;

        prefix = indent + trimmed[..valueStart];
        rest = trimmed[valueStart..];
        return true;
    }

    private static string UnquoteScalar(string value)
    {
        string trimmed = value.Trim();
        if (trimmed.Length >= 2 && trimmed[0] == '\'' && trimmed[^1] == '\'')
            return trimmed[1..^1].Replace("''", "'", StringComparison.Ordinal);

        if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"')
            return trimmed[1..^1];

        return trimmed;
    }

    /// <summary>
    /// A host configuration read as lines, each carrying the line break that ended it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Split on <c>'\n'</c> alone, a document written with lone CR endings is one long line, and
    /// every key this type looks for in column zero is looked for where the file does not have
    /// it: the <c>ontology:</c> block goes unfound, a second one is appended, and YAML refuses to
    /// load the result at all. A lone CR is a line break to YAML, so it has to be one here too.
    /// </para>
    /// <para>
    /// Each line keeps its own terminator rather than one style for the document, because this
    /// type edits a line and has no business normalizing the rest of an operator's file — the
    /// diff would show changes nobody made. Only the lines this tool adds take a new terminator,
    /// and they take the document's dominant style.
    /// </para>
    /// </remarks>
    private sealed class HostConfigLines
    {
        private readonly List<string> _content = [];
        private readonly List<string> _terminators = [];
        private readonly string _newline;

        private HostConfigLines(string newline)
        {
            _newline = newline;
        }

        public int Count => _content.Count;

        public string this[int index]
        {
            get => _content[index];
            set => _content[index] = value;
        }

        public static HostConfigLines Read(string text)
        {
            HostConfigLines lines = new(DetectNewline(text));

            int start = 0;
            for (int index = 0; index < text.Length; index++)
            {
                if (text[index] == '\r' && index + 1 < text.Length && text[index + 1] == '\n')
                {
                    lines.Append(text[start..index], "\r\n");
                    index++;
                    start = index + 1;
                    continue;
                }

                if (text[index] is '\r' or '\n')
                {
                    lines.Append(text[start..index], text[index].ToString());
                    start = index + 1;
                }
            }

            if (start < text.Length)
                lines.Append(text[start..], string.Empty);

            return lines;
        }

        public void Add(string line)
        {
            Terminate(_content.Count - 1);
            Append(line, _newline);
        }

        public void Insert(int index, string line)
        {
            Terminate(index - 1);
            AppendAt(index, line, _newline);
        }

        public void InsertRange(int index, IEnumerable<string> items)
        {
            Terminate(index - 1);
            foreach (string item in items)
            {
                AppendAt(index, item, _newline);
                index++;
            }
        }

        public void RemoveAt(int index)
        {
            if (index >= 0 && index < _content.Count)
            {
                _content.RemoveAt(index);
                _terminators.RemoveAt(index);
            }
        }

        public string ToText()
        {
            StringBuilder text = new();
            for (int index = 0; index < _content.Count; index++)
            {
                text.Append(_content[index]).Append(_terminators[index]);
            }

            return text.ToString();
        }

        private void Append(string content, string terminator)
        {
            _content.Add(content);
            _terminators.Add(terminator);
        }

        private void AppendAt(int index, string content, string terminator)
        {
            _content.Insert(index, content);
            _terminators.Insert(index, terminator);
        }

        /// <summary>
        /// Gives the line at <paramref name="index"/> the document's line break when it has none.
        /// A line added below one that ended the file — no break after it — would otherwise join
        /// that line rather than follow it.
        /// </summary>
        private void Terminate(int index)
        {
            if (index >= 0 && index < _terminators.Count && _terminators[index].Length == 0)
                _terminators[index] = _newline;
        }
    }
}
