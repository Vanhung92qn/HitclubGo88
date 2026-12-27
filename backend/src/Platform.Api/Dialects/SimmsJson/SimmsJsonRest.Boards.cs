using System.Globalization;
using Games.Slots;
using Games.Slots.MiniPoker;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.Infrastructure.Games.Plinko;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Games.TrenDuoi;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The generation-B mini games' boards (Pha 3 step 7, C7b; docs/cong/go88/THIET-KE-SOCKET-MINI.md §3.5): the jackpot history and the
/// ranking of Mini Poker, Kim Cương and Trên Dưới, and of the card games. Both are the same for every player, and name a player by its display name alone: the
/// login name never leaves here.
/// <list type="bullet">
/// <item>Jackpot history. T074/SlotLSHView.showData: <c>GET {jackpot_history_url}?game_id=N&amp;offset=&amp;limit=</c>, N the client's number
/// (199, 202, 206), no session (T606/GameHTTPManager.sendGetHttpRequest, <c>n = false</c>). The pops, the newest first: the real ones and, among them by time, the game's virtual ones (the owner, 2026-12-26) —
/// the slots' while their board is on (SlotVirtualBoards), Trên Dưới's while its top shows (TrenDuoiVirtualPops).</item>
/// <item>Ranking. T611/PopupXepHangGame.requestRanking: <c>POST {dua_top_tx}?type=turnover&amp;from=0&amp;size=20&amp;gid=vgmn_N</c>, the
/// session in <c>X-TOKEN</c>, the body <c>"{}"</c>. Each player's net winnings of the business day, the most first, above 0 only, among the
/// game's virtual top (<see cref="DayTopGames"/>, SimmsJsonRest.RankingGames.cs).</item>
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

    /// <summary>The client's page is 6 (landscape) or 5 (portrait), Trên Dưới's 13 (portrait); anything else is held to what a page bears.</summary>
    private const int JackpotHistoryMostRows = 13;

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
            // Tây Du Ký is 218 to its client and runs as 606 (SimmsJsonRest.BigSlotHistory.cs).
            TayDuKyPops => await BigSlotPopsAsync(services.GetRequiredService<SlotHistoryStore>(), SlotMachines.TayDuKyGid, game, skip, take, ct),

            // Mèo Tài Lộc is 224 to its client and runs as 605 (SimmsJsonRest.MeoTaiLocHistory.cs).
            MeoTaiLocPops => await MeoTaiLocPopsAsync(services.GetRequiredService<SlotHistoryStore>(), game, skip, take, ct),
            // Plinko is 270 to its client and runs as 608 (SimmsJsonRest.PlinkoHistory.cs).
            PlinkoPops => await PlinkoPopsAsync(services.GetRequiredService<PlinkoHistoryStore>(), game, skip, take, ct),
            TrenDuoiPops => await TrenDuoiPopsAsync(services, skip, take, ct),
            _ => new JackpotHistoryReply(Ok, OkCode, "", [], 0),
        };
    }

    private static async Task<JackpotHistoryReply> SlotPopsAsync(SlotHistoryStore store, short gameId, int asked, int skip, int take, CancellationToken ct)
    {
        var machine = SlotMachines.Of(gameId) ?? throw new InvalidOperationException($"No machine runs the game {gameId}.");
        var (items, count) = await store.ReadShownPopLinesAsync(gameId, take, skip, ct);
        return new JackpotHistoryReply(Ok, OkCode, "", [.. items.Select(pop => new JackpotHistoryRow(
            pop.At.ToUnixTimeMilliseconds(),
            new JackpotHistoryContent(pop.DisplayName, pop.Stake, pop.JackpotWon, asked, pop.SpinId, machine.HistorySymbols(pop.Symbols))))], count);
    }

    private static async Task<JackpotHistoryReply> TrenDuoiPopsAsync(IServiceProvider services, int skip, int take, CancellationToken ct)
    {
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        var invented = (await TrenDuoiVirtualPopsAsync(services, ct)).Where(pop => pop.At <= now)
            .Select(pop => new TrenDuoiPopLine(pop.SessionId, pop.Stake, pop.Name, pop.Paid, pop.At)).ToList();
        var (real, realCount) = await services.GetRequiredService<TrenDuoiHistoryStore>().ReadJackpotPopsAsync(skip + take, 0, ct);
        var (items, count) = (real.Concat(invented).OrderByDescending(pop => pop.At).ThenByDescending(pop => pop.SessionId).Skip(skip).Take(take), realCount + invented.Count);
        return new JackpotHistoryReply(Ok, OkCode, "", [.. items.Select(pop => new JackpotHistoryRow(
            pop.At.ToUnixTimeMilliseconds(),
            new JackpotHistoryContent(pop.DisplayName, pop.Stake, pop.JackpotWon, TrenDuoiPops, pop.SessionId, null)))], count);
    }

    /// <summary>Trên Dưới's virtual pops through today, the ones to come with them: while its top shows, on the names its top races.</summary>
    private static async Task<IReadOnlyList<VirtualWin>> TrenDuoiVirtualPopsAsync(IServiceProvider services, CancellationToken ct) =>
        await services.GetRequiredService<TrenDuoiVirtualPops>().PopsAsync(
            await services.GetRequiredService<RankingRacers>().CrowdAsync(TrenDuoiOptions.GameId, ct), ct);

    private static async Task<IReadOnlyList<VirtualWin>> TrenDuoiDayPopsAsync(IServiceProvider services, DateOnly day, CancellationToken ct)
    {
        var calendar = services.GetRequiredService<BusinessCalendar>();
        var (from, until) = (calendar.StartOf(day), calendar.StartOf(day.AddDays(1)));
        return [.. (await TrenDuoiVirtualPopsAsync(services, ct)).Where(pop => pop.At >= from && pop.At < until)];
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
        var today = services.GetRequiredService<BusinessCalendar>().BusinessDayOf(services.GetRequiredService<TimeProvider>().GetUtcNow());
        var gid = query["gid"].ToString();
        if (gid == AviatorClassicHistory)
        {
            // Aviator Classic's popup has the date picker: the day it asks, in range, not today's alone (SimmsJsonRest.AviatorClassicHistory.cs).
            return await AviatorClassicWinnersAsync(services, today, query["date"].ToString(), take, ct);
        }

        if (gid == DaoVangHistory)
        {
            // Đào Vàng's popup is of the same group, with the same picker (SimmsJsonRest.DaoVangHistory.cs).
            return await DaoVangWinnersAsync(services, today, query["date"].ToString(), take, ct);
        }

        return Ranked(DayTopGames.TryGetValue(gid, out var game) ? (await WinsBoardAsync(services, game, today, today, ct)).Take(take) : []);
    }

    private static TopRow TopRowOf(long playerId, string displayName, long net) =>
        new(playerId.ToString(CultureInfo.InvariantCulture), displayName, displayName, net);
}
