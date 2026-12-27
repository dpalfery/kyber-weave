using KyberWeave.Contracts.Repositories;

namespace KyberWeave.Data.Arbiter;

/// <summary>Creates the default HTTP transport the Arbiter's provider and Ollama probe run on.</summary>
public sealed class SocketArbiterHttpHandlers : IArbiterHttpHandlers
{
    /// <inheritdoc />
    // slopwatch-ignore: SW002 CA2000: Create transfers handler lifetime to the caller, which disposes it together with the client that uses it.
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Reliability",
        "CA2000:Dispose objects before losing scope",
        Justification = "The handler's lifetime transfers to the caller, which disposes it with the client that uses it.")]
    public HttpMessageHandler Create() => new HttpClientHandler();
}
