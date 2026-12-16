using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpsBoard.Contracts.Configuration;
using OpsBoard.Contracts.Hosting;

var builder = Host.CreateApplicationBuilder(args);
var datasetOptions = builder.Configuration
    .GetSection(DatasetOptions.ConfigurationSectionName)
    .Get<DatasetOptions>() ?? new DatasetOptions();
var scenarioOptions = builder.Configuration
    .GetSection(ScenarioOptions.ConfigurationSectionName)
    .Get<ScenarioOptions>();

builder.AddServiceDefaults();
builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);
builder.Logging.AddFilter("Polly", LogLevel.Warning);
builder.Services.AddHttpClient(
    OpsBoardResourceNames.Api,
    client => client.BaseAddress = new Uri(OpsBoardResourceNames.ApiServiceUri));

using var host = builder.Build();
using var scope = host.Services.CreateScope();
var httpClientFactory = scope.ServiceProvider.GetRequiredService<IHttpClientFactory>();
var timeProvider = scope.ServiceProvider.GetRequiredService<TimeProvider>();
var httpClient = httpClientFactory.CreateClient(OpsBoardResourceNames.Api);

var activeIncidentList = new ActiveIncidentListScenario(httpClient, timeProvider);
var activeIncidentDetails = new ActiveIncidentDetailsScenario(
    httpClient, timeProvider, datasetOptions.IsReferenceDataset);
var activeIncidentSummary = new ActiveIncidentSummaryScenario(httpClient, timeProvider);
var incidentUpdateScan = new IncidentUpdateScanScenario(httpClient, timeProvider);
var pagination = new IncidentPaginationScenario(httpClient, timeProvider);
var updateCount = datasetOptions.ExpectedUpdateCount;
var mutationConnection = datasetOptions.Persist || datasetOptions.IsPagination
    ? null
    : builder.Configuration.GetConnectionString(OpsBoardResourceNames.Database);
object report = scenarioOptions?.Lab04Strategy is { } strategy
    ? new { Lab04 = await incidentUpdateScan.RunAsync(updateCount, strategy) }
    : datasetOptions.IsPagination
        ? new { Lab05 = await pagination.RunAsync(datasetOptions, mutationConnection) }
        : new ScenarioRunReport(
            timeProvider.GetUtcNow(),
            await activeIncidentList.RunAsync(),
            await activeIncidentDetails.RunAsync(),
            await activeIncidentSummary.RunAsync(),
            await incidentUpdateScan.RunAsync(updateCount),
            await pagination.RunAsync(datasetOptions, mutationConnection),
            mutationConnection is null
                ? null
                : await new IncidentConcurrencyScenario(httpClient, timeProvider)
                    .RunAsync(mutationConnection, datasetOptions.ReferenceTime));

Console.WriteLine(JsonSerializer.Serialize(
    report,
    new JsonSerializerOptions
    {
        Converters = { new JsonStringEnumConverter() },
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    }));
