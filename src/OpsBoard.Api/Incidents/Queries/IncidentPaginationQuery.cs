using Microsoft.EntityFrameworkCore;
using OpsBoard.Contracts.Http;
using OpsBoard.Data;

namespace OpsBoard.Api.Incidents.Queries;

internal static class IncidentPaginationQuery
{
    public static IQueryable<IncidentSummaryRow> Create(
        OpsBoardDbContext dbContext, IncidentPageRequest request)
    {
        var query = ActiveIncidentListQuery.CreateOrdered(dbContext)
            .TagWith("Lab 05: paginate active incidents");

        if (request.Strategy == IncidentPaginationContract.Offset)
        {
            query = query.Skip(request.Offset);
        }
        else if (request.Cursor is { } cursor)
        {
            query = query.Where(incident => EF.Functions.LessThan(
                ValueTuple.Create(incident.LastActivityAt, incident.Id),
                ValueTuple.Create(cursor.LastActivityAt, cursor.Id)));
        }

        return ActiveIncidentSummaryQuery.ProjectPageRows(query.Take(request.PageSize + 1));
    }
}
