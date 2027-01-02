using System.Collections.Concurrent;
using System.Net;
using System.Text;
using KyberDash.Data.Collector;
using KyberDash.Data.LocalModels;
using Xunit;

namespace KyberDash.Data.Tests.LocalModels;

/// <summary>Verifies the size read from LM Studio is the loaded one, and that every failure is "no size".</summary>
public class LmStudioLoadedModelsTests
{
    private const string NewerPath = "/api/v1/models";
    private const string OlderPath = "/api/v0/models";
    private const string NewerSource = "lm-studio:loaded_instances.config.context_length";
    private const string OlderSource = "lm-studio:loaded_context_length";
    private const string Model = "qwen-27b";
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Uri LmStudioAddress = new("http://localhost:1234");

    private const string NewerList = """
        {"models":[
          {"key":"qwen-27b","max_context_length":1048576,"loaded_instances":[{"id":"qwen-27b","config":{"context_length":75000}}]},
          {"key":"gemma-12b","max_context_length":131072,"loaded_instances":[]},
          {"key":"twin","max_context_length":9000,"loaded_instances":[{"id":"twin:1","config":{"context_length":4096}},{"id":"twin:2","config":{"context_length":8192}}]},
          {"key":"pair","max_context_length":9000,"loaded_instances":[{"id":"pair:1","config":{"context_length":4096}},{"id":"pair:2","config":{"context_length":4096}}]},
          {"key":"odd","max_context_length":9000,"loaded_instances":[{"id":"odd"},{"config":{"context_length":5}}, 7]},
          {"key":"first","loaded_instances":[{"id":"same-id","config":{"context_length":4096}},{"id":"same-size","config":{"context_length":4096}}]},
          {"key":"second","loaded_instances":[{"id":"same-id","config":{"context_length":8192}},{"id":"same-size","config":{"context_length":4096}}]},
          {"key":"clash","loaded_instances":[{"id":"clash:1","config":{"context_length":4096}}]},
          {"key":"third","loaded_instances":[{"id":"clash","config":{}}]}
        ]}
        """;

    private const string OlderList = """
        {"data":[
          {"id":"qwen-27b","state":"loaded","max_context_length":1048576,"loaded_context_length":75000},
          {"id":"gemma-12b","state":"not-loaded","max_context_length":131072}
        ]}
        """;

    /// <summary>
    /// A loaded copy with the turn's name decides alone; else the copies of the model with that name do. Copies that
    /// disagree, or one whose size cannot be read, give no size.
    /// </summary>
    [Theory]
    [InlineData(Model, 75_000L)]
    [InlineData("twin:2", 8_192L)]
    [InlineData("pair", 4_096L)]
    [InlineData("same-size", 4_096L)]
    [InlineData("gemma-12b", null)]
    [InlineData("twin", null)]
    [InlineData("odd", null)]
    [InlineData("same-id", null)]
    [InlineData("clash", null)]
    [InlineData("QWEN-27B", null)]
    [InlineData("not-there", null)]
    public void Find_GivesTheLoadedSizeOfTheNamedModel(string modelId, long? expected)
    {
        using ScriptedHandler handler = new((NewerPath, HttpStatusCode.OK, NewerList));
        using LmStudioLoadedModels models = Create(handler);

        Assert.Equal(CollectedContextWindow.From(expected, NewerSource), models.Find(modelId, Now));
        Assert.Equal(["http://localhost:1234/api/v1/models"], handler.Requests);
    }

    /// <summary>The older list is asked for only after the newer one is missing, and its answer is kept like any other.</summary>
    [Fact]
    public void Find_OlderServer_ReadsTheOlderList()
    {
        using ScriptedHandler handler = new((NewerPath, HttpStatusCode.NotFound, "{}"), (OlderPath, HttpStatusCode.OK, OlderList));
        using LmStudioLoadedModels models = Create(handler);

        Assert.Equal(new CollectedContextWindow(75_000, OlderSource), models.Find(Model, Now));
        Assert.Null(models.Find("gemma-12b", Now));
        Assert.Equal(["http://localhost:1234/api/v1/models", "http://localhost:1234/api/v0/models"], handler.Requests);
    }

    /// <summary>Only a positive whole number is a size, in both lists.</summary>
    [Theory]
    [InlineData("-5")]
    [InlineData("0")]
    [InlineData("75000.5")]
    [InlineData("\"75000\"")]
    [InlineData("null")]
    [InlineData("true")]
    [InlineData("99999999999999999999")]
    public void Find_SizeThatIsNotAPositiveWholeNumber_GivesNoSize(string size)
    {
        using ScriptedHandler newer = new((NewerPath, HttpStatusCode.OK, NewerList.Replace("75000", size, StringComparison.Ordinal)));
        using LmStudioLoadedModels newerModels = Create(newer);
        using ScriptedHandler older = new(
            (NewerPath, HttpStatusCode.NotFound, "{}"),
            (OlderPath, HttpStatusCode.OK, OlderList.Replace("75000", size, StringComparison.Ordinal)));
        using LmStudioLoadedModels olderModels = Create(older);

        Assert.Null(newerModels.Find(Model, Now));
        Assert.Null(olderModels.Find(Model, Now));
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, "not json")]
    [InlineData(HttpStatusCode.OK, "[]")]
    [InlineData(HttpStatusCode.OK, """{"models":{}}""")]
    [InlineData(HttpStatusCode.OK, """{"models":[7,null,"qwen-27b"]}""")]
    [InlineData(HttpStatusCode.OK, """{"models":[{"key":"qwen-27b","loaded_instances":{"id":"qwen-27b"}}]}""")]
    [InlineData(HttpStatusCode.OK, """{"models":[{"key":7,"loaded_instances":[{"id":7,"config":{"context_length":5}}]}]}""")]
    [InlineData(HttpStatusCode.OK, """{"models":[{"key":"qwen-27b","loaded_instances":[{"id":"qwen-27b","config":5}]}]}""")]
    [InlineData(HttpStatusCode.OK, """{"models":[{"key":"\ud800","loaded_instances":[{"id":"qwen-27b","config":{"context_length":5}}]}]}""")]
    [InlineData(HttpStatusCode.Redirect, NewerList)]
    [InlineData(HttpStatusCode.Unauthorized, NewerList)]
    [InlineData(HttpStatusCode.InternalServerError, NewerList)]
    public void Find_UnusableAnswer_GivesNoSize(HttpStatusCode status, string body)
    {
        using ScriptedHandler handler = new((NewerPath, status, body));
        using LmStudioLoadedModels models = Create(handler);

        Assert.Null(models.Find(Model, Now));
    }

    /// <summary>The limit holds for both lists, also when the server does not say how long its answer is.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void Find_AnswerOverTheSizeLimit_GivesNoSize(bool newer, bool lengthKnown)
    {
        string padding = new(' ', LmStudioLoadedModels.MaxAnswerBytes);
        using ScriptedHandler handler = newer
            ? new((NewerPath, HttpStatusCode.OK, NewerList + padding)) { LengthKnown = lengthKnown }
            : new((NewerPath, HttpStatusCode.NotFound, "{}"), (OlderPath, HttpStatusCode.OK, OlderList + padding)) { LengthKnown = lengthKnown };
        using LmStudioLoadedModels models = Create(handler);

        Assert.Null(models.Find(Model, Now));
    }

    [Fact]
    public void Find_ServerOff_GivesNoSize_AndIsNotAskedAgainAtOnce()
    {
        using ScriptedHandler handler = new() { BeforeAnswer = static _ => throw new HttpRequestException("connection refused") };
        ManualClock clock = new(Now);
        using LmStudioLoadedModels models = new(LmStudioAddress, clock, handler);

        Assert.Null(models.Find(Model, Now));
        Assert.Null(models.Find(Model, Now));
        Assert.Single(handler.Requests);

        clock.Current = Now + LmStudioLoadedModels.AnswerLifetime;
        Assert.Null(models.Find(Model, clock.Current));
        Assert.Equal(2, handler.Requests.Count);
    }

    /// <summary>The time limit ends a request the server does not answer. Without the limit, the answer would come and count.</summary>
    [Fact]
    public void Find_SlowServer_GivesNoSize()
    {
        using ScriptedHandler handler = new((NewerPath, HttpStatusCode.OK, NewerList))
        {
            BeforeAnswer = static token =>
            {
                _ = token.WaitHandle.WaitOne(TimeSpan.FromSeconds(5));
                token.ThrowIfCancellationRequested();
            },
        };
        ManualClock clock = new(Now) { TimersAreDue = true };
        using LmStudioLoadedModels models = new(LmStudioAddress, clock, handler);

        Assert.Null(models.Find(Model, Now));
        _ = Assert.Single(handler.Requests);
        Assert.Equal([TimeSpan.FromSeconds(1)], clock.Limits);
    }

    /// <summary>Two turns that arrive together share one request: the second waits for the first one's answer.</summary>
    [Fact]
    public void Find_FromTwoThreads_AsksOnce()
    {
        using ManualResetEventSlim firstAsked = new();
        using ManualResetEventSlim secondStarted = new();
        using ScriptedHandler handler = new((NewerPath, HttpStatusCode.OK, NewerList))
        {
            BeforeAnswer = _ =>
            {
                firstAsked.Set();
                secondStarted.Wait(TimeSpan.FromSeconds(5), CancellationToken.None);
            },
        };
        using LmStudioLoadedModels models = Create(handler);
        ConcurrentBag<CollectedContextWindow?> sizes = [];
        Thread first = new(() => sizes.Add(models.Find(Model, Now)));
        Thread second = new(() =>
        {
            secondStarted.Set();
            sizes.Add(models.Find(Model, Now));
        });

        first.Start();
        firstAsked.Wait(TestContext.Current.CancellationToken);
        second.Start();
        first.Join();
        second.Join();

        _ = Assert.Single(handler.Requests);
        Assert.Equal([75_000L, 75_000L], sizes.Select(static size => size?.Tokens));
    }

    /// <summary>The size a model has now says nothing about a turn dated far from now, so the server is not asked.</summary>
    [Fact]
    public void Find_TurnDatedFarFromNow_IsNotAskedAbout()
    {
        TimeSpan tooFar = LmStudioLoadedModels.LiveTurnAge + TimeSpan.FromSeconds(1);
        using ScriptedHandler handler = new((NewerPath, HttpStatusCode.OK, NewerList));
        using LmStudioLoadedModels models = Create(handler);

        Assert.Null(models.Find(Model, Now - tooFar));
        Assert.Null(models.Find(Model, Now + tooFar));
        Assert.Null(models.Find(Model, default));
        Assert.Empty(handler.Requests);

        Assert.NotNull(models.Find(Model, Now - LmStudioLoadedModels.LiveTurnAge));
        Assert.NotNull(models.Find(Model, Now + LmStudioLoadedModels.LiveTurnAge));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Find_WithoutAModelName_IsRefused(string modelId)
    {
        using ScriptedHandler handler = new();
        using LmStudioLoadedModels models = Create(handler);

        _ = Assert.Throws<ArgumentException>(() => models.Find(modelId, Now));
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("localhost/relative")]
    [InlineData("ftp://localhost:1234")]
    public void Constructor_RefusesAnAddressItCannotAsk(string address) =>
        Assert.Throws<ArgumentException>(() => new LmStudioLoadedModels(new Uri(address, UriKind.RelativeOrAbsolute), TimeProvider.System));

    [Fact]
    public void Find_UsesOnlyTheSchemeHostAndPortOfTheAddress()
    {
        using ScriptedHandler handler = new((NewerPath, HttpStatusCode.OK, NewerList));
        using LmStudioLoadedModels models = new(new Uri("https://user:secret@studio.test:4321/prefix?x=1"), new ManualClock(Now), handler);

        Assert.NotNull(models.Find(Model, Now));
        Assert.Equal(["https://studio.test:4321/api/v1/models"], handler.Requests);
    }

    /// <summary>The transport used outside tests goes to the one address: it follows no redirect and uses no proxy.</summary>
    [Fact]
    public void Transport_FollowsNoRedirectAndUsesNoProxy()
    {
        using SocketsHttpHandler transport = LmStudioLoadedModels.CreateTransport();

        Assert.False(transport.AllowAutoRedirect);
        Assert.False(transport.UseProxy);
    }

    private static LmStudioLoadedModels Create(HttpMessageHandler handler) => new(LmStudioAddress, new ManualClock(Now), handler);

    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Current { get; set; } = now;

        /// <summary>Whether every timer runs out at once instead of never.</summary>
        public bool TimersAreDue { get; init; }

        /// <summary>How long each timer was asked to run.</summary>
        public ConcurrentQueue<TimeSpan> Limits { get; } = [];

        public override DateTimeOffset GetUtcNow() => Current;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Limits.Enqueue(dueTime);
            return System.CreateTimer(callback, state, TimersAreDue ? TimeSpan.Zero : Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }

    private sealed class ScriptedHandler(params (string Path, HttpStatusCode Status, string Body)[] answers) : HttpMessageHandler
    {
        public ConcurrentQueue<string> Requests { get; } = [];

        /// <summary>Runs before each answer, with the token that ends the request.</summary>
        public Action<CancellationToken>? BeforeAnswer { get; init; }

        public bool LengthKnown { get; init; } = true;

        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Enqueue(request.RequestUri!.AbsoluteUri);
            BeforeAnswer?.Invoke(cancellationToken);

            (string _, HttpStatusCode status, string body) = Assert.Single(
                answers,
                answer => string.Equals(answer.Path, request.RequestUri.AbsolutePath, StringComparison.Ordinal));
            return new HttpResponseMessage(status)
            {
                Content = LengthKnown
                    ? new StringContent(body, Encoding.UTF8, "application/json")
                    : new UnknownLengthContent(Encoding.UTF8.GetBytes(body)),
            };
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(Send(request, cancellationToken));
    }
}
