using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using OpsBoard.Contracts.Configuration;
using OpsBoard.Contracts.Http;

internal sealed class IncidentPaginationScenario(HttpClient httpClient, TimeProvider timeProvider)
{
    private const int PageSize = IncidentPaginationContract.DefaultPageSize;
    private const int SampleCount = 5;

    public async Task<IncidentPaginationReport> RunAsync(
        DatasetOptions dataset, string? mutationConnection, CancellationToken cancellationToken = default)
    {
        int[] pages = dataset.IsPagination ? [1, 50, 500] : [1, 2];
        var results = new List<IncidentPageMeasurement>(pages.Length * 2);

        foreach (var page in pages)
        {
            var anchor = await GetAnchorAsync(page, cancellationToken);
            var offsetPath = IncidentPaginationContract.OffsetPath(page, PageSize);
            var keysetPath = IncidentPaginationContract.KeysetPath(anchor, PageSize);
            var offsetWarmup = await ReadPageAsync(offsetPath, cancellationToken);
            await ReadPageAsync(keysetPath, cancellationToken);
            var expectedHasMore = page * PageSize < dataset.ExpectedActiveIncidentCount;
            var offsetSamples = new List<PageSample>(SampleCount);
            var keysetSamples = new List<PageSample>(SampleCount);

            for (var sample = 0; sample < SampleCount; sample++)
            {
                if (sample % 2 == 0)
                {
                    offsetSamples.Add(await ReadPageAsync(offsetPath, cancellationToken));
                    keysetSamples.Add(await ReadPageAsync(keysetPath, cancellationToken));
                }
                else
                {
                    keysetSamples.Add(await ReadPageAsync(keysetPath, cancellationToken));
                    offsetSamples.Add(await ReadPageAsync(offsetPath, cancellationToken));
                }
            }

            foreach (var sample in offsetSamples.Concat(keysetSamples))
            {
                AssertPage(sample, PageSize, expectedHasMore, offsetWarmup.BodySha256);
            }

            var offsetExplain = dataset.IsPagination
                ? await ExplainAsync(IncidentPaginationContract.OffsetPath(page, PageSize, explain: true), cancellationToken)
                : null;
            var keysetExplain = dataset.IsPagination
                ? await ExplainAsync(IncidentPaginationContract.KeysetPath(anchor, PageSize, explain: true), cancellationToken)
                : null;
            results.Add(Summarize(IncidentPaginationContract.Offset, page, offsetSamples, offsetExplain));
            results.Add(Summarize(IncidentPaginationContract.Keyset, page, keysetSamples, keysetExplain));
        }

        IncidentPaginationChanges? changes = null;
        if (!dataset.IsPagination)
        {
            await VerifyRequestBoundariesAsync(cancellationToken);
            if (!dataset.Persist)
            {
                var connection = mutationConnection
                    ?? throw new InvalidOperationException("The pagination mutation check requires a disposable database.");
                changes = await new IncidentPaginationMutations(this).RunAsync(connection, cancellationToken);
            }
        }

        return new IncidentPaginationReport("active-incident-pagination", timeProvider.GetUtcNow(), results, changes);
    }

    internal async Task<PageSample> ReadPageAsync(string path, CancellationToken cancellationToken)
    {
        var start = timeProvider.GetTimestamp();
        using var response = await httpClient.GetAsync(path, cancellationToken);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        var elapsed = timeProvider.GetElapsedTime(start).TotalMilliseconds;
        var page = JsonSerializer.Deserialize<Page>(body, JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException($"Missing page body at '{path}'.");
        return new PageSample(
            page,
            ScenarioSupport.ReadIntHeader(response, IncidentMetricsHeaders.QueryCount),
            ScenarioSupport.ReadDoubleHeader(response, IncidentMetricsHeaders.QueryDuration),
            ScenarioSupport.ReadDoubleHeader(response, IncidentMetricsHeaders.DataAccessElapsed),
            elapsed,
            ScenarioSupport.Hash(body));
    }

    private async Task<string?> GetAnchorAsync(int page, CancellationToken cancellationToken)
    {
        if (page == 1)
        {
            return null;
        }

        var anchorPage = await ReadPageAsync(
            IncidentPaginationContract.OffsetPath((page - 1) * PageSize, 1), cancellationToken);
        AssertPage(anchorPage, 1, hasMore: true);
        return anchorPage.Page.NextCursor;
    }

    private async Task VerifyRequestBoundariesAsync(CancellationToken cancellationToken)
    {
        var empty = await ReadPageAsync(IncidentPaginationContract.OffsetPath(3, PageSize), cancellationToken);
        AssertPage(empty, 0, hasMore: false);

        string[] invalidPaths =
        [
            IncidentPaginationContract.KeysetPath("invalid", PageSize),
            IncidentPaginationContract.OffsetPath(0, PageSize),
            IncidentPaginationContract.OffsetPath(int.MaxValue, PageSize),
            IncidentPaginationContract.OffsetPath(1, 101),
            IncidentPaginationContract.KeysetPath(null, PageSize) + "&page=2",
            IncidentPaginationContract.OffsetPath(1, PageSize) + "&cursor=invalid"
        ];
        foreach (var path in invalidPaths)
        {
            using var response = await httpClient.GetAsync(path, cancellationToken);
            if (response.StatusCode != HttpStatusCode.BadRequest)
            {
                throw new InvalidOperationException($"Expected HTTP 400 at '{path}', received {response.StatusCode}.");
            }
        }
    }

    private async Task<string> ExplainAsync(string path, CancellationToken cancellationToken)
    {
        var plan = await httpClient.GetFromJsonAsync<string[]>(path, cancellationToken);
        if (plan is not { Length: > 0 })
        {
            throw new InvalidOperationException($"PostgreSQL returned an empty execution plan at '{path}'.");
        }

        return string.Join('\n', plan);
    }

    private static void AssertPage(PageSample sample, int itemCount, bool hasMore, string? expectedHash = null)
    {
        if (sample.QueryCount != 1 || sample.Page.Items.Length != itemCount || sample.Page.HasMore != hasMore
            || (sample.Page.NextCursor is not null) != hasMore
            || (expectedHash is not null && sample.BodySha256 != expectedHash))
        {
            throw new InvalidOperationException(
                $"Invalid pagination result: {sample.QueryCount} commands, {sample.Page.Items.Length} items, "
                + $"hasMore={sample.Page.HasMore}, hash={sample.BodySha256}. Expected 1 command, {itemCount} items, "
                + $"hasMore={hasMore}, hash={expectedHash ?? "(any)"}.");
        }
    }

    private static IncidentPageMeasurement Summarize(
        string strategy, int page, List<PageSample> samples, string? explain)
    {
        var first = samples[0];
        return new IncidentPageMeasurement(strategy, page, PageSize, first.Page.Items.Length,
            first.Page.HasMore, first.QueryCount,
            ScenarioSupport.Median(samples.Select(sample => sample.QueryMilliseconds)),
            ScenarioSupport.Median(samples.Select(sample => sample.AccessMilliseconds)),
            ScenarioSupport.Median(samples.Select(sample => sample.HttpMilliseconds)),
            first.BodySha256, explain);
    }

    internal sealed record Page(PageItem[] Items, bool HasMore, string? NextCursor);
    internal sealed record PageItem(string Number, DateTimeOffset LastActivityAt);
    internal sealed record PageSample(
        Page Page, int QueryCount, double QueryMilliseconds, double AccessMilliseconds,
        double HttpMilliseconds, string BodySha256);
}
