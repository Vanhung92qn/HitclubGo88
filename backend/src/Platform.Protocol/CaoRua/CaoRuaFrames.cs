using System.Text.Json.Nodes;
using Platform.Protocol.Tables;

namespace Platform.Protocol.CaoRua;

/// <summary>
/// Cào Rùa's frames, each spelled exactly as the generation-B client reads it (docs/cong/go88/HOP-DONG-CAO-RUA.md §5-§9). Client
/// source: BCC = Client …/subgames/bacay/scripts/T002/BaCayController.ts of Go88 (Hitclub's T001, same lines). Every name is written
/// out — no naming policy: <c>cs</c>, <c>lpi</c>, <c>T</c>, <c>tp</c>, <c>mX</c>, <c>acps</c>, <c>rr</c>, <c>pS</c>, <c>fi</c> are
/// case-exact.
/// </summary>
/// <remarks>
/// <para>HIDDEN CARDS (contract §11). The deal's <c>cs</c> and the resume snapshot's <c>cs</c> carry ONE seat's cards and go where
/// only that seat's frame carries them; whose they are and which socket gets the frame are decided where the frame is made and sent.
/// A 1504 to the table carries the cards a seat turned itself, and only those nobody had seen. The result (1502) shows every card: the
/// round is over.</para>
/// <para>NEVER SENT: <c>hb</c>, <c>hsc</c>, <c>hsh</c>, <c>hsl</c> in 1502 (read and dropped, BCC:746-749); 603-606 (contract §10); an
/// extra draw in the <c>fi</c> of a result snapshot — a page that joins after the round may not find the seat that drew
/// (<c>getPlayer</c> unchecked, BCC:507-509).</para>
/// </remarks>
public static class CaoRuaFrames
{
    // The client is JavaScript: a number on the wire is 2^53 - 1 at the most (CLAUDE.md §3.2, 13).
    private const long MostOnTheWire = 9_007_199_254_740_991;

    /// <summary>
    /// 202 as every seat of the table reads it (BCC:263-323) — not a resume: no <c>re</c>, no card but a result's. <c>gS</c> is 1 at a
    /// waiting table (<c>rmT</c> what is left of the countdown, which the page restarts, BCC:316), 4 while the seats reveal their cards
    /// (<c>rmT</c> 0: a VIEWING page never reads it), 5 while a result shows: then <c>fi</c> is the 1502 everybody read with its extra
    /// draws left out, and <c>rmT</c> what is left of the phase. Every row has <c>pi</c> — dealt into the round on, or into the one
    /// shown — and <c>pS</c>: 0 not dealt in, 2 while the seats reveal their cards, 3 while the result shows.
    /// </summary>
    public static JsonArray Snapshot(TableSnapshot table)
    {
        ArgumentNullException.ThrowIfNull(table);
        GenerationB(table);
        JsonObject? extras = null;
        if (table.Result is { } shown)
        {
            if (table.Phase != TablePhase.Waiting || table.ResultLeftMilliseconds < 0
                || shown.Count != 2 || shown[1] is not JsonObject result
                || result["cmd"] is not JsonValue command || !command.TryGetValue<long>(out var cmd) || cmd != CaoRuaWire.Finish
                || result["ps"] is not JsonArray { Count: >= CaoRuaWire.MinimumPlayers })
            {
                throw new ArgumentException("A result phase is told as a waiting table with the 1502 it showed and the time left of it.", nameof(table));
            }

            var replay = (JsonObject)result.DeepClone();
            replay["acps"] = new JsonArray();
            extras = new JsonObject { ["rmT"] = Int(table.ResultLeftMilliseconds), ["fi"] = replay };
        }

        var state = extras is not null ? CaoRuaWire.TableShowing
            : table.Phase == TablePhase.Playing ? CaoRuaWire.TableRevealing
            : CaoRuaWire.TableWaiting;
        var frame = TableFrames.Snapshot(table, state, extras);
        var rows = (JsonArray)((JsonObject)frame[1]!)["ps"]!;
        for (var i = 0; i < table.Players.Count; i++)
        {
            var dealt = table.Players[i].Dealt;
            var row = (JsonObject)rows[i]!;
            row["pi"] = dealt;
            row["pS"] = Int(!dealt ? CaoRuaWire.SeatNotDealt : extras is not null ? CaoRuaWire.SeatShowing : CaoRuaWire.SeatRevealing);
        }

        return frame;
    }

    /// <summary>
    /// 1500, the deal, to ONE page (BCC:216-222 → <c>startGame</c> :418-448): <c>cs</c> the receiver's three cards in deal order — none
    /// for a page not dealt in, which then draws no hand of its own (:426) —, <c>lpi</c> everybody dealt in, in deal order, and
    /// <c>T</c> how long the seats reveal their cards (<see cref="CaoRuaWire.RevealMilliseconds"/>).
    /// </summary>
    public static JsonArray Deal(IReadOnlyList<int> hand, IReadOnlyList<long> dealtPlayerIds)
    {
        ArgumentNullException.ThrowIfNull(hand);
        Dealt(dealtPlayerIds);
        if (hand.Count is not (0 or CaoRuaWire.HandSize))
        {
            throw new ArgumentException("A deal is three cards to a seat dealt in, none to any other page.", nameof(hand));
        }

        return Extension(new JsonObject
        {
            ["cmd"] = Int(CaoRuaWire.Deal),
            ["cs"] = Cards(hand),
            ["lpi"] = Uids(dealtPlayerIds),
            ["T"] = Int(CaoRuaWire.RevealMilliseconds),
        });
    }

    /// <summary>
    /// 1504 to the whole table: the cards <paramref name="playerId"/> turned that nobody had seen, in the order it sent them. The page
    /// turns one back for each code in <c>cs</c> (BCC:695-735), so a code it was already told would turn a back that is not that card
    /// and leave the seat's last card hidden until the result (contract §7.3): never more than the new ones.
    /// </summary>
    public static JsonArray Revealed(long playerId, IReadOnlyList<int> newCards)
    {
        ArgumentNullException.ThrowIfNull(newCards);
        if (newCards.Count is < 1 or > CaoRuaWire.HandSize)
        {
            throw new ArgumentException("A seat reveals one to three cards nobody had seen.", nameof(newCards));
        }

        return Extension(new JsonObject
        {
            ["cmd"] = Int(CaoRuaWire.Revealed),
            ["uid"] = TableWire.Uid(playerId),
            ["cs"] = Cards(newCards),
        });
    }

    /// <summary>
    /// 1502, the result, to the whole table once the settlement is committed (BCC:736-822): a row for every seat dealt in, in deal
    /// order — <c>uid</c>, <c>cs</c> its three cards, <c>tp</c> its score (0-9, 999 for Ba Tây), <c>mX</c> its net and <c>m</c> its
    /// balance —, and <c>acps</c>, ALWAYS an array (the page reads its <c>length</c> unchecked, :751, :796): one entry for each round of
    /// extra draws, each a list of <c>{uid, cs}</c> of the seats still tied, in deal order, <c>cs</c> ONE code — not an array
    /// (<c>setServerCode(n.cs)</c>, :504-537).
    /// </summary>
    public static JsonArray Finished(CaoRuaResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(result.Rows);
        ArgumentNullException.ThrowIfNull(result.ExtraRounds);
        var seats = result.Rows;
        var order = new Dictionary<long, int>();
        foreach (var row in seats)
        {
            ArgumentNullException.ThrowIfNull(row);
            if (!order.TryAdd(row.PlayerId, order.Count))
            {
                throw new ArgumentException("Each seat dealt in has one row.", nameof(result));
            }
        }

        if (seats.Count is < CaoRuaWire.MinimumPlayers or > CaoRuaWire.MaximumPlayers)
        {
            throw new ArgumentException("Two to nine seats are dealt in.", nameof(result));
        }

        var shown = new List<int>();
        var rows = new JsonArray();
        foreach (var row in seats)
        {
            ArgumentNullException.ThrowIfNull(row.Cards);
            if (row.Cards.Count != CaoRuaWire.HandSize)
            {
                throw new ArgumentException("Every row of the result shows its three cards.", nameof(result));
            }

            if (row.Points is not (>= 0 and <= CaoRuaWire.MostPoints or CaoRuaWire.ThreeFacesPoints))
            {
                throw new ArgumentOutOfRangeException(nameof(result), row.Points, "tp is 0 to 9, or 999 for Ba Tây.");
            }

            if (row.Net is < -MostOnTheWire or > MostOnTheWire || row.Balance is < 0 or > MostOnTheWire)
            {
                throw new ArgumentOutOfRangeException(nameof(result), "Every number within 2^53 − 1, no balance below 0.");
            }

            shown.AddRange(row.Cards);
            rows.Add(new JsonObject
            {
                ["uid"] = TableWire.Uid(row.PlayerId),
                ["cs"] = Cards(row.Cards),
                ["tp"] = Int(row.Points),
                ["mX"] = Int(row.Net),
                ["m"] = Int(row.Balance),
            });
        }

        var rounds = new JsonArray();
        var best = seats.Max(row => row.Points);
        var tied = seats.Where(row => row.Points == best).Select(row => row.PlayerId).ToList();
        if ((tied.Count > 1) != (result.ExtraRounds.Count > 0))
        {
            throw new ArgumentException("Seats tied at the best score draw again, and only they.", nameof(result));
        }

        foreach (var round in result.ExtraRounds)
        {
            ArgumentNullException.ThrowIfNull(round);
            var drew = round.Select(draw => draw.PlayerId).ToList();
            if (drew.Count < 2 || !drew.All(tied.Contains) || drew.Distinct().Count() != drew.Count
                || !drew.Select(playerId => order[playerId]).SequenceEqual(drew.Select(playerId => order[playerId]).Order())
                || (rounds.Count == 0 && drew.Count != tied.Count))
            {
                throw new ArgumentException(
                    "A round of extra draws is two seats or more, in deal order: every seat tied at the best score, then those still tied.",
                    nameof(result));
            }

            var draws = new JsonArray();
            foreach (var draw in round)
            {
                shown.Add(draw.Card);
                draws.Add(new JsonObject { ["uid"] = TableWire.Uid(draw.PlayerId), ["cs"] = Int(Card(draw.Card)) });
            }

            rounds.Add(draws);
            tied = drew;
        }

        _ = Cards(shown);
        return Extension(new JsonObject { ["cmd"] = Int(CaoRuaWire.Finish), ["ps"] = rows, ["acps"] = rounds });
    }

    /// <summary>
    /// 202 with <c>re: true</c>, for ONE dealt seat back while the seats reveal their cards (BCC:290-306, :366-389): the table's snapshot
    /// as <see cref="Snapshot"/> draws it at <c>gS 4</c>, <c>rmT</c> what is left of the reveal (stored, never read), and on the
    /// receiver's row alone <c>cs</c> — its three cards in deal order: the page loops over exactly three (:381) — and <c>rr</c>, how many
    /// seats were dealt in: the stacks of chips the page draws again (CCR:45-51; without it the page draws one for every row).
    /// </summary>
    public static JsonArray ResumeSnapshot(TableSnapshot table, CaoRuaResume resume)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(resume);
        ArgumentNullException.ThrowIfNull(resume.Hand);
        if (table.Phase != TablePhase.Playing || table.Result is not null)
        {
            throw new ArgumentException("A seat resumes a round whose seats turn their cards.", nameof(table));
        }

        if (resume.Hand.Count != CaoRuaWire.HandSize)
        {
            throw new ArgumentException("A seat comes back to its three cards.", nameof(resume));
        }

        if (resume.MillisecondsLeft is < 0 or > CaoRuaWire.RevealMilliseconds)
        {
            throw new ArgumentOutOfRangeException(nameof(resume), resume.MillisecondsLeft, "rmT is what is left of the reveal: 0 to 15,000.");
        }

        var dealt = table.Players.Count(player => player.Dealt);
        if (dealt < CaoRuaWire.MinimumPlayers || !table.Players.Any(player => player.PlayerId == resume.PlayerId && player.Dealt))
        {
            throw new ArgumentException("Two seats or more are dealt in, the player the snapshot is for among them.", nameof(resume));
        }

        var frame = Snapshot(table);
        var payload = (JsonObject)frame[1]!;
        var rows = (JsonArray)payload["ps"]!;
        for (var i = 0; i < table.Players.Count; i++)
        {
            if (table.Players[i].PlayerId == resume.PlayerId)
            {
                // The one place a hand goes: the row of the player the snapshot is for.
                var row = (JsonObject)rows[i]!;
                row["cs"] = Cards(resume.Hand);
                row["rr"] = Int(dealt);
            }
        }

        payload["rmT"] = Int(resume.MillisecondsLeft);
        payload["re"] = TableFrames.ResumeMark(table);
        return frame;
    }

    // Generation B alone: the client of the Sunwin wire has no Cào Rùa (contract §1).
    private static void GenerationB(TableSnapshot table)
    {
        if (table.Wire != TableWireKind.GenerationB)
        {
            throw new ArgumentException("Cào Rùa is played on the generation-B wire alone.", nameof(table));
        }
    }

    private static JsonArray Uids(IReadOnlyList<long> playerIds)
    {
        var uids = new JsonArray();
        foreach (var playerId in playerIds)
        {
            uids.Add(TableWire.Uid(playerId));
        }

        return uids;
    }

    private static void Dealt(IReadOnlyList<long> playerIds)
    {
        ArgumentNullException.ThrowIfNull(playerIds);
        if (playerIds.Count is < CaoRuaWire.MinimumPlayers or > CaoRuaWire.MaximumPlayers || playerIds.Distinct().Count() != playerIds.Count)
        {
            throw new ArgumentException("Two to nine players are dealt in, each once.", nameof(playerIds));
        }
    }

    private static int Card(int code) =>
        code is >= 0 and < CaoRuaWire.DeckSize ? code : throw new ArgumentOutOfRangeException(nameof(code), code, "A card is a code from 0 to 51.");

    private static JsonArray Cards(IReadOnlyList<int> codes)
    {
        var cards = new JsonArray();
        var seen = 0UL;
        foreach (var code in codes)
        {
            if ((seen & (1UL << Card(code))) != 0)
            {
                throw new ArgumentOutOfRangeException(nameof(codes), code, "A card is given once.");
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

/// <summary>What a 1502 carries: one row a seat dealt in, and the rounds of extra draws.</summary>
/// <param name="Rows"><c>ps</c>: every seat dealt in, in deal order.</param>
/// <param name="ExtraRounds"><c>acps</c>: for each round of extra draws, the seats still tied, in deal order, and the card each drew; empty without a tie.</param>
public sealed record CaoRuaResult(IReadOnlyList<CaoRuaResultRow> Rows, IReadOnlyList<IReadOnlyList<CaoRuaDraw>> ExtraRounds);

/// <summary>One row of a 1502.</summary>
/// <param name="Cards"><c>cs</c>: the seat's three cards, shown to every seat now.</param>
/// <param name="Points"><c>tp</c>: its score, 0 to 9, or 999 for Ba Tây — stored by the page and never read; it scores the cards itself (BCC:792-793).</param>
/// <param name="Net"><c>mX</c>: what the seat's balance moved by, after the rake, the bonus of J♥ Q♥ K♥ in it.</param>
/// <param name="Balance"><c>m</c>: the number under the seat's name from now on.</param>
public sealed record CaoRuaResultRow(long PlayerId, IReadOnlyList<int> Cards, int Points, long Net, long Balance);

/// <summary>An entry of a round of <c>acps</c>: <c>uid</c> and <c>cs</c>, the ONE card it drew.</summary>
public readonly record struct CaoRuaDraw(long PlayerId, int Card);

/// <summary>What a resume 202 adds for the seat that comes back.</summary>
/// <param name="PlayerId">The player the snapshot is for: the only row that gets <c>cs</c> and <c>rr</c>.</param>
/// <param name="Hand"><c>cs</c>: its three cards, in deal order.</param>
/// <param name="MillisecondsLeft"><c>rmT</c>: what is left of the reveal on the server's clock.</param>
public sealed record CaoRuaResume(long PlayerId, IReadOnlyList<int> Hand, long MillisecondsLeft);
