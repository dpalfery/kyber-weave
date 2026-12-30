using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using KyberWeave.Arbiter.Hooks;
using KyberWeave.Core.Squad.Rendering;

namespace KyberWeave.Core.Squad.Deployment;

/// <summary>
/// Splices Squad's hook entries into the shared hook files the user also owns, without
/// disturbing the user's entries.
/// </summary>
/// <remarks>
/// JSON hook files carry no comments, so markers in the style of the Config Reg block cannot
/// be used (D25). Ownership is by command signature instead:
/// <c>kyber-weave-arbiter hook --harness &lt;h&gt;</c> or <c>kyber-weave-arbiter worker-guard --harness &lt;h&gt;</c>. Antigravity is the exception — Squad
/// owns the whole top-level <c>kyber-arbiter</c> group, since top-level keys there are group
/// names and any unknown key would read as another group.
/// </remarks>
public static class SquadHookJsonBlock
{
    private const string CommandPrefix = "kyber-weave-arbiter hook --harness ";

    /// <summary>The worker guard's command, which Squad also owns: <c>kyber-weave-arbiter worker-guard --harness &lt;h&gt;</c>.</summary>
    private const string WorkerGuardPrefix = "kyber-weave-arbiter worker-guard --harness ";

    private const string AntigravityGroupKey = "kyber-arbiter";

    private const string PreToolUseContainer = "PreToolUse";

    private const string PostToolUseContainer = "PostToolUse";

    // Factory's launch-time PostToolUse carries no worker report, so the Arbiter reads the
    // report on this container. Claude Code fires SubagentStop too, with no matcher, and its
    // entry is what closes a dispatch whose return hook timed out.
    private const string SubagentStopContainer = "SubagentStop";

    // Factory's worker guard joins session events, because a tool-call payload names no calling
    // subagent. The listener learns a child from its session start and forgets it at the end.
    private const string SessionStartContainer = "SessionStart";

    private const string SessionEndContainer = "SessionEnd";

    private static readonly string[] PreAndPostContainers = [PreToolUseContainer, PostToolUseContainer];

    /// <summary>Claude's containers: the two tool hooks and the matcher-less sub-agent stop.</summary>
    private static readonly string[] ClaudeContainers =
        [PreToolUseContainer, PostToolUseContainer, SubagentStopContainer];

    private static readonly string[] AllContainers =
        [PreToolUseContainer, PostToolUseContainer, SubagentStopContainer, SessionStartContainer, SessionEndContainer];

    /// <summary>The Factory containers Squad writes only when it has an entry for them.</summary>
    private static readonly string[] OptionalFactoryContainers =
        [SubagentStopContainer, SessionStartContainer, SessionEndContainer];

    /// <summary>The Claude containers Squad adds only when it has an entry for them.</summary>
    private static readonly string[] OptionalClaudeContainers = [SubagentStopContainer];

    // The lower-case spellings a Claude settings file held before the PascalCase fix.
    private static readonly string[] LegacyClaudeContainers = ["preToolUse", "postToolUse"];

    // Cursor's own spellings, which Squad writes into a new file.
    private static readonly string[] CursorContainers = ["preToolUse", "postToolUse"];

    private const string MissingReason = "missing";

    private const string ModifiedReason = "modified";

    // The relaxed encoder keeps the user's own text byte-faithful in the file (&&, quotes,
    // angle brackets and non-ASCII would otherwise be rewritten as \uXXXX escapes). The
    // digest stays on the default encoder inside CanonicalDigest, so recorded digests
    // never depend on how the file was written.
    private static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>The hook file owned through this format, as a portable relative path.</summary>
    public static string RelativePath(SquadHookBlockFormat format) =>
        format switch
        {
            SquadHookBlockFormat.Cursor => ".cursor/hooks.json",
            SquadHookBlockFormat.Codex => ".codex/hooks.json",
            SquadHookBlockFormat.Factory => ".factory/hooks.json",
            SquadHookBlockFormat.Devin => ".devin/hooks.v1.json",
            SquadHookBlockFormat.Antigravity => ".agents/hooks.json",
            SquadHookBlockFormat.Claude => "settings.json",
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unknown hook block format."),
        };

    /// <summary>
    /// Resolves the hook-file shape of one receipt-owned block, reading the receipt that recorded
    /// it rather than a render that may no longer exist.
    /// </summary>
    /// <remarks>
    /// The recorded target decides the shape first: four of the six formats write the same bare
    /// <c>hooks.json</c> beneath their own global root, so under global scope the path names the
    /// file but cannot name the format (global block identity plan, D8). A target that owns no
    /// shared hook file falls through to the per-format portable path, which is the
    /// project- and instance-scope shape where the path alone is unique. A corrupt record —
    /// a target whose own shape names a different path than the one recorded — fails closed
    /// instead of resolving, so status, doctor and uninstall report the corrupt receipt
    /// rather than operating on the wrong shape.
    /// </remarks>
    /// <returns><see langword="true"/> when the block's shape is known; otherwise <see langword="false"/>.</returns>
    public static bool TryResolveFormat(SquadOwnedBlock block, out SquadHookBlockFormat format)
    {
        ArgumentNullException.ThrowIfNull(block);

        SquadHookBlockFormat? ownedByTarget = SquadTargetCatalog.TryResolve(block.Target, out SquadTarget target)
            ? FormatOwnedBy(target)
            : null;
        if (ownedByTarget is { } known)
        {
            string expectedPath = RelativePath(known);
            string expectedFileName = Path.GetFileName(expectedPath);
            string recordedFileName = Path.GetFileName(block.RelativePath);
            bool fileNameMatchesOwnShape =
                string.Equals(recordedFileName, expectedFileName, StringComparison.OrdinalIgnoreCase);
            bool pathMatchesOwnShape =
                string.Equals(block.RelativePath, expectedPath, StringComparison.OrdinalIgnoreCase);
            if (fileNameMatchesOwnShape && (pathMatchesOwnShape || !block.RelativePath.Contains('/', StringComparison.Ordinal)))
            {
                format = known;
                return true;
            }

            format = default;
            return false;
        }

        foreach (SquadHookBlockFormat candidate in Enum.GetValues<SquadHookBlockFormat>())
        {
            if (string.Equals(RelativePath(candidate), block.RelativePath, StringComparison.OrdinalIgnoreCase))
            {
                format = candidate;
                return true;
            }
        }

        format = default;
        return false;
    }

    /// <summary>Whether a hook entry (or group) is one of Squad's, by command signature.</summary>
    /// <remarks>
    /// Cursor entries are flat and carry their own command. Codex, Factory and Devin entries
    /// are matcher groups, Squad's only when every hook in the group carries the signature —
    /// a group mixing Squad and user hooks stays user content. Antigravity is owned by key,
    /// so any group value presented for that format is Squad's.
    /// </remarks>
    public static bool IsSquadEntry(SquadHookBlockFormat format, JsonNode? node)
    {
        if (node is not JsonObject obj)
        {
            return false;
        }

        if (format == SquadHookBlockFormat.Antigravity)
        {
            return true;
        }

        if (format is SquadHookBlockFormat.Cursor or SquadHookBlockFormat.Claude)
        {
            if (obj["hooks"] is JsonArray cursorHooks)
            {
                return cursorHooks.Count > 0
                    && cursorHooks.All(hook => hook is JsonObject hookObj
                        && HasSignature(hookObj["command"], Harness(format)));
            }

            return HasSignature(obj["command"], Harness(format));
        }

        return obj["hooks"] is JsonArray hooks
            && hooks.Count > 0
            && hooks.All(hook => hook is JsonObject hookObj && HasSignature(hookObj["command"], Harness(format)));
    }

    /// <summary>The canonical digest of one owned entry: SHA-256 of its compact JSON.</summary>
    public static string CanonicalDigest(JsonNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(node.ToJsonString())));
    }

    /// <summary>
    /// Whether <paramref name="json"/> holds nothing except what Squad itself writes into a new hook file:
    /// the format's minimal document and Squad's own hook containers, empty.
    /// </summary>
    /// <remarks>
    /// Removing Squad's hooks deletes a file Squad created only when this is true, and some of these files are
    /// the harness's whole settings file. Anything unrecognized is therefore the user's content and answers false:
    /// another top-level key, another hook container even when empty, or a value of an unexpected shape.
    /// Content that is not a JSON object gets no answer: the call throws, so no caller can delete on it.
    /// </remarks>
    /// <exception cref="JsonException">The content is not valid JSON.</exception>
    /// <exception cref="InvalidOperationException">The root is not a JSON object.</exception>
    public static bool IsEmpty(SquadHookBlockFormat format, string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return true;
        }

        JsonObject minimal = MinimalDocument(format);
        return ParseObject(json).All(property => property.Key switch
        {
            "hooks" when minimal.ContainsKey("hooks") =>
                property.Value is JsonObject hooks && hooks.All(child => IsEmptySquadContainer(format, child)),
            _ when minimal.TryGetPropertyValue(property.Key, out JsonNode? written) =>
                JsonNode.DeepEquals(property.Value, written),
            // Only formats that keep containers at the root. Squad creates a Cursor file with its containers
            // under "hooks", so root-level ones are the user's and the file is kept.
            _ => !minimal.ContainsKey("hooks") && IsEmptySquadContainer(format, property),
        });
    }

    /// <summary>
    /// Whether a property is one of the format's own hook containers holding no entry. Names match exactly: a
    /// spelling Squad never wrote is the user's content. Cursor is read in both casings, and older Claude files
    /// hold the two lower-case tool containers.
    /// </summary>
    private static bool IsEmptySquadContainer(SquadHookBlockFormat format, KeyValuePair<string, JsonNode?> property)
    {
        string[] names = format switch
        {
            SquadHookBlockFormat.Antigravity => [],
            SquadHookBlockFormat.Claude => [.. ClaudeContainers, .. LegacyClaudeContainers],
            SquadHookBlockFormat.Cursor => [.. PreAndPostContainers, .. CursorContainers],
            _ => RootContainerNames(format),
        };
        return property.Value is JsonArray { Count: 0 } && names.Contains(property.Key, StringComparer.Ordinal);
    }

    /// <summary>
    /// Reports owned entries whose digest differs from <paramref name="expectedDigests"/>, or
    /// which are missing from <paramref name="currentJson"/> (Req 8.4).
    /// </summary>
    public static IReadOnlyList<SquadHookDrift> FindDrift(
        SquadHookBlockFormat format,
        string currentJson,
        IReadOnlyDictionary<string, string> expectedDigests)
    {
        ArgumentNullException.ThrowIfNull(expectedDigests);
        _ = RelativePath(format);

        JsonObject root = ParseObject(currentJson);
        List<SquadHookDrift> drift = [];
        Dictionary<string, HashSet<int>> claimed = new(StringComparer.Ordinal);
        List<UnanchoredEntry> unanchored = [];

        // Pass one claims every recorded index whose digest still matches where it was
        // recorded. Anchoring all of them before any re-anchor is what keeps two
        // identical twins from covering for each other: interleaved, the surviving twin
        // claimed the slot its edited sibling was recorded at, and the edit read as a
        // move rather than as damage.
        foreach ((string pointer, string digest) in expectedDigests)
        {
            JsonNode? node = ResolvePointer(root, pointer);
            bool hasContainer = TrySplitPointer(pointer, out string containerPointer, out int recordedIndex);
            if (node is not null
                && string.Equals(CanonicalDigest(node), digest, StringComparison.Ordinal))
            {
                if (hasContainer)
                {
                    ClaimedIn(claimed, containerPointer).Add(recordedIndex);
                }

                continue;
            }

            if (hasContainer)
            {
                unanchored.Add(new UnanchoredEntry(pointer, containerPointer, digest, node is null));
                continue;
            }

            drift.Add(new SquadHookDrift(pointer, node is null ? MissingReason : ModifiedReason));
        }

        // Pass two re-anchors only what pass one left unaccounted for, and only against
        // indices no pass-one claim took. A user who inserts a hook ahead of Squad's
        // shifts every entry, and reading that as drift would also stop `squad update`
        // from ever refreshing them.
        foreach (UnanchoredEntry entry in unanchored)
        {
            if (TryReanchor(format, root, claimed, entry))
            {
                continue;
            }

            drift.Add(new SquadHookDrift(entry.Pointer, entry.WasMissing ? MissingReason : ModifiedReason));
        }

        return drift;
    }

    /// <summary>
    /// Re-anchors one unanchored entry to an unclaimed index of its container, trying each spelling
    /// of that container, and claims the index it lands on. A receipt recorded before the PascalCase
    /// migration names a lower-case container that now sits under its PascalCase name, so it reads
    /// as moved rather than missing.
    /// </summary>
    private static bool TryReanchor(
        SquadHookBlockFormat format,
        JsonObject root,
        Dictionary<string, HashSet<int>> claimed,
        UnanchoredEntry entry)
    {
        foreach (string spelling in ContainerSpellings(format, entry.ContainerPointer))
        {
            if (ResolvePointer(root, spelling) is not JsonArray container)
            {
                continue;
            }

            HashSet<int> taken = ClaimedIn(claimed, spelling);
            int found = IndexOfUnclaimedDigest(container, entry.Digest, taken);
            if (found >= 0)
            {
                taken.Add(found);
                return true;
            }
        }

        return false;
    }

    /// <summary>The spellings one container pointer may be written under. Only Claude has two.</summary>
    private static string[] ContainerSpellings(SquadHookBlockFormat format, string containerPointer)
    {
        if (format != SquadHookBlockFormat.Claude)
        {
            return [containerPointer];
        }

        return containerPointer switch
        {
            "/hooks/PreToolUse" or "/hooks/preToolUse" => ["/hooks/PreToolUse", "/hooks/preToolUse"],
            "/hooks/PostToolUse" or "/hooks/postToolUse" => ["/hooks/PostToolUse", "/hooks/postToolUse"],
            _ => [containerPointer],
        };
    }

    /// <summary>A recorded entry whose digest did not match the index it was recorded at.</summary>
    private readonly record struct UnanchoredEntry(
        string Pointer,
        string ContainerPointer,
        string Digest,
        bool WasMissing);

    private static HashSet<int> ClaimedIn(Dictionary<string, HashSet<int>> claimed, string containerPointer)
    {
        if (!claimed.TryGetValue(containerPointer, out HashSet<int>? taken))
        {
            taken = [];
            claimed[containerPointer] = taken;
        }

        return taken;
    }

    private static int IndexOfUnclaimedDigest(JsonArray container, string digest, HashSet<int> taken)
    {
        for (int index = 0; index < container.Count; index++)
        {
            if (!taken.Contains(index)
                && container[index] is JsonNode candidate
                && string.Equals(CanonicalDigest(candidate), digest, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return -1;
    }

    private static bool TrySplitPointer(string pointer, out string containerPointer, out int index)
    {
        int slash = pointer.LastIndexOf('/');
        if (slash > 0
            && int.TryParse(
                pointer.AsSpan(slash + 1),
                System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture,
                out index))
        {
            containerPointer = pointer[..slash];
            return true;
        }

        containerPointer = string.Empty;
        index = -1;
        return false;
    }

    public static void RefuseForeignSubagentStop(SquadHookBlockFormat format, IReadOnlyList<JsonNode>? subagentStop)
    {
        if (!SupportsSubagentStop(format) && subagentStop is { Count: > 0 })
        {
            throw new InvalidOperationException(
                $"Only the Factory and Claude hook files hold SubagentStop entries; '{Harness(format)}' does not.");
        }
    }

    /// <summary>Whether a format's hook file holds the matcher-less <c>SubagentStop</c> container.</summary>
    public static bool SupportsSubagentStop(SquadHookBlockFormat format) =>
        format is SquadHookBlockFormat.Factory or SquadHookBlockFormat.Claude;

    /// <summary>
    /// Refuses a session-event entry for a format whose file never holds one. Factory alone runs the worker guard
    /// from session events, because its tool-call payload names no calling subagent.
    /// </summary>
    public static void RefuseForeignSessionEvents(
        SquadHookBlockFormat format,
        IReadOnlyList<JsonNode>? sessionStart,
        IReadOnlyList<JsonNode>? sessionEnd)
    {
        if (format != SquadHookBlockFormat.Factory
            && ((sessionStart?.Count ?? 0) > 0 || (sessionEnd?.Count ?? 0) > 0))
        {
            throw new InvalidOperationException(
                $"Only the Factory hook file holds SessionStart and SessionEnd entries; '{Harness(format)}' does not.");
        }
    }

    /// <summary>
    /// Splices Squad's entries into hook-file <paramref name="existing"/> content without
    /// touching the disk: the single implementation behind both <c>SquadHookJsonFile.SpliceFile</c> and
    /// the deployment plan, so a dry run and a real install can never disagree. A missing
    /// or blank file starts from the format's minimal document. Throws
    /// <see cref="JsonException"/> or <see cref="InvalidOperationException"/> when the
    /// content is not a usable hook file, leaving the caller to decide how to report it.
    /// </summary>
    /// <remarks>
    /// <paramref name="subagentStop"/> is accepted for Factory and Claude only. Every other format keeps
    /// its two containers, so its file bytes never change; a non-empty list for any other
    /// format is a caller bug and is refused rather than silently dropped.
    /// </remarks>
    public static (string Content, IReadOnlyList<SquadHookOwnedEntry> Owned) SpliceContent(
        SquadHookBlockFormat format,
        string? existing,
        IReadOnlyList<JsonNode> preToolUse,
        IReadOnlyList<JsonNode> postToolUse,
        IReadOnlyList<JsonNode>? subagentStop = null,
        IReadOnlyList<JsonNode>? sessionStart = null,
        IReadOnlyList<JsonNode>? sessionEnd = null)
    {
        ArgumentNullException.ThrowIfNull(preToolUse);
        ArgumentNullException.ThrowIfNull(postToolUse);

        RefuseForeignSubagentStop(format, subagentStop);
        RefuseForeignSessionEvents(format, sessionStart, sessionEnd);
        IReadOnlyList<JsonNode> stop = subagentStop ?? [];
        IReadOnlyList<JsonNode> start = sessionStart ?? [];
        IReadOnlyList<JsonNode> end = sessionEnd ?? [];

        JsonObject root = ParseOrMinimal(format, existing);
        List<SquadHookOwnedEntry> owned = [];

        if (format == SquadHookBlockFormat.Antigravity)
        {
            root.Remove(AntigravityGroupKey);
            if (preToolUse.Count > 0 || postToolUse.Count > 0)
            {
                JsonObject group = new JsonObject
                {
                    ["PreToolUse"] = ProjectedArray(format, preToolUse),
                    ["PostToolUse"] = ProjectedArray(format, postToolUse),
                };
                root[AntigravityGroupKey] = group;
                CollectOwned(group, $"/{AntigravityGroupKey}", owned);
            }
        }
        else
        {
            // Only the containers that are optional for the format are created when there is an entry to
            // write, so a file that never had one gains no key.
            IReadOnlyList<string> optional = OptionalContainers(format);
            JsonObject? optionalParent = format switch
            {
                SquadHookBlockFormat.Factory => root,
                SquadHookBlockFormat.Claude => root["hooks"] as JsonObject,
                _ => null,
            };
            HashSet<string> hadOptional = optionalParent is null
                ? []
                : [.. optional.Where(optionalParent.ContainsKey)];
            if (format == SquadHookBlockFormat.Claude)
            {
                RemoveSquadFromLegacyClaudeContainers(root, dropEmptied: true);
            }

            List<(string Pointer, JsonArray Array)> containers = OwnedArrays(format, root, create: true);
            // Positional with the containers OwnedArrays returns: create: true yields every
            // container the format holds, in the order listed in RootContainerNames (or the
            // Claude containers for that shape).
            IReadOnlyList<JsonNode>[] managed = format switch
            {
                SquadHookBlockFormat.Factory => [preToolUse, postToolUse, stop, start, end],
                SquadHookBlockFormat.Claude => [preToolUse, postToolUse, stop],
                _ => [preToolUse, postToolUse],
            };
            for (int i = 0; i < containers.Count; i++)
            {
                (string pointer, JsonArray array) = containers[i];
                RemoveSquadEntries(format, array);

                foreach (JsonNode entry in managed[i])
                {
                    JsonNode projected = ProjectEntry(format, entry);
                    array.Add(projected);
                    string entryPointer = $"{pointer}/{array.Count - 1}";
                    owned.Add(new SquadHookOwnedEntry(entryPointer, CanonicalDigest(projected)));
                }
            }

            // Re-resolved: a file with no hooks object yet gained one above.
            JsonObject? writtenOptionalParent = format switch
            {
                SquadHookBlockFormat.Factory => root,
                SquadHookBlockFormat.Claude => root["hooks"] as JsonObject,
                _ => null,
            };
            if (writtenOptionalParent is not null)
            {
                foreach (string name in optional)
                {
                    if (!hadOptional.Contains(name) && writtenOptionalParent[name] is JsonArray { Count: 0 })
                    {
                        writtenOptionalParent.Remove(name);
                    }
                }
            }

            if (format == SquadHookBlockFormat.Cursor && !root.ContainsKey("version"))
            {
                root["version"] = 1;
            }
        }

        return (Serialize(root), owned);
    }

    /// <summary>
    /// Removes Squad's entries from hook-file <paramref name="existing"/> content without
    /// touching the disk, restoring the user's content. Same failure contract as
    /// <see cref="SpliceContent"/>. A container this call empties is dropped, and so is a
    /// <c>hooks</c> object that ends empty; containers the user left empty are kept.
    /// </summary>
    public static string RemoveContent(SquadHookBlockFormat format, string? existing)
    {
        JsonObject root = ParseOrMinimal(format, existing);

        if (format == SquadHookBlockFormat.Antigravity)
        {
            root.Remove(AntigravityGroupKey);
        }
        else
        {
            bool hooksHeldEntries = root["hooks"] is JsonObject { Count: > 0 };
            if (format == SquadHookBlockFormat.Claude)
            {
                RemoveSquadFromLegacyClaudeContainers(root, dropEmptied: true);
            }

            foreach ((_, JsonArray array) in OwnedArrays(format, root, create: false))
            {
                bool hadEntries = array.Count > 0;
                RemoveSquadEntries(format, array);
                if (hadEntries && array.Count == 0 && array.Parent is JsonObject container)
                {
                    container.Remove(container.First(child => ReferenceEquals(child.Value, array)).Key);
                }
            }

            if (hooksHeldEntries && root["hooks"] is JsonObject { Count: 0 })
            {
                root.Remove("hooks");
            }
        }

        return Serialize(root);
    }

    /// <summary>
    /// The file's text with Squad's entries cut down to what a render writes with the Arbiter off: the dispatch hook, on
    /// <c>PreToolUse</c> alone for Claude and on <c>PostToolUse</c> too for Factory. Only those two blocks hold more
    /// than that with the Arbiter on. User entries are untouched.
    /// </summary>
    /// <param name="format">The shared hook-file shape.</param>
    /// <param name="existing">The file's text.</param>
    /// <param name="removedDigests">Takes the digest of every entry removed, so its ownership record can be dropped.</param>
    /// <returns>The new text, or <paramref name="existing"/> itself when nothing was removed.</returns>
    public static string RemoveArbiterOnlyContent(
        SquadHookBlockFormat format, string existing, ICollection<string>? removedDigests = null)
    {
        ArgumentNullException.ThrowIfNull(existing);

        string? dispatchMatcher = format switch
        {
            SquadHookBlockFormat.Factory => FactoryRenderer.ArbiterMatcher,
            SquadHookBlockFormat.Claude => ClaudeRenderer.DispatchMatcher,
            _ => null,
        };
        if (dispatchMatcher is null)
        {
            return existing;
        }

        JsonObject root = ParseOrMinimal(format, existing);
        JsonObject containers = root["hooks"] as JsonObject ?? root;
        bool removed = false;
        foreach ((string name, JsonNode? node) in containers.ToList())
        {
            if (node is not JsonArray array)
            {
                continue;
            }

            bool dispatchContainer = format == SquadHookBlockFormat.Claude
                ? string.Equals(name, PreToolUseContainer, StringComparison.Ordinal)
                : PreAndPostContainers.Contains(name, StringComparer.Ordinal);
            int before = array.Count;
            for (int index = array.Count - 1; index >= 0; index--)
            {
                if (array[index] is not JsonObject entry
                    || !IsSquadEntry(format, entry)
                    || (dispatchContainer && IsDispatchHook(entry, dispatchMatcher)))
                {
                    continue;
                }

                removedDigests?.Add(CanonicalDigest(entry));
                array.RemoveAt(index);
                removed = true;
            }

            if (before > 0 && array.Count == 0)
            {
                containers.Remove(name);
            }
        }

        return removed ? Serialize(root) : existing;
    }

    private static bool IsDispatchHook(JsonObject entry, string dispatchMatcher) =>
        entry["matcher"] is JsonValue matcher
        && matcher.TryGetValue(out string? text)
        && string.Equals(text, dispatchMatcher, StringComparison.Ordinal)
        && entry["hooks"] is JsonArray hooks
        && hooks.All(hook => hook is JsonObject command
            && command["command"] is JsonValue value
            && value.TryGetValue(out string? line)
            && line.StartsWith(CommandPrefix, StringComparison.Ordinal));

    /// <summary>
    /// Removes Squad's entries from a container's array, keeping every user entry in its place.
    /// </summary>
    private static void RemoveSquadEntries(SquadHookBlockFormat format, JsonArray array)
    {
        for (int index = array.Count - 1; index >= 0; index--)
        {
            if (IsSquadEntry(format, array[index]))
            {
                array.RemoveAt(index);
            }
        }
    }

    /// <summary>
    /// Removes Squad's entries from the lower-case <c>preToolUse</c> and <c>postToolUse</c> containers
    /// a file written before the PascalCase fix holds. Claude Code never reads those, so they are
    /// retired here. When <paramref name="dropEmptied"/> is set, a container this removal leaves
    /// empty is deleted; one still holding user entries stays as the user wrote it.
    /// </summary>
    private static void RemoveSquadFromLegacyClaudeContainers(JsonObject root, bool dropEmptied)
    {
        if (root["hooks"] is not JsonObject hooks)
        {
            return;
        }

        foreach (string name in LegacyClaudeContainers)
        {
            if (hooks[name] is not JsonArray array)
            {
                continue;
            }

            bool hadEntries = array.Count > 0;
            RemoveSquadEntries(SquadHookBlockFormat.Claude, array);
            if (dropEmptied && hadEntries && array.Count == 0)
            {
                hooks.Remove(name);
            }
        }
    }

    private static void CollectOwned(JsonObject group, string prefix, List<SquadHookOwnedEntry> owned)
    {
        // Antigravity's group never holds SubagentStop, so this reads it as absent there.
        foreach (string container in AllContainers)
        {
            if (group[container] is JsonArray array)
            {
                for (int index = 0; index < array.Count; index++)
                {
                    if (array[index] is { } node)
                    {
                        owned.Add(new SquadHookOwnedEntry($"{prefix}/{container}/{index}", CanonicalDigest(node)));
                    }
                }
            }
        }
    }

    private static List<(string Pointer, JsonArray Array)> OwnedArrays(
        SquadHookBlockFormat format, JsonObject root, bool create)
    {
        return format switch
        {
            SquadHookBlockFormat.Cursor => CursorArrays(root, create),
            SquadHookBlockFormat.Claude => ClaudeArrays(root, create),
            SquadHookBlockFormat.Codex => PrefixedArrays(root, "/hooks", create),
            SquadHookBlockFormat.Factory or SquadHookBlockFormat.Devin => RootArrays(format, root, create),
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unknown hook block format."),
        };
    }

    /// <summary>
    /// The containers a format's root holds, in the order Squad writes them. Devin shares the
    /// root shape with Factory but holds no SubagentStop, so only Factory gains the third name.
    /// </summary>
    private static string[] RootContainerNames(SquadHookBlockFormat format) =>
        format == SquadHookBlockFormat.Factory ? AllContainers : PreAndPostContainers;

    /// <summary>The containers each format adds only when it has an entry for them.</summary>
    private static IReadOnlyList<string> OptionalContainers(SquadHookBlockFormat format) => format switch
    {
        SquadHookBlockFormat.Factory => OptionalFactoryContainers,
        SquadHookBlockFormat.Claude => OptionalClaudeContainers,
        _ => [],
    };

    private static List<(string Pointer, JsonArray Array)> CursorArrays(JsonObject root, bool create)
    {
        bool hasRootArrays = root.ContainsKey("preToolUse") || root.ContainsKey("PreToolUse")
            || root.ContainsKey("postToolUse") || root.ContainsKey("PostToolUse");
        JsonObject hooks;
        string pointerPrefix;
        if (root["hooks"] is JsonObject nested)
        {
            hooks = nested;
            pointerPrefix = "/hooks/";
        }
        else if (hasRootArrays)
        {
            hooks = root;
            pointerPrefix = "/";
        }
        else if (create)
        {
            hooks = EnsureObject(root, "hooks");
            pointerPrefix = "/hooks/";
        }
        else
        {
            hooks = new JsonObject();
            pointerPrefix = "/hooks/";
        }

        List<(string Pointer, JsonArray Array)> containers = [];
        foreach ((string lowerName, string pascalName) in new[] { ("preToolUse", "PreToolUse"), ("postToolUse", "PostToolUse") })
        {
            string name = hooks.ContainsKey(pascalName) ? pascalName : lowerName;
            JsonArray? array = hooks[name] as JsonArray;
            if (array is null && hooks[name == lowerName ? pascalName : lowerName] is JsonArray alternate)
            {
                name = name == lowerName ? pascalName : lowerName;
                array = alternate;
            }

            if (array is null)
            {
                if (!create)
                {
                    continue;
                }

                if (hooks[name] is not null)
                {
                    throw new InvalidOperationException($"Hook container '{name}' must be a JSON array.");
                }

                array = [];
                hooks[name] = array;
            }

            containers.Add(($"{pointerPrefix}{name}", array));
        }

        return containers;
    }

    /// <summary>
    /// Claude Code reads only the PascalCase containers under <c>hooks</c>, so those are the only
    /// containers this shape owns: always the <c>hooks</c> object and <c>PreToolUse</c> and
    /// <c>PostToolUse</c>, plus the <c>SubagentStop</c> the stop hook is registered on. A lower-case
    /// spelling a file already holds is retired by the callers, not read here.
    /// </summary>
    private static List<(string Pointer, JsonArray Array)> ClaudeArrays(JsonObject root, bool create) =>
        PrefixedArrays(root, "/hooks", create, ClaudeContainers);

    private static List<(string Pointer, JsonArray Array)> PrefixedArrays(
        JsonObject root, string prefix, bool create, string[]? names = null)
    {
        JsonObject hooks = create ? EnsureObject(root, "hooks") : root["hooks"] as JsonObject ?? new JsonObject();
        return NamedArrays(hooks, prefix, create, names ?? PreAndPostContainers);
    }

    private static List<(string Pointer, JsonArray Array)> RootArrays(
        SquadHookBlockFormat format, JsonObject root, bool create) =>
        NamedArrays(root, string.Empty, create, RootContainerNames(format));

    private static List<(string Pointer, JsonArray Array)> NamedArrays(
        JsonObject parent, string prefix, bool create, IEnumerable<string> names)
    {
        List<(string Pointer, JsonArray Array)> containers = [];
        foreach (string name in names)
        {
            JsonArray? array = parent[name] as JsonArray;
            if (array is null)
            {
                if (!create)
                {
                    continue;
                }

                if (parent[name] is not null)
                {
                    throw new InvalidOperationException($"Hook container '{name}' must be a JSON array.");
                }

                array = [];
                parent[name] = array;
            }

            containers.Add(($"{prefix}/{name}", array));
        }

        return containers;
    }

    private static JsonObject EnsureObject(JsonObject parent, string name)
    {
        if (parent[name] is JsonObject existing)
        {
            return existing;
        }

        if (parent[name] is not null)
        {
            throw new InvalidOperationException($"Hook section '{name}' must be a JSON object.");
        }

        JsonObject created = new JsonObject();
        parent[name] = created;
        return created;
    }

    private static JsonObject ParseOrMinimal(SquadHookBlockFormat format, string? existing)
    {
        if (string.IsNullOrWhiteSpace(existing))
        {
            return MinimalDocument(format);
        }

        return ParseObject(existing);
    }

    private static JsonObject ParseObject(string json)
    {
        return JsonNode.Parse(json) as JsonObject
            ?? throw new InvalidOperationException("A hook file must be a JSON object at its root.");
    }

    private static JsonObject MinimalDocument(SquadHookBlockFormat format) =>
        format switch
        {
            SquadHookBlockFormat.Cursor => new JsonObject { ["version"] = 1, ["hooks"] = new JsonObject() },
            SquadHookBlockFormat.Codex or SquadHookBlockFormat.Claude => new JsonObject { ["hooks"] = new JsonObject() },
            SquadHookBlockFormat.Factory or SquadHookBlockFormat.Devin or SquadHookBlockFormat.Antigravity => new JsonObject(),
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unknown hook block format."),
        };

    /// <summary>Copies only the documented fields of a managed entry, dropping anything else.</summary>
    /// <remarks>
    /// The renderer may pass through richer shapes; the file carries only what the harness
    /// documents, and never a sentinel key (D25).
    /// </remarks>
    private static JsonNode ProjectEntry(SquadHookBlockFormat format, JsonNode entry)
    {
        if (entry is not JsonObject obj)
        {
            throw new InvalidOperationException("A managed hook entry must be a JSON object.");
        }

        if (format == SquadHookBlockFormat.Cursor && obj["hooks"] is null)
        {
            JsonObject projected = new();
            foreach (string field in new[] { "command", "matcher", "timeout", "failClosed" })
            {
                if (obj[field] is JsonNode value)
                {
                    projected[field] = value.DeepClone();
                }
            }

            return projected;
        }

        JsonObject group = new JsonObject();
        if (obj["matcher"] is JsonNode matcher)
        {
            group["matcher"] = matcher.DeepClone();
        }

        if (obj["hooks"] is JsonArray hooks)
        {
            JsonArray projectedHooks = new JsonArray();
            foreach (JsonNode? hook in hooks)
            {
                if (hook is not JsonObject hookObj)
                {
                    throw new InvalidOperationException("A managed hook entry must hold JSON objects.");
                }

                JsonObject projectedHook = new JsonObject();
                foreach (string field in new[] { "type", "command", "timeout" })
                {
                    if (hookObj[field] is JsonNode value)
                    {
                        projectedHook[field] = value.DeepClone();
                    }
                }

                projectedHooks.Add(projectedHook);
            }

            group["hooks"] = projectedHooks;
        }
        else if (obj["hooks"] is not null)
        {
            throw new InvalidOperationException("A managed matcher group must hold a 'hooks' array.");
        }

        return group;
    }

    private static JsonArray ProjectedArray(SquadHookBlockFormat format, IReadOnlyList<JsonNode> entries)
    {
        JsonArray array = new JsonArray();
        foreach (JsonNode entry in entries)
        {
            array.Add(ProjectEntry(format, entry));
        }

        return array;
    }

    private static JsonNode? ResolvePointer(JsonNode root, string pointer)
    {
        JsonNode? current = root;
        foreach (string raw in pointer.Split('/').Skip(1))
        {
            string segment = raw
                .Replace("~1", "/", StringComparison.Ordinal)
                .Replace("~0", "~", StringComparison.Ordinal);
            current = current switch
            {
                JsonObject obj => obj[segment],
                JsonArray arr when int.TryParse(
                    segment,
                    System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out int index)
                    && index >= 0 && index < arr.Count => arr[index],
                _ => null,
            };

            if (current is null)
            {
                return null;
            }
        }

        return current;
    }

    private static bool HasSignature(JsonNode? node, string harness)
    {
        if (node is not JsonValue value || !value.TryGetValue<string>(out string? command) || command is null)
        {
            return false;
        }

        if (string.Equals(command, CommandPrefix + harness, StringComparison.Ordinal)
            || string.Equals(command, CommandPrefix + harness + " --scope global", StringComparison.Ordinal)
            || string.Equals(command, WorkerGuardPrefix + harness, StringComparison.Ordinal))
        {
            return true;
        }

        int hookIndex = command.IndexOf("kyber-weave-arbiter hook", StringComparison.Ordinal);
        if (hookIndex >= 0)
        {
            string remainder = command[(hookIndex + "kyber-weave-arbiter hook".Length)..].Trim();
            if (string.Equals(remainder, "--harness " + harness, StringComparison.Ordinal)
                || string.Equals(remainder, "--harness " + harness + " --scope global", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    public static string Harness(SquadHookBlockFormat format) =>
        format switch
        {
            SquadHookBlockFormat.Cursor => HarnessRegistry.CursorToken,
            SquadHookBlockFormat.Claude => HarnessRegistry.ClaudeToken,
            SquadHookBlockFormat.Codex => HarnessRegistry.CodexToken,
            SquadHookBlockFormat.Factory => HarnessRegistry.FactoryToken,
            SquadHookBlockFormat.Devin => HarnessRegistry.DevinToken,
            SquadHookBlockFormat.Antigravity => HarnessRegistry.AntigravityToken,
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unknown hook block format."),
        };

    /// <summary>
    /// The shape that owns <paramref name="target"/>'s hooks, or <see langword="null"/> when the
    /// target keeps no shared hook file. The inverse of <see cref="Harness"/>, kept beside it so the
    /// two cannot drift apart.
    /// </summary>
    private static SquadHookBlockFormat? FormatOwnedBy(SquadTarget target) =>
        target switch
        {
            SquadTarget.Cursor => SquadHookBlockFormat.Cursor,
            SquadTarget.Claude => SquadHookBlockFormat.Claude,
            SquadTarget.Codex => SquadHookBlockFormat.Codex,
            SquadTarget.Factory => SquadHookBlockFormat.Factory,
            SquadTarget.Devin => SquadHookBlockFormat.Devin,
            SquadTarget.Antigravity => SquadHookBlockFormat.Antigravity,
            _ => null,
        };

    /// <summary>
    /// Parses and re-serializes hook-file content exactly as a splice or removal would, so a
    /// caller can tell "nothing of Squad's was in this file" apart from a real rewrite.
    /// </summary>
    public static string NormalizeContent(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        return Serialize(ParseObject(json));
    }

    private static string Serialize(JsonNode root) => root.ToJsonString(Indented) + "\n";
}
