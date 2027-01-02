using System.Buffers.Binary;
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

    [Theory]
    [InlineData(1)]
    [InlineData(31)]
    [InlineData(32)]
    [InlineData(33)]
    [InlineData(40)]
    public void StripIdentityAttributes_RemovesIdentityKeysAtEveryDepth(int wraps)
    {
        string inMaps = string.Concat(Enumerable.Repeat("{\"wrap\":", wraps))
            + "{\"user.email\":\"deep@example.com\",\"safe\":\"ok\"}" + new string('}', wraps);
        string inArrays = new string('[', wraps)
            + "{\"user.email\":\"deep@example.com\",\"safe\":\"ok\"}" + new string(']', wraps);
        Dictionary<string, JsonElement> attributes = new(StringComparer.Ordinal)
        {
            ["maps"] = Parse(inMaps),
            ["arrays"] = Parse(inArrays),
        };

        IReadOnlyDictionary<string, JsonElement> stripped = OtlpCollector.StripIdentityAttributes(attributes);

        const string identity = "\"user.email\":\"deep@example.com\",";
        Assert.Equal(inMaps.Replace(identity, string.Empty, StringComparison.Ordinal), stripped["maps"].GetRawText());
        Assert.Equal(inArrays.Replace(identity, string.Empty, StringComparison.Ordinal), stripped["arrays"].GetRawText());
    }

    [Fact]
    public void StripIdentityAttributes_LeavesAValueWithoutIdentityKeysAsItWasWritten()
    {
        const string raw = "{ \"tier\" : 1.50, \"layers\" : [ { \"model.id\" : \"m\" } ] }";
        Dictionary<string, JsonElement> attributes = new(StringComparer.Ordinal) { ["clean"] = Parse(raw) };

        Assert.Equal(raw, OtlpCollector.StripIdentityAttributes(attributes)["clean"].GetRawText());
    }

    [Fact]
    public void DecodeTracesProtobuf_RemovesIdentityKeysInsideNestedKvListAndArray()
    {
        byte[] inner = KvList(KeyValue("tier", Text("inner")), KeyValue("user.email", Text("nested-secret@example.com")));
        byte[] outer = KvList(
            KeyValue("session.id", Text("sess-keep")),
            KeyValue("organization.id", Text("org-nested")),
            KeyValue("layers", Delimited(5, Delimited(1, inner))));
        byte[] span =
        [
            .. Delimited(1, Convert.FromHexString("0102030405060708090a0b0c0d0e0f10")),
            .. Delimited(2, Convert.FromHexString("aabbccddeeff0102")),
            .. Delimited(5, Encoding.UTF8.GetBytes("nested.kv")),
            .. Fixed64(7, 1),
            .. Fixed64(8, 2),
            .. Delimited(9, KeyValue("exporter.context", outer)),
        ];

        OtlpSpan decoded = Assert.Single(OtlpCollector.DecodeTracesProtobuf(Delimited(1, Delimited(2, Delimited(2, span)))));

        Assert.Equal(
            "{\"session.id\":\"sess-keep\",\"layers\":[{\"tier\":\"inner\"}]}",
            decoded.Attributes["exporter.context"].GetRawText());
    }

    private static JsonElement Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static byte[] Text(string value) => Delimited(1, Encoding.UTF8.GetBytes(value));

    private static byte[] KeyValue(string key, byte[] value) =>
        [.. Delimited(1, Encoding.UTF8.GetBytes(key)), .. Delimited(2, value)];

    private static byte[] KvList(params byte[][] pairs) => Delimited(6, [.. pairs.SelectMany(pair => Delimited(1, pair))]);

    private static byte[] Delimited(int field, byte[] payload)
    {
        List<byte> bytes = [(byte)((field << 3) | 2)];
        int length = payload.Length;
        while (length > 0x7F)
        {
            bytes.Add((byte)((length & 0x7F) | 0x80));
            length >>= 7;
        }

        bytes.Add((byte)length);
        bytes.AddRange(payload);
        return [.. bytes];
    }

    private static byte[] Fixed64(int field, ulong value)
    {
        byte[] bytes = new byte[9];
        bytes[0] = (byte)((field << 3) | 1);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(1), value);
        return bytes;
    }
}
