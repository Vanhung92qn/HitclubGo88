namespace Platform.Protocol.Cc30;

/// <summary>
/// The 4-byte key of a cc30 connection's XOR transform, derived from the <c>sId</c> the server announces in
/// <c>socket-info</c> exactly as the client's <c>updateKeyAB</c> does it. Client source: Client/assets/_restored_scripts/
/// _chunks_common/game-network.ts (GN below). Contract: docs/HOP-DONG-SICBO.md §3.1, §3.3.
/// </summary>
public sealed class Cc30Key
{
    /// <summary>The key's length: <c>new ArrayBuffer(4)</c> (GN:1582), whatever the length of the text it came from.</summary>
    public const int Length = 4;

    /// <summary>The client's fallback when <c>sId</c> is missing or empty (GN:1580-1581: <c>e &amp;&amp; …</c>).</summary>
    private const string Fallback = "abcd";

    private readonly byte[] _bytes;

    private Cc30Key(byte[] bytes) => _bytes = bytes;

    public ReadOnlySpan<byte> Bytes => _bytes;

    /// <summary>
    /// GN:1578-1584: <c>sId.substring(9, 13)</c>, each UTF-16 unit's <c>charCodeAt % 128</c> into a zeroed 4-byte buffer
    /// (<c>substring</c> clamps, so a short <c>sId</c> leaves trailing zeros); a null or empty <c>sId</c> takes "abcd".
    /// </summary>
    public static Cc30Key FromSessionId(string? sessionId)
    {
        var source = string.IsNullOrEmpty(sessionId)
            ? Fallback
            : sessionId[Math.Min(9, sessionId.Length)..Math.Min(13, sessionId.Length)];
        var bytes = new byte[Length];
        for (var i = 0; i < source.Length; i++)
        {
            bytes[i] = (byte)(source[i] % 128);
        }

        return new Cc30Key(bytes);
    }

    /// <summary>
    /// Byte i XOR key[i % 4]: the client's <c>_encrypt_5_2</c> for <c>q52</c> (GN:1495-1500) and its event <c>"2"</c> handler
    /// (GN:1298). Its own inverse, so it both reads a request and writes event <c>"2"</c>.
    /// </summary>
    public byte[] Xor(ReadOnlySpan<byte> data)
    {
        var output = new byte[data.Length];
        for (var i = 0; i < data.Length; i++)
        {
            output[i] = (byte)(data[i] ^ _bytes[i % Length]);
        }

        return output;
    }
}

/// <summary>The keyless transform of event <c>"1"</c> (docs/HOP-DONG-SICBO.md §3.3).</summary>
public static class Cc30PlusOne
{
    /// <summary>
    /// Every byte + 1, wrapping 255 to 0: the client undoes it with <c>s[c]--</c> on a <c>Uint8Array</c> (GN:1277), which
    /// wraps 0 back to 255.
    /// </summary>
    public static byte[] Encode(ReadOnlySpan<byte> data)
    {
        var output = new byte[data.Length];
        for (var i = 0; i < data.Length; i++)
        {
            output[i] = unchecked((byte)(data[i] + 1));
        }

        return output;
    }

    /// <summary>What the client does to event <c>"1"</c> (GN:1277): every byte − 1, wrapping 0 to 255.</summary>
    public static byte[] Decode(ReadOnlySpan<byte> data)
    {
        var output = new byte[data.Length];
        for (var i = 0; i < data.Length; i++)
        {
            output[i] = unchecked((byte)(data[i] - 1));
        }

        return output;
    }
}
