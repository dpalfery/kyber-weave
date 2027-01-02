using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Domain.Review.Evidence;

/// <summary>The JSON fields a source file reads, held against the JSON that was recorded from the real program.</summary>
/// <param name="Recordings">The recorded files.</param>
/// <param name="Read">How many different fields the code reads.</param>
/// <param name="NeverRecorded">The fields the code reads and no recording holds.</param>
/// <param name="NeverRead">The fields the recordings hold and the code never reads.</param>
public sealed record RecordedFields(
    IReadOnlyList<string> Recordings, int Read, IReadOnlyList<SourceName> NeverRecorded, IReadOnlyList<string> NeverRead);
