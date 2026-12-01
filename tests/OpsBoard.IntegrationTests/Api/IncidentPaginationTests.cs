using Microsoft.EntityFrameworkCore;
using OpsBoard.Api.Incidents;
using OpsBoard.Api.Incidents.Queries;
using OpsBoard.Contracts.Http;

namespace OpsBoard.IntegrationTests.Api;

public sealed class IncidentPaginationTests
{
    [Fact]
    public void Cursor_round_trips_the_exact_utc_instant_and_id()
    {
        var cursor = new IncidentPageCursor(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddTicks(12340),
            long.MaxValue);

        Assert.True(IncidentPageCursor.TryDecode(cursor.Encode(), out var decoded));
        Assert.Equal(cursor, decoded);
    }

    [Fact]
    public void Keyset_translates_to_a_lexicographic_comparison_and_looks_ahead_one_row()
    {
        using var dbContext = TestDbContextFactory.Create();
        var cursor = new IncidentPageCursor(DateTimeOffset.UnixEpoch, 123);
        var (request, errors) = IncidentPageRequest.Parse(IncidentPaginationContract.Keyset, null, cursor.Encode(), 50);

        var sql = IncidentPaginationQuery.Create(dbContext, request).ToQueryString();

        Assert.Empty(errors);
        Assert.Contains("\"LastActivityAt\", i.\"Id\") <", sql, StringComparison.Ordinal);
        Assert.Contains("ORDER BY i.\"LastActivityAt\" DESC, i.\"Id\" DESC", sql, StringComparison.Ordinal);
        Assert.Contains("'51'", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("OFFSET", sql, StringComparison.Ordinal);
    }
}
