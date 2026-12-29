using System.Text.Json;
using System.Text.Json.Serialization;

namespace Platform.GameHost.Games.C6;

/// <summary>
/// The C6 network layer as the client writes it (docs/cong/go88/HOP-DONG-AZTEC.md §1): plain JSON REST under
/// <see cref="Prefix"/> and one Centrifuge socket at <see cref="SocketPath"/>, both on the portal's own origin. It is the
/// third wire of the line, beside the Simms socket and cc30: the bundles that speak it (Kho Báu Aztec) carry their own
/// network stack, so nothing of the other two is reused — only the money underneath (the cc30 slot family's session store).
/// <para>
/// Client sources are cited from <c>Client/go88-m1/assets/scripts/</c> (Hitclub's are the same files, the T-number one
/// higher): AC = T835/C6_ApiClient.ts, SS = T835/C6_SocketService.ts, SR = T778/C6_AZTEC_SettingsRepository.ts,
/// GM = T776/C6_AZTEC_GameManager.ts, AD = T778/C6_AZTEC_FullApiAdapter.ts.
/// </para>
/// </summary>
internal static class C6Wire
{
    /// <summary>
    /// What the client's base url must become: the portal's own origin and this (<c>location.origin + "/c6"</c>, client
    /// patch AZ1 against SR:21-32, which ships pointing at the vendor). Every REST path below is this one and the path the
    /// client appends (AC:534 <c>this.baseUrl + path</c>).
    /// </summary>
    public const string Prefix = "/c6";

    /// <summary>GM:178, :956 — the call that opens the game and the one that reads the wallet back after a refused spin.</summary>
    public const string GameInfoPath = Prefix + "/slots/game-info";

    /// <summary>GM:245 — one spin, one cascade step, or one free spin.</summary>
    public const string SpinPath = Prefix + "/slots/spin";

    /// <summary>GM:432 — a page of the player's own rounds.</summary>
    public const string TicketsPath = Prefix + "/slots/tickets";

    /// <summary>GM:449 — one round with every step of it.</summary>
    public const string TicketPath = Prefix + "/slots/tickets/{ticket}";

    /// <summary>AC:140, :320 — the Centrifuge socket. The client reaches it through AZ1's <c>wss://&lt;host&gt;/c6/connection/ws</c>.</summary>
    public const string SocketPath = Prefix + "/connection/ws";

    /// <summary>AC:538-540: the lobby's session token, the game's service id, and the wallet's currency, on every REST call.</summary>
    public const string TokenHeader = "x-token";

    public const string GameHeader = "x-game-id";

    public const string CurrencyHeader = "x-currency";

    /// <summary>The only currency either portal keeps a wallet in; the client sends it and shows what it is told.</summary>
    public const string Currency = "VND";

    // -------------------------------------------------------------------------------------------------------------------
    // The codes the client knows (AC ApiError, :58-66). Anything else reaches the player as a bare "data error" toast, so
    // every refusal of ours is one of these.
    // -------------------------------------------------------------------------------------------------------------------

    /// <summary>No token, or one that names no live login. The client gives up retrying and goes back to the lobby.</summary>
    public const string Unauthorized = "401";

    /// <summary>The portal does not serve this game at all.</summary>
    public const string Forbidden = "403";

    /// <summary>Something the protocol does not allow — a spin id out of turn, a bet the ladder has not got. The client stops.</summary>
    public const string SystemMaintenance = "555";

    /// <summary>The game's switch is closed — or the admin banned the player from the game (<see cref="C6RefusedException.Banned"/>).</summary>
    public const string GameMaintenance = "82555";

    /// <summary>The login is no longer the player's live one (signed in somewhere else).</summary>
    public const string MultipleSessions = "4501";

    /// <summary>The wallet cannot cover the spin. The client shows its own "not enough" popup and keeps the session.</summary>
    public const string NotEnoughMoney = "1002";

    /// <summary>
    /// 🔴 The ONLY code the client retries (AC:329-331 <c>isConnectionError</c>): it sends the call again, up to ten times,
    /// two seconds apart, WITH THE SAME <c>spin_id</c> (AC:311, :430). So a database that could not answer is told as this
    /// and nothing else — the retry is then safe, the spin id being the idempotency key.
    /// </summary>
    public const string NetworkBusy = "NETWORK_BUSY";

    /// <summary>Names as the client reads them, never a naming policy (CLAUDE.md §2); a null field is left out rather than sent as null.</summary>
    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = null,
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
}

/// <summary>Every answer the client takes is <c>{data: …}</c> (AC:570-577, GM reads <c>response.data</c>).</summary>
internal sealed record C6Reply<T>([property: JsonPropertyName("data")] T Data);

/// <summary>AC:498-504: the client reads <c>error.code</c> first and falls back to the HTTP status.</summary>
internal sealed record C6ErrorBody(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("message")] string Message);

internal sealed record C6ErrorReply([property: JsonPropertyName("error")] C6ErrorBody Error);

/// <summary>
/// A call refused with a code the client knows. Thrown by a game's answer and turned into its status and body by the door;
/// 🔴 it says nothing was written — a refusal that may have moved money is never one of these.
/// </summary>
internal sealed class C6RefusedException(string code, string message, int status) : Exception(message)
{
    /// <summary>What goes in <c>error.code</c>.</summary>
    public string Code { get; } = code;

    /// <summary>The HTTP status it is sent with; the client reads the code, this is for logs and proxies.</summary>
    public int Status { get; } = status;

    public static C6RefusedException Unauthorized() =>
        new(C6Wire.Unauthorized, "unauthorized", StatusCodes.Status401Unauthorized);

    public static C6RefusedException Forbidden() =>
        new(C6Wire.Forbidden, "forbidden", StatusCodes.Status403Forbidden);

    public static C6RefusedException Protocol(string why) =>
        new(C6Wire.SystemMaintenance, why, StatusCodes.Status400BadRequest);

    public static C6RefusedException GameClosed() =>
        new(C6Wire.GameMaintenance, "the game is closed", StatusCodes.Status503ServiceUnavailable);

    /// <summary>
    /// The admin banned the player from the game. The client has no words for it: told as the game's maintenance, whose popup leads back to
    /// the lobby — its "403" would be the "connection issue" popup, which offers to try again (T785/C6_AZTEC_PopupInformation.ts:189-226).
    /// </summary>
    public static C6RefusedException Banned() =>
        new(C6Wire.GameMaintenance, "the player is banned from the game", StatusCodes.Status403Forbidden);

    public static C6RefusedException LoginEnded() =>
        new(C6Wire.MultipleSessions, "the login is not live", StatusCodes.Status401Unauthorized);

    public static C6RefusedException NotEnoughMoney() =>
        new(C6Wire.NotEnoughMoney, "not enough money", StatusCodes.Status400BadRequest);

    /// <summary>Say again with the same spin id: nothing of this call stands, and the key makes the second one safe.</summary>
    public static C6RefusedException Busy() =>
        new(C6Wire.NetworkBusy, C6Wire.NetworkBusy, StatusCodes.Status503ServiceUnavailable);
}
