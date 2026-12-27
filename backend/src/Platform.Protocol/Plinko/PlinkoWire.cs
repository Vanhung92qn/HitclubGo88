namespace Platform.Protocol.Plinko;

/// <summary>
/// Where Plinko travels and its command numbers, as the generation-B clients spell them (Go88, Hitclub;
/// docs/cong/go88/HOP-DONG-PLINKO.md §3). The client sends <c>["6", Zone, Plugin, {cmd, …}]</c> on the minigame socket
/// (PRH = T649/PlinkoRequestHandle.ts, Go88; T650 on Hitclub, byte for byte the same but for its import folders) and reads
/// <c>[5, {cmd, …}]</c>; the numbers are PlinkoMessage.ts:1-9.
/// <para>
/// 🔴 1302 is this game's ERROR frame and the mini slots' SPIN answer: the numbers of the minigame socket collide, and only the
/// plugin tells them apart (CLAUDE.md §8). Nothing of this game is ever routed by <c>cmd</c> alone.
/// </para>
/// </summary>
public static class PlinkoWire
{
    public const string Zone = "MiniGame";

    /// <summary>PRH:20-43 — this game's alone; no command of another game reaches it.</summary>
    public const string Plugin = "plinkoPlugin";

    /// <summary>The game as the client numbers it (GAME.PLINKO, T642/MessageCardGameHandler.ts:116): its REST keys say <c>vgs_270</c>.</summary>
    public const int ClientGameId = 270;

    /// <summary>The one asset a request may name (<c>aid: 1</c>, PRH:23-29).</summary>
    public const long Asset = 1;

    // Client to server (PRH:20-43).

    /// <summary>1901 <c>{b, nB, aid, gid}</c> — drop <c>nB</c> balls at <c>b</c> on each.</summary>
    public const long Spin = 1901;

    /// <summary>1902 <c>{gid}</c> — the scene opened.</summary>
    public const long Subscribe = 1902;

    /// <summary>1903 <c>{b, gid}</c> — "Thử Vận May" at the bet level <c>b</c>.</summary>
    public const long TestLucky = 1903;

    // Server to client (PlinkoController.ts:258-307).

    /// <summary>1304 <c>{gid, Js}</c> — the jackpots, pushed; the client reads it only for its own gid.</summary>
    public const long UpdateJackpot = 1304;

    /// <summary>1907 <c>{id, cLv, rs}</c> — one mini game level's balls.</summary>
    public const long MiniGameBalls = 1907;

    /// <summary>1908 <c>{sid, "1", "2"}</c> — a mini game whole, its rounds under the keys "1" and "2".</summary>
    public const long MiniGameInfo = 1908;

    /// <summary>1302 <c>{mgs}</c> — a message in a box; the scene lets the player play on (PlinkoController.ts:261-263).</summary>
    public const long Error = 1302;
}

/// <summary>What the player is told when a command cannot be served. Vietnamese, as the client shows it in a box.</summary>
public static class PlinkoMessages
{
    public const string Maintenance = "Trò chơi đang bảo trì, vui lòng quay lại sau";

    public const string InvalidBet = "Mức cược không hợp lệ";

    public const string NotEnoughMoney = "Bạn không đủ tiền đặt cược, xin vui lòng nạp thêm";

    public const string TooFast = "Bạn thao tác quá nhanh, vui lòng thử lại";

    public const string Busy = "Hệ thống đang bận, vui lòng thử lại";

    public const string SessionEnded = "Phiên đăng nhập đã kết thúc, vui lòng đăng nhập lại";

    /// <summary>The meter is under one per cent — the client's own button is grey at that point (PlinkoController.ts:574).</summary>
    public const string NotEnoughPoints = "Bạn chưa đủ % để thử vận may";

    /// <summary>The meter was spent by another press between the roll and the writing: press again.</summary>
    public const string MeterChanged = "% tích luỹ vừa thay đổi, vui lòng thử lại";

    /// <summary>The spin was played once already and the ledger compaction has taken it: it is never played again.</summary>
    public const string AlreadyPlayed = "Lượt chơi này đã được tính, vui lòng chơi lượt mới";
}
