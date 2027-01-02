using KyberDash.Domain;

namespace KyberDash.Contracts.Repositories;

/// <summary>The public model list in use: the newer of the copy that ships with KyberDash and the one last downloaded.</summary>
/// <param name="Lookup">Sizes of the list.</param>
/// <param name="RowCount">Models the list has a size for.</param>
/// <param name="LastRefreshAt">
/// When the list in use was downloaded, or <see langword="null"/> while the shipped copy is in use, also when an older
/// download is stored.
/// </param>
public record ModelWindowCatalog(ModelWindowLookup Lookup, int RowCount, DateTimeOffset? LastRefreshAt);

/// <summary>Keeps the public model list.</summary>
public interface IModelWindowRepository
{
    /// <summary>Reads the list in use.</summary>
    ModelWindowCatalog Load();

    /// <summary>Replaces the downloaded list.</summary>
    /// <param name="entries">Rows of the new list.</param>
    /// <param name="retrievedAt">When it was downloaded.</param>
    void Save(IReadOnlyList<ModelWindowEntry> entries, DateTimeOffset retrievedAt);
}

/// <summary>Why a download gave no usable list. The remote answer itself is never kept.</summary>
public enum ModelWindowFetchFailure
{
    /// <summary>No connection, or an answer other than success.</summary>
    Unreachable,

    /// <summary>The download took longer than allowed.</summary>
    TimedOut,

    /// <summary>The document is larger than allowed.</summary>
    TooLarge,

    /// <summary>The document is not a usable model list.</summary>
    Unusable,
}

/// <summary>What a download gave: the rows, or why there are none.</summary>
public record ModelWindowDownload
{
    /// <summary>Creates the result of a download that gave a list.</summary>
    /// <param name="entries">Rows of the list. Without any, the download counts as unusable.</param>
    public ModelWindowDownload(IReadOnlyList<ModelWindowEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        Entries = entries;
        Failure = entries.Count == 0 ? ModelWindowFetchFailure.Unusable : null;
    }

    /// <summary>Creates the result of a download that failed.</summary>
    /// <param name="failure">Why it failed.</param>
    public ModelWindowDownload(ModelWindowFetchFailure failure)
    {
        Entries = [];
        Failure = failure;
    }

    /// <summary>Rows of the list; empty when the download failed.</summary>
    public IReadOnlyList<ModelWindowEntry> Entries { get; }

    /// <summary>Why the download failed, or <see langword="null"/>. It is never <see langword="null"/> without rows.</summary>
    public ModelWindowFetchFailure? Failure { get; }
}

/// <summary>Downloads the public model list. The address is fixed; no caller can name one.</summary>
public interface IModelWindowSource
{
    /// <summary>Downloads and checks the list.</summary>
    /// <param name="cancellationToken">Stops the download.</param>
    Task<ModelWindowDownload> FetchAsync(CancellationToken cancellationToken);
}

/// <summary>A model that ran in at least one turn for which the tool gave no context size.</summary>
/// <param name="Harness">Tool that ran the model.</param>
/// <param name="Model">Model name as the tool wrote it.</param>
public record UnsizedModel(string Harness, string Model);

/// <summary>A session that ran a model in at least one turn for which the tool gave no context size.</summary>
/// <param name="Harness">Tool that ran the model.</param>
/// <param name="Model">Model name as the tool wrote it.</param>
/// <param name="SessionKey">The session.</param>
public record UnsizedModelUse(string Harness, string Model, string SessionKey);

/// <summary>Reads which models ran without a context size from the tool.</summary>
public interface IModelUsageReader
{
    /// <summary>Lists each tool and model with such a turn once.</summary>
    IReadOnlyList<UnsizedModel> ListUnsizedModels();

    /// <summary>Lists each tool, model and session with such a turn once.</summary>
    /// <param name="models">Model names to look for, as the tools wrote them.</param>
    IReadOnlyList<UnsizedModelUse> ListUnsizedModelUse(IReadOnlyCollection<string> models);
}
