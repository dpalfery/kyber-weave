using System.Text;
using System.Text.Json;
using Xunit;

namespace KyberDash.Domain.Tests;

public class OtlpCollectorIdentityTests
{
    [Fact]
    public void StripIdentityAttributes_RemovesIdentityKeysInsideNestedKvListValue()
    {
        string json = """
            {
              "resourceSpans": [{
                "scopeSpans": [{
                  "spans": [{
                    "traceId": "0102030405060708090a0b0c0d0e0f10",
                    "spanId": "aabbccddeeff0102",
                    "name": "nested.kv",
                    "startTimeUnixNano": "1",
                    "endTimeUnixNano": "2",
                    "attributes": [{
                      "key": "exporter.context",
                      "value": {
                        "kvlistValue": {
                          "values": [
                            { "key": "session.id", "value": { "stringValue": "sess-keep" } },
                            { "key": "user.email", "value": { "stringValue": "nested-secret@example.com" } },
                            { "key": "organization.id", "value": { "stringValue": "org-nested" } },
                            { "key": "model.id", "value": { "stringValue": "gpt-test" } }
                          ]
                        }
                      }
                    }]
                  }]
                }]
              }]
            }
            """;

        OtlpSpan span = Assert.Single(OtlpCollector.DecodeTracesJson(Encoding.UTF8.GetBytes(json)));
        JsonElement nested = span.Attributes["exporter.context"];
        Assert.Equal(JsonValueKind.Object, nested.ValueKind);
        Assert.Equal("sess-keep", nested.GetProperty("session.id").GetString());
        Assert.Equal("gpt-test", nested.GetProperty("model.id").GetString());
        Assert.False(nested.TryGetProperty("user.email", out _));
        Assert.False(nested.TryGetProperty("organization.id", out _));
    }

    [Fact]
    public void StripIdentityAttributes_RemovesIdentityKeysInsideArrayWrappedKvList()
    {
        string json = """
            {
              "resourceLogs": [{
                "scopeLogs": [{
                  "logRecords": [{
                    "timeUnixNano": "1760000000000000000",
                    "attributes": [{
                      "key": "layers",
                      "value": {
                        "arrayValue": {
                          "values": [{
                            "kvlistValue": {
                              "values": [
                                { "key": "tier", "value": { "stringValue": "inner" } },
                                { "key": "userEmail", "value": { "stringValue": "array-nested@example.com" } }
                              ]
                            }
                          }]
                        }
                      }
                    }]
                  }]
                }]
              }]
            }
            """;

        OtlpLog log = Assert.Single(OtlpCollector.DecodeLogsJson(Encoding.UTF8.GetBytes(json)));
        JsonElement layers = log.Attributes["layers"];
        Assert.Equal(JsonValueKind.Array, layers.ValueKind);
        JsonElement innerMap = layers[0];
        Assert.Equal("inner", innerMap.GetProperty("tier").GetString());
        Assert.False(innerMap.TryGetProperty("userEmail", out _));
    }

    [Fact]
    public void StripIdentityAttributes_StillRemovesTopLevelIdentityKeys()
    {
        Dictionary<string, JsonElement> raw = new(StringComparer.Ordinal)
        {
            ["user.email"] = JsonSerializer.SerializeToElement("top@example.com"),
            ["gen_ai.request.model"] = JsonSerializer.SerializeToElement("claude"),
            ["bag"] = JsonSerializer.SerializeToElement(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["user.id"] = "nested-user",
                ["keep"] = "yes",
            }),
        };

        IReadOnlyDictionary<string, JsonElement> stripped = OtlpCollector.StripIdentityAttributes(raw);
        Assert.False(stripped.ContainsKey("user.email"));
        Assert.Equal("claude", stripped["gen_ai.request.model"].GetString());
        JsonElement bag = stripped["bag"];
        Assert.Equal("yes", bag.GetProperty("keep").GetString());
        Assert.False(bag.TryGetProperty("user.id", out _));
    }

    [Fact]
    public void StripIdentityAttributes_StopsRecursingAtMaxProtobufDepth()
    {
        JsonElement deepLeaf = JsonSerializer.SerializeToElement(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["user.email"] = "too-deep@example.com",
            ["safe"] = "ok",
        });

        for (int depth = 0; depth < 40; depth++)
        {
            deepLeaf = JsonSerializer.SerializeToElement(new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["wrap"] = deepLeaf,
            });
        }

        Dictionary<string, JsonElement> attributes = new(StringComparer.Ordinal)
        {
            ["tree"] = deepLeaf,
        };

        IReadOnlyDictionary<string, JsonElement> stripped = OtlpCollector.StripIdentityAttributes(attributes);
        string serialized = stripped["tree"].GetRawText();
        Assert.Contains("too-deep@example.com", serialized, StringComparison.Ordinal);
        Assert.Contains("\"safe\":\"ok\"", serialized, StringComparison.Ordinal);
    }
}
