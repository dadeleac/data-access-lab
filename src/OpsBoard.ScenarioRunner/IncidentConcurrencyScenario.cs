using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using OpsBoard.Contracts.Http;
using OpsBoard.Data;
using OpsBoard.Data.Model;

internal sealed class IncidentConcurrencyScenario(HttpClient httpClient, TimeProvider timeProvider)
{
    private const string Number = "LAB06-CHECK";
    private const string InitialTitle = "Intermittent payment failures";
    private const string FirstTitle = "Card payments failing";
    private const string SecondTitle = "Mobile checkout failing";
    private static readonly string Path = IncidentTitleContract.CreateRequestPath(Number);

    public async Task<IncidentConcurrencyReport> RunAsync(
        string connection, DateTimeOffset referenceTime, CancellationToken cancellationToken = default)
    {
        var options = new DbContextOptionsBuilder<OpsBoardDbContext>().UseNpgsql(connection).Options;
        await using var fixtures = new OpsBoardDbContext(options);
        var incident = new Incident
        {
            Number = Number,
            Title = InitialTitle,
            Description = "Temporary incident for concurrency verification.",
            ServiceId = await fixtures.Services.MinAsync(service => service.Id, cancellationToken),
            Status = IncidentStatus.Open,
            Severity = IncidentSeverity.Low,
            CreatedAt = referenceTime,
            LastActivityAt = referenceTime,
            SlaDueAt = referenceTime.AddDays(1)
        };
        fixtures.Incidents.Add(incident);
        await fixtures.SaveChangesAsync(cancellationToken);

        try
        {
            var (reloaded, reloadedSql) = await RunWithReloadedVersionAsync(connection, cancellationToken);
            var current = await ReadAsync(cancellationToken);
            await SaveAsync(InitialTitle, current.Tag, cancellationToken);
            var (observed, observedSql) = await RunWithObservedVersionAsync(cancellationToken);

            Require(reloadedSql == observedSql
                && reloadedSql.Contains("AND xmin = ", StringComparison.Ordinal)
                && reloadedSql.Contains("RETURNING xmin", StringComparison.Ordinal),
                "Both strategies must use the same UPDATE with the concurrency predicate and RETURNING xmin.");

            var latest = await ReadAsync(cancellationToken);
            await VerifyInvalidRequestsAsync(latest, cancellationToken);
            var retried = await SaveAsync(SecondTitle, latest.Tag, cancellationToken);
            Require(await ReadAsync(cancellationToken) == retried, "The explicit retry must persist the proposed title.");

            var (statuses, winner) = await VerifySimultaneousEditsAsync(retried, cancellationToken);
            return new IncidentConcurrencyReport(
                "incident-title-concurrency", timeProvider.GetUtcNow(), observedSql,
                FirstTitle, SecondTitle, [reloaded, observed], retried.Title, statuses, winner);
        }
        finally
        {
            await fixtures.Incidents.Where(row => row.Id == incident.Id).ExecuteDeleteAsync();
        }
    }

    private async Task<(IncidentConcurrencyResult Result, string Sql)> RunWithReloadedVersionAsync(
        string connection, CancellationToken cancellationToken)
    {
        var (before, afterFirstSave) = await SaveFirstEditAsync(cancellationToken);
        var trace = new IncidentTitleSqlInterceptor();
        var options = new DbContextOptionsBuilder<OpsBoardDbContext>().UseNpgsql(connection).AddInterceptors(trace).Options;
        await using var dbContext = new OpsBoardDbContext(options);
        var incident = await dbContext.Incidents.SingleAsync(row => row.Number == Number, cancellationToken);

        // This is the control: keep the original version EF captured while reloading B's write.
        var reloadedVersion = dbContext.Entry(incident).Property(row => row.Version).OriginalValue;
        Require(reloadedVersion == afterFirstSave.Tag.Version && incident.Title == FirstTitle,
            "The control must reload the title and version stored by the first operator.");
        var changed = await IncidentTitleUpdate.SaveAsync(dbContext, incident, SecondTitle, cancellationToken);
        var stored = await ReadAsync(cancellationToken);
        Require(changed == 1 && trace.CheckedVersion == reloadedVersion
            && stored.Title == SecondTitle && stored.Tag.Version == incident.Version && stored.Tag != afterFirstSave.Tag,
            "Using EF's reloaded original version must overwrite the first edit.");

        return (new IncidentConcurrencyResult("reloaded-version", before.Tag.Version, reloadedVersion,
            reloadedVersion, changed, null, stored.Title),
            trace.Sql ?? throw new InvalidOperationException("The control UPDATE was not captured."));
    }

    private async Task<(IncidentConcurrencyResult Result, string Sql)> RunWithObservedVersionAsync(
        CancellationToken cancellationToken)
    {
        var (before, afterFirstSave) = await SaveFirstEditAsync(cancellationToken);
        var stale = await PatchAsync(SecondTitle, before.Tag.Format(), cancellationToken);
        var trace = stale.Trace ?? throw new InvalidOperationException("The stale UPDATE was not captured.");
        var stored = await ReadAsync(cancellationToken);
        Require(stale.Status == HttpStatusCode.PreconditionFailed && stored == afterFirstSave
            && trace.LoadedVersion == afterFirstSave.Tag.Version && trace.CheckedVersion == before.Tag.Version,
            "Using the version seen by the second operator must reject the edit and preserve the first one.");

        var unchangedTitle = await PatchAsync(FirstTitle, before.Tag.Format(), cancellationToken);
        Require(unchangedTitle.Status == HttpStatusCode.PreconditionFailed
            && unchangedTitle.Trace?.CheckedVersion == before.Tag.Version
            && await ReadAsync(cancellationToken) == afterFirstSave,
            "The API must also check a stale version when the requested title matches the stored title.");

        return (new IncidentConcurrencyResult("user-version", before.Tag.Version, trace.LoadedVersion,
            trace.CheckedVersion, 0, (int)stale.Status, stored.Title), trace.Sql);
    }

    private async Task<(TitleSnapshot Before, TitleSnapshot AfterFirstSave)> SaveFirstEditAsync(
        CancellationToken cancellationToken)
    {
        var operatorA = await ReadAsync(cancellationToken);
        var operatorB = await ReadAsync(cancellationToken);
        Require(operatorA == operatorB && operatorA.Title == InitialTitle,
            "Both operators must start from the same title and ETag.");
        return (operatorB, await SaveAsync(FirstTitle, operatorA.Tag, cancellationToken));
    }

    private async Task VerifyInvalidRequestsAsync(TitleSnapshot current, CancellationToken cancellationToken)
    {
        var missing = await PatchAsync(SecondTitle, null, cancellationToken);
        var malformed = await PatchAsync(SecondTitle, "*", cancellationToken);
        var invalidTitle = await PatchAsync(" ", current.Tag.Format(), cancellationToken);
        Require(missing.Status == HttpStatusCode.PreconditionRequired
            && malformed.Status == HttpStatusCode.BadRequest
            && invalidTitle.Status == HttpStatusCode.BadRequest
            && missing.Trace is null && malformed.Trace is null && invalidTitle.Trace is null
            && await ReadAsync(cancellationToken) == current,
            "Missing and invalid edit preconditions must be rejected before issuing an UPDATE.");
    }

    private async Task<(int[] Statuses, string Winner)> VerifySimultaneousEditsAsync(
        TitleSnapshot before, CancellationToken cancellationToken)
    {
        var writes = await Task.WhenAll(
            PatchAsync("Simultaneous edit A", before.Tag.Format(), cancellationToken),
            PatchAsync("Simultaneous edit B", before.Tag.Format(), cancellationToken));
        var statuses = writes.Select(write => (int)write.Status).Order().ToArray();
        var winner = writes.FirstOrDefault(write => write.Status == HttpStatusCode.OK)?.Snapshot;
        var stored = await ReadAsync(cancellationToken);
        Require(statuses is [200, 412] && winner == stored && before.Tag != stored.Tag
            && writes.All(write => write.Trace?.CheckedVersion == before.Tag.Version),
            "Exactly one simultaneous edit must succeed and its title must remain in the database.");
        return (statuses, stored.Title);
    }

    private async Task<TitleSnapshot> SaveAsync(string title, IncidentVersionTag version, CancellationToken cancellationToken)
    {
        var result = await PatchAsync(title, version.Format(), cancellationToken);
        if (result is not { Status: HttpStatusCode.OK, Snapshot: { } updated }
            || updated.Title != title || updated.Tag == version || result.Trace?.CheckedVersion != version.Version)
        {
            throw new InvalidOperationException($"Expected the edit of '{Number}' to succeed with a new ETag.");
        }

        return updated;
    }

    private async Task<TitleSnapshot> ReadAsync(CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(Path, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await ReadSnapshotAsync(response, cancellationToken);
    }

    private async Task<PatchResult> PatchAsync(string title, string? tag, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Patch, Path)
        {
            Content = JsonContent.Create(new ChangeIncidentTitleRequest(title))
        };
        if (tag is not null)
        {
            request.Headers.IfMatch.ParseAdd(tag);
        }

        using var response = await httpClient.SendAsync(request, cancellationToken);
        var snapshot = response.StatusCode == HttpStatusCode.OK
            ? await ReadSnapshotAsync(response, cancellationToken)
            : null;
        var trace = response.Headers.Contains(IncidentTitleContract.Headers.UpdateSql)
            ? new WriteTrace(
                ScenarioSupport.ReadHeader(response, IncidentTitleContract.Headers.UpdateSql),
                ReadVersion(response, IncidentTitleContract.Headers.LoadedVersion),
                ReadVersion(response, IncidentTitleContract.Headers.CheckedVersion))
            : null;
        return new PatchResult(response.StatusCode, snapshot, trace);
    }

    private static async Task<TitleSnapshot> ReadSnapshotAsync(
        HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var incident = await response.Content.ReadFromJsonAsync<IncidentTitleResult>(cancellationToken);
        if (incident?.Number != Number || !IncidentVersionTag.TryParse(response.Headers.ETag?.ToString(), out var tag))
        {
            throw new InvalidOperationException("The response did not contain the incident title and its version.");
        }

        return new TitleSnapshot(incident.Title, tag);
    }

    private static uint ReadVersion(HttpResponseMessage response, string header) =>
        uint.Parse(ScenarioSupport.ReadHeader(response, header), CultureInfo.InvariantCulture);

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private sealed record TitleSnapshot(string Title, IncidentVersionTag Tag);
    private sealed record WriteTrace(string Sql, uint LoadedVersion, uint CheckedVersion);
    private sealed record PatchResult(HttpStatusCode Status, TitleSnapshot? Snapshot, WriteTrace? Trace);
}
