using System.Text.Json.Nodes;
using Platform.Protocol.Tables;

namespace Platform.Protocol.TienLen.StakeMultiples;

/// <summary>
/// Tiến Lên Miền Nam's own frames on the generation-B wire (Hitclub, Go88: their gid 11, canonical 3001; docs/cong/go88/
/// HOP-DONG-BAN-CHOI.md §9.3), each spelled exactly as the client reads it. TLMN = subgames/tlmnremake/scripts/T738/
/// TLMNRemakeController.ts of the Go88 client (Hitclub's is T739/TLMNRemakeController.ts, the same lines but its imports). A round
/// there is played until every place is taken, so two frames are its own:
/// the result (252), which names a place and a loss mark on every row, and the mark on every 251 of whether a free trick follows it (<c>nR</c>).
/// Every other frame of the round is <see cref="TienLenFrames"/>'. Every name is written out — no naming policy: <c>fP</c>,
/// <c>dCs</c>, <c>wI</c>, <c>lT</c>, <c>whR</c>, <c>nR</c> are case-exact.
/// </summary>
/// <remarks>
/// <para>HIDDEN CARDS. Only the 252 carries cards here, and the round is over: every hand is public then.</para>
/// <para>WHY EVERY ROW HAS <c>lT</c>. Without it the client works out a loss mark from the cards it is shown (TLMN:1055-1064 for
/// <c>fP</c>, 1179-1189 for a row): "thối" for a two or a bomb, "cóng" for a seat it counts thirteen cards for. It guesses wrong
/// twice — a last place at a table with a seat knocked out pays no thối ("D bét, C ba"), and after an instant win it counts
/// thirteen for every seat (it deals them again, TLMN:543) and marks each loser "cóng". With <c>lT</c> on the row it guesses
/// nothing (<c>void 0 != lT</c>): 1 "cóng", 2 "thối", and 0, a value its enum lacks, draws no mark at all.</para>
/// </remarks>
public static class StakeMultiplesFrames
{
    private const int MinimumPlayers = 2;
    private const int MaximumPlayers = 4;

    /// <summary>
    /// A 251 (<see cref="TienLenFrames.Played(long, IReadOnlyList{int}, long, long?, long?, TableWireKind)"/> or
    /// <see cref="TienLenFrames.Passed(long, long, TableWireKind)"/>) marked with whether the seat of its <c>tP</c> leads a free
    /// trick after it: <c>nR: true</c> at the top level when it does, <c>nR: false</c> on every other 251 of the round. Its client
    /// patch V1 (docs/cong/go88/THIET-KE-BAN-CHOI.md §8) opens the new trick on <c>nR: true</c> and works none out on a 251 that
    /// carries <c>nR</c> — on one without it the patched client still guesses as the unpatched one did (Go88's release candidate
    /// 6c6370ff7, Hitclub's 7c84fc633: TLMN:627, 661-680, 689, 706, "without nR the old guess below stays"): it counts passes against
    /// the seats it thinks still hold cards, and a seat knocked out for never playing still holds thirteen (unpatched TLMN:981-1002);
    /// and when a seat goes out it opens a new trick the rules do not have (unpatched TLMN:639-650: the last play of a seat that went
    /// out can still be beaten, and chopped). So every 251 of the round is marked (lead 15/12, after e2e E4b).
    /// </summary>
    public static JsonArray MarkTrick(JsonArray move, bool freeTrick)
    {
        ArgumentNullException.ThrowIfNull(move);
        if (move is not [JsonValue kind, JsonObject payload] || kind.GetValue<long>() != TableWire.ExtensionResponse
            || payload["cmd"] is not JsonValue cmd || cmd.GetValue<long>() != TienLenWire.Move || payload.ContainsKey("nR"))
        {
            throw new ArgumentException("A 251 is marked once, and only a 251.", nameof(move));
        }

        payload["nR"] = JsonValue.Create(freeTrick);
        return move;
    }

    /// <summary>
    /// 252 for a round that was played (TLMN:1043-1199): <c>fP</c> is the play that ENDED it, by the seat that went out with it,
    /// with that seat's place (<c>wI</c>) and result; <c>ps</c> has one row for every OTHER seat dealt in — never one for the seat
    /// of <c>fP</c>, whose money and place the client would show twice. Every row has <c>cs</c> (TLMN:1101 reads its length): <c>[]</c>
    /// for a seat that went out before, with <c>dCs: []</c> beside it (read when <c>cs</c> is empty; empty, the client plays no old
    /// play again); the cards still held otherwise. Every row has <c>wI</c> (its place: the client shows "Bét" for the number of
    /// seats, TLMN:887) and <c>lT</c>, <c>fP</c> too. Sent only once the settlement is committed: <c>m</c> and <c>mX</c> are what it
    /// wrote, <c>mX</c> a seat's net of the whole round, chops included.
    /// </summary>
    public static JsonArray Finished(StakeMultiplesEnder ender, IReadOnlyList<StakeMultiplesSeatResult> others)
    {
        ArgumentNullException.ThrowIfNull(ender);
        ArgumentNullException.ThrowIfNull(ender.LastPlay);
        ArgumentNullException.ThrowIfNull(others);
        if (ender.LastPlay.Count is 0 or > TienLenWire.HandSize || others.Count is < MinimumPlayers - 1 or > MaximumPlayers - 1)
        {
            throw new ArgumentException("A played round ends on a play, with one to three other seats.", nameof(others));
        }

        var seats = others.Count + 1;
        var places = new HashSet<int> { Place(ender.Place, seats) };
        var last = new JsonObject
        {
            ["uid"] = TableWire.Uid(ender.PlayerId),
            ["dCs"] = Cards(ender.LastPlay),
            ["m"] = Int(ender.Balance),
            ["mX"] = Int(ender.Net),
            ["wI"] = Int(ender.Place),
            ["lT"] = Int((long)LossMark.None),
        };

        var rows = new JsonArray();
        var seen = new HashSet<long> { ender.PlayerId };
        foreach (var other in others)
        {
            ArgumentNullException.ThrowIfNull(other.CardsLeft);
            if (!seen.Add(other.PlayerId) || !places.Add(Place(other.Place, seats)) || other.CardsLeft.Count > TienLenWire.HandSize || !Enum.IsDefined(other.Loss)
                || (other.CardsLeft.Count == 0 && other.Loss != LossMark.None)
                || (other.Loss == LossMark.NeverPlayed && other.CardsLeft.Count != TienLenWire.HandSize))
            {
                throw new ArgumentException(
                    "Each other seat has one row and its own place; a seat that went out holds nothing and has no mark, and one knocked out holds thirteen.",
                    nameof(others));
            }

            var row = new JsonObject
            {
                ["uid"] = TableWire.Uid(other.PlayerId),
                ["m"] = Int(other.Balance),
                ["mX"] = Int(other.Net),
                ["cs"] = Cards(other.CardsLeft),
                ["wI"] = Int(other.Place),
                ["lT"] = Int((long)other.Loss),
            };
            if (other.CardsLeft.Count == 0)
            {
                row["dCs"] = new JsonArray();
            }

            rows.Add(row);
        }

        return Extension(new JsonObject { ["cmd"] = Int(TienLenWire.Finish), ["fP"] = last, ["ps"] = rows });
    }

    /// <summary>
    /// 252 for an instant win: <see cref="TienLenFrames.InstantWin"/> — no <c>fP</c>, a row for every seat dealt in with its thirteen
    /// cards, <c>whR</c> on the winner's — and <c>lT</c> on every row: a loser pays thối for what it holds (2) or nothing more (0);
    /// the winner's is 0. Never 1: nobody was knocked out.
    /// </summary>
    public static JsonArray InstantWin(IReadOnlyList<TienLenInstantWinRow> rows, IReadOnlyList<LossMark> losses)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(losses);
        if (losses.Count != rows.Count)
        {
            throw new ArgumentException("Every row has its loss mark.", nameof(losses));
        }

        var frame = TienLenFrames.InstantWin(rows);
        var list = (JsonArray)((JsonObject)frame[1]!)["ps"]!;
        for (var i = 0; i < rows.Count; i++)
        {
            var loss = losses[i];
            if (loss is not (LossMark.None or LossMark.Held) || (rows[i].InstantWinCode is not null && loss != LossMark.None))
            {
                throw new ArgumentException("After an instant win a loser pays thối or nothing more, and the winner pays nothing.", nameof(losses));
            }

            ((JsonObject)list[i]!)["lT"] = Int((long)loss);
        }

        return frame;
    }

    private static int Place(int place, int seats) =>
        place >= 1 && place <= seats ? place : throw new ArgumentOutOfRangeException(nameof(place), place, $"A place is 1 to {seats}.");

    private static JsonArray Cards(IReadOnlyList<int> codes)
    {
        var cards = new JsonArray();
        var seen = 0UL;
        foreach (var code in codes)
        {
            if (code is < 0 or >= TienLenWire.DeckSize || (seen & (1UL << code)) != 0)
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

/// <summary><c>lT</c> of a 252 row (TLMN:29-32, <c>ETLMNRemakeLoseType</c>): the mark the client draws beside a seat that lost.</summary>
public enum LossMark
{
    /// <summary>0, not the client's: it draws no mark, and guesses none (<see cref="StakeMultiplesFrames"/>).</summary>
    None = 0,

    /// <summary>1, "cóng": the seat was knocked out for never playing a card.</summary>
    NeverPlayed = 1,

    /// <summary>2, "thối": the settlement charged the seat for twos or bombs it still held.</summary>
    Held = 2,
}

/// <summary><c>fP</c> of a Miền Nam 252: the seat whose play ended the round (TLMN:1048-1080).</summary>
/// <param name="LastPlay"><c>dCs</c>: the play that ended the round — that seat's last.</param>
/// <param name="Place"><c>wI</c>: the place it took with it.</param>
/// <param name="Balance"><c>m</c>: the number under the name from now on.</param>
/// <param name="Net"><c>mX</c>: the seat's net of the whole round, of either sign.</param>
public sealed record StakeMultiplesEnder(long PlayerId, IReadOnlyList<int> LastPlay, int Place, long Balance, long Net);

/// <summary>A row of <c>ps</c> in a Miền Nam 252: a seat other than the one that ended the round (TLMN:1088-1191).</summary>
/// <param name="Place"><c>wI</c>: its place; a seat knocked out is below every place.</param>
/// <param name="CardsLeft"><c>cs</c>: what it still holds, turned face up beside it; empty for a seat that went out.</param>
/// <param name="Loss"><c>lT</c>: the mark beside it.</param>
public sealed record StakeMultiplesSeatResult(long PlayerId, int Place, IReadOnlyList<int> CardsLeft, LossMark Loss, long Balance, long Net);
