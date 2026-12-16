using System.Globalization;

namespace OpsBoard.Contracts.Http;

public static class IncidentTitleContract
{
    public const string Route = "/api/incidents/{number}/title";
    public const string EnabledKey = "Lab06:Enabled";

    public static string CreateRequestPath(string number) => $"/api/incidents/{Uri.EscapeDataString(number)}/title";

    public static class Headers
    {
        public const string UpdateSql = "X-OpsBoard-Update-Sql";
        public const string LoadedVersion = "X-OpsBoard-Loaded-Version";
        public const string CheckedVersion = "X-OpsBoard-Checked-Version";
    }
}

public sealed record IncidentTitleResult(string Number, string Title);

public sealed record ChangeIncidentTitleRequest(string? Title);

public readonly record struct IncidentVersionTag(long Id, uint Version)
{
    public string Format() => string.Create(CultureInfo.InvariantCulture, $"\"{Id}-{Version}\"");

    public static bool TryParse(string? value, out IncidentVersionTag tag)
    {
        tag = default;
        if (value is not { Length: >= 5 and <= 32 } || value[0] != '"' || value[^1] != '"')
        {
            return false;
        }

        var contents = value.AsSpan(1, value.Length - 2);
        var separator = contents.IndexOf('-');
        if (separator <= 0 ||
            !long.TryParse(contents[..separator], NumberStyles.None, CultureInfo.InvariantCulture, out var id) ||
            !uint.TryParse(contents[(separator + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var version) ||
            id <= 0 || version == 0)
        {
            return false;
        }

        tag = new IncidentVersionTag(id, version);
        return value == tag.Format();
    }
}
