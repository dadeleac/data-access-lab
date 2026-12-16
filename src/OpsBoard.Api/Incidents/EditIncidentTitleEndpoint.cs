using System.Globalization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;
using OpsBoard.Contracts.Http;
using OpsBoard.Data;
using OpsBoard.Data.Model;

namespace OpsBoard.Api.Incidents;

internal static class EditIncidentTitleEndpoint
{
    public static void MapIncidentTitle(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(IncidentTitleContract.Route, ReadAsync)
            .WithName("ReadIncidentTitle")
            .WithSummary("Reads the title and its version for the concurrency laboratory.");
        endpoints.MapPatch(IncidentTitleContract.Route, EditAsync)
            .WithName("EditIncidentTitle")
            .WithSummary("Updates the title only if it still has the version in If-Match.")
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired);
    }

    private static async Task<Results<Ok<IncidentTitleResult>, NotFound>> ReadAsync(
        string number, OpsBoardDbContext dbContext, HttpResponse response, CancellationToken cancellationToken)
    {
        var incident = await dbContext.Incidents.AsNoTracking().Where(row => row.Number == number)
            .Select(row => new { row.Id, row.Number, row.Title, row.Version })
            .SingleOrDefaultAsync(cancellationToken);

        if (incident is null)
        {
            return TypedResults.NotFound();
        }

        response.Headers.CacheControl = "no-store";
        response.Headers.ETag = new IncidentVersionTag(incident.Id, incident.Version).Format();
        return TypedResults.Ok(new IncidentTitleResult(incident.Number, incident.Title));
    }

    private static async Task<Results<Ok<IncidentTitleResult>, NotFound, ValidationProblem, ProblemHttpResult>> EditAsync(
        string number, ChangeIncidentTitleRequest change, [FromHeader(Name = "If-Match")] string? ifMatch,
        OpsBoardDbContext dbContext, IncidentTitleSqlInterceptor trace, HttpResponse response,
        CancellationToken cancellationToken)
    {
        if (ifMatch is null)
        {
            return TypedResults.Problem(
                title: "If-Match is required.",
                detail: "Read the title and send its ETag with the edit.",
                statusCode: StatusCodes.Status428PreconditionRequired);
        }

        if (!IncidentVersionTag.TryParse(ifMatch, out var expected))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                [HeaderNames.IfMatch] = ["Supply the single strong ETag returned when reading the title."]
            });
        }

        if (string.IsNullOrWhiteSpace(change.Title) || change.Title.Length > Incident.TitleMaxLength)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["title"] = [$"Title must contain text and be at most {Incident.TitleMaxLength} characters long."]
            });
        }

        var incident = await dbContext.Incidents.SingleOrDefaultAsync(row => row.Number == number, cancellationToken);
        if (incident is null)
        {
            return TypedResults.NotFound();
        }

        if (incident.Id != expected.Id)
        {
            return StaleVersion();
        }

        var loadedVersion = incident.Version;
        dbContext.Entry(incident).Property(row => row.Version).OriginalValue = expected.Version;

        try
        {
            await IncidentTitleUpdate.SaveAsync(dbContext, incident, change.Title, cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            WriteTrace(response, loadedVersion, trace);
            return StaleVersion();
        }

        WriteTrace(response, loadedVersion, trace);
        response.Headers.ETag = new IncidentVersionTag(incident.Id, incident.Version).Format();
        return TypedResults.Ok(new IncidentTitleResult(incident.Number, incident.Title));
    }

    private static ProblemHttpResult StaleVersion() => TypedResults.Problem(
        title: "The incident version has changed.",
        detail: "Read the latest title and review your edit before resubmitting it with the current ETag.",
        statusCode: StatusCodes.Status412PreconditionFailed);

    private static void WriteTrace(HttpResponse response, uint loadedVersion, IncidentTitleSqlInterceptor trace)
    {
        if (trace.Sql is null || trace.CheckedVersion is not uint checkedVersion)
        {
            return;
        }

        response.Headers[IncidentTitleContract.Headers.UpdateSql] = trace.Sql;
        response.Headers[IncidentTitleContract.Headers.LoadedVersion] = loadedVersion.ToString(CultureInfo.InvariantCulture);
        response.Headers[IncidentTitleContract.Headers.CheckedVersion] = checkedVersion.ToString(CultureInfo.InvariantCulture);
    }
}
