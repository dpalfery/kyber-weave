using KyberDash.Contracts.Repositories;

namespace KyberDash.Data.Repositories;

/// <summary>The precomputed session rows other readers build on.</summary>
internal interface ISessionProjectionReads
{
    /// <inheritdoc cref="IProjectionStore.GetSessionProjection" />
    StoredSessionProjection? GetSessionProjection(string sessionId);

    /// <inheritdoc cref="IProjectionStore.GetSessionTurns" />
    IReadOnlyList<StoredSessionTurn> GetSessionTurns(string sessionId);

    /// <inheritdoc cref="IProjectionStore.ListSessionProjections" />
    IReadOnlyList<StoredSessionProjection> ListSessionProjections(string? harnessId = null);
}
