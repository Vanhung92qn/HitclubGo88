using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;

namespace Platform.GameHost.Games.Slots.Cc30;

/// <summary>
/// One version's frames (docs/HOP-DONG-SLOT-CC30.md §3–§11): what its client reads of a step, of a resumed session and of its join.
/// A frame is built from what the store keeps of a step alone (<see cref="Cc30SlotPlayed"/>, its <see cref="Cc30SlotPlayed.Shown"/>),
/// so the frame of a command sent again, or of a glt, is the frame the command got the first time.
/// </summary>
internal interface ICc30SlotFrames
{
    /// <summary>
    /// The join's <c>exD</c>: the bets the client offers (<c>mb</c>, <c>eb</c>) and whatever else the version's join tells — what the
    /// player carries of each level, for a version that carries something (Ông Đồ's ribbons, <c>ed</c>).
    /// </summary>
    JsonObject Extend(Cc30SlotCarries carries);

    /// <summary>A step as <c>state-updated</c> carries it, and as a glt's <c>state-pushed</c> does with its <c>cIdt</c>.</summary>
    JsonObject Step(Cc30SlotPlayed played, string userId);

    /// <summary>An open session as the join's <c>&lt;userId&gt;</c> carries it: the client resumes it (GSS:877).</summary>
    JsonObject Resume(Cc30OpenSession open, string userId);

    /// <summary>
    /// The steps of a session as its history's detail lists them (<c>data.scroll</c> of getHistoryUserSpinSummary and …Details,
    /// docs/HOP-DONG-SLOT-CC30.md §13): one entry a step, "index:mode:…", the index the one …Details is asked with.
    /// </summary>
    JsonArray HistoryScroll(Cc30SessionRecord session);

    /// <summary>A session as its history's detail opens it (getHistoryUserSpinSummary's item).</summary>
    JsonObject HistorySummary(Cc30SessionRecord session);

    /// <summary>A step of a session as its history's detail shows it (getHistoryUserSpinDetails' item); null for an index the detail shows no step at.</summary>
    JsonObject? HistoryStep(Cc30SessionRecord session, int index, string userId);

    /// <summary>A session's <c>metaData</c> on its row of getHistoryUserSpins; null for none (every version but Santa: its row's bet is the bet).</summary>
    JsonObject? HistoryRowMetaData(Cc30SessionLine line) => null;

    /// <summary>
    /// The version's lines, as a row of getHistoryUserSpins tells them (<c>bettingLines</c>): read where the version pays fixed lines (its
    /// config's PAY_LINE_ALLWAYS false: cc-common r006/SlotBetCellHistory.ts:73; the slotlib cell r110/BetCellHistoryModule.ts:113-115);
    /// null for a version paying ways, whose cell shows its own text instead.
    /// </summary>
    int? BettingLines => null;
}

/// <summary>What every version's frames write alike.</summary>
internal static class Cc30SlotFrame
{
    /// <summary>
    /// The bet levels as <c>mb</c> carries them: "key;value" joined by commas; the client keys each by its first character (DIR:404-416),
    /// so the tenth is "a;…" (<see cref="BetLadder.KeyOf"/>) — "10;…" would be read as a second level 1.
    /// </summary>
    public static string Ladder(IReadOnlyList<long> values) =>
        string.Join(',', values.Select((value, at) => string.Create(CultureInfo.InvariantCulture, $"{BetLadder.KeyOf(at + 1)};{value}")));

    /// <summary>A pool's key in the client's jackpots (Jackpot.ts:117-120): service, bet key ("a" for the tenth level) and tier.</summary>
    public static string PoolKey(string serviceId, int betLevel, JackpotTier tier) =>
        string.Create(CultureInfo.InvariantCulture, $"{serviceId}_{BetLadder.KeyOf(betLevel)}_{JackpotTiers.Name(tier)}");

    /// <summary>
    /// The big wins of the versions whose client reads them from the server (L4, docs/THIET-KE-SLOT-CC30-RESPIN.md R7: Bí Ngô, Frankenstein,
    /// Momotaro — none of them reckons its own): BIG, MEGA and SUPER at 20, 50 and 80 total bets, what the join's eData tells (<c>bw:</c>).
    /// </summary>
    public const string BigWinThresholds = "bw:20;50;80";

    /// <summary>The big win a step's win is (<c>wt</c>, its amount in <c>bwa</c>); null below 20 total bets.</summary>
    public static string? WinType(long won, long totalBet) =>
        won >= checked(80 * totalBet) ? "SUPER" : won >= checked(50 * totalBet) ? "MEGA" : won >= checked(20 * totalBet) ? "BIG" : null;

    /// <summary>An amount as a pay line or a step's pool carries it in text: whole coins written plainly, a pay line's with two decimals.</summary>
    public static string Amount(long amount) => amount.ToString(CultureInfo.InvariantCulture);

    public static string Decimals(long amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);
}
