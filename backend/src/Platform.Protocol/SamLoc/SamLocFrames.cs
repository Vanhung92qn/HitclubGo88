using System.Text.Json.Nodes;
using Platform.Protocol.Tables;

namespace Platform.Protocol.SamLoc;

/// <summary>
/// Sâm Lốc's frames, each spelled exactly as the client reads it. Contract: docs/HOP-DONG-SAM-LOC.md. Client source:
/// SFS = Client/assets/sam/_restored_scripts/r000/SamFullScreenGameView.ts. Every name is written out — no naming policy:
/// <c>tP</c>, <c>fP</c>, <c>dCs</c>, <c>lt</c>, <c>wcr</c>, <c>ib</c>, <c>icbs</c>, <c>tfbs</c> are case-exact.
/// </summary>
/// <remarks>
/// <para>HIDDEN CARDS. The client never draws another seat's cards from a frame while a round is played: opponents are a
/// COUNT — ten at the deal (<c>lpi</c>), <c>rmC</c> on a resume. So each frame here has room for ONE hand at most: 700 is a
/// single hand, and a resume snapshot takes one hand for one named player and writes <c>cs</c> into that player's row
/// alone. It does NOT decide whose hand it is, nor which socket gets the frame: that belongs where the frame is made and
/// sent (docs/THIET-KE-P6.md §5.4). The 701 frames carry cards of every seat: the round is over, they are public.</para>
/// <para>Never sent: <c>fP.rfu</c> (it makes the client read a top-level <c>rfu</c> that is not there, SFS:799-805),
/// <c>fP.lm</c> (unused), <c>sm</c> (top level it replays a chop's effect, on a row it stands in for <c>mX</c>: SFS:820,
/// 998), and <c>tP.ib</c> unless the seat declared — the client shows "Báo Sâm" for the key, whatever its value (SFS:786).</para>
/// </remarks>
public static class SamLocFrames
{
    // fP.pS of 703 (SFS:792-811): 1 a play, 2 a pass.
    private const long PlayedCards = 1;
    private const long PassedTurn = 2;

    // gS of a resume snapshot (SFS:685-686, 731-746): 3 the seats are asked "Báo Sâm?", 4 they play.
    private const long Declaring = 3;
    private const long Playing = 4;

    // lt (SFS:1109-1114) and wcr (SFS:1112).
    private const int LastMark = 6;
    private const int FirstInstantWinCode = 1;
    private const int LastInstantWinCode = 6;

    /// <summary>
    /// 700, the deal, to ONE seat (SFS:772-779, 1282-1356): <c>cs</c> its ten cards, <c>lpi</c> everybody dealt in — the
    /// client gives each other seat ten card backs. No <c>tP</c>: the 703 that ends the asking says who leads. Never sent
    /// while the client still shows the last result: a 700 that finds it playing makes it reconnect (SFS:773).
    /// </summary>
    public static JsonArray Deal(SamLocDeal deal)
    {
        ArgumentNullException.ThrowIfNull(deal);
        if (deal.Hand.Count != SamLocWire.HandSize)
        {
            throw new ArgumentException($"A dealt hand is {SamLocWire.HandSize} cards, not {deal.Hand.Count}.", nameof(deal));
        }

        return Extension(new JsonObject
        {
            ["cmd"] = Int(SamLocWire.Deal),
            ["cs"] = Cards(deal.Hand),
            ["lpi"] = Players(deal.DealtPlayerIds),
        });
    }

    /// <summary>702, a seat said "Không Sâm": to everybody; the client shows "Huỷ Sâm" at that seat (SFS:831-834, 882-892).</summary>
    public static JsonArray Declined(long playerId) =>
        Extension(new JsonObject { ["cmd"] = Int(SamLocWire.Declined), ["uid"] = TableWire.Uid(playerId) });

    /// <summary>
    /// 703 without <c>fP</c>: the asking is over and <paramref name="leaderId"/> leads (SFS:784-791). <c>tP.ib</c> only when
    /// that seat declared Sâm — the key alone shows "Báo Sâm".
    /// </summary>
    public static JsonArray Opened(long leaderId, bool declared)
    {
        var leader = Player(leaderId);
        if (declared)
        {
            leader["ib"] = true;
        }

        return Extension(new JsonObject { ["cmd"] = Int(SamLocWire.Turn), ["tP"] = leader });
    }

    /// <summary>
    /// 703 for a play that does not end the round (SFS:792-805): <c>fP</c> who played and what, <c>tP</c> who acts next.
    /// The play that ends a round is told by 701 alone.
    /// </summary>
    /// <param name="chopAmount">
    /// <c>fP.mX</c>, on a chop of twos and on nothing else: above 0, the client shows "+amount" on this seat and "−amount"
    /// on the seat that played before it, and moves no balance (SFS:1196-1211). Null leaves the key out.
    /// </param>
    public static JsonArray Played(long playerId, IReadOnlyList<int> cards, long nextPlayerId, long? chopAmount = null) =>
        Played(playerId, cards, nextPlayerId, chopAmount, choppedPlayerId: null, TableWireKind.Sunwin);

    /// <summary>
    /// <see cref="Played(long, IReadOnlyList{int}, long, long?)"/> on <paramref name="wire"/>. The generation-B client does not work out
    /// the loss of the seat chopped: it shows <c>fP.lm</c>, below 0, on the seat <c>fP.puid</c> names (SamLocRemakeController.ts:
    /// 616-618, 686-697 at Go88; docs/cong/go88/HOP-DONG-BAN-CHOI.md §9.1) — both come with <c>fP.mX</c>, and never without it.
    /// </summary>
    /// <param name="choppedPlayerId">With <paramref name="chopAmount"/>: the player of the seat chopped, who pays it.</param>
    public static JsonArray Played(long playerId, IReadOnlyList<int> cards, long nextPlayerId, long? chopAmount, long? choppedPlayerId, TableWireKind wire)
    {
        ArgumentNullException.ThrowIfNull(cards);
        if (cards.Count == 0)
        {
            throw new ArgumentException("A play has cards; a pass is its own frame.", nameof(cards));
        }

        var played = new JsonObject { ["uid"] = TableWire.Uid(playerId), ["pS"] = Int(PlayedCards), ["dCs"] = Cards(cards) };
        if (chopAmount is { } amount)
        {
            played["mX"] = Int(amount > 0 ? amount : throw new ArgumentOutOfRangeException(nameof(chopAmount), amount, "A chop amount is above 0."));
            if (wire == TableWireKind.GenerationB)
            {
                var payer = choppedPlayerId ?? throw new ArgumentNullException(nameof(choppedPlayerId), "A chop told on the generation-B wire names who pays it.");
                played["puid"] = TableWire.Uid(payer == playerId ? throw new ArgumentException("A seat never chops itself.", nameof(choppedPlayerId)) : payer);
                played["lm"] = Int(-amount);
            }
        }

        return Extension(new JsonObject { ["cmd"] = Int(SamLocWire.Turn), ["fP"] = played, ["tP"] = Player(nextPlayerId) });
    }

    /// <summary>
    /// 703 for a pass (SFS:806-810): <c>pS: 2</c> and no <c>dCs</c>. The client counts these to know when a trick is over
    /// (SFS:1116-1122); there is no frame for a new trick.
    /// </summary>
    public static JsonArray Passed(long playerId, long nextPlayerId) =>
        Extension(new JsonObject
        {
            ["cmd"] = Int(SamLocWire.Turn),
            ["fP"] = new JsonObject { ["uid"] = TableWire.Uid(playerId), ["pS"] = Int(PassedTurn) },
            ["tP"] = Player(nextPlayerId),
        });

    /// <summary>
    /// 701 for a round that was played (SFS:812-830, 985-1114): <c>fP</c> is the seat whose play ended the round — the
    /// play is drawn from <c>fP.dCs</c>, then <c>fP</c> is the first result row —; <c>ps</c> has one row for every OTHER
    /// seat dealt in. Sent only once the settlement is committed: <c>m</c> and <c>mX</c> are what it wrote. <c>cs</c> on
    /// <c>fP</c> only when that seat still holds cards (the seat that blocked a declaration).
    /// </summary>
    public static JsonArray Finished(SamLocFinisher finisher, IReadOnlyList<SamLocSeatResult> others)
    {
        ArgumentNullException.ThrowIfNull(finisher);
        ArgumentNullException.ThrowIfNull(others);
        ArgumentNullException.ThrowIfNull(finisher.FinishingPlay);
        ArgumentNullException.ThrowIfNull(finisher.CardsLeft);
        if (finisher.FinishingPlay.Count == 0 || others.Count is < SamLocWire.MinimumPlayers - 1 or > SamLocWire.MaximumPlayers - 1)
        {
            throw new ArgumentException("A played round ends on a play, with one to four other seats.", nameof(finisher));
        }

        var last = new JsonObject
        {
            ["uid"] = TableWire.Uid(finisher.PlayerId),
            ["dCs"] = Cards(finisher.FinishingPlay),
            ["m"] = Int(finisher.Balance),
            ["mX"] = Int(finisher.Net),
            ["lt"] = Int(Mark(finisher.Mark)),
        };
        if (finisher.CardsLeft.Count > 0)
        {
            last["cs"] = Cards(finisher.CardsLeft);
        }

        var rows = new JsonArray();
        var seen = new HashSet<long> { finisher.PlayerId };
        foreach (var other in others)
        {
            ArgumentNullException.ThrowIfNull(other.CardsLeft);
            if (!seen.Add(other.PlayerId) || other.CardsLeft.Count is 0 or > SamLocWire.HandSize)
            {
                throw new ArgumentException("Each other seat has one row and still holds one to ten cards.", nameof(others));
            }

            rows.Add(new JsonObject
            {
                ["uid"] = TableWire.Uid(other.PlayerId),
                ["m"] = Int(other.Balance),
                ["mX"] = Int(other.Net),
                ["cs"] = Cards(other.CardsLeft),
                ["lt"] = Int(Mark(other.Mark)),
            });
        }

        return Extension(new JsonObject { ["cmd"] = Int(SamLocWire.Finish), ["fP"] = last, ["ps"] = rows });
    }

    /// <summary>
    /// 701 for a win at the deal (SFS:823-830, 1282-1356): no <c>fP</c>, no 700 before it, a row for EVERY seat dealt in,
    /// the winner too, each with its ten cards — the client deals from its own row, then shows the result for
    /// <c>tfeg</c> + 2 s. The winner's row carries <c>wcr</c>, the banner (SFS:1112).
    /// </summary>
    public static JsonArray InstantWin(IReadOnlyList<SamLocInstantWinRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Count is < SamLocWire.MinimumPlayers or > SamLocWire.MaximumPlayers || rows.Count(row => row.InstantWinCode is not null) != 1)
        {
            throw new ArgumentException("Two to five seats are dealt in, exactly one of them the instant winner.", nameof(rows));
        }

        var list = new JsonArray();
        var seen = new HashSet<long>();
        foreach (var row in rows)
        {
            ArgumentNullException.ThrowIfNull(row.Hand);
            if (!seen.Add(row.PlayerId) || row.Hand.Count != SamLocWire.HandSize)
            {
                throw new ArgumentException($"Each seat has one row with its {SamLocWire.HandSize} cards.", nameof(rows));
            }

            var item = new JsonObject
            {
                ["uid"] = TableWire.Uid(row.PlayerId),
                ["m"] = Int(row.Balance),
                ["mX"] = Int(row.Net),
                ["cs"] = Cards(row.Hand),
            };
            if (row.InstantWinCode is { } code)
            {
                item["wcr"] = Int(code is >= FirstInstantWinCode and <= LastInstantWinCode
                    ? code
                    : throw new ArgumentOutOfRangeException(nameof(rows), code, "wcr is 1 to 6."));
            }

            list.Add(item);
        }

        return Extension(new JsonObject { ["cmd"] = Int(SamLocWire.Finish), ["ps"] = list });
    }

    /// <summary>
    /// 202 of a Sâm table for everybody — between rounds, and to a viewer during one (SFS:674-748): the table's plain
    /// snapshot and <c>tfbs</c>, the length of the bar of every asking that follows. Without it the client draws that bar
    /// as <c>NaN</c> (SFS:691-693, 1347-1354). No card is in it.
    /// </summary>
    public static JsonArray Snapshot(TableSnapshot table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return TableFrames.Snapshot(table, (long)table.Phase, new JsonObject { ["tfbs"] = Int(SamLocWire.DeclareBarMilliseconds) });
    }

    /// <summary>
    /// 202 with <c>re: 1</c> for a seat that only WATCHES the running round (the owner, 2026-11-02; docs/HOP-DONG-SAM-LOC.md
    /// §4): the resume snapshot's every field — every seat's <c>pS</c>, <c>rmC</c> (its backs), <c>icbs</c> / <c>ib</c> —, the
    /// play on the table and the bar, and on the watcher's own row <c>pS: 0</c>, <c>rmC: 0</c> and an EMPTY <c>cs</c>. No hand
    /// of anybody. The client keeps a page with no card of its own "viewing" (patch #20, SFS:910): it shows no button of the
    /// asking, leaves at once and counts a trick's passes without itself.
    /// </summary>
    public static JsonArray WatchSnapshot(TableSnapshot table, SamLocWatch watch)
    {
        ArgumentNullException.ThrowIfNull(watch);
        var own = watch.Seats.Where(seat => seat.PlayerId == watch.WatcherId).ToList();
        if (own is not [{ Status: SamLocSeatStatus.NotDealt, CardsLeft: 0 }])
        {
            throw new ArgumentException("The watcher has one row, and it is not dealt in.", nameof(watch));
        }

        if (!watch.Seats.Any(seat => seat.CardsLeft > 0) || (!watch.Declaring && watch.Seats.Count(seat => seat.Status == SamLocSeatStatus.ToAct) != 1))
        {
            throw new ArgumentException("A watcher is shown a round somebody holds cards in, with one seat to act once the play is open.", nameof(watch));
        }

        return ResumeSnapshot(table, new SamLocResume(watch.WatcherId, [], watch.OnTable, watch.Declaring, watch.MillisecondsLeft, watch.Seats));
    }

    /// <summary>
    /// 202 with <c>re: 1</c> (<c>true</c> on the generation-B wire, <see cref="TableFrames.ResumeMark"/>), for ONE dealt seat that comes
    /// back to a running round (SFS:674-748, 858-983): the table's
    /// snapshot, plus <c>gS</c> 3 while the seats are asked and 4 while they play, <c>rmT</c> (what is left of the bar of
    /// the asking, 10,000 at the most, or of the turn, 20,000 at the most), <c>ldc</c> (the play on the table; <c>[]</c>
    /// when the seat to act leads, and while the seats are asked), <c>tfbs</c>, on every row <c>pS</c> and <c>rmC</c>,
    /// <c>icbs</c> on a row that said "Không Sâm" while the seats are asked, <c>ib</c> on the declarer's row while they play,
    /// and <c>cs</c> — the receiver's hand — on the receiver's row and on no other.
    /// </summary>
    public static JsonArray ResumeSnapshot(TableSnapshot table, SamLocResume resume)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(resume);
        ArgumentNullException.ThrowIfNull(resume.Hand);
        ArgumentNullException.ThrowIfNull(resume.OnTable);
        if (table.Phase != TablePhase.Playing)
        {
            throw new ArgumentException("A seat resumes a round that is running.", nameof(table));
        }

        if (resume.MillisecondsLeft < 0 || (resume.Declaring && resume.OnTable.Count > 0))
        {
            throw new ArgumentException("rmT is never below 0, and nothing lies on the table while the seats are asked.", nameof(resume));
        }

        var progress = new Dictionary<long, SamLocSeatProgress>();
        foreach (var seat in resume.Seats)
        {
            var wrong = !Enum.IsDefined(seat.Status) || seat.CardsLeft is < 0 or > SamLocWire.HandSize || !progress.TryAdd(seat.PlayerId, seat)
                || (seat.Declined && (!resume.Declaring || seat.Status == SamLocSeatStatus.NotDealt))
                || (seat.Declared && resume.Declaring)
                || (resume.Declaring && seat.Status is SamLocSeatStatus.ToAct or SamLocSeatStatus.Passed);
            if (wrong)
            {
                throw new ArgumentException("pS is 0 to 3 (1 or 0 while the seats are asked), rmC 0 to 10, icbs only while asked, ib only in play, a seat once.", nameof(resume));
            }
        }

        if (resume.Seats.Count(seat => seat.Declared) > 1)
        {
            throw new ArgumentException("One seat declares Sâm at most.", nameof(resume));
        }

        var frame = TableFrames.Snapshot(table);
        var payload = (JsonObject)frame[1]!;
        var rows = (JsonArray)payload["ps"]!;
        var ownRows = 0;
        for (var i = 0; i < table.Players.Count; i++)
        {
            var playerId = table.Players[i].PlayerId;
            if (progress.Count != table.Players.Count || !progress.TryGetValue(playerId, out var seat))
            {
                throw new ArgumentException("Every seat of the table has its status and its count.", nameof(resume));
            }

            var row = (JsonObject)rows[i]!;
            row["pS"] = Int((long)seat.Status);
            row["rmC"] = Int(seat.CardsLeft);
            if (playerId == resume.PlayerId)
            {
                // The one place a hand can go: the row of the player the snapshot is for.
                row["cs"] = Cards(resume.Hand);
                ownRows++;
            }

            if (seat.Declined)
            {
                row["icbs"] = true;
            }

            if (seat.Declared)
            {
                row["ib"] = true;
            }
        }

        if (ownRows != 1)
        {
            throw new ArgumentException("The player a snapshot is for sits at the table.", nameof(resume));
        }

        // A clock of the server is longer than the bar the client draws: the frame says the bar's length at the most. gS 3 and 4 on
        // both wires: the generation-B client resumes the play on 4 (GameBaseController.ts:63-79), and draws the asking from 3 on its
        // other path — it reads the rows and brings its Sâm buttons back whatever the base made of the number
        // (SamLocRemakeController.ts:266-375 at Go88).
        payload["gS"] = Int(resume.Declaring ? Declaring : Playing);
        payload["rmT"] = Int(Math.Min(resume.MillisecondsLeft, resume.Declaring ? SamLocWire.DeclareBarMilliseconds : SamLocWire.TurnBarMilliseconds));
        payload["tfbs"] = Int(SamLocWire.DeclareBarMilliseconds);
        payload["re"] = TableFrames.ResumeMark(table);
        payload["ldc"] = Cards(resume.OnTable);
        return frame;
    }

    private static int Mark(int mark) =>
        mark is >= 0 and <= LastMark ? mark : throw new ArgumentOutOfRangeException(nameof(mark), mark, "lt is 0 to 6.");

    private static JsonObject Player(long playerId) => new() { ["uid"] = TableWire.Uid(playerId) };

    private static JsonArray Players(IReadOnlyList<long> playerIds)
    {
        ArgumentNullException.ThrowIfNull(playerIds);
        if (playerIds.Count is < SamLocWire.MinimumPlayers or > SamLocWire.MaximumPlayers || playerIds.Distinct().Count() != playerIds.Count)
        {
            throw new ArgumentException("Two to five players are dealt in, each once.", nameof(playerIds));
        }

        var list = new JsonArray();
        foreach (var playerId in playerIds)
        {
            list.Add(TableWire.Uid(playerId));
        }

        return list;
    }

    private static JsonArray Cards(IReadOnlyList<int> codes)
    {
        ArgumentNullException.ThrowIfNull(codes);
        var cards = new JsonArray();
        var seen = 0UL;
        foreach (var code in codes)
        {
            if (code is < 0 or >= SamLocWire.DeckSize || (seen & (1UL << code)) != 0)
            {
                throw new ArgumentOutOfRangeException(nameof(codes), code, "A card is a code from 0 to 51, once.");
            }

            seen |= 1UL << code;
            cards.Add(Int(code));
        }

        return cards;
    }

    private static JsonArray Extension(JsonObject payload) => [Int(TableWire.ExtensionResponse), payload];

    // Integers always as long: the codec writes a long in its smallest MessagePack form and as a JSON number.
    private static JsonValue Int(long value) => JsonValue.Create(value);
}

/// <summary>What a 700 carries (SFS:772-779): ONE hand — the receiver's — and who was dealt in.</summary>
/// <param name="Hand"><c>cs</c>: ten codes, in the order to show them.</param>
/// <param name="DealtPlayerIds"><c>lpi</c>: every player dealt in, the receiver too.</param>
public sealed record SamLocDeal(IReadOnlyList<int> Hand, IReadOnlyList<long> DealtPlayerIds);

/// <summary><c>fP</c> of a 701: the seat whose play ended the round, and its result (SFS:813-822, 985-1008).</summary>
/// <param name="FinishingPlay"><c>dCs</c>: the play that ended the round.</param>
/// <param name="CardsLeft"><c>cs</c>: what the seat still holds — only the seat that blocked a declaration holds any.</param>
/// <param name="Balance"><c>m</c>: the number under the name from now on.</param>
/// <param name="Net"><c>mX</c>: the seat's net of the whole round, of either sign.</param>
/// <param name="Mark"><c>lt</c>: the words under the seat, 0 to 6.</param>
public sealed record SamLocFinisher(long PlayerId, IReadOnlyList<int> FinishingPlay, IReadOnlyList<int> CardsLeft, long Balance, long Net, int Mark);

/// <summary>A row of <c>ps</c> in a 701 for a played round: a seat that still held cards (SFS:985-1094).</summary>
/// <param name="Net"><c>mX</c>: the seat's net of the whole round, of either sign.</param>
/// <param name="CardsLeft"><c>cs</c>: turned face up beside the seat.</param>
/// <param name="Mark"><c>lt</c>: the words under the seat, 0 to 6.</param>
public sealed record SamLocSeatResult(long PlayerId, long Balance, long Net, IReadOnlyList<int> CardsLeft, int Mark);

/// <summary>A row of <c>ps</c> in a 701 for a win at the deal (SFS:823-830).</summary>
/// <param name="Hand"><c>cs</c>: all ten cards.</param>
/// <param name="InstantWinCode"><c>wcr</c>, on the winner's row only: 1 to 6 (SFS:1112).</param>
public sealed record SamLocInstantWinRow(long PlayerId, long Balance, long Net, IReadOnlyList<int> Hand, int? InstantWinCode);

/// <summary>What a resume snapshot adds to the table's, for ONE player (SFS:674-748, 858-983).</summary>
/// <param name="PlayerId">The player the snapshot is for: the only row that gets <c>cs</c>.</param>
/// <param name="Hand"><c>cs</c>: that player's cards now.</param>
/// <param name="OnTable"><c>ldc</c>: the play to beat; empty when the seat to act leads, and while the seats are asked.</param>
/// <param name="Declaring">The seats are asked "Báo Sâm?" (gS 3); otherwise they play (gS 4).</param>
/// <param name="MillisecondsLeft">What is left of the clock that runs on the SERVER: of the asking, or of the turn.</param>
/// <param name="Seats">One for every row of the table's snapshot.</param>
public sealed record SamLocResume(
    long PlayerId,
    IReadOnlyList<int> Hand,
    IReadOnlyList<int> OnTable,
    bool Declaring,
    long MillisecondsLeft,
    IReadOnlyList<SamLocSeatProgress> Seats);

/// <summary>What a seat that only watches a running round is told of it (<see cref="SamLocFrames.WatchSnapshot"/>): the play on the table, whether the seats are asked, what is left of the bar, every seat's status, count and answer — no hand.</summary>
public sealed record SamLocWatch(long WatcherId, IReadOnlyList<int> OnTable, bool Declaring, long MillisecondsLeft, IReadOnlyList<SamLocSeatProgress> Seats);

/// <summary>A seat during a round, as anybody may know it: <c>pS</c>, <c>rmC</c>, and its answer to "Báo Sâm?" — never cards.</summary>
/// <param name="Declined"><c>icbs</c>: it said "Không Sâm" (while the seats are asked).</param>
/// <param name="Declared"><c>ib</c>: it declared Sâm (while they play).</param>
public readonly record struct SamLocSeatProgress(long PlayerId, SamLocSeatStatus Status, int CardsLeft, bool Declined, bool Declared);
