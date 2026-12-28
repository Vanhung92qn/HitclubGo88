using Games.TaiXiu.Classic;
using Games.TaiXiu.Md5;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Ranking;
using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// Tài Xỉu's ranking on the generation-B clients (Pha 3 step 7, C7c; docs/cong/go88/HOP-DONG-TAI-XIU.md §6). The popup asks
/// <c>GET {rankingConfig.urlRanking}top/{gid}/{daily|weekly}/win</c> on its "Tổng thắng" tab and <c>top-jp/{gid}/{daily|weekly}</c> on
/// its jackpot tab (T611/PopupXepHangGame.ts:416-425), the session in <c>X-TOKEN</c> (T606/GameHTTPManager.ts:49-52); it opens on
/// "Tổng thắng" and the week (:111-125, the client's defaults). Each row names a player by its display name alone: the login name never
/// leaves here.
/// <list type="bullet">
/// <item>Tổng thắng: Sunwin's day top, over the business day or week — each player's net winnings of the rounds settled in it, the big
/// names of the crowd among them (ITaiXiuRanking), above 0 only — kept in memory and added to as rounds settle
/// (<see cref="TaiXiuRankingWeek"/>), never read whole for an ask.</item>
/// <item>Jackpot, of the games of <see cref="JackpotTabGames"/>: each name's shares of the pops decided in it (JackpotStore.ReadTopWinnersAsync:
/// the names the 1013 lists; a C5 table's, LiveWinnersReader.ReadJackpotsAsync), among the game's virtual top of jackpots.</item>
/// <item>The day and the week are the business ones (CLAUDE.md rule 14): BusinessCalendar's day, and its week from Monday 00:00 in
/// Vietnam (the portal lead, 2026-12-14).</item>
/// <item>Tài Xỉu MD5 (<c>vgmn_101</c>, GameReplace.TaiXiuMD5Variant.gameID: PXH:181; the lane's M3c, HOP-DONG-TAI-XIU-MD5.md §8): "Tổng
/// thắng" as Tài Xỉu's, from the rounds of 2100. It has no jackpot: its jackpot tab is the empty list of a game not served. (Its popup hides
/// its left board for it, PXH:428-444.)</item>
/// <item>Xóc Đĩa, Bầu Cua, Bầu Cua Bonus, Bát Môn, Tam Hoa and Live Tài Xỉu ask the same way: <see cref="WinsTabGames"/>.</item>
/// <item>Every "Tổng thắng" ranks the real players together with the game's virtual top (<see cref="CrowdTop"/>): Phiếu B M4 for MD5
/// (2026-12-18), every game since 2026-12-26. SimmsJsonRest.RankingGames.cs says how.</item>
/// <item>A game these do not serve, or a period the client never asks for, is an empty list: the popup shows "no data".</item>
/// </list>
/// No <c>date</c>, <c>next</c> or <c>prev</c> in the answer: with the three the popup would show a date picker (PXH:756-773).
/// </summary>
internal static partial class SimmsJsonRest
{
    /// <summary>The ranking's root, the profile's <c>rankingConfig.urlRanking</c>: the client appends <c>top/…</c> or <c>top-jp/…</c> to it.</summary>
    public const string RankingRoot = "/api/history/ranking/";

    /// <summary>The "Tổng thắng" tab's path, under <see cref="RankingRoot"/>; then <c>/{gid}/{daily|weekly}/win</c>.</summary>
    public const string RankingWinsPath = "/api/history/ranking/top";

    /// <summary>The jackpot tab's path, under <see cref="RankingRoot"/>; then <c>/{gid}/{daily|weekly}</c>.</summary>
    public const string RankingJackpotsPath = "/api/history/ranking/top-jp";

    private const string Daily = "daily";
    private const string Weekly = "weekly";

    /// <summary>Rows sent: as many as <c>dua_top_tx</c>'s (the portal lead, 2026-12-14); the popup shows every row it is sent.</summary>
    private const int RankingMostRows = 20;

    private static void AddRanking(IServiceCollection services)
    {
        // Sunwin's lobby registers the same (LobbyEndpoints): whichever comes first is the one.
        services.TryAddSingleton<ITaiXiuRanking, TaiXiuRankingStore>();
        services.TryAddSingleton<JackpotStore>();
        services.TryAddKeyedSingleton<ITaiXiuRanking>(
            TaiXiuMd5Game.GameId, (provider, _) => new TaiXiuRankingStore(provider.GetRequiredService<Npgsql.NpgsqlDataSource>(), TaiXiuMd5Game.GameId));
        services.AddSingleton<RankingRacers>();
        services.AddSingleton<RankingReads>();
        services.AddSingleton<NetWinnersStore>();
        services.AddSingleton<LiveWinnersReader>();
        services.AddKeyedSingleton(
            BauCuaFourReelsGameId, (provider, _) => new BauCuaHistoryStore(provider.GetRequiredService<Npgsql.NpgsqlDataSource>(), BauCuaFourReelsGameId));
        services.AddKeyedSingleton(TaiXiuClassicGame.GameId, (provider, _) => WeekOf(provider, provider.GetRequiredService<ITaiXiuRanking>()));
        services.AddKeyedSingleton(TaiXiuMd5Game.GameId, (provider, _) => WeekOf(provider, provider.GetRequiredKeyedService<ITaiXiuRanking>(TaiXiuMd5Game.GameId)));
        services.AddHostedService<RankingWarmup>();
    }

    private static TaiXiuRankingWeek WeekOf(IServiceProvider services, ITaiXiuRanking rounds) => new(
        rounds, services.GetRequiredService<BusinessCalendar>(), services.GetRequiredService<TimeProvider>(), services.GetRequiredService<ILogger<TaiXiuRankingWeek>>());

    /// <summary>The "Tổng thắng" tab: <paramref name="gid"/>'s net winners over <paramref name="period"/>.</summary>
    private static async Task<object> RankingWinsAsync(HttpContext http, IIdentityService identity, string gid, string period, CancellationToken ct)
    {
        var session = await identity.AuthenticateSessionAsync(SessionOf(http) ?? "", ct);
        if (session is null)
        {
            return Error(SessionEndedCode, IdentityMessages.SessionEnded);
        }

        var services = http.RequestServices;
        if (PeriodOf(services, period) is not (var first, var today))
        {
            return Ranked([]);
        }

        if (gid is TaiXiuHistory or TaiXiuMd5History)
        {
            return Ranked(await TaiXiuBoardAsync(services, gid == TaiXiuHistory ? TaiXiuClassicGame.GameId : TaiXiuMd5Game.GameId, first, today, ct));
        }

        if (!WinsTabGames.TryGetValue(gid, out var game))
        {
            return Ranked([]);
        }

        var rows = await WinsBoardAsync(services, game, first, today, ct);
        return gid switch
        {
            // Two popups of their own, whose rows are {fullname, total} (PR8:56-62, DXI:25-27).
            BatMonHistory => new BatMonTopReply(Ok, OkCode, "", [.. rows.Select(row => new BatMonTopRow(row.DisplayName, row.Amount))]),
            TamHoaHistory => new TamHoaTopReply(Ok, OkCode, "", [.. rows.Select(row => new TamHoaTopRow(row.DisplayName, row.Amount))]),
            HacHongHistory => new HacHongTopReply(Ok, OkCode, "", [.. rows.Select(row => new HacHongTopRow(row.DisplayName, row.Amount))]),
            RussianRouletteHistory => new RussianRouletteTopReply(
                Ok, OkCode, "", [.. rows.Select(row => new RussianRouletteTopRow(row.DisplayName, row.Amount))]),
            _ => Ranked(rows),
        };
    }

    /// <summary>The jackpot tab: what <paramref name="gid"/>'s pops over <paramref name="period"/> shared to each name.</summary>
    private static async Task<object> RankingJackpotsAsync(HttpContext http, IIdentityService identity, string gid, string period, CancellationToken ct)
    {
        var session = await identity.AuthenticateSessionAsync(SessionOf(http) ?? "", ct);
        if (session is null)
        {
            return Error(SessionEndedCode, IdentityMessages.SessionEnded);
        }

        var services = http.RequestServices;
        if (PeriodOf(services, period) is not (var first, var today))
        {
            return Ranked([]);
        }

        return Ranked(JackpotTabGames.TryGetValue(gid, out var game) ? await JackpotsBoardAsync(services, game, first, today, ct) : []);
    }

    /// <summary>
    /// The business days of the period the client names: today alone (<c>daily</c>), or its week from Monday to today (<c>weekly</c>); null for
    /// any other name. From <see cref="BusinessCalendar"/>, never from the database's clock.
    /// </summary>
    private static (DateOnly First, DateOnly Today)? PeriodOf(IServiceProvider services, string period)
    {
        var today = services.GetRequiredService<BusinessCalendar>().BusinessDayOf(services.GetRequiredService<TimeProvider>().GetUtcNow());
        return period switch
        {
            Daily => (today, today),
            Weekly => (BusinessCalendar.WeekStartOf(today), today),
            _ => null,
        };
    }

    /// <summary>
    /// Tài Xỉu's "Tổng thắng", 100's and MD5's: <see cref="TaiXiuRankingWeek"/>'s nets above 0 — the crowd's big names among 100's — ranked
    /// together with the game's racers over the same business days (<see cref="Mixed"/>).
    /// </summary>
    private static async Task<IReadOnlyList<RankedRow>> TaiXiuBoardAsync(IServiceProvider services, short gameId, DateOnly first, DateOnly today, CancellationToken ct)
    {
        var nets = await services.GetRequiredKeyedService<TaiXiuRankingWeek>(gameId).NetsAsync(week: first != today, ct);
        var racers = await services.GetRequiredService<RankingRacers>().OverAsync(gameId, CrowdTopBoard.Wins, first, today, ct);
        return Mixed([.. nets.Values.Select(player => new RankedRow(player.PlayerId, player.DisplayName, player.Net))], racers);
    }
}
