using System.Buffers.Binary;
using System.Buffers.Text;

namespace OpsBoard.Api.Incidents;

internal readonly record struct IncidentPageCursor(DateTimeOffset LastActivityAt, long Id)
{
    private const byte Version = 1;
    private const int CursorByteCount = 17;

    public string Encode()
    {
        Span<byte> bytes = stackalloc byte[CursorByteCount];
        bytes[0] = Version;
        BinaryPrimitives.WriteInt64BigEndian(bytes[1..], LastActivityAt.UtcTicks);
        BinaryPrimitives.WriteInt64BigEndian(bytes[9..], Id);
        return Base64Url.EncodeToString(bytes);
    }

    public static bool TryDecode(string value, out IncidentPageCursor cursor)
    {
        cursor = default;
        Span<byte> bytes = stackalloc byte[CursorByteCount];
        if (value.Length != Base64Url.GetEncodedLength(CursorByteCount)
            || !Base64Url.TryDecodeFromChars(value, bytes, out var length)
            || length != CursorByteCount || bytes[0] != Version)
        {
            return false;
        }

        var ticks = BinaryPrimitives.ReadInt64BigEndian(bytes[1..]);
        var id = BinaryPrimitives.ReadInt64BigEndian(bytes[9..]);
        if (ticks <= DateTimeOffset.MinValue.UtcTicks || ticks >= DateTimeOffset.MaxValue.UtcTicks || id <= 0)
        {
            return false;
        }

        cursor = new IncidentPageCursor(new DateTimeOffset(ticks, TimeSpan.Zero), id);
        return true;
    }
}
