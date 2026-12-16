using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace OpsBoard.Data;

public sealed class IncidentTitleSqlInterceptor : DbCommandInterceptor
{
    public string? Sql { get; private set; }
    public uint? CheckedVersion { get; private set; }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        if (eventData.CommandSource == CommandSource.SaveChanges
            && command.CommandText.StartsWith("UPDATE \"Incidents\" ", StringComparison.Ordinal))
        {
            Sql = string.Join(' ', command.CommandText.Split(
                ['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            CheckedVersion = command.Parameters.Cast<DbParameter>().Select(parameter => parameter.Value)
                .OfType<uint>().Select(version => (uint?)version).SingleOrDefault();
        }

        return ValueTask.FromResult(result);
    }
}
