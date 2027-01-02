namespace KyberDash.Domain;

/// <summary>
/// The context sizes a tool reported for the turns of one session. The size can change during a session, so
/// each turn is compared with its own.
/// </summary>
public class ReportedContextWindows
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
                || CanonPricing.ReportedSizeOf(record) is not long size)
            {
                continue;
            }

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

    /// <summary>Size in force on the turn that filled most of its own, or <see langword="null"/> when no turn has one.</summary>
    public long? SizeOfFullestTurn { get; }

    /// <summary>
    /// The size a turn reported, else the one size its model reported elsewhere in the session, else
    /// <see langword="null"/>.
    /// </summary>
    /// <param name="record">A model turn of the session.</param>
    public long? SizeOf(CanonicalRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return CanonPricing.ReportedSizeOf(record)
            ?? (CanonPricing.ModelIdentityOf([record]) is { } model ? sizeByModel.GetValueOrDefault(model) : null);
    }
}
