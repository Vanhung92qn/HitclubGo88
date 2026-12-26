namespace Games.NumberGame;

/// <summary>
/// Number Game 609, the generation-B clients' Number Game (CLAUDE.md §2, a game's family and its versions: this is the family itself, with
/// three versions of table in it; docs/cong/go88/HOP-DONG-NUMBER-GAME.md): its rows' game_id, the key its own parts are registered under.
/// The clients call it gid 129874 (lobby tile <c>vgnb_1002</c>); the platform's id is 609 (the lead's, 2026-12-27).
/// </summary>
public static class NumberGameGame
{
    /// <summary>The game's canonical id: its row in game.lease and game.game_switch (V900).</summary>
    public const short GameId = 609;

    /// <summary>How many balls a round draws, each in a betting window of its own (the rules image <c>Sprites/luatCHoiNbg.png</c>).</summary>
    public const int Segments = 3;

    /// <summary>
    /// 🔴 The table both history popups look up by name at <c>onLoad</c> — <c>getTableIDByName("Turbo Game")</c> (PKQ:39, PKC:40) — so a
    /// portal always has it open. The client cuts <c>" Number"</c> out of the name it is sent (NGC:478).
    /// </summary>
    public const string HistoryTableName = "Turbo Number Game";
}

/// <summary>
/// The three versions of table, each its own board and its own set of gates (NGC:252-258, 305-320 builds one interface a tab;
/// docs/cong/go88/HOP-DONG-NUMBER-GAME.md §3.1).
/// </summary>
public enum NumberGameVariant : short
{
    /// <summary>Turbo and Live: 75 balls, every gate; <c>next_h</c> / <c>next_l</c> is Warrior at segment 1 and Next High/Low after.</summary>
    Normal = 1,

    /// <summary>Supper 1 and 2: 75 balls, every gate; <c>next_h</c> / <c>next_l</c> is Blue / Red, at every segment (TSU:81-85).</summary>
    Supper = 2,

    /// <summary>Mini 1 and 2: 35 balls, no Next Combo, Warrior at segment 1 alone (TMU:13-14, 119-123).</summary>
    Mini = 3,
}

/// <summary>
/// A table's rhythm (docs/cong/go88/HOP-DONG-NUMBER-GAME.md §3.2, the lead's, 2026-12-27): every segment lasts <see cref="Segment"/>, and
/// the next round opens <see cref="Gap"/> after the third ball. The gap is never zero — the client divides by the seconds it is sent
/// (NGC:834), so a zero would have it call the portal in a tight loop (§3.3).
/// </summary>
public sealed record NumberGameSchedule
{
    public NumberGameSchedule(TimeSpan segment, TimeSpan gap)
    {
        if (segment < TimeSpan.FromSeconds(5) || gap < TimeSpan.FromSeconds(5))
        {
            throw new ArgumentException($"A segment and the gap after a round each last five seconds or more: {segment}, {gap}.");
        }

        (Segment, Gap) = (segment, gap);
    }

    /// <summary>How long one segment takes bets.</summary>
    public TimeSpan Segment { get; }

    /// <summary>From the third ball to the next round's open: the "waiting for the result" animation.</summary>
    public TimeSpan Gap { get; }

    /// <summary>From the open to the third ball.</summary>
    public TimeSpan Round => Segment * NumberGameGame.Segments;

    /// <summary>From one round's open to the next's.</summary>
    public TimeSpan Cycle => Round + Gap;

    /// <summary>From the open to the close of segment <paramref name="segment"/>, when its ball is drawn.</summary>
    public TimeSpan Closes(int segment)
    {
        if (segment is < 1 or > NumberGameGame.Segments)
        {
            throw new ArgumentOutOfRangeException(nameof(segment), segment, $"A round has {NumberGameGame.Segments} segments.");
        }

        return Segment * segment;
    }
}

/// <summary>
/// One of the six tables the client draws a tab for (NGC:30-37). The client cuts <c>" Number"</c> out of the name and looks the tab up
/// <b>by name</b>, not by where the table sits in the array (<c>getTableEnumIdByName</c>, NGC:883-899) — one wrong character and the tab
/// comes out <c>undefined</c> and the table silently never shows (CLAUDE.md §2), so the names are fixed, character for character.
/// </summary>
public sealed record NumberGameTable(short TableId, string Name, NumberGameVariant Variant, NumberGameSchedule Schedule)
{
    /// <summary>The six tables, in the client's tab order; all six are open (the lead's, 2026-12-27).</summary>
    public static IReadOnlyList<NumberGameTable> All { get; } =
    [
        new(1, NumberGameGame.HistoryTableName, NumberGameVariant.Normal, new NumberGameSchedule(TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(15))),
        new(2, "Live Number Game", NumberGameVariant.Normal, new NumberGameSchedule(TimeSpan.FromSeconds(40), TimeSpan.FromSeconds(20))),
        new(3, "Supper Number Game 1", NumberGameVariant.Supper, new NumberGameSchedule(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(15))),
        new(4, "Supper Number Game 2", NumberGameVariant.Supper, new NumberGameSchedule(TimeSpan.FromSeconds(45), TimeSpan.FromSeconds(15))),
        new(5, "Mini Number Game 1", NumberGameVariant.Mini, new NumberGameSchedule(TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(15))),
        new(6, "Mini Number Game 2", NumberGameVariant.Mini, new NumberGameSchedule(TimeSpan.FromSeconds(35), TimeSpan.FromSeconds(15))),
    ];

    /// <summary>What the client shows the table as, and what it writes in a bet's chat line: the name without <c>" Number"</c> (NGC:478).</summary>
    public string ClientName => Name.Replace(" Number", string.Empty, StringComparison.Ordinal);

    /// <summary>The board the table plays on.</summary>
    public NumberGameBoard Board => NumberGameBoard.Of(Variant);

    /// <summary>The table of that id; anything else throws.</summary>
    public static NumberGameTable ById(short tableId) =>
        All.FirstOrDefault(table => table.TableId == tableId)
        ?? throw new ArgumentOutOfRangeException(nameof(tableId), tableId, "Not a table of Number Game 609.");

    /// <summary>The table of that id, or null: what a wire that may name anything asks with.</summary>
    public static NumberGameTable? Find(long tableId) => All.FirstOrDefault(table => table.TableId == tableId);

    /// <summary>The table of that name, spelled exactly as the portal sends it.</summary>
    public static bool TryByName(string? name, out NumberGameTable table)
    {
        table = All.FirstOrDefault(candidate => string.Equals(candidate.Name, name, StringComparison.Ordinal))!;
        return table is not null;
    }
}
