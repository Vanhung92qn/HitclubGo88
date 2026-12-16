namespace Platform.Protocol.Aviator.Classic;

/// <summary>
/// Where Aviator's generation-B version travels and its command numbers, as the Go88 and Hitclub clients spell them
/// (docs/cong/go88/HOP-DONG-AVIATOR.md §2, §4; the two clients' Aviator code is the same line for line, §0). The client sends
/// <c>["6","MiniGame","aviatorPlugin",{cmd,…}]</c> on the minigame socket (ARH:17-75, <c>T651/AviatorRequestHandle.ts</c> of Go88) and reads
/// <c>[5,{cmd,…}]</c>; its game's <c>switch (i.cmd)</c> reads no gid (AC:216-329), so no other minigame frame may use 100000-100016. Route
/// by zone and plugin first (CLAUDE.md §8). Abbreviations as the contract's table: AC = <c>T651/AviatorController.ts</c>.
/// </summary>
public static class AviatorClassicWire
{
    public const string Zone = "MiniGame";

    /// <summary>The one plugin of every request (ARH:21, 34, 46, 54, 60, 66, 72).</summary>
    public const string Plugin = "aviatorPlugin";

    /// <summary>The client's game id: <c>AVIATOR = 221</c> (MCH:108), canonical 2506.</summary>
    public const int ClientGameId = 221;

    /// <summary><c>aid</c>: the one asset the client plays in (ARH:24, 37, 47).</summary>
    public const long Asset = 1;

    // AviatorMessage (AM:2-18). 100004, 100011, 100012 and 100013 are only in the enum: nobody sends or reads them (§2).
    public const long Subscribe = 100000;
    public const long Unsubscribe = 100001;
    public const long Bet = 100002;
    public const long CashOut = 100003;
    public const long StartBetting = 100005;
    public const long StartCashOut = 100006;
    public const long EndGame = 100007;
    public const long UpdateBetting = 100008;
    public const long UpdateCashOut = 100009;
    public const long Chat = 100010;
    public const long JackpotHistory = 100014;
    public const long EndGameReal = 100016;

    /// <summary>The minigame socket's error frame: AC ignores it (AC:325-326), <c>MiniGameNode</c> shows its <c>mgs</c> (§5.7).</summary>
    public const long Error = 1;

    /// <summary>
    /// <c>eI.mOdd</c>: the rate past which the client lights the jackpot (AC:140, 222, 608-610), ×1,000 — the owner's "tàu bay 1,000X sẽ Nổ
    /// Hũ" (§1, §8).
    /// </summary>
    public const long JackpotLightRate = 1000;
}

/// <summary>The client's game phase <c>gS</c> (AC:249; §3): betting, flying, crashed.</summary>
public enum AviatorClassicPhase
{
    Betting = 2,
    Flying = 3,
    Crashed = 4,
}
