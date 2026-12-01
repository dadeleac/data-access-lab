using Microsoft.EntityFrameworkCore;
using OpsBoard.Contracts.Configuration;
using OpsBoard.Data;
using OpsBoard.Data.Model;

namespace OpsBoard.DataGenerator.Generation;

internal static class PaginationDataset
{
    public static async Task AppendAsync(
        OpsBoardDbContext dbContext, DatasetOptions options, CancellationToken cancellationToken)
    {
        var extraActive = DatasetOptions.PaginationActiveIncidentCount - DatasetOptions.DefaultActiveIncidentCount;
        var extraTotal = DatasetOptions.PaginationIncidentCount - DatasetOptions.DefaultIncidentCount;

        // Cycle through activity timestamps so both active and closed incidents share timestamps.
        // The extra incidents have no children and use the services seeded by the base profile.
        var added = await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            WITH service_ids AS (
                SELECT array_agg("Id" ORDER BY "Slug") AS ids FROM "Services"
            ), source AS (
                SELECT n, ids[1 + n % cardinality(ids)] AS service_id,
                    {options.ReferenceTime} - ((n + abs({options.Seed}::bigint)) % 20000) * interval '1 minute'
                        AS activity,
                    CASE
                        WHEN n > {extraActive} THEN {(int)IncidentStatus.Closed}
                        WHEN n % 2 = 0 THEN {(int)IncidentStatus.Open}
                        ELSE {(int)IncidentStatus.Investigating}
                    END AS status
                FROM generate_series(1, {extraTotal}) AS n CROSS JOIN service_ids
            )
            INSERT INTO "Incidents" (
                "Number", "ServiceId", "Title", "Description", "Status", "Severity",
                "CreatedAt", "ResolvedAt", "ClosedAt", "LastActivityAt", "SlaDueAt")
            SELECT 'PAGE-' || lpad(n::text, 6, '0'), service_id,
                'Pagination incident ' || n, 'Synthetic incident for the pagination laboratory.',
                status, {(int)IncidentSeverity.Low}, activity - interval '1 day',
                CASE WHEN status = {(int)IncidentStatus.Closed} THEN activity END,
                CASE WHEN status = {(int)IncidentStatus.Closed} THEN activity END,
                activity, activity + interval '1 day'
            FROM source
            ORDER BY n
            """, cancellationToken);

        if (added != extraTotal)
        {
            throw new InvalidOperationException($"Expected {extraTotal} additional incidents, inserted {added}.");
        }

        await dbContext.Database.ExecuteSqlRawAsync("""ANALYZE "Incidents" """, cancellationToken);
    }
}
