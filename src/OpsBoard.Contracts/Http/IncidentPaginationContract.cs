using System.Globalization;

namespace OpsBoard.Contracts.Http;

public static class IncidentPaginationContract
{
    public const string Route = "/api/incidents/active/pages";
    public const string ExplainRoute = Route + "/explain";
    public const string ExplainEnabledKey = "Lab05:Explain";
    public const string Offset = "offset";
    public const string Keyset = "keyset";
    public const int DefaultPageSize = 50;
    public const int MaximumPageSize = 100;

    public static string OffsetPath(int page, int pageSize, bool explain = false) =>
        string.Create(CultureInfo.InvariantCulture,
            $"{(explain ? ExplainRoute : Route)}?strategy={Offset}&page={page}&pageSize={pageSize}");

    public static string KeysetPath(string? cursor, int pageSize, bool explain = false)
    {
        var path = string.Create(CultureInfo.InvariantCulture,
            $"{(explain ? ExplainRoute : Route)}?strategy={Keyset}&pageSize={pageSize}");
        return cursor is null ? path : $"{path}&cursor={Uri.EscapeDataString(cursor)}";
    }
}
