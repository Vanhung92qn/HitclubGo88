using System.Globalization;
using Games.XocDia;
using Platform.Protocol.XocDia.Classic;

namespace Platform.GameHost.Games.XocDia.Classic;

/// <summary>
/// What one table takes and offers (docs/HOP-DONG-XOC-DIA.md §11.8): its stake — what the lobby lists it by and a new table of
/// that stake is answered with —, the least money a player joins it with (<c>mM</c> of its row), the least one bet (copied into
/// each round's row at the open) and its chips, rising.
/// </summary>
internal sealed record XocDiaClassicTableOptions(long Stake, long MinimumMoney, long MinimumStake, IReadOnlyList<long> Chips);

/// <summary>
/// What the classic game's rounds are played under (docs/THIET-KE-XOC-DIA.md §12): its own schedule
/// (<see cref="XocDiaClassicOptions.Rounds"/>) and each table's options. The rules, the paytable and how a result is drawn are
/// the family's, as Tứ Linh's: a table differs only in what it takes and offers. Not configurable: a change is a decision.
/// </summary>
internal sealed record XocDiaClassicOptions(RoundSchedule Schedule, IReadOnlyList<XocDiaClassicTableOptions> Tables)
{
    /// <summary>The classic game, the client's gid 9: its rounds' game_id, its rows in game.lease and game.game_switch (V027).</summary>
    public const short GameId = (short)XocDiaClassicWire.GameId;

    /// <summary>
    /// The classic game's schedule (owner, 2026-10-17): the bowl opens 0.5 s after the client's bar runs out — the family's
    /// schedule opened it 7 s after, this game's first one 2 s. Shaking 3 s and betting 20 s are the client's own count
    /// (XocDiaFullScreenGameView.ts:1045-1053); locked 0.25 s and revealing 0.25 s, where production closes a round and
    /// settles it within some 20 ms each of their time (a slower one only tells its 907 later) — the family's 5 s reveal is
    /// Tứ Linh's, on its own frame, while here ONE 907 at the settlement opens the bowl and pays (docs/HOP-DONG-XOC-DIA.md
    /// §11.6); then 7.5 s for that 907's bowl and chips (the chips fly 2.7 s in, payChips XocDiaFullScreenGameView.ts:
    /// 1215-1245) before the next 904: 31 s a round, against Tứ Linh's 33.
    /// </summary>
    public static RoundSchedule Rounds { get; } = new(
        shaking: TimeSpan.FromSeconds(3),
        betting: TimeSpan.FromSeconds(20),
        locked: TimeSpan.FromMilliseconds(250),
        revealing: TimeSpan.FromMilliseconds(250),
        finish: TimeSpan.FromMilliseconds(7_500));

    /// <summary>
    /// The six tables, one per stake of the create-table popup and in its order (owner, 2026-10-16: fixed tables, "Tạo bàn" and
    /// "Chơi nhanh" join one). The numbers are the owner's (2026-10-17, docs/HOP-DONG-XOC-DIA.md §11.8): the least money the
    /// stake itself ("bàn 100 thì có 100 là thỏa mãn"), the least bet the stake (no cap, as Tứ Linh), chips 1 / 5 / 10 / 50 / 100 ×
    /// the stake — each table's first chip its own, as the chip panel needs (XocDiaClassicWire.ChipSlots).
    /// </summary>
    public static XocDiaClassicOptions Production { get; } = new(
        Rounds,
        [.. XocDiaClassicWire.Stakes.Select(stake => new XocDiaClassicTableOptions(
            Stake: stake,
            MinimumMoney: stake,
            MinimumStake: stake,
            Chips: [stake, 5 * stake, 10 * stake, 50 * stake, 100 * stake]))]);

    public XocDiaClassicTableOptions Of(int table) =>
        table >= 0 && table < Tables.Count ? Tables[table] : throw new ArgumentOutOfRangeException(nameof(table), table, "A table without options.");
}

/// <summary>What the classic game names of its tables beyond their index: by their stake, in the logs and in the family's numbers.</summary>
internal static class XocDiaClassicTables
{
    /// <summary>The table in the logs: "table 100", "table 1K" … "table 100K".</summary>
    public static string Name(long stake) => "table " + Short(stake, "K");

    /// <summary>
    /// The table's tag in the family's numbers (<see cref="XocDiaMetrics.Transition"/>): "classic-100" … "classic-100k" — never one
    /// of Tứ Linh's room tags, whose numbers carry no game.
    /// </summary>
    public static string Tag(long stake) => "classic-" + Short(stake, "k");

    private static string Short(long stake, string thousands) =>
        stake % 1_000 == 0
            ? (stake / 1_000).ToString(CultureInfo.InvariantCulture) + thousands
            : stake.ToString(CultureInfo.InvariantCulture);
}
