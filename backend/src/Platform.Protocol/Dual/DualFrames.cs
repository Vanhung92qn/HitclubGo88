using System.Text.Json.Nodes;

namespace Platform.Protocol.Dual;

/// <summary>
/// What every frame a game sends on the Dual socket shares (docs/HOP-DONG-DUAL.md §2.4). Client sources live under
/// Client/assets/; abbreviations: DS = dual/_restored_scripts/r000/DualSocket.ts, BCNH = baucualocthu/_restored_scripts/
/// r000/BauCuaNetworkHandler.ts, XH = xocdiatulinh/_restored_scripts/r001/XocDiaTuLinhNetworkHandler.ts, XGV =
/// xocdiatulinh/_restored_scripts/r001/XocDiaTuLinhGameView.ts.
/// </summary>
public static class DualFrames
{
    private const long ExtensionResponse = 5;

    /// <summary>
    /// <c>[5, {…, gid}]</c>: two games share one socket (DS:44-60), and each drops a frame whose <c>gid</c> is not its own
    /// before it reads anything else (BCNH:62-67, XH:160-168) — so every frame names its game, and only this method writes
    /// that name, last.
    /// </summary>
    public static JsonArray Extension(long gameId, JsonObject payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(gameId);
        if (payload.ContainsKey("gid"))
        {
            throw new ArgumentException("The gid of a Dual frame is written by DualFrames alone.", nameof(payload));
        }

        payload["gid"] = Int(gameId);
        return new JsonArray { Int(ExtensionResponse), payload };
    }

    /// <summary>
    /// ERROR_MESSAGE <c>{cmd: 1, mgs, gid}</c>. DualSocket hands it to EVERY game it carries, its gid unread (DS:105-109):
    /// Tứ Linh shows it whether it is its own or not (XGV:1054-1064). <c>mgs</c> is required — without it, a TypeError.
    /// </summary>
    public static JsonArray Error(long gameId, string message)
    {
        ArgumentException.ThrowIfNullOrEmpty(message);
        return Extension(gameId, new JsonObject { ["cmd"] = Int(DualWire.ErrorMessage), ["mgs"] = message });
    }

    // Integers always as long: the codec writes a long in its smallest MessagePack form and as a JSON number.
    private static JsonValue Int(long value) => JsonValue.Create(value);
}
