using System.Globalization;
using Games.Aviator.Classic;
using Games.Slots;
using Games.Slots.MiniPoker;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Games.TrenDuoi;
using Games.Aviator;
using Platform.Infrastructure.Games.Aviator;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The generation-B mini games' boards (Pha 3 step 7, C7b; docs/cong/go88/THIET-KE-SOCKET-MINI.md §3.5): the jackpot history and the
/// ranking of Mini Poker, Kim Cương and Trên Dưới. Both are the same for every player, and name a player by its display name alone: the
/// login name never leaves here.
/// <list type="bullet">
/// <item>Jackpot history. T074/SlotLSHView.showData: <c>GET {jackpot_history_url}?game_id=N&amp;offset=&amp;limit=</c>, N the client's number
/// (199, 202, 206), no session (T606/GameHTTPManager.sendGetHttpRequest, <c>n = false</c>). The pops, the newest first; real ones only.</item>
/// <item>Ranking. T611/PopupXepHangGame.requestRanking: <c>POST {dua_top_tx}?type=turnover&amp;from=0&amp;size=20&amp;gid=vgmn_N</c>, the
/// session in <c>X-TOKEN</c>, the body <c>"{}"</c>. Each player's net winnings of the business day, the most first, above 0 only.</item>
/// <item>A game these do not serve is an empty list: the client shows "no data".</item>
/// </list>
/// Contracts: HOP-DONG-MINI-SLOT.md §7.2-7.3, HOP-DONG-TREN-DUOI.md §7.
/// </summary>
internal static partial class SimmsJsonRest
{
    /// <summary>The jackpot history's path; the client appends <c>?game_id=…</c> to it.</summary>
    public const string JackpotHistoryPath = "/api/history/jackpots";

    /// <summary>The ranking's path (the profile's <c>dua_top_tx</c>); the client appends <c>?type=turnover…</c> to it.</summary>
    public const string TopPath = "/api/history/top";

    /// <summary>The client's page is 6 (landscape) or 5 (portrait); anything else is held to what a page bears.</summary>
    private const int JackpotHistoryMostRows = 10;

    /// <summary>The ranking the client asks for: <c>size=20</c> (PXH:461), and it shows every row it is sent.</summary>
    private const int TopMostRows = 20;

    /// <summary>The games the jackpot history serves, by the number the client asks with (T642/MessageCardGameHandler.ts:98-102, GAME).</summary>
    private const int MiniPokerPops = 199;
    private const int KimCuongPops = 202;
    private const int TrenDuoiPops = 206;

    private static async Task<object> JackpotHistoryAsync(HttpContext http, CancellationToken ct)
    {
        var query = http.Request.Query;
        var take = int.TryParse(query["limit"].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var limit) ? Math.Clamp(limit, 1, JackpotHistoryMostRows) : 6;
        var skip = int.TryParse(query["offset"].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var offset) ? Math.Clamp(offset, 0, 1_000_000) : 0;
        var services = http.RequestServices;
        var game = int.TryParse(query["game_id"].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var asked) ? asked : 0;
        return game switch
        {
            MiniPokerPops => await SlotPopsAsync(services.GetRequiredService<SlotHistoryStore>(), MiniPokerMachine.Gid, game, skip, take, ct),
            // The generation-B Kim Cương is 202 to its client and runs as 2202 (docs/cong/go88/THIET-KE-SOCKET-MINI.md §3.1).
            KimCuongPops => await SlotPopsAsync(services.GetRequiredService<SlotHistoryStore>(), SlotMachines.KimCuongAnyTwoGid, game, skip, take, ct),
            // The generation-B Thần Tài is 204 to its client and runs as 2204 (SimmsJsonRest.BigSlotHistory.cs).
            ThanTaiPops => await BigSlotPopsAsync(services.GetRequiredService<SlotHistoryStore>(), SlotMachines.ThanTaiWildPopsGid, game, skip, take, ct),
            TrenDuoiPops => await TrenDuoiPopsAsync(services.GetRequiredService<TrenDuoiHistoryStore>(), skip, take, ct),
            _ => new JackpotHistoryReply(Ok, OkCode, "", [], 0),
        };
    }

    private static async Task<JackpotHistoryReply> SlotPopsAsync(SlotHistoryStore store, short gameId, int asked, int skip, int take, CancellationToken ct)
    {
        var machine = SlotMachines.Of(gameId) ?? throw new InvalidOperationException($"No machine runs the game {gameId}.");
        var (items, count) = await store.ReadPopLinesAsync(gameId, take, skip, ct);
        return new JackpotHistoryReply(Ok, OkCode, "", [.. items.Select(pop => new JackpotHistoryRow(
            pop.At.ToUnixTimeMilliseconds(),
            new JackpotHistoryContent(pop.DisplayName, pop.Stake, pop.JackpotWon, asked, pop.SpinId, machine.HistorySymbols(pop.Symbols))))], count);
    }

    private static async Task<JackpotHistoryReply> TrenDuoiPopsAsync(TrenDuoiHistoryStore store, int skip, int take, CancellationToken ct)
    {
        var (items, count) = await store.ReadJackpotPopsAsync(take, skip, ct);
        return new JackpotHistoryReply(Ok, OkCode, "", [.. items.Select(pop => new JackpotHistoryRow(
            pop.At.ToUnixTimeMilliseconds(),
            new JackpotHistoryContent(pop.DisplayName, pop.Stake, pop.JackpotWon, TrenDuoiPops, pop.SessionId, null)))], count);
    }

    /// <summary>
    /// The ranking of <c>gid</c> today. The day is the business day (CLAUDE.md rule 14): its bounds come from <see cref="BusinessCalendar"/>,
    /// never from the database's clock. <c>from</c> is not read: the client always sends 0 (PXH:461).
    /// </summary>
    private static async Task<object> TopAsync(HttpContext http, IIdentityService identity, CancellationToken ct)
    {
        var session = await identity.AuthenticateSessionAsync(SessionOf(http) ?? "", ct);
        if (session is null)
        {
            return Error(SessionEndedCode, IdentityMessages.SessionEnded);
        }

        var query = http.Request.Query;
        var take = int.TryParse(query["size"].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var size) ? Math.Clamp(size, 1, TopMostRows) : TopMostRows;
        var services = http.RequestServices;
        var calendar = services.GetRequiredService<BusinessCalendar>();
        var today = calendar.BusinessDayOf(services.GetRequiredService<TimeProvider>().GetUtcNow());
        var (from, until) = (calendar.StartOf(today), calendar.StartOf(today.AddDays(1)));
        return query["gid"].ToString() switch
        {
            MiniPokerHistory => Ranked(await services.GetRequiredService<SlotHistoryStore>().ReadDayWinnersAsync(MiniPokerMachine.Gid, from, until, take, ct)),
            KimCuongHistory => Ranked(await services.GetRequiredService<SlotHistoryStore>().ReadDayWinnersAsync(SlotMachines.KimCuongAnyTwoGid, from, until, take, ct)),
            TrenDuoiHistory => Ranked(await services.GetRequiredService<TrenDuoiHistoryStore>().ReadDayWinnersAsync(from, until, take, ct)),
            // Aviator Classic's popup has the date picker: the day it asks, in range, not today's alone (SimmsJsonRest.AviatorClassicHistory.cs).
            AviatorClassicHistory => await AviatorClassicWinnersAsync(
                services.GetRequiredKeyedService<AviatorHistoryStore>(ClassicRules.GameId), calendar, today, query["date"].ToString(), take, ct),
            _ => new TopReply(Ok, OkCode, "", []),
        };
    }

    private static TopReply Ranked(IReadOnlyList<SlotDayWinner> winners) =>
        new(Ok, OkCode, "", [.. winners.Select(winner => TopRowOf(winner.PlayerId, winner.DisplayName, winner.Net))]);

    private static TopReply Ranked(IReadOnlyList<TrenDuoiDayWinner> winners) =>
        new(Ok, OkCode, "", [.. winners.Select(winner => TopRowOf(winner.PlayerId, winner.DisplayName, winner.Net))]);

    private static TopRow TopRowOf(long playerId, string displayName, long net) =>
        new(playerId.ToString(CultureInfo.InvariantCulture), displayName, displayName, net);
}
