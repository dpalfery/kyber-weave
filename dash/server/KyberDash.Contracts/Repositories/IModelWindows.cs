using KyberDash.Domain;

namespace KyberDash.Contracts.Repositories;

/// <summary>The public model list in use: the newer of the copy that ships with KyberDash and the one last downloaded.</summary>
/// <param name="Lookup">Sizes of the list.</param>
/// <param name="RowCount">Models the list has a size for.</param>
/// <param name="LastRefreshAt">When the list was last downloaded, or <see langword="null"/> when it never was.</param>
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
/// <param name="Entries">Rows of the list; empty when it failed.</param>
/// <param name="Failure">Why it failed, or <see langword="null"/>.</param>
public record ModelWindowDownload(IReadOnlyList<ModelWindowEntry> Entries, ModelWindowFetchFailure? Failure = null);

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
