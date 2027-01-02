using System.Text.Json;
using Xunit;

namespace KyberDash.Domain.Tests;

/// <summary>Factory hook mapping for supported events, omitted fields, consent, and missing ids.</summary>
public sealed class FactoryHookMapperContractTests
{
    [Theory]
    [InlineData("SessionStart", "factory.session")]
    [InlineData("UserPromptSubmit", "factory.turn")]
    [InlineData("PreToolUse", "factory.tool")]
    [InlineData("PostToolUse", "factory.tool")]
    [InlineData("Stop", "factory.turn")]
    [InlineData("SessionEnd", "factory.session")]
    public void SupportedEventsProduceTheContractSpan(string hookEvent, string spanName)
    {
        using JsonDocument document = JsonDocument.Parse($$"""
            {
              "hook_event_name": "{{hookEvent}}",
              "session_id": "sess-1",
              "cwd": "/kw/work",
              "message_id": "msg-1",
              "tool_name": "Read",
              "tool_input": { "path": "a.txt" }
            }
            """);

        FactoryWireSpan span = Assert.Single(FactoryHookMapper.MapHookEvent(document.RootElement));
        Assert.Equal(spanName, span.Name);
        Assert.Contains(span.Attributes, static entry => entry.Key == FactoryKeys.ContractVersion && entry.Value.StringValue == "1");
        Assert.Contains(span.Attributes, static entry => entry.Key == FactoryKeys.SessionId && entry.Value.StringValue == "sess-1");
    }

    [Fact]
    public void OmittedFieldsStayAbsentRatherThanEmptyOrZero()
    {
        using JsonDocument document = JsonDocument.Parse("""
            { "hook_event_name": "PreToolUse", "session_id": "sess-1" }
            """);

        FactoryWireSpan span = Assert.Single(FactoryHookMapper.MapHookEvent(document.RootElement));
        Assert.DoesNotContain(span.Attributes, static entry => entry.Key == FactoryKeys.ToolName);
        Assert.DoesNotContain(span.Attributes, static entry => entry.Key == FactoryKeys.ToolCallId);
        Assert.DoesNotContain(span.Attributes, static entry => entry.Key == FactoryKeys.ToolInputBytes);
        Assert.DoesNotContain(span.Attributes, static entry => entry.Key == FactoryKeys.Cwd);
    }

    [Fact]
    public void PromptTextTravelsOnlyWhenConsentAllowsIt()
    {
        using JsonDocument document = JsonDocument.Parse("""
            { "hook_event_name": "UserPromptSubmit", "session_id": "sess-1", "prompt": "synthetic prompt" }
            """);

        FactoryWireSpan withheld = Assert.Single(FactoryHookMapper.MapHookEvent(document.RootElement, new FactoryMapOptions(ContentAllowed: false)));
        FactoryWireSpan allowed = Assert.Single(FactoryHookMapper.MapHookEvent(document.RootElement, new FactoryMapOptions(ContentAllowed: true)));

        Assert.DoesNotContain(withheld.Attributes, static entry => entry.Key == FactoryKeys.PromptText);
        Assert.Contains(allowed.Attributes, static entry => entry.Key == FactoryKeys.PromptText && entry.Value.StringValue == "synthetic prompt");
    }

    [Fact]
    public void MissingSessionIdsDoNotCollapseOntoOneEmptyIdentity()
    {
        using JsonDocument first = JsonDocument.Parse("""{ "hook_event_name": "SessionStart", "cwd": "/one" }""");
        using JsonDocument second = JsonDocument.Parse("""{ "hook_event_name": "SessionStart", "cwd": "/two" }""");

        FactoryWireSpan a = Assert.Single(FactoryHookMapper.MapHookEvent(first.RootElement));
        FactoryWireSpan b = Assert.Single(FactoryHookMapper.MapHookEvent(second.RootElement));

        Assert.NotEqual(a.TraceId, b.TraceId);
        Assert.DoesNotContain(a.Attributes, static entry => entry.Key == FactoryKeys.SessionId);
        Assert.DoesNotContain(b.Attributes, static entry => entry.Key == FactoryKeys.SessionId);
    }

    [Fact]
    public void BadOrUnknownPayloadsProduceNoSpan()
    {
        using JsonDocument unknown = JsonDocument.Parse("""{ "hook_event_name": "Notification", "session_id": "sess-1" }""");
        using JsonDocument missing = JsonDocument.Parse("""{ "session_id": "sess-1" }""");

        Assert.Empty(FactoryHookMapper.MapHookEvent(unknown.RootElement));
        Assert.Empty(FactoryHookMapper.MapHookEvent(missing.RootElement));
        Assert.Empty(FactoryHookMapper.MapHookEvent(JsonDocument.Parse("[]").RootElement));
    }
}
