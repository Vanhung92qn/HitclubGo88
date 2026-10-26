using System.Text.Json.Nodes;
using Platform.Protocol.Tables;

namespace Platform.Protocol.MauBinh;

/// <summary>
/// Mậu Binh's frames, each spelled exactly as the client reads it. Contract: docs/HOP-DONG-MAU-BINH.md. Client source:
/// BV = Client/assets/binh/_restored_scripts/r000/AloneBinhFullScreenGameView.ts, BM = …/AloneBinhMessageManager.ts.
/// Every name is written out — no naming policy: <c>lpi</c>, <c>iar</c>, <c>gr</c>, <c>psh</c>, <c>psl</c>, <c>rp</c>,
/// <c>tp</c>, <c>rr</c>, <c>mX</c> are case-exact.
/// </summary>
/// <remarks>
/// <para>HIDDEN CARDS. A deal (600) carries ONE hand — the receiver's — or none for a seat not dealt in; the
/// declaration's answer carries the Mậu Binh's code to the declarer alone (<see cref="Arranged"/> with a code is that
/// frame; the table gets the one without). Only the result (602) carries every seat's cards: the round is over. As for
/// Tiến Lên, this assembly cannot see the rules: whose hand a frame carries and which socket it goes to belong where the
/// frame is made and sent.</para>
/// <para>Cards go on the wire in wire order (HOP-DONG §5.1): <c>cs[0..4]</c> the client's "Chi 1", <c>cs[5..9]</c>
/// "Chi 2", <c>cs[10..12]</c> "Chi 3" (the three-card row).</para>
/// </remarks>
public static class MauBinhFrames
{
    private const int MinimumPlayers = 2;
    private const int MaximumPlayers = 4;
    private const int Rows = 3;

    /// <summary>
    /// 600, the deal, to ONE receiver (BM:133-135, BV:516-691): <c>cs</c> its thirteen cards in wire order — or none, for
    /// a seat not dealt in, which then watches — and <c>lpi</c> everybody dealt in. Never sent to a client still showing
    /// the last result or still playing: a 600 that finds it PLAYING makes it drop its socket (BM:134).
    /// </summary>
    public static JsonArray Deal(IReadOnlyList<int> hand, IReadOnlyList<long> dealtPlayerIds)
    {
        ArgumentNullException.ThrowIfNull(hand);
        ArgumentNullException.ThrowIfNull(dealtPlayerIds);
        if (hand.Count is not (0 or MauBinhWire.HandSize))
        {
            throw new ArgumentException($"A dealt hand is {MauBinhWire.HandSize} cards, or none for a seat not dealt in; not {hand.Count}.", nameof(hand));
        }

        if (dealtPlayerIds.Count is < MinimumPlayers or > MaximumPlayers || dealtPlayerIds.Distinct().Count() != dealtPlayerIds.Count)
        {
            throw new ArgumentException("Two to four players are dealt in, each once.", nameof(dealtPlayerIds));
        }

        var dealt = new JsonArray();
        foreach (var playerId in dealtPlayerIds)
        {
            dealt.Add(TableWire.Uid(playerId));
        }

        return Extension(new JsonObject { ["cmd"] = Int(MauBinhWire.Deal), ["cs"] = Cards(hand), ["lpi"] = dealt });
    }

    /// <summary>
    /// 603, who is done arranging (<paramref name="done"/>) or arranging again (BM:136; BV:1099-1202, 2300-2336). To the
    /// whole table without <paramref name="naturalCode"/>. With it — <c>r</c>, a Mậu Binh's code — only to the seat whose
    /// declaration was accepted: the client prints the Mậu Binh and hides "Xếp Lại" (a declaration is final, BV:2287).
    /// <c>r: 1</c> is never sent: it would show "Binh Lủng" and lock the seat out of "Xếp Lại" before the result
    /// (BV:1131) — a fouled hand is told by the 602 alone.
    /// </summary>
    public static JsonArray Arranged(long playerId, bool done, int? naturalCode = null)
    {
        var payload = new JsonObject { ["cmd"] = Int(MauBinhWire.Arranged), ["uid"] = TableWire.Uid(playerId), ["iar"] = JsonValue.Create(done) };
        if (naturalCode is { } code)
        {
            if (!done || !MauBinhWire.NaturalCodes.Contains(code))
            {
                throw new ArgumentOutOfRangeException(nameof(naturalCode), code, "r is a Mậu Binh's code, on a seat that is done.");
            }

            payload["r"] = Int(code);
        }

        return Extension(payload);
    }

    /// <summary><c>{cmd:1, c:600}</c>: the declaration refused — "Báo Binh không thành công!" and Xếp Xong back (BM:142-144).</summary>
    public static JsonArray DeclareRefused() =>
        Extension(new JsonObject { ["cmd"] = Int(TableWire.Error), ["c"] = Int(MauBinhWire.DeclareRefusedCode) });

    /// <summary>607, the table's countdown before a deal (BM:136 → PK:677-689): <c>T</c> in milliseconds.</summary>
    public static JsonArray Countdown(long milliseconds) =>
        Extension(new JsonObject
        {
            ["cmd"] = Int(MauBinhWire.Countdown),
            ["T"] = Int(milliseconds is > 0 and <= MauBinhWire.ArrangeMilliseconds
                ? milliseconds
                : throw new ArgumentOutOfRangeException(nameof(milliseconds), milliseconds, "A countdown is above 0 and at most a minute.")),
        });

    /// <summary>
    /// 602, the result (BV:834-1086), to the whole table once the settlement is committed: <c>hb</c>, <c>hsc</c>,
    /// <c>hsh</c>, <c>hsl</c> pick the steps the client plays; a row for every seat dealt in with its cards, its
    /// <c>gr</c> (for each row of cards, a cell for every other seat dealt in: the client sums a row's cells into "+N Chi"),
    /// <c>psh</c>, <c>psl</c>, <c>rp</c>, <c>tp</c>, <c>rr</c> only for a fouled hand or a Mậu Binh, <c>mX</c> and <c>m</c>.
    /// The frame refuses a row whose <c>tp</c> is not the sum of its parts, totals that do not sum to zero, a cell without
    /// its mirror, and a card given twice.
    /// </summary>
    public static JsonArray Finished(MauBinhResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(result.Seats);
        var seats = result.Seats;
        if (seats.Count is < MinimumPlayers or > MaximumPlayers)
        {
            throw new ArgumentException("Two to four seats are dealt in.", nameof(result));
        }

        var players = seats.Select(s => s.PlayerId).ToHashSet();
        if (players.Count != seats.Count)
        {
            throw new ArgumentException("Each seat has one row.", nameof(result));
        }

        var cells = new Dictionary<(long Of, int Row, long Against), int>();
        var rows = new JsonArray();
        var allCards = new List<int>();
        foreach (var seat in seats)
        {
            ArgumentNullException.ThrowIfNull(seat.Cards);
            ArgumentNullException.ThrowIfNull(seat.Rows);
            if (seat.Cards.Count != MauBinhWire.HandSize || seat.Rows.Count != Rows)
            {
                throw new ArgumentException($"A row of the result has {MauBinhWire.HandSize} cards and three rows of cells.", nameof(result));
            }

            if (seat.Code is { } code && code != MauBinhWire.FouledCode && !MauBinhWire.NaturalCodes.Contains(code))
            {
                throw new ArgumentOutOfRangeException(nameof(result), code, "rr is 1 (Binh Lủng) or a Mậu Binh's code.");
            }

            allCards.AddRange(seat.Cards);
            var gr = new JsonArray();
            var sum = 0L;
            for (var row = 0; row < Rows; row++)
            {
                var list = seat.Rows[row];
                ArgumentNullException.ThrowIfNull(list);
                var against = list.Select(c => c.OpponentId).ToHashSet();
                if (list.Count != seats.Count - 1 || against.Count != list.Count || against.Contains(seat.PlayerId) || !against.IsSubsetOf(players))
                {
                    throw new ArgumentException("A row of cells has one cell for every other seat dealt in.", nameof(result));
                }

                var cellsOfRow = new JsonArray();
                foreach (var cell in list)
                {
                    cells[(seat.PlayerId, row, cell.OpponentId)] = cell.Chi;
                    sum += cell.Chi;
                    cellsOfRow.Add(new JsonObject { ["sc"] = Int(cell.Chi), ["uid"] = TableWire.Uid(cell.OpponentId) });
                }

                gr.Add(cellsOfRow);
            }

            if (sum + seat.Scoop + seat.ScoopAll + seat.Showdown != seat.Total)
            {
                throw new ArgumentException($"tp of {seat.PlayerId} is not the sum of its cells, psh, psl and rp.", nameof(result));
            }

            var item = new JsonObject
            {
                ["uid"] = TableWire.Uid(seat.PlayerId),
                ["cs"] = Cards(seat.Cards),
                ["gr"] = gr,
                ["psh"] = Int(seat.Scoop),
                ["psl"] = Int(seat.ScoopAll),
                ["rp"] = Int(seat.Showdown),
                ["tp"] = Int(seat.Total),
            };
            if (seat.Code is { } rr)
            {
                item["rr"] = Int(rr);
            }

            item["mX"] = Int(seat.Net);
            item["m"] = Int(seat.Balance >= 0 ? seat.Balance : throw new ArgumentOutOfRangeException(nameof(result), seat.Balance, "m is a balance: never below 0."));
            rows.Add(item);
        }

        if (seats.Sum(s => (long)s.Total) != 0)
        {
            throw new ArgumentException("The tp of a round sum to zero.", nameof(result));
        }

        foreach (var ((of, row, against), chi) in cells)
        {
            if (cells[(against, row, of)] != -chi)
            {
                throw new ArgumentException("Every cell is the negative of its mirror.", nameof(result));
            }
        }

        _ = Cards(allCards);
        return Extension(new JsonObject
        {
            ["cmd"] = Int(MauBinhWire.Finish),
            ["hb"] = JsonValue.Create(result.AnyShowdown),
            ["hsc"] = JsonValue.Create(result.AnyCompared),
            ["hsh"] = JsonValue.Create(result.AnyScoop),
            ["hsl"] = JsonValue.Create(result.AnyScoopAll),
            ["ps"] = rows,
        });
    }

    private static JsonArray Cards(IReadOnlyList<int> codes)
    {
        ArgumentNullException.ThrowIfNull(codes);
        var cards = new JsonArray();
        var seen = 0UL;
        foreach (var code in codes)
        {
            if (code is < 0 or >= MauBinhWire.DeckSize || (seen & (1UL << code)) != 0)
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

/// <summary>What a 602 carries: the steps the client plays, and one row a seat dealt in.</summary>
/// <param name="AnyShowdown"><c>hb</c>: a Mậu Binh or a Binh Lủng — "So Binh".</param>
/// <param name="AnyCompared"><c>hsc</c>: at least two seats compared rows.</param>
/// <param name="AnyScoop"><c>hsh</c>: "So Sập Hầm".</param>
/// <param name="AnyScoopAll"><c>hsl</c>: "So Sập Làng".</param>
public sealed record MauBinhResult(bool AnyShowdown, bool AnyCompared, bool AnyScoop, bool AnyScoopAll, IReadOnlyList<MauBinhResultSeat> Seats);

/// <summary>One row of a 602.</summary>
/// <param name="Cards"><c>cs</c>: the seat's thirteen cards in wire order — shown to every seat now.</param>
/// <param name="Rows"><c>gr</c>: for "Chi 1", "Chi 2", "Chi 3", a cell for every other seat dealt in.</param>
/// <param name="Scoop"><c>psh</c>.</param>
/// <param name="ScoopAll"><c>psl</c>.</param>
/// <param name="Showdown"><c>rp</c>.</param>
/// <param name="Total"><c>tp</c>: the cells, psh, psl and rp summed.</param>
/// <param name="Code"><c>rr</c>: 1 for Binh Lủng, a Mậu Binh's code, or null for a seat that compared rows.</param>
/// <param name="Net"><c>mX</c>: what the seat's balance moved by, after the rake.</param>
/// <param name="Balance"><c>m</c>: the number under the seat's name from now on.</param>
public sealed record MauBinhResultSeat(long PlayerId, IReadOnlyList<int> Cards, IReadOnlyList<IReadOnlyList<MauBinhCell>> Rows,
    int Scoop, int ScoopAll, int Showdown, int Total, int? Code, long Net, long Balance);

/// <summary>A cell of <c>gr</c>: <c>sc</c> the chi one row won (positive) or lost against <c>uid</c>.</summary>
public readonly record struct MauBinhCell(long OpponentId, int Chi);
