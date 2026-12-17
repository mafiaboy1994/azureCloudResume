using System;
using System.Collections.Generic;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Company.Function;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;
using Moq;
using Xunit;

public sealed class TestCounter : IDisposable
{
    private const string OriginSecretSetting = "RESUME_COUNTER_ORIGIN_SECRET";
    private const string OriginHeader = "X-Origin-Secret";
    private const string QueryToken = "test-query-token";
    private const string OriginSecret = "test-origin-secret";

    private readonly string? _originalOriginSecret = Environment.GetEnvironmentVariable(OriginSecretSetting);
    private readonly Mock<Container> _counter = new(MockBehavior.Strict);
    // Loose: an unconfigured CreateItemAsync returns a completed task, i.e. the marker was created.
    private readonly Mock<Container> _throttle = new();
    private readonly List<PartitionKey?> _throttleKeys = new();
    private readonly GetResumeCounter _function;

    public TestCounter()
    {
        Environment.SetEnvironmentVariable(OriginSecretSetting, OriginSecret);

        var database = new Mock<Database>(MockBehavior.Strict);
        database.Setup(db => db.GetContainer("Counter")).Returns(_counter.Object);
        database.Setup(db => db.GetContainer("resumeCounterThrottle")).Returns(_throttle.Object);
        var cosmos = new Mock<CosmosClient>(MockBehavior.Strict);
        cosmos.Setup(client => client.GetDatabase("AzureResume")).Returns(database.Object);
        _function = new GetResumeCounter(NullLogger<GetResumeCounter>.Instance, cosmos.Object,
            new CounterSettings(600, "test-salt"));
    }

    // ----- Origin secret -----

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-secret")]
    [InlineData(QueryToken)]
    public async Task RejectsMissingOrIncorrectSecret(string? secret)
    {
        var req = new DefaultHttpContext().Request;
        req.QueryString = new QueryString("?token=" + QueryToken);
        if (secret is not null)
            req.Headers[OriginHeader] = secret;

        await AssertForbidden(req);
    }

    [Fact]
    public Task RejectsMultipleSecretValues()
    {
        var req = new DefaultHttpContext().Request;
        req.Headers[OriginHeader] = new StringValues(new[] { OriginSecret, OriginSecret });

        return AssertForbidden(req);
    }

    [Fact]
    public Task RejectsRequestsWhenSecretIsUnconfigured()
    {
        Environment.SetEnvironmentVariable(OriginSecretSetting, null);
        return AssertForbidden(AuthenticatedRequest());
    }

    // ----- Counting -----

    [Fact]
    public async Task NewVisitor_IncrementsAtomically()
    {
        ThrottleAccepts();
        CounterPatchReturns(42);
        var req = AuthenticatedRequest();

        var result = await _function.Run(req);

        AssertCount(result, 42);
        Assert.Contains("no-store", req.HttpContext.Response.Headers["Cache-Control"].ToString());
        _counter.Verify(c => c.PatchItemAsync<Counter>("1", new PartitionKey("1"),
            It.Is<IReadOnlyList<PatchOperation>>(ops => ops.Count == 1 && ops[0].Path == "/count" && ops[0].OperationType == PatchOperationType.Increment),
            null, It.IsAny<CancellationToken>()), Times.Once);
        _counter.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task NewVisitor_CreatesCounterWhenMissing()
    {
        ThrottleAccepts();
        _counter.Setup(c => c.PatchItemAsync<Counter>("1", new PartitionKey("1"), It.IsAny<IReadOnlyList<PatchOperation>>(), null, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CosmosException("missing", HttpStatusCode.NotFound, 0, "test", 0));
        _counter.Setup(c => c.CreateItemAsync(It.Is<Counter>(x => x.Id == "1" && x.PartitionKey == "1" && x.Count == 1), new PartitionKey("1"), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Counter c, PartitionKey? _, ItemRequestOptions _, CancellationToken _) => Mock.Of<ItemResponse<Counter>>(r => r.Resource == c));

        var result = await _function.Run(AuthenticatedRequest());

        AssertCount(result, 1);
    }

    [Fact]
    public async Task ThrottledVisitor_ReadsWithoutWriting()
    {
        ThrottleThrows(HttpStatusCode.Conflict);
        CounterReadReturns(42);

        var result = await _function.Run(AuthenticatedRequest());

        AssertCount(result, 42);
        _counter.Verify(c => c.PatchItemAsync<Counter>(It.IsAny<string>(), It.IsAny<PartitionKey>(), It.IsAny<IReadOnlyList<PatchOperation>>(), It.IsAny<PatchItemRequestOptions>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task ThrottleFailure_StillReturnsCurrentCount(HttpStatusCode status)
    {
        ThrottleThrows(status);
        CounterReadReturns(42);

        var result = await _function.Run(AuthenticatedRequest());

        AssertCount(result, 42);
    }

    [Fact]
    public async Task ThrottledVisitor_ReturnsZeroWhenCounterMissing()
    {
        ThrottleThrows(HttpStatusCode.Conflict);
        _counter.Setup(c => c.ReadItemAsync<Counter>("1", new PartitionKey("1"), null, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CosmosException("missing", HttpStatusCode.NotFound, 0, "test", 0));

        var result = await _function.Run(AuthenticatedRequest());

        AssertCount(result, 0);
    }

    // ----- Visitor key -----

    [Fact]
    public async Task VisitorKey_PrefersCookieOverIp()
    {
        ThrottleAccepts();
        CounterPatchReturns(1);

        await _function.Run(AuthenticatedRequest(ip: "203.0.113.1", cookie: "visitor-a"));
        await _function.Run(AuthenticatedRequest(ip: "203.0.113.2", cookie: "visitor-a"));
        await _function.Run(AuthenticatedRequest(ip: "203.0.113.2"));

        Assert.Equal(_throttleKeys[0], _throttleKeys[1]);
        Assert.NotEqual(_throttleKeys[1], _throttleKeys[2]);
    }

    // ----- Settings -----

    [Fact]
    public void Settings_DefaultWindowWhenUnset()
    {
        var settings = CounterSettings.FromEnvironment(name => name == "HASH_SALT" ? "salt" : null);
        Assert.Equal(600, settings.ThrottleWindowSeconds);
        Assert.Equal("salt", settings.HashSalt);
    }

    [Theory]
    [InlineData("ten")]
    [InlineData("0")]
    [InlineData("-5")]
    public void Settings_RejectsInvalidWindow(string window)
    {
        Assert.Throws<InvalidOperationException>(() => CounterSettings.FromEnvironment(
            name => name == "HASH_SALT" ? "salt" : window));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Settings_RequiresSalt(string? salt)
    {
        Assert.Throws<InvalidOperationException>(() => CounterSettings.FromEnvironment(
            name => name == "HASH_SALT" ? salt : "600"));
    }

    [Fact]
    public void Counter_SerializesWithCosmosFieldNames()
    {
        var json = JsonSerializer.Serialize(new Counter { Count = 7 });
        Assert.Equal("{\"id\":\"1\",\"partitionKey\":\"1\",\"count\":7}", json);
    }

    // ----- Helpers -----

    private void ThrottleAccepts() =>
        _throttle.Setup(c => c.CreateItemAsync(It.IsAny<It.IsAnyType>(), It.IsAny<PartitionKey?>(), null, It.IsAny<CancellationToken>()))
            .Callback(new InvocationAction(i => _throttleKeys.Add((PartitionKey?)i.Arguments[1])));

    private void ThrottleThrows(HttpStatusCode status) =>
        _throttle.Setup(c => c.CreateItemAsync(It.IsAny<It.IsAnyType>(), It.IsAny<PartitionKey?>(), null, It.IsAny<CancellationToken>()))
            .Throws(new CosmosException("throttle", status, 0, "test", 0));

    private void CounterPatchReturns(int count) =>
        _counter.Setup(c => c.PatchItemAsync<Counter>("1", new PartitionKey("1"), It.IsAny<IReadOnlyList<PatchOperation>>(), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Mock.Of<ItemResponse<Counter>>(r => r.Resource == new Counter { Count = count }));

    private void CounterReadReturns(int count) =>
        _counter.Setup(c => c.ReadItemAsync<Counter>("1", new PartitionKey("1"), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Mock.Of<ItemResponse<Counter>>(r => r.Resource == new Counter { Count = count }));

    private async Task AssertForbidden(HttpRequest request)
    {
        var result = await _function.Run(request);

        var response = Assert.IsType<StatusCodeResult>(result);
        Assert.Equal(StatusCodes.Status403Forbidden, response.StatusCode);
        _counter.VerifyNoOtherCalls();
        _throttle.VerifyNoOtherCalls();
    }

    private static HttpRequest AuthenticatedRequest(string? ip = null, string? cookie = null)
    {
        var req = new DefaultHttpContext().Request;
        req.Headers[OriginHeader] = OriginSecret;
        if (ip is not null)
            req.Headers["X-Resume-Visitor-Ip"] = ip;
        if (cookie is not null)
            req.Headers["Cookie"] = "visitorId=" + cookie;
        return req;
    }

    private static void AssertCount(IActionResult result, int expectedCount)
    {
        var response = Assert.IsType<OkObjectResult>(result);
        Assert.Equal(expectedCount, Assert.IsType<Counter>(response.Value).Count);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(OriginSecretSetting, _originalOriginSecret);
    }
}
