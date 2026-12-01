using Microsoft.EntityFrameworkCore;
using OpsBoard.Contracts.Http;
using OpsBoard.Data;
using OpsBoard.Data.Model;

internal sealed class IncidentPaginationMutations(IncidentPaginationScenario scenario)
{
    public async Task<IncidentPaginationChanges> RunAsync(string connection, CancellationToken cancellationToken)
    {
        var options = new DbContextOptionsBuilder<OpsBoardDbContext>().UseNpgsql(connection).Options;
        await using var dbContext = new OpsBoardDbContext(options);

        var before = await scenario.ReadPageAsync(IncidentPaginationContract.OffsetPath(1, 2), cancellationToken);
        var cursor = before.Page.NextCursor
            ?? throw new InvalidOperationException("The pagination mutation check needs a second page.");
        var continuationPath = IncidentPaginationContract.KeysetPath(cursor, 2);
        var originalNext = await scenario.ReadPageAsync(continuationPath, cancellationToken);
        var top = before.Page.Items[0].LastActivityAt.AddSeconds(1);
        var serviceId = await dbContext.Services.Select(service => service.Id).MinAsync(cancellationToken);

        var inserted = new List<long>(2);
        string repeated;
        string firstAfterInsert;
        string[] tiedOrder;
        try
        {
            inserted.Add(await InsertAsync(dbContext, "LAB05-CHECK-1", serviceId, top, cancellationToken));
            var offsetNext = await scenario.ReadPageAsync(IncidentPaginationContract.OffsetPath(2, 2), cancellationToken);
            var keysetNext = await scenario.ReadPageAsync(continuationPath, cancellationToken);
            repeated = offsetNext.Page.Items[0].Number;
            firstAfterInsert = keysetNext.Page.Items[0].Number;
            if (repeated != before.Page.Items[^1].Number || keysetNext.BodySha256 != originalNext.BodySha256)
            {
                throw new InvalidOperationException("Inserting before page one must shift offset and preserve the cursor continuation.");
            }

            inserted.Add(await InsertAsync(dbContext, "LAB05-CHECK-2", serviceId, top, cancellationToken));
            tiedOrder = await VerifyTieAsync(top, cancellationToken);
        }
        finally
        {
            if (inserted.Count > 0)
            {
                await dbContext.Incidents.Where(incident => inserted.Contains(incident.Id)).ExecuteDeleteAsync();
            }
        }

        var moved = originalNext.Page.Items[0];
        var movedRow = dbContext.Incidents.Where(incident => incident.Number == moved.Number);
        string firstAfterMove;
        try
        {
            var updated = await movedRow
                .Where(incident => incident.LastActivityAt == moved.LastActivityAt)
                .ExecuteUpdateAsync(setters => setters.SetProperty(incident => incident.LastActivityAt, top), cancellationToken);
            if (updated != 1)
            {
                throw new InvalidOperationException("The incident selected for the move changed unexpectedly.");
            }

            var refreshed = await scenario.ReadPageAsync(IncidentPaginationContract.OffsetPath(1, 2), cancellationToken);
            var keysetNext = await scenario.ReadPageAsync(continuationPath, cancellationToken);
            firstAfterMove = keysetNext.Page.Items[0].Number;
            if (refreshed.Page.Items[0].Number != moved.Number
                || firstAfterMove != originalNext.Page.Items[1].Number
                || keysetNext.Page.Items.Any(item => item.Number == moved.Number))
            {
                throw new InvalidOperationException("The old cursor must skip the incident moved ahead of it.");
            }
        }
        finally
        {
            await movedRow.Where(incident => incident.LastActivityAt == top)
                .ExecuteUpdateAsync(setters => setters.SetProperty(incident => incident.LastActivityAt, moved.LastActivityAt));
        }

        return new IncidentPaginationChanges(repeated, firstAfterInsert, moved.Number, firstAfterMove, tiedOrder);
    }

    private async Task<string[]> VerifyTieAsync(DateTimeOffset timestamp, CancellationToken cancellationToken)
    {
        var first = await scenario.ReadPageAsync(IncidentPaginationContract.KeysetPath(null, 1), cancellationToken);
        var cursor = first.Page.NextCursor
            ?? throw new InvalidOperationException("The first tied incident must have a continuation cursor.");
        var next = await scenario.ReadPageAsync(IncidentPaginationContract.KeysetPath(cursor, 1), cancellationToken);
        var offset = await scenario.ReadPageAsync(IncidentPaginationContract.OffsetPath(2, 1), cancellationToken);
        if (first.Page.Items is not [{ Number: "LAB05-CHECK-2" } latest] || latest.LastActivityAt != timestamp
            || next.Page.Items is not [{ Number: "LAB05-CHECK-1" } previous] || previous.LastActivityAt != timestamp
            || next.BodySha256 != offset.BodySha256)
        {
            throw new InvalidOperationException("Pagination must use descending incident ID to split equal timestamps.");
        }

        return [latest.Number, previous.Number];
    }

    private static async Task<long> InsertAsync(
        OpsBoardDbContext dbContext, string number, long serviceId, DateTimeOffset timestamp,
        CancellationToken cancellationToken)
    {
        var incident = new Incident
        {
            Number = number,
            ServiceId = serviceId,
            Title = "Pagination verification incident",
            Description = "Temporary incident inserted between requests.",
            Status = IncidentStatus.Open,
            Severity = IncidentSeverity.Low,
            CreatedAt = timestamp,
            LastActivityAt = timestamp,
            SlaDueAt = timestamp.AddDays(1)
        };
        dbContext.Incidents.Add(incident);
        await dbContext.SaveChangesAsync(cancellationToken);
        dbContext.Entry(incident).State = EntityState.Detached;
        return incident.Id;
    }
}
