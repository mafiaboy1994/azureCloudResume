using System.Text.Json;
using Company.Function;
using Microsoft.Azure.Cosmos;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var settings = CounterSettings.FromEnvironment(Environment.GetEnvironmentVariable);
var connectionString = Environment.GetEnvironmentVariable("AzureResumeConnectionString")
    ?? throw new InvalidOperationException("AzureResumeConnectionString must be set.");

var host = new HostBuilder()
    .ConfigureFunctionsWebApplication()
    .ConfigureServices(services =>
    {
        services.AddApplicationInsightsTelemetryWorkerService();
        services.ConfigureFunctionsApplicationInsights();

        services.AddSingleton(settings);
        // System.Text.Json so the [JsonPropertyName] attributes on Counter apply to Cosmos writes.
        services.AddSingleton(_ => new CosmosClient(connectionString, new CosmosClientOptions
        {
            UseSystemTextJsonSerializerWithOptions = new JsonSerializerOptions(),
        }));
    })
    .Build();

host.Run();
