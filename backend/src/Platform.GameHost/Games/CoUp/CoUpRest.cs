using System.Globalization;
using System.Text.Json.Nodes;
using Games.CoUp;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.CoUp;

namespace Platform.GameHost.Games.CoUp;

/// <summary>
/// Cờ Úp's REST calls under the cc30 prefix (docs/HOP-DONG-CO-UP.md §9): the history list and a round's detail — which the replay reads
/// too. The client calls nothing else of the game's (no statistics, top winners, last results, players list or jackpot). A detail is
/// the public round: what turned over (<c>=Tên</c>) and what was taken, never the arrangement — a piece that never moved is never named.
/// </summary>
internal static class CoUpRest
{
    public const string GameId = "ktc_7993";
    public const string HistoryPath = Cc30Rest.Prefix + "history/getUserHistoryChess";
    public const string DetailPath = Cc30Rest.Prefix + "history/getUserHistoryChessDetails";

    /// <summary>The popup has five rows (PH:94-125): a sixth would break it.</summary>
    public const int PageSize = 5;

    public static WebApplication MapCoUpRest(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var rest = new Rest(app.Services.GetRequiredService<Cc30RestServices>(), app.Services.GetRequiredService<CoUpStore>());
        app.MapGet(HistoryPath, (HttpContext http) => HistoryAsync(http, rest));
        app.MapGet(DetailPath, (HttpContext http) => DetailAsync(http, rest));
        return app;
    }

    private static Task HistoryAsync(HttpContext http, Rest rest) => Cc30Rest.AuthenticatedAsync(http, rest.Common, async (session, cancellationToken) =>
    {
        var page = Cc30Rest.Parameter(http.Request, "curPage", 1, 1, 10_000);
        var (lines, total) = await rest.Common.Database.BoundedAsync(ct => rest.Store.ReadHistoryAsync(session.PlayerId, page, PageSize, ct), cancellationToken);
        var list = new JsonArray();
        foreach (var line in lines)
        {
            list.Add(new JsonObject
            {
                ["gameNum"] = "#" + line.Gn.ToString(CultureInfo.InvariantCulture),
                ["time"] = line.EndedAt.ToUnixTimeMilliseconds(),
                ["sessionId"] = line.RoundId.ToString(CultureInfo.InvariantCulture),
                ["betAmt"] = line.Stake,
                ["tableType"] = TableType(line.Minutes),
                ["winLoss"] = line.Net,
                ["boardStatus"] = line.Winner is null ? "d" : line.Winner == line.Side ? "w" : "l",
            });
        }

        return new JsonObject
        {
            ["data"] = new JsonObject { ["curPage"] = page, ["totalPage"] = (total + PageSize - 1) / PageSize, ["resultList"] = list },
        };
    });

    private static Task DetailAsync(HttpContext http, Rest rest) => Cc30Rest.AuthenticatedAsync(http, rest.Common, async (session, cancellationToken) =>
    {
        if (!long.TryParse(http.Request.Query["pId"].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var roundId)
            || await rest.Common.Database.BoundedAsync(ct => rest.Store.ReadPlayedAsync(session.PlayerId, roundId, ct), cancellationToken) is not { } played)
        {
            return new JsonObject { ["data"] = new JsonObject() };
        }

        return new JsonObject { ["data"] = Detail(played) };
    });

    /// <summary>The detail the popup and the replay read (DI:213-387; RG:186-310).</summary>
    public static JsonObject Detail(CoUpPlayed played)
    {
        ArgumentNullException.ThrowIfNull(played);
        var round = played.Round;
        var result = round.Result!;
        var side = round.SideOf(played.PlayerId)!.Value;
        var shown = CoUpView.Result(null, round, played.PlayerId);
        var gains = result.Net(side) > 0;
        var sign = gains ? 1 : -1;
        return new JsonObject
        {
            ["color"] = (int)side,
            ["boardStatus"] = result.Winner is null ? "d" : result.Winner == side ? "w" : "l",
            ["reason"] = CoUpView.Reason(result.Reason),
            ["enemyName"] = played.OpponentName,
            ["enemyAvatar"] = Cc30Rest.AvatarOf(played.OpponentId),
            ["displayName"] = played.PlayerName,
            ["betAmt"] = result.TableMoney,
            ["chessEatAtm"] = sign * result.CaptureMoney,
            ["theCoAtm"] = sign * result.CheckMoney,
            ["taxAtm"] = gains ? result.Rake : 0,
            ["sumAtm"] = shown["sam"]!.GetValue<long>(),
            ["winLoss"] = result.Net(side),
            ["eatChessDetailAmt"] = shown["ed"]!.GetValue<string>(),
            ["eatChessDetail"] = shown["edn"]!.GetValue<string>(),
            ["theCoChieu"] = shown["tn"]!.GetValue<string>(),
            ["tni"] = shown["tni"]!.GetValue<string>(),
            ["history"] = Moves(round),
            ["duration"] = (long)(result.EndedAt - round.StartedAt).TotalMilliseconds,
            ["gameNum"] = "#" + round.Gn.ToString(CultureInfo.InvariantCulture),
            ["tableType"] = TableType(played.Minutes),
        };
    }

    /// <summary>
    /// <c>history</c> (RG:222-266): turns joined by <c>;</c>, each <c>&lt;Red's move&gt;,&lt;Black's move&gt;</c>; a move is exactly five
    /// fields — its notation, the match's milliseconds, the mover's bank left, the status it gave (1 check, 2 mate, 3 stalemate, or
    /// nothing) and the code of what it took (or nothing).
    /// </summary>
    public static string Moves(CoUpRoundRow round)
    {
        ArgumentNullException.ThrowIfNull(round);
        var moves = round.Moves.Select(m =>
        {
            var side = m.Ply % 2 == 1 ? Side.Red : Side.Black;
            var notation = Notation.Of(new PlayedMove(m.Ply, side, m.From, m.To, m.Kind, m.Flipped, m.Captured, m.CapturedHidden, m.Status, null));
            var status = m.Status == MoveStatus.None ? string.Empty : ((int)m.Status).ToString(CultureInfo.InvariantCulture);
            var taken = m.Captured is { } kind ? ((int)kind).ToString(CultureInfo.InvariantCulture) : string.Empty;
            return string.Create(CultureInfo.InvariantCulture, $"{notation}:{(long)(m.PlayedAt - round.StartedAt).TotalMilliseconds}:{m.BankAfterMs}:{status}:{taken}");
        }).ToList();
        return string.Join(';', moves.Chunk(2).Select(turn => string.Join(',', turn)));
    }

    /// <summary>The table's clock as the history prints it; the replay starts the clocks at 5 minutes when it holds a "5" (RG:692).</summary>
    public static string TableType(short minutes) => minutes == 10 ? "60s - 10'" : "30s - 5'";

    private sealed record Rest(Cc30RestServices Common, CoUpStore Store);
}
