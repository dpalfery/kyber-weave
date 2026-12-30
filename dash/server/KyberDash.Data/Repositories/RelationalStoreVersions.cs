namespace KyberDash.Data.Repositories;

/// <summary>The schema and detector generations this build writes and expects.</summary>
public static class RelationalStoreVersions
{
    /// <summary>Current normalized relational schema version stamped in <c>store_state</c>.</summary>
    /// <remarks>
    /// Version 30 adds <c>record_skill_listing</c>, the skills a harness listed to the agent on a
    /// record. The rebuild-and-re-ingest pattern applies, so every source is read again and its
    /// listings, invoked skills and tool schemas are stored by the current mappers.
    /// </remarks>
    public const int SchemaVersion = 30;

    /// <summary>Current detector generation stamped in <c>store_state</c>.</summary>
    /// <remarks>
    /// Generation 6: records read back carry their source name, so the projector's source rules
    /// (the Droid plugin/file split and the file-source twin collapses) apply again, and every
    /// projection built under generation 5's source-less hydration is rebuilt.
    /// Generation 7: records read back carry their stored skill listing, and hydration exposes the
    /// listing and the stored skill invocations to the inactive-skill-reference detector, so every
    /// Claude Code session's findings are rebuilt.
    /// Generation 8: Claude Code v2 transcript hydration adds streaming <c>message.id</c> coalescence,
    /// <c>tool_use</c> content parts, tail-only overflow measurement, <c>claude:compact_boundary</c>
    /// hydration, and <c>#agent-</c> subagent isolation, so projections built under generation 7 and
    /// earlier rebuild on upgrade.
    /// Generation 9: hydration exposes each stored tool input's fingerprint to the duplicate-call
    /// detector, so projections built under generation 8 and earlier rebuild their findings.
    /// </remarks>
    public const int DetectorVersion = 9;
}
