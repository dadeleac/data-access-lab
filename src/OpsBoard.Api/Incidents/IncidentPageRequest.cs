using OpsBoard.Contracts.Http;

namespace OpsBoard.Api.Incidents;

internal sealed record IncidentPageRequest(
    string Strategy, int Offset, IncidentPageCursor? Cursor, int PageSize)
{
    public static (IncidentPageRequest Request, Dictionary<string, string[]> Errors) Parse(
        string? strategy, int? page, string? cursor, int? pageSize)
    {
        var errors = new Dictionary<string, string[]>();
        var size = pageSize ?? IncidentPaginationContract.DefaultPageSize;
        var selectedStrategy = strategy?.ToLowerInvariant() ?? IncidentPaginationContract.Offset;
        var offset = 0;
        IncidentPageCursor? position = null;
        if (size is < 1 or > IncidentPaginationContract.MaximumPageSize)
        {
            errors[nameof(pageSize)] = [$"Page size must be between 1 and {IncidentPaginationContract.MaximumPageSize}."];
        }

        switch (selectedStrategy)
        {
            case IncidentPaginationContract.Offset:
                var requestedOffset = ((long)(page ?? 1) - 1) * size;
                if (page is < 1 || requestedOffset > int.MaxValue)
                {
                    errors[nameof(page)] = ["Page must be positive and its offset must fit in a 32-bit integer."];
                }
                else if (errors.Count == 0)
                {
                    offset = (int)requestedOffset;
                }

                if (cursor is not null)
                {
                    errors[nameof(cursor)] = ["A cursor requires the keyset strategy."];
                }
                break;
            case IncidentPaginationContract.Keyset:
                if (page is not null)
                {
                    errors[nameof(page)] = ["A page number requires the offset strategy."];
                }

                if (cursor is not null)
                {
                    if (IncidentPageCursor.TryDecode(cursor, out var decodedPosition))
                    {
                        position = decodedPosition;
                    }
                    else
                    {
                        errors[nameof(cursor)] = ["The cursor is invalid."];
                    }
                }
                break;
            default:
                errors[nameof(strategy)] = ["The supported strategies are: offset and keyset."];
                break;
        }

        return (new IncidentPageRequest(selectedStrategy, offset, position, size), errors);
    }
}
