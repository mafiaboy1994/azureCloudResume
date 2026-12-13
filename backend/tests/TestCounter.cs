using System;
using System.Net;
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
    private const string LegacySecretSetting = "RESUME_COUNTER_SECRET";
    private const string OriginSecretSetting = "RESUME_COUNTER_ORIGIN_SECRET";
    private const string OriginHeader = "X-Origin-Secret";
    private const string LegacyToken = "test-legacy-token";
    private const string OriginSecret = "test-origin-secret";

    private readonly string? _originalLegacySecret = Environment.GetEnvironmentVariable(LegacySecretSetting);
    private readonly string? _originalOriginSecret = Environment.GetEnvironmentVariable(OriginSecretSetting);
    private readonly Mock<Container> _counter = new(MockBehavior.Strict);
    private readonly Mock<Container> _throttle = new();
    private readonly GetResumeCounter _function;

    public TestCounter()
    {
        Environment.SetEnvironmentVariable(LegacySecretSetting, LegacyToken);
        Environment.SetEnvironmentVariable(OriginSecretSetting, OriginSecret);

        var database = new Mock<Database>(MockBehavior.Strict);
        database.Setup(db => db.GetContainer("Counter")).Returns(_counter.Object);
        database.Setup(db => db.GetContainer("resumeCounterThrottle")).Returns(_throttle.Object);
        var cosmos = new Mock<CosmosClient>(MockBehavior.Strict);
        cosmos.Setup(client => client.GetDatabase("AzureResume")).Returns(database.Object);
        _function = new GetResumeCounter(NullLogger<GetResumeCounter>.Instance, cosmos.Object);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-secret")]
    [InlineData(LegacyToken)]
    public async Task HeaderRoute_RejectsMissingOrIncorrectSecret(string? secret)
    {
        var req = new DefaultHttpContext().Request;
        req.QueryString = new QueryString("?token=" + LegacyToken);
        if (secret is not null)
            req.Headers[OriginHeader] = secret;

        await AssertForbidden(req);
    }

    [Fact]
    public Task HeaderRoute_RejectsMultipleSecretValues()
    {
        var req = new DefaultHttpContext().Request;
        req.Headers[OriginHeader] = new StringValues(new[] { OriginSecret, OriginSecret });

        return AssertForbidden(req);
    }

    [Fact]
    public Task HeaderRoute_RejectsRequestsWhenSecretIsUnconfigured()
    {
        Environment.SetEnvironmentVariable(OriginSecretSetting, null);
        return AssertForbidden(AuthenticatedRequest());
    }

    [Fact]
    public async Task HeaderRoute_ReadsAndUpdatesCounterAfterAuthentication()
    {
        var counter = new Counter { Count = 41 };
        var item = Mock.Of<ItemResponse<Counter>>(response => response.Resource == counter);
        _counter.Setup(c => c.ReadItemAsync<Counter>("1", new PartitionKey("1"), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(item);
        var req = AuthenticatedRequest();

        var result = await _function.RunWithOriginSecret(req);

        AssertCounterResponse(result, 42);
        Assert.Same(counter, result.UpdatedCounter);
        Assert.Contains("no-store", req.HttpContext.Response.Headers["Cache-Control"].ToString());
        _counter.Verify(c => c.ReadItemAsync<Counter>("1", new PartitionKey("1"), null, It.IsAny<CancellationToken>()), Times.Once);
        _throttle.Verify(c => c.CreateItemAsync(It.IsAny<It.IsAnyType>(), It.IsAny<PartitionKey?>(), null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task HeaderRoute_DoesNotWriteCounterWhenVisitorIsThrottled()
    {
        var counter = new Counter { Count = 42 };
        var item = Mock.Of<ItemResponse<Counter>>(response => response.Resource == counter);
        _counter.Setup(c => c.ReadItemAsync<Counter>("1", new PartitionKey("1"), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(item);
        _throttle.Setup(c => c.CreateItemAsync(It.IsAny<It.IsAnyType>(), It.IsAny<PartitionKey?>(), null, It.IsAny<CancellationToken>()))
            .Throws(new CosmosException("Already counted", HttpStatusCode.Conflict, 0, "test", 0));

        var result = await _function.RunWithOriginSecret(AuthenticatedRequest());

        AssertCounterResponse(result, 42);
        Assert.Null(result.UpdatedCounter);
    }

    [Fact]
    public async Task LegacyRoute_WithValidToken_IncrementsAndReturnsOk()
    {
        var req = new DefaultHttpContext().Request;
        var counter = new Counter { Count = 41 };

        var result = await _function.Run(req, counter, LegacyToken);

        AssertCounterResponse(result, 42);
        Assert.Same(counter, result.UpdatedCounter);
        _counter.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task LegacyRoute_WithInvalidToken_ReturnsUnauthorized()
    {
        var req = AuthenticatedRequest();

        var result = await _function.Run(req, new Counter(), "wrong-token");

        Assert.IsType<UnauthorizedResult>(result.HttpResponse);
        Assert.Null(result.UpdatedCounter);
        AssertNoCosmosCalls();
    }

    private async Task AssertForbidden(HttpRequest request)
    {
        var result = await _function.RunWithOriginSecret(request);

        var response = Assert.IsType<StatusCodeResult>(result.HttpResponse);
        Assert.Equal(StatusCodes.Status403Forbidden, response.StatusCode);
        Assert.Null(result.UpdatedCounter);
        AssertNoCosmosCalls();
    }

    private void AssertNoCosmosCalls()
    {
        _counter.VerifyNoOtherCalls();
        _throttle.VerifyNoOtherCalls();
    }

    private static HttpRequest AuthenticatedRequest()
    {
        var req = new DefaultHttpContext().Request;
        req.Headers[OriginHeader] = OriginSecret;
        return req;
    }

    private static void AssertCounterResponse(GetResumeCounter.ResumeCounterResponse result, int expectedCount)
    {
        var response = Assert.IsType<OkObjectResult>(result.HttpResponse);
        Assert.Equal(expectedCount, Assert.IsType<Counter>(response.Value).Count);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(LegacySecretSetting, _originalLegacySecret);
        Environment.SetEnvironmentVariable(OriginSecretSetting, _originalOriginSecret);
    }
}
