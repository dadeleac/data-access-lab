using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using OpsBoard.Contracts.Http;
using OpsBoard.Data.Model;

namespace OpsBoard.IntegrationTests.Api;

public sealed class IncidentConcurrencyTests
{
    [Fact]
    public void Incident_version_uses_the_generated_postgresql_concurrency_token()
    {
        using var dbContext = TestDbContextFactory.Create();
        var property = dbContext.Model.FindEntityType(typeof(Incident))!.FindProperty(nameof(Incident.Version))!;

        Assert.True(property.IsConcurrencyToken);
        Assert.Equal(ValueGenerated.OnAddOrUpdate, property.ValueGenerated);
        Assert.Equal("xmin", property.GetColumnName(StoreObjectIdentifier.Table("Incidents")));
        Assert.Equal("xid", property.GetColumnType());
    }

    [Fact]
    public void The_strong_tag_round_trips_the_incident_id_and_version()
    {
        var tag = new IncidentVersionTag(long.MaxValue, uint.MaxValue);

        Assert.True(IncidentVersionTag.TryParse(tag.Format(), out var parsed));
        Assert.Equal(tag, parsed);
    }

    [Theory]
    [InlineData("*")]
    [InlineData("W/\"1-2\"")]
    [InlineData("\"1-2\", \"1-3\"")]
    [InlineData("\"1-0\"")]
    [InlineData("\"01-2\"")]
    public void A_tag_must_be_one_canonical_version_for_one_incident(string value)
    {
        Assert.False(IncidentVersionTag.TryParse(value, out _));
    }
}
