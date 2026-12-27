using System.Text.Json.Nodes;
using Games.DaoVang;
using Platform.Infrastructure.Games.DaoVang;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// Đào Vàng's bet history and ranking (docs/cong/go88/HOP-DONG-DAO-VANG.md §10): the game is 230 to its client and runs as 607.
/// <list type="bullet">
/// <item>History: its menu calls <c>SlotLSCView.showData(GAMEID.DAO_VANG)</c> = "vgmn_230" (PopupBackDaoVang.ts:93-94), which asks
/// <c>GET {bet_history_url}/?from=&amp;size=&amp;game_id=vgmn_230</c> — one row a session that ended, newest first. Its cell
/// (LSCDaoVangItem.ts:190-226) parses <c>game_your_bet</c>: <c>{sessionId, currOdd, aco}</c>; <c>currOdd</c> above 0 prints
/// "<c>&lt;factor&gt;x</c>" in green, and <c>currOdd</c> at 0 or a negative <c>game_winlost</c> prints "BOM" in red.</item>
/// <item>Ranking: <c>showPopupXepHangGame(GAME.DAO_VANG)</c> (PopupBackDaoVang.ts:76) puts the game in the group whose popup has the date
/// picker (PopupXepHangGame.ts:221-222, :361), so it asks <c>…&amp;gid=vgmn_230&amp;date=dd/MM/yyyy</c> — read as Aviator Classic's is.</item>
/// </list>
/// </summary>
internal static partial class SimmsJsonRest
{
    /// <summary>Đào Vàng: its menu shows the history of "vgmn_230" and its ranking popup asks for "vgmn_230".</summary>
    private const string DaoVangHistory = "vgmn_230";

    private static void AddDaoVangHistory(IServiceCollection services) =>
        services.AddSingleton(provider => new DaoVangHistoryStore(provider.GetRequiredService<Npgsql.NpgsqlDataSource>()));

    private static async Task<BetHistoryReply> DaoVangBetsAsync(DaoVangHistoryStore store, long playerId, int skip, int take, CancellationToken ct)
    {
        var (sessions, total) = await store.ReadPlayerSessionsAsync(playerId, take, skip, ct);
        return new BetHistoryReply(Ok, OkCode, "", [.. sessions.Select(session => new BetHistoryRow(
            new BetHistorySource(
                session.SessionId,
                session.StartedAt.ToUnixTimeMilliseconds(),
                session.Stake,
                session.Net,
                DaoVangYourBet(session),
                TicketOf(session.Net)),
            null))], total);
    }

    /// <summary>
    /// A session's <c>game_your_bet</c>, a JSON string (contract §10): <c>{sessionId, currOdd}</c>, the factor it ended at — a number with
    /// two decimals, as the cell prints it — and <c>aco</c> when the game took the money itself. A bomb ends at 0, which the cell reads as
    /// "BOM".
    /// </summary>
    internal static string DaoVangYourBet(DaoVangSessionLine session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var yourBet = new JsonObject
        {
            ["sessionId"] = session.SessionId,
            ["currOdd"] = session.Factor / (decimal)Paytable.FactorScale,
        };
        if (session.AutoTaken)
        {
            yourBet["aco"] = true;
        }

        return yourBet.ToJsonString();
    }

    private static readonly RankedGame DaoVangBoard = new(DaoVangGame.GameId, async (services, from, until, ct) =>
        [.. (await services.GetRequiredService<DaoVangHistoryStore>().ReadDayWinnersAsync(from, until, TopMostRows, ct))
            .Select(winner => new RankedRow(winner.PlayerId, winner.DisplayName, winner.Net))]);

    /// <summary>
    /// The ranking of the business day the picker asked for (contract §10): each player's net of 607's sessions that ended that day, above
    /// 0, ranked together with that day's racers, with the day ranked and the days on either side. The picker is Aviator's
    /// (<see cref="AviatorClassicRankingDayOf"/>): the same popup, the same seven days.
    /// </summary>
    private static async Task<DatedTopReply> DaoVangWinnersAsync(IServiceProvider services, DateOnly today, string asked, int take, CancellationToken ct)
    {
        var day = AviatorClassicRankingDayOf(asked, today);
        var rows = await WinsBoardAsync(services, DaoVangBoard, day.Day, day.Day, ct);
        return new DatedTopReply(
            Ok, OkCode, "", [.. rows.Take(take).Select(row => TopRowOf(row.PlayerId, row.DisplayName, row.Amount))],
            RankingDayText(day.Day), day.Next is { } next ? RankingDayText(next) : null, day.Prev is { } prev ? RankingDayText(prev) : null);
    }
}
