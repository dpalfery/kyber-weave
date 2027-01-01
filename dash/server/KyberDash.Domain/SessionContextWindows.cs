namespace KyberDash.Domain;

/// <summary>
/// The context size of each turn of one session and where the sizes came from: reported or declared by the tool, else
/// looked up in the public model list, else unknown.
/// </summary>
/// <remarks>
/// A session has one source, and a turn without a size is compared with the session's. So the list is used only when
/// the tool gave no size at all and the list knows every turn; otherwise a looked-up size could be shown as reported,
/// or a turn compared with the size of another model.
/// </remarks>
public class SessionContextWindows
{
    private readonly ReportedContextWindows reported;
    private readonly ModelWindowLookup? lookup;

    /// <summary>Works out the sizes of a session.</summary>
    /// <param name="records">Records of one session.</param>
    /// <param name="windows">Sizes of the public model list.</param>
    public SessionContextWindows(IReadOnlyList<CanonicalRecord> records, ModelWindowLookup windows)
    {
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(windows);

        reported = new ReportedContextWindows(records);
        Session = CanonPricing.ContextLimitOf(records);
        if (string.Equals(Session.ContextLimitSource, "default", StringComparison.Ordinal)
            && SizeOfFullestTurn(records, windows) is long size)
        {
            Session = new ContextWindowResult(size, CanonPricing.CatalogContextLimitSource);
            lookup = windows;
        }
    }

    /// <summary>The size in force on the fullest turn, and the source of every size of the session.</summary>
    public ContextWindowResult Session { get; }

    /// <summary>The turn's own size, or <see langword="null"/> when it has none and the session's applies.</summary>
    /// <param name="record">A model turn of the session.</param>
    public long? SizeOf(CanonicalRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return lookup is null ? reported.SizeOf(record) : LookUp(record, lookup);
    }

    private static long? SizeOfFullestTurn(IReadOnlyList<CanonicalRecord> records, ModelWindowLookup windows)
    {
        long? fullestSize = null;
        double fullest = -1;
        foreach (CanonicalRecord record in records)
        {
            long input = Math.Max(record.Tokens.ReportedInput, CanonPricing.MeasuredInput(record.Tokens));
            if (!string.Equals(record.Op, "llm.invoke", StringComparison.Ordinal) || input <= 0)
                continue;

            if (LookUp(record, windows) is not long size)
                return null;

            double pressure = (double)input / size;
            if (pressure > fullest)
            {
                fullest = pressure;
                fullestSize = size;
            }
        }

        return fullestSize;
    }

    private static long? LookUp(CanonicalRecord record, ModelWindowLookup windows) =>
        CanonPricing.ModelIdentityOf(record) is { } model ? windows.SizeOf(record.Harness, model) : null;
}
