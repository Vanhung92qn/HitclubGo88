using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Platform.Protocol.BanCa;

/// <summary>
/// Where Bắn Cá travels and its request ids, as the client spells them (docs/HOP-DONG-BAN-CA.md). The fish bundle is the one
/// game on cc-common's "gf" frame: a raw WebSocket per stage (lobby, then desk), binary MessagePack <c>{requestId, content}</c>
/// both ways (gfNetworkSocket.ts:217-223), no JSON mode. CC = cc-common/_restored_scripts, F = cc30-fish4-1993/_restored_scripts.
/// </summary>
public static class BanCaWire
{
    /// <summary>The lobby's and the desks' one path: <c>IPMaster88</c> and 1006's <c>url</c> (docs/THIET-KE-BAN-CA.md §4).</summary>
    public const string Path = "/ws/banca";

    /// <summary>The <c>/cc30/config.json</c> key the fish bundle opens its lobby socket at (F/r002/Config1993.ts:77).</summary>
    public const string ConfigKey = "IPMaster88";

    /// <summary>
    /// 1031's version tag: the generation-B bundle's <c>GameId</c> under its short key (F9/T236/gfNetworkParser.js:69), "1999"
    /// (docs/cong/go88/HOP-DONG-BAN-CA.md §1.2). Sunwin's bundle sends none.
    /// </summary>
    public const string GameTagKey = "gmId";

    // Lobby (CC/r056/gfNetworkEvent.ts; docs §3).
    public const int LobbyLogin = 1001;
    public const int SystemMessage = 1002;
    public const int LobbyWallet = 1003;
    public const int LobbyResume = 1005;
    public const int LobbyRoomInfo = 1006;
    public const int LobbyJackpot = 1007;

    /// <summary>1008 <c>{typ, data, env?}</c>: a notice in the lobby — a jackpot popped (docs §12.3; CC/r056/gfNetworkGameEvent.ts:19).</summary>
    public const int LobbyNotify = 1008;
    public const int LobbyRefresh = 1010;
    public const int LobbyOpen = 1031;

    // Desk (docs §4–§8).
    public const int GameLogin = 2001;
    public const int GameBoard = 2002;
    public const int GamePlayerEnter = 2003;
    public const int GameFire = 2005;
    public const int GameCreateFish = 2006;
    public const int GameCatchFish = 2007;

    /// <summary>2014: a skill gun's shot — the laser's, up and down; the bomb's blast, down only (docs/HOP-DONG-BAN-CA.md §9.1, §9.2).</summary>
    public const int GameSkill = 2014;

    /// <summary>2055 <c>{fid, po, lvl}</c>: the king's payout and level (docs §5.5).</summary>
    public const int GameKingPayout = 2055;

    /// <summary>2033 <c>{am}</c>: the room's jackpot (rooms 3 and 4 only; docs §10.1, §11; CC/r056/gfNetworkGameEvent.ts:55).</summary>
    public const int GameJackpot = 2033;

    /// <summary>2036 <c>{typ, data, env?}</c>: a notice in a room — a jackpot popped (docs §12.3; gfNetworkGameEvent.ts:58).</summary>
    public const int GameNotify = 2036;

    /// <summary>
    /// 2048 <c>{rk}</c> up: the gen-B bundle opened its auto-fire popup behind a waiting screen with no limit; down <c>{}</c> lets it go
    /// (docs/cong/go88/HOP-DONG-BAN-CA.md §9; ktek_fish_1999 PopupAutoBotSetting1999.js:396-414). Sunwin's bundle never sends it.
    /// </summary>
    public const int GameAutoBot = 2048;

    /// <summary>A notice's <c>typ</c> for a jackpot: <c>data = [name, 32|64, amount]</c> (F/r009/NotifyJackpot1993.ts:50-54).</summary>
    public const int JackpotNotice = 1;

    /// <summary>2042: a boss's award told — the dragon's balls, the frog's items (CC/r043/gfDragonNetworkEvent.ts:12; docs §10.1, §11).</summary>
    public const int GameBossAward = 2042;

    /// <summary>2043: a boss's end — popped, or gone (gfDragonNetworkEvent.ts:13).</summary>
    public const int GameBossEnd = 2043;

    /// <summary>2044: the dragon is coming (gfDragonNetworkEvent.ts:14).</summary>
    public const int GameBossWarning = 2044;

    /// <summary>2056: the frog gun's time is up — up nil when its countdown ends, down <c>{staId, grw}</c> hides the seat's gun (docs §11).</summary>
    public const int GameFrogGunGone = 2056;

    /// <summary>2057: up nil when the winner closes the frog's popup; down <c>{sid: 64, ttl}</c> starts its countdown (docs §11).</summary>
    public const int GameFrogGunTime = 2057;

    /// <summary>
    /// 1012 (a lobby) <c>{kind: 79|39, am}</c>: a god's jackpot of Hải Thần's room 4, one object a jackpot (F9/T337/NetworkParser1999.js:24-27;
    /// F9/T337/MainController1999.js:24-25, 30-33 of the gen-B client). Sunwin's bundle has none.
    /// </summary>
    public const int LobbyGodJackpot = 1012;

    /// <summary>2034 (a desk of Hải Thần's room 4): <see cref="LobbyGodJackpot"/>'s object at a desk (F9/T337/NetworkParser1999.js:26).</summary>
    public const int GameGodJackpot = 2034;

    /// <summary>
    /// 2057 down to the gen-B bundle, its content not read: the golden god vanishes — its jackpot popped at another desk
    /// (GOLDEN_GOD_DIE_OTHER_ROOM, F9/T343/GoldenGodConfig1999.js:141-143; F9/T343/GodManager1999.js:45, 65-69). Thiềm Thừ's
    /// <see cref="GameFrogGunTime"/> by the same number.
    /// </summary>
    public const int GameGoldenGodGone = 2057;

    /// <summary>The frog gun's <c>sid</c> (SkillID 64: docs §11).</summary>
    public const int FrogGunSkill = 64;

    /// <summary>The laser gun's <c>sid</c> (SkillID 1: docs §9.1).</summary>
    public const int LaserSkill = 1;

    /// <summary>The bomb's blast's <c>sid</c> in 2014 (docs §9.2).</summary>
    public const int BombSkill = 5;
    public const int GameExit = 2008;
    public const int GameIdle = 2019;
    public const int GameParadeStart = 2022;
    public const int GameChangeRound = 2028;
    public const int GameError = 2029;
    public const int GameWallet = 2037;
    public const int GameShowAgain = 2038;
    public const int GameHide = 2052;
    public const int GameUnload = 2800;
    public const int GameJoinDesk = 3001;

    // The connection (CC/r056/gfNetworkSocket.ts:130-138, 191-210).
    public const int Kick = 3000;
    public const int Ping = 3999;

    /// <summary>3000's codes: the client closes for good on any of them (gfNetworkSocket.ts:191-210).</summary>
    public static class KickCodes
    {
        /// <summary>Logged in elsewhere.</summary>
        public const int Elsewhere = 1;

        /// <summary>The token did not authenticate.</summary>
        public const int Unauthenticated = 2;

        /// <summary>Maintenance: the client shows a popup, then goes back to the lobby after 2 s (F/r002/MainController1993.ts:70-85).</summary>
        public const int Maintenance = 503;
    }

    /// <summary>1002/2029 codes with words the client has (docs §14). 104, 206, 212, 107, 210, 211, 303: never.</summary>
    public static class Codes
    {
        public const int NoSuchRoom = 103;
        public const int ServerUnavailable = 105;
        public const int NotEnoughToEnter = 106;
        public const int RoomFull = 203;
        public const int NotEnoughToFire = 205;
        public const int SentAwayIdle = 207;
        public const int Failed = 300;
        public const int Maintenance = 503;
    }
}

/// <summary>What a socket's subprotocol says: a lobby's access token, or a desk's ticket (docs/THIET-KE-BAN-CA.md §4).</summary>
public enum BanCaCredentialKind
{
    Invalid,

    /// <summary>The lobby socket: <c>encodeURIComponent(token + "|5|1|1|1")</c> (CC/r044/gfMainController.ts:95).</summary>
    Lobby,

    /// <summary>A desk socket: the ticket 1006 gave, as is (CC/r056/gfNetworkParser.ts:69-74).</summary>
    Desk,
}

/// <summary>A socket's subprotocol, read: what kind, and the access token or the ticket.</summary>
public readonly record struct BanCaCredential(BanCaCredentialKind Kind, string Value)
{
    /// <summary>A ticket: "bc1" and 16 random bytes in lowercase hex — a valid subprotocol token, nothing to escape.</summary>
    public const string TicketPrefix = "bc1";

    public const int TicketLength = 35;

    /// <summary>
    /// The lobby's token is percent-encoded, its parts joined by <c>|</c> (<c>%7C</c>); the access token is the first part.
    /// A ticket has the one shape this server gives. Anything else is <see cref="BanCaCredentialKind.Invalid"/>.
    /// </summary>
    public static BanCaCredential Read(string? subprotocol)
    {
        if (string.IsNullOrEmpty(subprotocol) || subprotocol.Length > 4_096)
        {
            return default;
        }

        if (IsTicket(subprotocol))
        {
            return new BanCaCredential(BanCaCredentialKind.Desk, subprotocol);
        }

        if (subprotocol.Contains("%7C", StringComparison.OrdinalIgnoreCase))
        {
            string decoded;
            try
            {
                decoded = Uri.UnescapeDataString(subprotocol);
            }
            catch (UriFormatException)
            {
                return default;
            }

            var token = decoded.Split('|')[0];
            return token.Length > 0 ? new BanCaCredential(BanCaCredentialKind.Lobby, token) : default;
        }

        return default;
    }

    public static string NewTicket() => TicketPrefix + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

    /// <summary>What the session's row keeps of a ticket: its SHA-256, never the ticket.</summary>
    public static byte[] HashOf(string ticket) => SHA256.HashData(Encoding.ASCII.GetBytes(ticket));

    private static bool IsTicket(string value)
    {
        if (value.Length != TicketLength || !value.StartsWith(TicketPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        foreach (var c in value.AsSpan(TicketPrefix.Length))
        {
            if (c is not (>= '0' and <= '9' or >= 'a' and <= 'f'))
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>A frame from the client: its request id and its content (a map; nil for some, e.g. 1010).</summary>
public sealed record BanCaRequest(int RequestId, JsonObject? Content)
{
    /// <summary>
    /// A frame as <see cref="WireCodec"/> decoded it, or null when it is no frame: not a map, no integer <c>requestId</c>, or a
    /// <c>content</c> that is neither a map nor nil.
    /// </summary>
    public static BanCaRequest? Of(JsonNode? frame)
    {
        if (frame is not JsonObject map || !map.TryGetPropertyValue("requestId", out var id) || !BanCaNumbers.TryInteger(id, out var requestId)
            || requestId is < int.MinValue or > int.MaxValue)
        {
            return null;
        }

        return map.TryGetPropertyValue("content", out var content) switch
        {
            false => new BanCaRequest((int)requestId, null),
            true when content is null => new BanCaRequest((int)requestId, null),
            true when content is JsonObject body => new BanCaRequest((int)requestId, body),
            _ => null,
        };
    }

    /// <summary>A string field (1006's <c>kind</c> is the string "1", "3" or "4").</summary>
    public string? Text(string key) =>
        Content is not null && Content.TryGetPropertyValue(key, out var node) && node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>An integer field, sent as an integer or — msgpack-lite's way beyond int32 — a float64 that is whole.</summary>
    public long? Whole(string key) =>
        Content is not null && Content.TryGetPropertyValue(key, out var node) && BanCaNumbers.TryInteger(node, out var value) ? value : null;

    /// <summary>A number field, whole or not (2005's <c>ag</c>, an angle in degrees).</summary>
    public double? Real(string key)
    {
        if (Content is null || !Content.TryGetPropertyValue(key, out var node) || node is not JsonValue value)
        {
            return null;
        }

        return value.TryGetValue<long>(out var whole) ? whole : value.TryGetValue<double>(out var real) && double.IsFinite(real) ? real : null;
    }
}

/// <summary>Numbers as msgpack-lite sends them: outside int32, and every fraction, as float64 (msgpack.min.js:1125).</summary>
public static class BanCaNumbers
{
    private const long MaxSafeInteger = 9_007_199_254_740_991;

    /// <summary>An integer, or a float64 that is exactly one within ±(2^53 − 1); a fraction or anything else is not.</summary>
    public static bool TryInteger(JsonNode? node, out long value)
    {
        value = 0;
        if (node is not JsonValue number)
        {
            return false;
        }

        if (number.TryGetValue<long>(out var integer))
        {
            value = integer;
            return true;
        }

        if (number.TryGetValue<double>(out var real) && double.IsFinite(real) && Math.Abs(real) <= MaxSafeInteger && Math.Floor(real) == real)
        {
            value = (long)real;
            return true;
        }

        return false;
    }
}
