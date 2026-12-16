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

    /// <summary>
    /// The refused declaration as <paramref name="wire"/> spells it: Sunwin's <see cref="DeclareRefused()"/>, byte for byte; on the
    /// generation-B wire the same with <c>mgs</c> (<see cref="MauBinhWire.DeclareRefusedWords"/>) — that page has no branch for
    /// <c>c: 600</c> and, without words, shows nothing (docs/cong/go88/HOP-DONG-MAU-BINH.md §7.2).
    /// </summary>
    public static JsonArray DeclareRefused(TableWireKind wire) => wire switch
    {
        TableWireKind.Sunwin => DeclareRefused(),
        TableWireKind.GenerationB => Extension(new JsonObject
        {
            ["cmd"] = Int(TableWire.Error),
            ["c"] = Int(MauBinhWire.DeclareRefusedCode),
            ["mgs"] = MauBinhWire.DeclareRefusedWords,
        }),
        _ => throw new ArgumentOutOfRangeException(nameof(wire), wire, "No table frames are drawn for this wire."),
    };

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

    /// <summary>
    /// 202 as every seat of the table reads it (BM:64-104) — not a resume: no <c>re</c>, and no card but a result's.
    /// <c>gS</c> is 1 at a waiting table (<c>rmT</c> what is left of the countdown), 4 while a round is arranged, 5 while
    /// its result shows: then <c>fi</c> is the 602 everybody read and <c>rmT</c> what is left of the phase, and the page
    /// replays the result from there (BM:102). Every row has <c>pi</c> — dealt into the round on, or into the one shown
    /// (an undealt row joins the next round's queue, BM:83) — and <c>pS</c>: 0 not dealt in, 3 when the result shows, 2
    /// while the round is on (the table does not say who is done; a seat reads as arranging until its next 603).
    /// </summary>
    public static JsonArray TableSnapshot(TableSnapshot table)
    {
        ArgumentNullException.ThrowIfNull(table);
        JsonObject? extras = null;
        if (table.Result is { } shown)
        {
            if (table.Phase != TablePhase.Waiting || table.ResultLeftMilliseconds < 0
                || shown.Count != 2 || shown[1] is not JsonObject result
                || result["cmd"] is not JsonValue command || !command.TryGetValue<long>(out var cmd) || cmd != MauBinhWire.Finish
                || result["ps"] is not JsonArray { Count: >= MinimumPlayers })
            {
                throw new ArgumentException("A result phase is told as a waiting table with the 602 it showed and the time left of it.", nameof(table));
            }

            extras = new JsonObject { ["rmT"] = Int(table.ResultLeftMilliseconds), ["fi"] = result.DeepClone() };
        }

        var state = extras is not null ? MauBinhWire.TableShowing
            : table.Phase == TablePhase.Playing ? MauBinhWire.TableArranging
            : MauBinhWire.TableWaiting;
        var frame = TableFrames.Snapshot(table, state, extras);
        var rows = (JsonArray)((JsonObject)frame[1]!)["ps"]!;
        for (var i = 0; i < table.Players.Count; i++)
        {
            var dealt = table.Players[i].Dealt;
            var row = (JsonObject)rows[i]!;
            row["pi"] = JsonValue.Create(dealt);
            row["pS"] = Int(!dealt ? 0 : extras is not null ? 3 : 2);
        }

        return frame;
    }

    /// <summary>
    /// 202 for a seat that only WATCHES the round being arranged (the owner, 2026-11-02; docs/HOP-DONG-MAU-BINH.md §6): the
    /// table's snapshot (<c>gS: 4</c>, every row <c>pi</c>), each dealt row's <c>pS</c> — 3 for a seat whose "Xếp xong" the
    /// table was told (603), 2 for one still arranging — and <c>rmT</c>, what is left of the client's 60 s (BM:67, 102: the
    /// page's clock runs). No <c>re</c>, no card: every dealt seat is 13 backs until the result turns them (client patch #20
    /// lifts a "Giấu Mặt" table's masks for such a page, BM:85, so that the result shows their faces).
    /// </summary>
    public static JsonArray WatchSnapshot(TableSnapshot table, IReadOnlyList<MauBinhSeatState> seats, long millisecondsLeft)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(seats);
        if (table.Phase != TablePhase.Playing || table.Result is not null)
        {
            throw new ArgumentException("A seat watches a round that is arranged.", nameof(table));
        }

        if (millisecondsLeft is < 0 or > MauBinhWire.ArrangeMilliseconds)
        {
            throw new ArgumentOutOfRangeException(nameof(millisecondsLeft), millisecondsLeft, "rmT is what is left of the 60 s: 0 to 60,000.");
        }

        var state = seats.ToDictionary(s => s.PlayerId);
        if (state.Count != seats.Count || state.Count != table.Players.Count || seats.Count(s => s.Dealt) < MinimumPlayers
            || table.Players.Any(player => !state.TryGetValue(player.PlayerId, out var seat) || seat.Dealt != player.Dealt))
        {
            throw new ArgumentException("Every seat of the table has its state, once, as the table deals it; two seats or more are dealt in.", nameof(seats));
        }

        var frame = TableSnapshot(table);
        var payload = (JsonObject)frame[1]!;
        payload["rmT"] = Int(millisecondsLeft);
        var rows = (JsonArray)payload["ps"]!;
        for (var i = 0; i < table.Players.Count; i++)
        {
            var seat = state[table.Players[i].PlayerId];
            ((JsonObject)rows[i]!)["pS"] = Int(seat.Dealt ? seat.Done ? 3 : 2 : 0);
        }

        return frame;
    }

    /// <summary>
    /// 202 for ONE dealt seat that comes back while the round is arranged (BM:64-104; HOP-DONG §2): the table's snapshot
    /// with the Binh fields — <c>gS: 4</c> (the client reads 4 and 5 as "a round is on", never Tiến Lên's 3), <c>rmT</c>
    /// what is left of the client's 60 s, <c>re: true</c>, on every row <c>pi</c> (dealt in) and <c>pS</c> (2 arranging, 3
    /// done), and on the receiver's row alone <c>cs</c> — its rows as last laid out, wire order — and <c>rr</c> when its
    /// declaration was accepted. Built on <see cref="TableFrames.Snapshot"/> until the table frame's own hook for the
    /// BaseBettingGame family takes the table-level fields (docs/THIET-KE-MAU-BINH.md §4.2).
    /// </summary>
    public static JsonArray ResumeSnapshot(TableSnapshot table, MauBinhResume resume)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(resume);
        ArgumentNullException.ThrowIfNull(resume.Rows);
        if (resume.Rows.Count != MauBinhWire.HandSize)
        {
            throw new ArgumentException($"A seat comes back to its {MauBinhWire.HandSize} cards.", nameof(resume));
        }

        if (resume.NaturalCode is { } declared && !MauBinhWire.NaturalCodes.Contains(declared))
        {
            throw new ArgumentOutOfRangeException(nameof(resume), declared, "rr of a resume is the Mậu Binh the seat declared.");
        }

        if (resume.MillisecondsLeft is < 0 or > MauBinhWire.ArrangeMilliseconds)
        {
            throw new ArgumentOutOfRangeException(nameof(resume), resume.MillisecondsLeft, "rmT is what is left of the 60 s: 0 to 60,000.");
        }

        var state = resume.Seats.ToDictionary(s => s.PlayerId);
        if (state.Count != resume.Seats.Count || state.Count != table.Players.Count || resume.Seats.Count(s => s.Dealt) < MinimumPlayers)
        {
            throw new ArgumentException("Every seat of the table has its state, once; two seats or more are dealt in.", nameof(resume));
        }

        var frame = TableFrames.Snapshot(table);
        var payload = (JsonObject)frame[1]!;
        var rows = (JsonArray)payload["ps"]!;
        var own = 0;
        for (var i = 0; i < table.Players.Count; i++)
        {
            var playerId = table.Players[i].PlayerId;
            if (!state.TryGetValue(playerId, out var seat))
            {
                throw new ArgumentException("Every seat of the table has its state.", nameof(resume));
            }

            var row = (JsonObject)rows[i]!;
            row["pi"] = JsonValue.Create(seat.Dealt);
            row["pS"] = Int(seat.Dealt ? seat.Done ? 3 : 2 : 0);
            if (playerId == resume.PlayerId)
            {
                if (!seat.Dealt)
                {
                    throw new ArgumentException("A seat comes back to a round it was dealt into.", nameof(resume));
                }

                // The one place a hand can go: the row of the player the snapshot is for.
                row["cs"] = Cards(resume.Rows);
                if (resume.NaturalCode is { } rr)
                {
                    row["rr"] = Int(rr);
                }

                own++;
            }
        }

        if (own != 1)
        {
            throw new ArgumentException("The player a snapshot is for sits at the table.", nameof(resume));
        }

        payload["gS"] = Int(MauBinhWire.TableArranging);
        payload["rmT"] = Int(resume.MillisecondsLeft);
        payload["re"] = JsonValue.Create(true);
        return frame;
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

/// <summary>What a resume 202 adds for the seat that comes back (BM:69-98; BV:368-403).</summary>
/// <param name="PlayerId">Whom the snapshot is for.</param>
/// <param name="Rows"><c>cs</c> of its row: its rows as last laid out, wire order.</param>
/// <param name="NaturalCode"><c>rr</c> of its row: the Mậu Binh it declared and the server accepted, or null.</param>
/// <param name="MillisecondsLeft"><c>rmT</c>: what is left of the client's 60 s.</param>
/// <param name="Seats">Every seated player: dealt in or not, done or still arranging.</param>
public sealed record MauBinhResume(long PlayerId, IReadOnlyList<int> Rows, int? NaturalCode, long MillisecondsLeft, IReadOnlyList<MauBinhSeatState> Seats);

/// <summary>A row's <c>pi</c> (dealt in) and <c>pS</c> (3 done, 2 arranging, 0 not dealt) in a resume 202.</summary>
public readonly record struct MauBinhSeatState(long PlayerId, bool Dealt, bool Done);
