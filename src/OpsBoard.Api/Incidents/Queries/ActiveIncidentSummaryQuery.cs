using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using OpsBoard.Data;
using OpsBoard.Data.Model;

namespace OpsBoard.Api.Incidents.Queries;

internal static class ActiveIncidentSummaryQuery
{
    private static readonly Expression<Func<Incident, IncidentSummaryItem>> Projection =
        incident => new IncidentSummaryItem(
            incident.Number,
            incident.Title,
            incident.Status,
            incident.Severity,
            incident.Service.Name,
            incident.Service.Team.Name,
            incident.Assignee == null ? null : incident.Assignee.DisplayName,
            incident.LastActivityAt);

    private static readonly Func<Incident, IncidentSummaryItem> Map = Projection.Compile();
    private static readonly Expression<Func<Incident, IncidentSummaryRow>> PageProjection = IncludeCursorId();

    public static IQueryable<Incident> CreateFullEntityQuery(OpsBoardDbContext dbContext, int limit) =>
        ActiveIncidentListQuery.Create(dbContext, limit)
            .TagWith("Lab 03: materialize full incident and reference entities")
            .Include(incident => incident.Service)
                .ThenInclude(service => service.Team)
            .Include(incident => incident.Assignee);

    public static IQueryable<IncidentSummaryItem> CreateProjectedQuery(OpsBoardDbContext dbContext, int limit) =>
        ActiveIncidentListQuery.Create(dbContext, limit)
            .TagWith("Lab 03: project eight incident summary fields")
            .Select(Projection);

    public static IQueryable<IncidentSummaryRow> ProjectPageRows(IQueryable<Incident> query) =>
        query.Select(PageProjection);

    public static async Task<IReadOnlyList<IncidentSummaryItem>> LoadFullEntitiesAsync(
        OpsBoardDbContext dbContext,
        int limit,
        CancellationToken cancellationToken)
    {
        var incidents = await CreateFullEntityQuery(dbContext, limit).ToListAsync(cancellationToken);
        return incidents.Select(Map).ToArray();
    }

    private static Expression<Func<Incident, IncidentSummaryRow>> IncludeCursorId()
    {
        Expression<Func<long, IncidentSummaryItem, IncidentSummaryRow>> row = (id, item) => new(id, item);
        var incident = Projection.Parameters[0];
        var id = Expression.Property(incident, nameof(Incident.Id));
        return Expression.Lambda<Func<Incident, IncidentSummaryRow>>(
            Expression.Invoke(row, id, Projection.Body), incident);
    }
}

internal readonly record struct IncidentSummaryRow(long Id, IncidentSummaryItem Item);
