using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Games.CoUp;
using Platform.GameHost.Games.Cc30;
using Platform.Infrastructure.Games.CoUp;
using Platform.Protocol.CoUp;

namespace Platform.GameHost.Games.CoUp;

/// <summary>
/// What a table read looks like on the wire (docs/HOP-DONG-CO-UP.md §5–§6), pure: the table's frame — the same for both players — and
/// each player's own. Only the public board goes out: a face-down piece is code 8 until it moves; a face-down piece that was taken is
/// named to the side that took it and shown as code 8 to the side that lost it until the round is over (owner 2026-11-07, Q2;
/// docs/THIET-KE-CO-UP.md §9). The arrangement is not in a read at all.
/// </summary>
internal static class CoUpView
{
    /// <summary>The round the table shows: the newest one while it is opening, played or showing its result.</summary>
    public static CoUpRoundRow? Shown(CoUpTableRead read) =>
        read.Round is { Status: not CoUpRoundStatus.Voided } round
        && read.Table.Phase is CoUpPhase.Preparing or CoUpPhase.Playing or CoUpPhase.Result or CoUpPhase.Finished
            ? round
            : null;

    public static string GameNumber(CoUpTableRead read) => Shown(read) is { } round ? CoUpFrames.GameNumber(round.Gn) : string.Empty;

    /// <summary>The phase with its start and end; a round being played ends at the latest when both banks could have run out.</summary>
    public static string Phase(CoUpTableRead read)
    {
        var table = read.Table;
        var starts = table.PhaseAt.ToUnixTimeMilliseconds();
        var ends = table.PhaseUntil?.ToUnixTimeMilliseconds()
                   ?? (Shown(read) is { } round ? round.TurnAt.ToUnixTimeMilliseconds() + (2 * round.Clock.BankMs) + 60_000 : starts + 86_400_000);
        return CoUpFrames.Phase((int)table.Phase, starts, ends);
    }

    /// <summary>The players in the order the table shows them: Red first while a round is shown, otherwise the seats (host first).</summary>
    public static IReadOnlyList<long> Order(CoUpTableRead read) => Shown(read) is { } round
        ? [round.RedPlayer, round.BlackPlayer]
        : [.. read.Seats.OrderByDescending(s => s.Host).ThenBy(s => s.Id).Select(s => s.PlayerId)];

    public static CoUpLine Line(CoUpTableRead read, long player)
    {
        var known = read.Players.TryGetValue(player, out var row);
        var host = read.Seats.Any(s => s.PlayerId == player && s.Host);
        return new CoUpLine(Id(player), known ? row!.Name : Id(player), Cc30Rest.AvatarOf(player), known ? row!.Main + row.Held : 0, host);
    }

    /// <summary>The table's frame (<c>data[tableId].data</c>; also what <c>client-join-table-result</c> and <c>multi-state-pushed</c> carry).</summary>
    public static JsonObject Table(CoUpTableRead read)
    {
        var table = read.Table;
        var order = Order(read);
        var json = new JsonObject
        {
            ["version"] = table.Seq,
            ["tableId"] = CoUpWire.TableId(table.Id),
            ["tId"] = CoUpWire.TableId(table.Id),
            ["gn"] = GameNumber(read),
            ["cs"] = Phase(read),
            ["bam"] = table.Stake,
            ["ma"] = table.Entry,
            ["mto"] = table.Clock.BankMs,
            ["tto"] = table.Clock.TurnMs,
            ["cps"] = read.Seats.Count,
            ["ps"] = string.Join(',', order.Select(p => Line(read, p).Text())),
        };
        if (order.Count > 0)
        {
            json["a1"] = Cc30Rest.AvatarOf(order[0]);
        }

        if (order.Count > 1)
        {
            json["a2"] = Cc30Rest.AvatarOf(order[1]);
        }

        if (table.Code is { } code)
        {
            json["tc"] = code;
        }

        if (Shown(read) is { } round)
        {
            json["cmd"] = new JsonObject { ["data"] = BoardSetup(read, round), ["dt"] = 2000 };
            AddClock(json, read, round);
        }

        return json;
    }

    /// <summary>The whole board (<c>cmd 1</c>, GW:480-518): who moves first, the pieces of each side, the last move, the most one may lose.</summary>
    public static JsonObject BoardSetup(CoUpTableRead read, CoUpRoundRow round)
    {
        var board = round.Board();
        var last = round.Moves.Count > 0 ? round.Moves[^1] : null;
        var json = new JsonObject
        {
            ["cmd"] = 1,
            ["bv"] = round.Ply + 1,
            ["pns"] = $"{Id(round.RedPlayer)},{Id(round.BlackPlayer)}",
            ["bi"] = Pieces(board),
            ["bs"] = last is null ? 0 : (int)last.Status,
            ["st"] = round.StartedAt.ToUnixTimeMilliseconds(),
            ["ctt"] = round.StartedAt.ToUnixTimeMilliseconds(),
            ["ml"] = string.Create(CultureInfo.InvariantCulture, $"{read.Table.Stake}:{4 * read.Table.Stake}:{5 * read.Table.Stake}:{read.Table.Entry}"),
            ["rp"] = AutoRematch(read),
        };
        if (last is not null)
        {
            json["ido"] = last.From;
            json["idn"] = last.To;
        }

        return json;
    }

    /// <summary><c>bi</c>: Red's pieces, then Black's, each <c>code:square</c> (8 for a face-down piece), joined by <c>;</c> and <c>|</c>.</summary>
    public static string Pieces(Board board)
    {
        var red = new List<string>();
        var black = new List<string>();
        foreach (var (square, piece) in board.Pieces())
        {
            (piece.Side == Side.Red ? red : black).Add(string.Create(CultureInfo.InvariantCulture, $"{piece.Code}:{square}"));
        }

        return string.Join(';', red) + "|" + string.Join(';', black);
    }

    /// <summary>
    /// The player's own state (<c>data["7993"].data</c>, GW:1675-1741): its line, what it may do, its auto-ready setting, the waiting
    /// countdown, and — when given — one event in <c>cmd.data</c>.
    /// </summary>
    public static JsonObject Player(CoUpTableRead read, long viewer, bool autoReady, JsonObject? events)
    {
        var table = read.Table;
        var seat = read.Seats.FirstOrDefault(s => s.PlayerId == viewer);
        var json = new JsonObject
        {
            ["gn"] = GameNumber(read),
            ["cs"] = Phase(read),
            ["pi"] = Line(read, viewer).Text(),
            ["a1"] = Cc30Rest.AvatarOf(viewer),
            ["ac"] = Allowed(read, viewer),
            ["wac"] = table.Phase == CoUpPhase.Waiting && seat is { Ready: false } ? new JsonArray(CoUpWire.MayReady) : new JsonArray(),
            ["sard"] = autoReady,
        };
        if (table.Phase == CoUpPhase.Waiting && table.PhaseUntil is { } until)
        {
            json["rt"] = "0:" + until.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
        }

        if (table.Code is { } code && seat is { Host: true })
        {
            json["tc"] = code;
        }

        if (Shown(read) is { } round)
        {
            AddClock(json, read, round);
        }

        if (events is not null)
        {
            json["cmd"] = new JsonObject { ["data"] = events };
        }

        return json;
    }

    /// <summary>What the player may send (<c>ac</c>): leave when no round of its is opening or played; offer a draw; resign.</summary>
    public static JsonArray Allowed(CoUpTableRead read, long viewer)
    {
        var allowed = new JsonArray();
        var round = Shown(read);
        var playing = read.Table.Phase is CoUpPhase.Preparing or CoUpPhase.Playing && round?.SideOf(viewer) is not null;
        if (!playing)
        {
            allowed.Add(CoUpWire.MayLeave);
            return allowed;
        }

        if (round is { Status: CoUpRoundStatus.Playing } && read.Table.Phase == CoUpPhase.Playing && round.SideOf(viewer) is { } side)
        {
            allowed.Add(CoUpWire.MayResign);
            if (round.OfferBy is null && !round.Offered(side) && round.Lost(side) >= Round.DrawOfferAfterLosses)
            {
                allowed.Add(CoUpWire.MayOfferDraw);
            }
        }

        return allowed;
    }

    /// <summary>A move as the client draws it (<c>cmd 2</c>, GW:532-564) — the move just played, or the one it played again.</summary>
    public static JsonObject Moved(CoUpTableRead read, CoUpRoundRow round, CoUpMoveRow move, long viewer)
    {
        var mover = round.SideOf(move.PlayerId)!.Value;
        var json = new JsonObject
        {
            ["cmd"] = 2,
            ["bv"] = move.Ply + 1,
            ["np"] = move.Ply % 2 == 0 ? 1 : 2,
            ["ido"] = move.From,
            ["idn"] = string.Create(CultureInfo.InvariantCulture, $"{(int)move.Kind}:{(int)mover}:{move.To}"),
            ["bs"] = (int)move.Status,
            ["cc"] = string.Empty,
            ["ikc"] = move.Captured is null ? 0 : 1,
            ["drs"] = CoUpWire.MoveValid,
            ["ctt"] = round.StartedAt.ToUnixTimeMilliseconds(),
        };
        if (round.Result is { Reason: EndReason.NoCaptureDraw } && move.Ply == round.Ply)
        {
            json["tie"] = 1;
        }

        AddCaptures(json, round, viewer);
        return json;
    }

    /// <summary>A refused move (<c>cmd 2</c> with <c>drs</c>, BV:265-286): the client takes its piece back from the square it moved it to.</summary>
    public static JsonObject Refused(CoUpRoundRow? round, Move move, string code)
    {
        var board = round?.Board() ?? Board.Opening();
        var piece = board[move.From];
        return new JsonObject
        {
            ["cmd"] = 2,
            ["bv"] = (round?.Ply ?? 0) + 1,
            ["np"] = round is null ? 1 : round.Ply % 2 == 0 ? 1 : 2,
            ["ido"] = move.From,
            ["idn"] = string.Create(CultureInfo.InvariantCulture, $"{piece?.Code ?? 0}:{(int)(piece?.Side ?? Side.Red)}:{move.To}"),
            ["bs"] = 0,
            ["drs"] = code,
        };
    }

    /// <summary>A draw offered to the viewer (<c>cmd 14</c>).</summary>
    public static JsonObject Offered(CoUpTableRead read, long offerer) =>
        new() { ["cmd"] = 14, ["pn"] = Id(offerer), ["nn"] = Line(read, offerer).Name };

    /// <summary>The answer to the viewer's offer (<c>cmd 16</c>): who answered and whether yes.</summary>
    public static JsonObject Answered(CoUpTableRead read, long viewer, long answerer, bool accepted) =>
        new() { ["cmd"] = 16, ["pn"] = Id(viewer), ["nn"] = Line(read, answerer).Name, ["iah"] = accepted, ["cou"] = 1, ["adx"] = false };

    /// <summary>
    /// The result as the viewer's result screen reads it (GW:634-691; PR:309-410): its side in <c>wp</c>, magnitudes (the client adds the
    /// signs), the capture money of each side and the check detail. Everything taken is named now — the round is over.
    /// </summary>
    public static JsonObject Result(CoUpTableRead? read, CoUpRoundRow round, long viewer)
    {
        var result = round.Result!;
        var side = round.SideOf(viewer) ?? Side.Red;
        var other = side.Other();
        long winner, loser;
        if (result.Winner is { } won)
        {
            (winner, loser) = (round.PlayerOf(won), round.PlayerOf(won.Other()));
        }
        else
        {
            var gainer = result.Gainer ?? Side.Red;
            (winner, loser) = (round.PlayerOf(gainer), round.PlayerOf(gainer.Other()));
        }

        var gains = result.Net(side) > 0;
        var total = gains ? result.Amount - result.Rake : result.Amount;
        var forfeit = result.Reason is EndReason.Resign or EndReason.Timeout or EndReason.Abandon;
        var json = new JsonObject
        {
            ["rs"] = result.Winner is null ? 3 : 1,
            ["wp"] = $"{Id(winner)};{Id(loser)}:{(int)side}",
            ["ld"] = Reason(result.Reason),
            ["bam"] = result.TableMoney,
            ["cam"] = result.CaptureMoney,
            ["tam"] = result.CheckMoney,
            ["fam"] = total,
            ["tax"] = gains ? result.Rake : 0,
            ["sam"] = forfeit ? total : 0,
            ["ed"] = string.Create(CultureInfo.InvariantCulture, $"{CaptureNet(result, side)}:{CaptureNet(result, other)}:{(result.Protected ? 1 : 0)}"),
            ["edn"] = Taken(round, side, viewer, named: true) + "|" + Taken(round, other, viewer, named: true),
            ["tn"] = result.CheckDetail ?? string.Empty,
            ["tni"] = result.CheckDetail ?? string.Empty,
            ["apr"] = round.BankOf(side),
            ["opr"] = round.BankOf(other),
            ["et"] = (long)(result.EndedAt - round.StartedAt).TotalMilliseconds,
            ["rp"] = read is null ? string.Empty : AutoRematch(read),
        };
        AddCaptures(json, round, viewer);
        return json;
    }

    /// <summary>
    /// <c>ce</c>: what each side took — Red's then Black's, <c>code:count</c>; a face-down piece is named to the side that took it and
    /// shown as 8 to the side that lost it while the round is played (Q2). <c>end</c>: the trays are drawn again from these.
    /// </summary>
    public static void AddCaptures(JsonObject json, CoUpRoundRow round, long viewer)
    {
        var over = round.Status is CoUpRoundStatus.Ended or CoUpRoundStatus.Settled or CoUpRoundStatus.Voided;
        json["ce"] = Taken(round, Side.Red, viewer, over) + "#" + Taken(round, Side.Black, viewer, over);
        json["end"] = 1;
    }

    private static string Taken(CoUpRoundRow round, Side by, long viewer, bool named)
    {
        var viewerSide = round.SideOf(viewer);
        var codes = new SortedDictionary<int, int>();
        foreach (var move in round.Moves.Where(m => m.Captured is not null && round.SideOf(m.PlayerId) == by))
        {
            var code = move.CapturedHidden && !named && viewerSide != by ? Pieces_.HiddenCode : (int)move.Captured!.Value;
            codes[code] = codes.GetValueOrDefault(code) + 1;
        }

        var text = new StringBuilder();
        foreach (var (code, count) in codes)
        {
            text.Append(text.Length == 0 ? string.Empty : ";").Append(code.ToString(CultureInfo.InvariantCulture)).Append(':').Append(count.ToString(CultureInfo.InvariantCulture));
        }

        return text.ToString();
    }

    /// <summary>The clock of the turn (<c>ap</c>) and the other side's bank (<c>op</c>), GW:759-789.</summary>
    private static void AddClock(JsonObject json, CoUpTableRead read, CoUpRoundRow round)
    {
        if (round.Status != CoUpRoundStatus.Playing)
        {
            return;
        }

        var side = round.ToMove;
        var start = round.TurnAt.ToUnixTimeMilliseconds();
        json["ap"] = string.Create(
            CultureInfo.InvariantCulture,
            $"{Id(round.PlayerOf(side))}:{start}:{start + round.Clock.TurnMs}:{start + round.BankOf(side)}:{round.Clock.SpeedRate}");
        json["op"] = string.Create(CultureInfo.InvariantCulture, $"{Id(round.PlayerOf(side.Other()))}:{round.BankOf(side.Other())}");
    }

    /// <summary>The <c>apc</c> of <c>sync-time</c>: the side to move and what its bank shows now (GW:451-473).</summary>
    public static string ActiveClock(CoUpRoundRow round, DateTimeOffset now)
    {
        var side = round.ToMove;
        var elapsed = Math.Max(0, (long)(now - round.TurnAt).TotalMilliseconds);
        var left = CoUpClock.BankAfter(round.BankOf(side), elapsed, round.Clock);
        return string.Create(CultureInfo.InvariantCulture, $"{Id(round.PlayerOf(side))}:{left}");
    }

    private static string AutoRematch(CoUpTableRead read) => string.Join(',', read.Seats.Where(s => s.AutoRematch).Select(s => Id(s.PlayerId)));

    private static long CaptureNet(CoUpResult result, Side side) => side == Side.Red ? result.RedCaptureNet : -result.RedCaptureNet;

    public static string Reason(EndReason reason) => reason switch
    {
        EndReason.Checkmate => CoUpWire.Checkmate,
        EndReason.Stalemate => CoUpWire.Stalemate,
        EndReason.Resign => CoUpWire.Resigned,
        EndReason.Timeout => CoUpWire.TimedOut,
        EndReason.Abandon => CoUpWire.Abandoned,
        EndReason.AgreedDraw => CoUpWire.AgreedDraw,
        _ => CoUpWire.NoCaptureDraw,
    };

    public static string Id(long player) => player.ToString(CultureInfo.InvariantCulture);

    // Games.CoUp.Pieces, named apart from this class's Pieces method.
    private static class Pieces_
    {
        public const int HiddenCode = global::Games.CoUp.Pieces.HiddenCode;
    }
}
