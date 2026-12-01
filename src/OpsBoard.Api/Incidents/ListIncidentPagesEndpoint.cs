using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using OpsBoard.Api.Diagnostics;
using OpsBoard.Api.Incidents.Queries;
using OpsBoard.Contracts.Http;
using OpsBoard.Data;

namespace OpsBoard.Api.Incidents;

internal static class ListIncidentPagesEndpoint
{
    public static IEndpointRouteBuilder MapIncidentPages(this IEndpointRouteBuilder endpoints, bool explainEnabled)
    {
        endpoints.MapGet(IncidentPaginationContract.Route, ExecuteAsync)
            .WithName("ListIncidentPages")
            .WithSummary("Paginates active incidents by offset or cursor.");

        if (explainEnabled)
        {
            endpoints.MapGet(IncidentPaginationContract.ExplainRoute, ExplainAsync)
                .ExcludeFromDescription();
        }

        return endpoints;
    }

    private static async Task<Results<Ok<IncidentPage>, ValidationProblem>> ExecuteAsync(
        string? strategy, int? page, string? cursor, int? pageSize,
        OpsBoardDbContext dbContext, DbCommandMetrics commandMetrics, TimeProvider timeProvider,
        HttpResponse response, CancellationToken cancellationToken)
    {
        var (request, errors) = IncidentPageRequest.Parse(strategy, page, cursor, pageSize);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        commandMetrics.Reset();
        var startedAt = timeProvider.GetTimestamp();
        var rows = await IncidentPaginationQuery.Create(dbContext, request).ToListAsync(cancellationToken);
        IncidentMetricsResponse.Write(response, request.Strategy, commandMetrics, timeProvider.GetElapsedTime(startedAt));

        var hasMore = rows.Count > request.PageSize;
        string? nextCursor = null;
        if (hasMore)
        {
            rows.RemoveAt(request.PageSize);
            var last = rows[^1];
            nextCursor = new IncidentPageCursor(last.Item.LastActivityAt, last.Id).Encode();
        }

        return TypedResults.Ok(new IncidentPage(rows.Select(row => row.Item).ToArray(), hasMore, nextCursor));
    }

    private static async Task<Results<Ok<string[]>, ValidationProblem>> ExplainAsync(
        string? strategy, int? page, string? cursor, int? pageSize,
        OpsBoardDbContext dbContext, CancellationToken cancellationToken)
    {
        var (request, errors) = IncidentPageRequest.Parse(strategy, page, cursor, pageSize);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        await using var command = IncidentPaginationQuery.Create(dbContext, request).CreateDbCommand();
        command.CommandText = "EXPLAIN (ANALYZE, BUFFERS) " + command.CommandText;
        await dbContext.Database.OpenConnectionAsync(cancellationToken);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var lines = new List<string>();
        while (await reader.ReadAsync(cancellationToken))
        {
            lines.Add(reader.GetString(0));
        }

        return TypedResults.Ok(lines.ToArray());
    }
}

internal sealed record IncidentPage(IReadOnlyList<IncidentSummaryItem> Items, bool HasMore, string? NextCursor);
