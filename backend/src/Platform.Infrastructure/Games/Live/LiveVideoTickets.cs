using System.Buffers.Text;
using System.Text.Json;

namespace Platform.Infrastructure.Games.Live;

/// <summary>What the lane reads of a video ticket itself (C3a.2): a Nanocosmos ticket is a JWT, and its own exp says how long it lives.</summary>
public static class LiveVideoTickets
{
    /// <summary>The longest payload read: a ticket is a few hundred bytes (V351 holds it to 8 KiB).</summary>
    private const int MostPayloadLength = 8192;

    /// <summary>
    /// The ticket's expiry, from the <c>exp</c> claim of its JWT payload (seconds since the epoch); null when the ticket is not a
    /// JWT, its payload is not JSON, or it has no numeric <c>exp</c>. Read, never verified: the signature is the upstream's to check,
    /// and the lane only needs to know when to stop handing the ticket out. The upstream may hand back a ticket it already gave
    /// (V0, 13/11: one 433 s old), so this, not "obtained now + a lifetime", is when it stops opening a connection.
    /// </summary>
    public static DateTimeOffset? ExpiryOf(string? ticket)
    {
        if (string.IsNullOrEmpty(ticket))
        {
            return null;
        }

        var parts = ticket.Split('.');
        if (parts.Length != 3 || parts[1].Length is 0 or > MostPayloadLength)
        {
            return null;
        }

        var payload = new byte[Base64Url.GetMaxDecodedLength(parts[1].Length)];
        if (Base64Url.DecodeFromChars(parts[1], payload, out _, out var written) != System.Buffers.OperationStatus.Done)
        {
            return null;
        }

        try
        {
            using var claims = JsonDocument.Parse(payload.AsMemory(0, written));
            if (claims.RootElement.ValueKind != JsonValueKind.Object
                || !claims.RootElement.TryGetProperty("exp", out var exp)
                || exp.ValueKind != JsonValueKind.Number
                || !exp.TryGetDouble(out var seconds)
                || !double.IsFinite(seconds)
                || seconds is < 0 or > 253402300799)
            {
                return null;
            }

            return DateTimeOffset.FromUnixTimeSeconds((long)Math.Floor(seconds));
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
