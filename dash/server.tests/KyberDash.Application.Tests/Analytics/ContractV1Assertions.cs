using System.Text.Json;
using Xunit;

namespace KyberDash.Application.Tests.Analytics;

/// <summary>Assertions on the version 1 analytics response envelope.</summary>
internal static class ContractV1Assertions
{
    /// <summary>Asserts a complete error envelope with no data.</summary>
    /// <param name="envelope">Response envelope.</param>
    /// <param name="expectedCode">Expected error code.</param>
    internal static void AssertContractV1ErrorEnvelope(JsonElement envelope, string expectedCode)
    {
        string rawJson = envelope.GetRawText();
        Assert.False(string.IsNullOrWhiteSpace(rawJson));
        Assert.Equal(JsonValueKind.Object, envelope.ValueKind);

        Assert.Equal(1, envelope.GetProperty("contractVersion").GetInt32());
        Assert.Equal(JsonValueKind.Object, envelope.GetProperty("scope").ValueKind);
        Assert.Equal(JsonValueKind.Null, envelope.GetProperty("data").ValueKind);
        Assert.Equal(JsonValueKind.Object, envelope.GetProperty("measurement").ValueKind);
        Assert.Equal(JsonValueKind.Object, envelope.GetProperty("coverage").ValueKind);
        Assert.Equal(JsonValueKind.Object, envelope.GetProperty("freshness").ValueKind);
        Assert.Equal(JsonValueKind.Array, envelope.GetProperty("evidence").ValueKind);
        Assert.Equal(JsonValueKind.Object, envelope.GetProperty("pagination").ValueKind);

        JsonElement error = envelope.GetProperty("error");
        Assert.Equal(JsonValueKind.Object, error.ValueKind);
        Assert.Equal(expectedCode, error.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(error.GetProperty("message").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(error.GetProperty("hint").GetString()));
    }
}
