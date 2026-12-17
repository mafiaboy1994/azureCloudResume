using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Cosmos;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace Company.Function;

public class GetResumeCounter
{
    private const string OriginSecretSetting = "RESUME_COUNTER_ORIGIN_SECRET";
    private const string OriginSecretHeader = "X-Origin-Secret";
    private const string VisitorIpHeader = "X-Resume-Visitor-Ip";
    private const string CounterId = "1";

    private readonly ILogger<GetResumeCounter> _logger;
    private readonly CounterSettings _settings;
    private readonly Container _counter;
    private readonly Container _throttle;

    public GetResumeCounter(ILogger<GetResumeCounter> logger, CosmosClient cosmos, CounterSettings settings)
    {
        _logger = logger;
        _settings = settings;

        var db = cosmos.GetDatabase("AzureResume");
        _counter = db.GetContainer("Counter");
        _throttle = db.GetContainer("resumeCounterThrottle");
    }

    [Function("GetResumeCounter")]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "GetResumeCounter")] HttpRequest req)
    {
        SetNoStore(req.HttpContext.Response);

        var expected = Environment.GetEnvironmentVariable(OriginSecretSetting);
        if (string.IsNullOrEmpty(expected)
            || !req.Headers.TryGetValue(OriginSecretHeader, out var supplied)
            || supplied.Count != 1
            || !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(supplied.ToString())))
        {
            return new StatusCodeResult(StatusCodes.Status403Forbidden);
        }

        var cancellationToken = req.HttpContext.RequestAborted;
        var counter = await IsNewVisit(req, cancellationToken)
            ? await IncrementAsync(cancellationToken)
            : await ReadAsync(cancellationToken);

        return new OkObjectResult(counter);
    }

    /// <summary>
    /// Records the visitor in the throttle container. Returns true only when this is the
    /// visitor's first request in the window. Throttle failures other than a conflict are
    /// logged and treated as "do not count", so the page still gets the current count.
    /// </summary>
    private async Task<bool> IsNewVisit(HttpRequest req, CancellationToken cancellationToken)
    {
        // The visitorId cookie wins when present; otherwise the IP the Worker took from CF-Connecting-IP.
        var visitorIp = IPAddress.TryParse(req.Headers[VisitorIpHeader].ToString(), out var ip)
            ? ip.ToString()
            : null;
        var rawKey = req.Cookies["visitorId"] ?? visitorIp ?? "unknown";
        var keyHash = HashKey(rawKey, _settings.HashSalt);

        try
        {
            var marker = new ThrottleDoc
            {
                id = keyHash,
                pk = keyHash,
                createdUtc = DateTime.UtcNow,
                ttl = _settings.ThrottleWindowSeconds,
            };
            await _throttle.CreateItemAsync(marker, new PartitionKey(keyHash), cancellationToken: cancellationToken);
            return true;
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.Conflict)
        {
            return false;
        }
        catch (CosmosException ex)
        {
            _logger.LogWarning(ex, "Throttle write failed with {StatusCode}; returning the count without incrementing.", ex.StatusCode);
            return false;
        }
    }

    /// <summary>Adds one to the count atomically, creating the counter document on first use.</summary>
    private async Task<Counter> IncrementAsync(CancellationToken cancellationToken)
    {
        try
        {
            var patched = await _counter.PatchItemAsync<Counter>(
                CounterId,
                new PartitionKey(CounterId),
                new[] { PatchOperation.Increment("/count", 1) },
                cancellationToken: cancellationToken);
            return patched.Resource;
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            try
            {
                var created = await _counter.CreateItemAsync(
                    new Counter { Id = CounterId, PartitionKey = CounterId, Count = 1 },
                    new PartitionKey(CounterId),
                    cancellationToken: cancellationToken);
                return created.Resource;
            }
            catch (CosmosException conflict) when (conflict.StatusCode == HttpStatusCode.Conflict)
            {
                // Another request created the document first; increment that one instead.
                return await IncrementAsync(cancellationToken);
            }
        }
    }

    private async Task<Counter> ReadAsync(CancellationToken cancellationToken)
    {
        try
        {
            var item = await _counter.ReadItemAsync<Counter>(CounterId, new PartitionKey(CounterId),
                cancellationToken: cancellationToken);
            return item.Resource;
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return new Counter { Id = CounterId, PartitionKey = CounterId, Count = 0 };
        }
    }

    private static void SetNoStore(HttpResponse response)
    {
        response.Headers["Cache-Control"] = "no-store, no-cache, must-revalidate, max-age=0";
        response.Headers["Pragma"] = "no-cache";
        response.Headers["Expires"] = "0";
        response.Headers["Surrogate-Control"] = "no-store";
    }

    private static string HashKey(string input, string salt)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{salt}:{input}")));
    }

    private sealed class ThrottleDoc
    {
        public string id { get; set; } = default!;
        public string pk { get; set; } = default!;
        public DateTime createdUtc { get; set; }
        public int ttl { get; set; } // seconds; requires TTL enabled on the container
    }
}
