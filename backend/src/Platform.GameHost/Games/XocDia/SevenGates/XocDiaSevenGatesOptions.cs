using System.Globalization;
using Games.XocDia;
using Platform.Protocol.XocDia.SevenGates;

namespace Platform.GameHost.Games.XocDia.SevenGates;

/// <summary>
/// What one room takes and offers (docs/cong/go88/HOP-DONG-XOC-DIA.md §2.1): its name in the logs and its tag in the numbers; its
/// stake — what the lobby lists it by and a new table of that stake is answered with —, the least money a player joins it with
/// (<c>mM</c> of its row), the least one bet (copied into each round's row at the open) and its chips, rising; its seats on the wire
/// (<c>Mu</c>) and the players it takes; whether it shows its rounds' MD5 (§4.1).
/// </summary>
internal sealed record XocDiaSevenGatesTableOptions(
    string Name,
    string Tag,
    long Stake,
    long MinimumMoney,
    long MinimumStake,
    IReadOnlyList<long> Chips,
    long Seats,
    int PlayersAtMost,
    bool Md5Shown)
{
    /// <summary>A house room — Long, Hổ, Sư, Phụng —, the client's "bàn chung": not one of the six players' tables.</summary>
    public bool IsHouseRoom => Seats != XocDiaSevenGatesWire.TableSeats;
}

/// <summary>
/// A version played at the ten rooms of 2009's kind, as the host knows it: its variant — its gid and the gates its tables take
/// (<see cref="XocDiaVariants"/>) —, the name its logs say it by, the migration that brought its rows in (game.lease,
/// game.game_switch), and its virtual table's master switch (docs/THIET-KE-QUAN-LY-BOT.md §16.2): no version's switch turns another's
/// table on; how many guests, their bets and their chat are the version's row of the bot settings. 2009's is
/// <see cref="XocDiaSevenGatesHosting.Version"/>.
/// </summary>
internal sealed record XocDiaSevenGatesVersion(
    XocDiaVariant Variant,
    string Name,
    string Migration,
    string BotsEnabledKey)
{
    /// <summary>The version's canonical gid: its rounds' game_id, its rows in game.lease and game.game_switch, the key of its parts.</summary>
    public short GameId => (short)Variant.GameId;
}

/// <summary>
/// What a version's rounds at its ten rooms are played under (docs/THIET-KE-XOC-DIA.md §12): its version, its own schedule
/// (<see cref="XocDiaSevenGatesOptions.Rounds"/>) and each room's options, by index — the six players' tables, then the four house
/// rooms. The rules, the paytable and how a result is drawn are the family's: a room differs only in what it takes and offers, and
/// a version only in the gates it takes. Not configurable: a change is a decision.
/// </summary>
internal sealed record XocDiaSevenGatesOptions(XocDiaSevenGatesVersion Version, RoundSchedule Schedule, IReadOnlyList<XocDiaSevenGatesTableOptions> Tables)
{
    /// <summary>The version's canonical gid (<see cref="XocDiaSevenGatesVersion.GameId"/>).</summary>
    public short GameId => Version.GameId;

    /// <summary>Whether the version's tables take a bet on <paramref name="eid"/> (<see cref="XocDiaVariant.Takes"/>).</summary>
    public bool Takes(long eid) => Version.Variant.Takes(eid);

    /// <summary>The number of gates the version's tables take: the length of its totals, by eid.</summary>
    public int GateCount => Version.Variant.Layout.Count;

    /// <summary>
    /// Checks a part handed to the version — its round store, chat or bet writer — is the version's own: one of another game
    /// THROWS, and the host does not start, rather than open, take or tell one version's rounds under another's gid.
    /// </summary>
    public void Owns(short partGameId, string part)
    {
        if (partGameId != GameId)
        {
            throw new ArgumentException($"{Version.Name} (game {GameId}) was handed the {part} of game {partGameId}.", nameof(partGameId));
        }
    }

    /// <summary>
    /// The six tables' schedule (owner, 2026-10-17): the bowl opens 0.5 s after the client's bar runs out — the family's
    /// schedule opened it 7 s after, this game's first one 2 s. Shaking 3 s and betting 20 s are the client's own count
    /// (XocDiaFullScreenGameView.ts:1045-1053); locked 0.25 s and revealing 0.25 s, where production closes a round and
    /// settles it within some 20 ms each of their time (a slower one only tells its 907 later) — here ONE 907 at the settlement
    /// opens the bowl and pays (docs/HOP-DONG-XOC-DIA.md §11.6), where the family's schedule gives the reveal 5 s of its own; then
    /// 7.5 s for that 907's bowl and chips (the chips fly 2.7 s in, payChips XocDiaFullScreenGameView.ts:1215-1245) before the next
    /// 904: 31 s a round, against the family's 33 (<see cref="RoundSchedule.Default"/>).
    /// </summary>
    public static RoundSchedule Rounds { get; } = new(
        shaking: TimeSpan.FromSeconds(3),
        betting: TimeSpan.FromSeconds(20),
        locked: TimeSpan.FromMilliseconds(250),
        revealing: TimeSpan.FromMilliseconds(250),
        finish: TimeSpan.FromMilliseconds(7_500));

    /// <summary>
    /// A version's options (docs/cong/go88/HOP-DONG-XOC-DIA.md §2.1, §18 H1: every version alike) and the schedule:
    /// <list type="bullet">
    /// <item>rooms 0 to 5, the six players' tables, one per stake and in its order (<see cref="XocDiaSevenGatesWire.Stakes"/>; owner,
    ///   2026-10-16: fixed tables, "Tạo bàn" and "Chơi nhanh" join one): nine seats each, the least money ten times the stake (owner,
    ///   2026-12-18, as the real list's "100 / 1K"), the least bet the stake (no cap), chips 1 / 5 / 10 / 50 / 100 × the stake —
    ///   each table's first chip its own; no MD5;</item>
    /// <item>rooms 6 to 9, the four house rooms Long, Hổ, Sư, Phụng (<see cref="XocDiaSevenGatesHouse"/>; owner, 2026-12-18): a stake
    ///   and least bet of 1,000 and Tứ Linh's thirteen chips (<see cref="XocDiaSevenGatesWire.HouseChips"/>), no least money — the
    ///   client asks none at a house row (TCX:131) and shows "0" for it (TCX:53-55) —, fifty players; MD5 at Hổ, Sư and Phụng.</item>
    /// </list>
    /// </summary>
    public static XocDiaSevenGatesOptions For(XocDiaSevenGatesVersion version) => new(
        version,
        Rounds,
        [
            .. XocDiaSevenGatesWire.Stakes.Select(stake => new XocDiaSevenGatesTableOptions(
                Name: XocDiaSevenGatesTables.Name(stake),
                Tag: XocDiaSevenGatesTables.Tag(stake),
                Stake: stake,
                MinimumMoney: 10 * stake,
                MinimumStake: stake,
                Chips: [stake, 5 * stake, 10 * stake, 50 * stake, 100 * stake],
                Seats: XocDiaSevenGatesWire.TableSeats,
                PlayersAtMost: (int)XocDiaSevenGatesWire.TableSeats,
                Md5Shown: false)),
            .. Enum.GetValues<XocDiaSevenGatesHouse>().Select(house => new XocDiaSevenGatesTableOptions(
                Name: XocDiaSevenGatesTables.Name(house),
                Tag: XocDiaSevenGatesTables.Tag(house),
                Stake: XocDiaSevenGatesWire.HouseStake,
                MinimumMoney: 0,
                MinimumStake: XocDiaSevenGatesWire.HouseStake,
                Chips: XocDiaSevenGatesWire.HouseChips,
                Seats: XocDiaSevenGatesWire.HouseSeats(house),
                PlayersAtMost: XocDiaSevenGatesWire.PlayersAtMost,
                Md5Shown: house != XocDiaSevenGatesHouse.Dragon)),
        ]);

    /// <summary>The six players' tables, by index: the rooms 307 and 308 answer with.</summary>
    public IEnumerable<int> PlayersTables => Enumerable.Range(0, Tables.Count).Where(table => !Tables[table].IsHouseRoom);

    public XocDiaSevenGatesTableOptions Of(int table) =>
        table >= 0 && table < Tables.Count ? Tables[table] : throw new ArgumentOutOfRangeException(nameof(table), table, "A table without options.");
}

/// <summary>
/// What the ten rooms are named by beyond their index, in the logs and in the family's numbers: a players' table by its stake, a
/// house room by its name.
/// </summary>
internal static class XocDiaSevenGatesTables
{
    /// <summary>The table in the logs: "table 100", "table 1K" … "table 100K".</summary>
    public static string Name(long stake) => "table " + Short(stake, "K");

    /// <summary>
    /// The table's tag in the family's numbers (<see cref="XocDiaMetrics.Transition"/>): "classic-100" … "classic-100k", the tags
    /// the six tables have always had there.
    /// </summary>
    public static string Tag(long stake) => "classic-" + Short(stake, "k");

    /// <summary>The house room in the logs: "room Long", "room Hổ", "room Sư", "room Phụng".</summary>
    public static string Name(XocDiaSevenGatesHouse house) => "room " + house switch
    {
        XocDiaSevenGatesHouse.Dragon => "Long",
        XocDiaSevenGatesHouse.Tiger => "Hổ",
        XocDiaSevenGatesHouse.Lion => "Sư",
        XocDiaSevenGatesHouse.Phoenix => "Phụng",
        _ => throw new ArgumentOutOfRangeException(nameof(house), house, "Four house rooms."),
    };

    /// <summary>The house room's tag in the family's numbers: "house-long", "house-ho", "house-su", "house-phung" — ASCII, few and bounded.</summary>
    public static string Tag(XocDiaSevenGatesHouse house) => "house-" + house switch
    {
        XocDiaSevenGatesHouse.Dragon => "long",
        XocDiaSevenGatesHouse.Tiger => "ho",
        XocDiaSevenGatesHouse.Lion => "su",
        XocDiaSevenGatesHouse.Phoenix => "phung",
        _ => throw new ArgumentOutOfRangeException(nameof(house), house, "Four house rooms."),
    };

    private static string Short(long stake, string thousands) =>
        stake % 1_000 == 0
            ? (stake / 1_000).ToString(CultureInfo.InvariantCulture) + thousands
            : stake.ToString(CultureInfo.InvariantCulture);
}
