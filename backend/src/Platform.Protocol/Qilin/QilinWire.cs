using System.Collections.Immutable;

namespace Platform.Protocol.Qilin;

/// <summary>
/// Where Kỳ Lân travels and its command numbers, as the client spells them (docs/HOP-DONG-QILIN.md). Its own socket speaks the
/// Dual gateway's protocol — zone "ShakeDisk", plugin <see cref="Plugin"/>, JSON text (QilinEventSocket.ts:24-25;
/// QilinBaseWebSocket.ts:109-165) — so it is served on /ws/dual. It reads <c>e[1]</c> of <c>[5, {cmd, gid, …}]</c> and drops a
/// frame whose gid is another game's (QilinGameManager.ts:340-347). Client sources under
/// Client/assets/qilin_game/_restored_scripts/: GT = r001/QilinGameTypes.ts, GD = r001/QilinGameData.ts.
/// </summary>
public static class QilinWire
{
    /// <summary>QilinConfig.runtime.currentGameId (r001/QilinConfig.ts:40).</summary>
    public const long GameId = 508;

    /// <summary>The one plugin of every request (QilinEventSocket.ts:25).</summary>
    public const string Plugin = "QilinPlugin";

    // QilinGameCMD (GT:23-50).
    public const long UserInfo = 100;
    public const long SelfBet = 900;
    public const long OthersBet = 901;
    public const long StartGame = 904;
    public const long EndGame = 907;
    public const long Payout = 908;
    public const long RefreshMoney = 310;
    public const long Maintain = 369;
    public const long HiddenCount = 1105;
    public const long HiddenPage = 1106;
    public const long FetchChatHistory = 1969;

    /// <summary>SESSION_ANALYTIC: the client sends it from nowhere and handles its answer with an empty method (GM:583-585).</summary>
    public const long SessionAnalytic = 1965;

    /// <summary>The longest betting the client's countdown draws (QilinGameUIManager.ts:671): <c>rmT</c> above it is read as
    /// milliseconds, at or below it as seconds (QilinResultUtils.ts:52-57).</summary>
    public const long CountdownSeconds = 28;

    /// <summary>
    /// The chips the table offers (owner Q6, 2026-11-06): eleven buttons in the scene, each value with a picture in
    /// sprites/Main/chips (QilinChipsPanel.ts:189-234 keeps only those), from the least stake of 1,000 up.
    /// </summary>
    public static readonly ImmutableArray<long> Chips =
        [1_000, 5_000, 10_000, 50_000, 100_000, 500_000, 1_000_000, 5_000_000, 10_000_000, 50_000_000, 100_000_000];
}

/// <summary>
/// <c>gS</c> of the table (GT:14-22; QilinRoundController.ts:67-100, 196-206). The client takes 5 as betting; 6 and 7 as a
/// round over — it lights the last <c>gr</c>'s gates and does not replay the result. 1 to 4 with time left also read as betting:
/// never sent.
/// </summary>
public enum QilinTablePhase
{
    /// <summary>Taking bets: the client counts <c>rmT</c> down.</summary>
    Betting = 5,

    /// <summary>Betting closed, the result told and being played (OPEN_DISK).</summary>
    Revealing = 6,

    /// <summary>The round settled, the next not yet open (PAYOUT).</summary>
    Paying = 7,
}

/// <summary>One gate (eid 0..6: Chẵn, Lẻ, Vàng, Hồng, Đỏ, Tím, Lam) and an amount on it.</summary>
public readonly record struct QilinStake(int Gate, long Amount);

/// <summary>A gate on the table: its total and how many players are on it (<c>v</c>, <c>uC</c>: "N người" when above 0).</summary>
public readonly record struct QilinGateTotal(long Amount, long Players);

/// <summary>
/// A round as the client plays it once told: the three dice (<c>resultDice</c>, 1..6), the tile the qilin stops on (<c>qP</c>,
/// 1..32), the three minislot gems (<c>dice</c>, a gate 0..6 each). The steps (<c>qM</c>) are the dice's sum and a triple is
/// three alike: both follow, nothing to disagree.
/// </summary>
public readonly record struct QilinRoundShown(int D1, int D2, int D3, int Stop, int Gem1, int Gem2, int Gem3)
{
    public int Steps => D1 + D2 + D3;

    public bool Triple => D1 == D2 && D2 == D3;
}

/// <summary>One dot of the soi cầu (<c>gr</c> "màu,chẵnlẻ,hũ"): the colour gate 2..6, the parity gate 0/1, whether it popped.</summary>
public readonly record struct QilinResultShown(int Colour, int Parity, bool Jackpot);

/// <summary>A player as the table lists it (202 <c>ps</c>, 200 <c>p</c>, 1106 <c>ps</c>): found by uid — the player id as text.</summary>
/// <param name="Bets">What the player holds on each gate this round, totals; empty between rounds.</param>
public sealed record QilinPlayer(long PlayerId, string DisplayName, long Gold, string AvatarUrl, IReadOnlyList<QilinStake> Bets);

/// <summary>Everything GAME_DETAIL (202) carries for one socket that joins the table.</summary>
/// <param name="RemainingMilliseconds">Of the bets while <see cref="QilinTablePhase.Betting"/>; 0 otherwise.</param>
/// <param name="RoundNumber">The round on the table (<c>sid</c>).</param>
/// <param name="Position">Where the qilin stands (<c>cpos</c>): the round's start while betting, its stop once told.</param>
/// <param name="Shown">
/// The dice and gems on the table: the round's own once told, the last told round's while betting (the slot spins then and
/// the dice are hidden). Null only before a game's first round ever: neutral faces are sent — the client reads both unchecked.
/// </param>
/// <param name="Results">The soi cầu, oldest first; the last is the round on the table once told.</param>
/// <param name="GateTotals">Seven, by eid.</param>
/// <param name="Players">The players listed, the joining one among them with its bets (the client restores them from it).</param>
/// <param name="Jackpot">The pool's meter; null when the game has no running jackpot.</param>
/// <param name="Triple">Whether the told round shown threw a triple: its winning gates show "x1.5".</param>
public sealed record QilinTable(
    QilinTablePhase Phase,
    long RemainingMilliseconds,
    long RoundNumber,
    int Position,
    QilinRoundShown? Shown,
    IReadOnlyList<QilinResultShown> Results,
    IReadOnlyList<QilinGateTotal> GateTotals,
    IReadOnlyList<QilinPlayer> Players,
    long? Jackpot,
    bool Triple);

/// <summary>A player whose bets OTHERS_BET tells: the chips it put down since the last telling, and its gold after them.</summary>
public sealed record QilinPlayerBets(long PlayerId, string DisplayName, long Gold, IReadOnlyList<QilinStake> Added);

/// <summary>A player PAYOUT pays: its gold once settled, and what the round gave it back, stake (and jackpot share) included.</summary>
public readonly record struct QilinPayee(long PlayerId, string DisplayName, long Gold, long Returned);

/// <summary>One round of a player's bet history (1954): settled, or refunded (no stop: no gate, nothing shown for its result).</summary>
/// <param name="Net">What the round gave back less what the player staked: negative for a loss, 0 for a refund.</param>
/// <param name="Colour">The stop's colour gate (2..6); null for a refunded round.</param>
/// <param name="Parity">The stop's parity gate (0/1); null for a refunded round.</param>
public sealed record QilinHistoryItem(
    long RoundNumber, long BetAtUnixMilliseconds, IReadOnlyList<QilinStake> Stakes, long Net, int? Colour, int? Parity);

/// <summary>One pop of the jackpot as the history shows it (1963): when, the pool, the three gems, the largest shares first.</summary>
public sealed record QilinJackpotPopShown(DateTimeOffset At, long Amount, IReadOnlyList<int> Gems, IReadOnlyList<QilinJackpotWinnerShown> Winners);

/// <summary>A name a pop was shared to: its share and its stake on the popped gate.</summary>
public readonly record struct QilinJackpotWinnerShown(string DisplayName, long Won, long Stake);

/// <summary>One line of the ranking (1960): rank from 1, display name, amount.</summary>
public readonly record struct QilinRank(int Rank, string DisplayName, long Amount);

/// <summary>One line of the chat history: who wrote it and what.</summary>
public readonly record struct QilinChatLine(string DisplayName, string Line);
