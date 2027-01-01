namespace KyberDash.Domain;

/// <summary>
/// The context sizes a tool reported for the turns of one session. The size can change during a session, so
/// each turn is compared with its own.
/// </summary>
public sealed class ReportedContextWindows
{
    private readonly Dictionary<string, long?> sizeByModel = new(StringComparer.Ordinal);

    /// <summary>Collects the sizes the model turns among <paramref name="records"/> reported.</summary>
    /// <param name="records">Records of one session.</param>
    public ReportedContextWindows(IReadOnlyList<CanonicalRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);
        double fullest = -1;
        foreach (CanonicalRecord record in records)
        {
            if (!string.Equals(record.Op, "llm.invoke", StringComparison.Ordinal)
                || CanonPricing.ReportedLimitOf(record) is not { } named)
            {
                continue;
            }

            AnyNamed = true;
            if (CanonPricing.UsableLimit(named) is not long size)
                continue;

            if (CanonPricing.ModelIdentityOf([record]) is { } model)
                sizeByModel[model] = sizeByModel.TryGetValue(model, out long? known) && known != size ? null : size;

            double pressure = (double)CanonPricing.MeasuredInput(record.Tokens) / size;
            if (pressure > fullest)
            {
                fullest = pressure;
                SizeOfFullestTurn = size;
            }
        }
    }

    /// <summary>Whether any turn named a size, usable or not.</summary>
    public bool AnyNamed { get; }

    /// <summary>Size in force on the turn that filled most of its own, or <see langword="null"/> when none is usable.</summary>
    public long? SizeOfFullestTurn { get; }

    /// <summary>
    /// The size a turn reported, else the one size its model reported elsewhere in the session, else
    /// <see langword="null"/>.
    /// </summary>
    /// <param name="record">A model turn of the session.</param>
    public long? SizeOf(CanonicalRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (CanonPricing.ReportedLimitOf(record) is { } named && CanonPricing.UsableLimit(named) is long own)
            return own;

        return CanonPricing.ModelIdentityOf([record]) is { } model ? sizeByModel.GetValueOrDefault(model) : null;
    }
}
