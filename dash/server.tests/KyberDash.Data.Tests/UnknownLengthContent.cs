using System.Net;

namespace KyberDash.Data.Tests;

/// <summary>A response body sent without a length, as a server does that streams its answer in chunks.</summary>
/// <param name="body">The bytes of the body.</param>
internal sealed class UnknownLengthContent(byte[] body) : HttpContent
{
    /// <inheritdoc />
    protected override void SerializeToStream(Stream stream, TransportContext? context, CancellationToken cancellationToken) =>
        stream.Write(body);

    /// <inheritdoc />
    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
        stream.WriteAsync(body).AsTask();

    /// <inheritdoc />
    protected override bool TryComputeLength(out long length)
    {
        length = 0;
        return false;
    }
}
