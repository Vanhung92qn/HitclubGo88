using Games.BauCua.Bonus;
using Games.TaiXiu.Classic;
using Games.TaiXiu.Md5;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.Infrastructure.Games.BatMon;
using Platform.Infrastructure.Games.TamHoa;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Jackpot;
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
/// <item>Jackpot: each name's shares of the pops decided in it (JackpotStore.ReadTopWinnersAsync), the names the 1013 lists.</item>
/// <item>The day and the week are the business ones (CLAUDE.md rule 14): BusinessCalendar's day, and its week from Monday 00:00 in
/// Vietnam (the portal lead, 2026-12-14).</item>
/// <item>Tài Xỉu MD5 (<c>vgmn_101</c>, GameReplace.TaiXiuMD5Variant.gameID: PXH:181; the lane's M3c, HOP-DONG-TAI-XIU-MD5.md §8): "Tổng
/// thắng" as Tài Xỉu's, from the rounds of 2100, ranked together with its virtual top's racers (Phiếu B M4, 2026-12-18:
/// <see cref="TaiXiuMd5RankingRacers"/>). It has no jackpot: its jackpot tab is the empty list of a game not served. (Its popup hides its left
/// board for it, PXH:428-444.)</item>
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
        services.TryAddSingleton<TaiXiuMd5RankingRacers>();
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
        if (PeriodOf(services, period) is not (var from, var until))
        {
            return new TopReply(Ok, OkCode, "", []);
        }

        return gid switch
        {
            TaiXiuHistory => await TaiXiuWinnersAsync(services, period == Weekly, ct),
            TaiXiuMd5History => await TaiXiuMd5WinnersAsync(services, period == Weekly, ct),
            BauCuaBonusHistory => await BauCuaBonusWinnersAsync(services.GetRequiredKeyedService<BauCuaHistoryStore>(BauCuaBonusGame.GameId), from, until, ct),
            BatMonHistory => await BatMonWinnersAsync(services.GetRequiredService<BatMonHistoryStore>(), from, until, ct),
            TamHoaHistory => await TamHoaWinnersAsync(services.GetRequiredService<TamHoaHistoryStore>(), from, until, ct),
            _ => new TopReply(Ok, OkCode, "", []),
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
        if (PeriodOf(services, period) is not (var from, var until))
        {
            return new TopReply(Ok, OkCode, "", []);
        }

        return gid switch
        {
            TaiXiuHistory => new TopReply(Ok, OkCode, "", [.. (await services.GetRequiredService<JackpotStore>()
                .ReadTopWinnersAsync(TaiXiuClassicGame.GameId, from, until, RankingMostRows, ct))
                .Select(winner => TopRowOf(winner.PlayerId, winner.DisplayName, winner.Won))]),
            _ => new TopReply(Ok, OkCode, "", []),
        };
    }

    /// <summary>
    /// The bounds of the business day or week holding now, as the client names it (<c>daily</c>, <c>weekly</c>); null for any other name.
    /// Both from <see cref="BusinessCalendar"/>, never from the database's clock.
    /// </summary>
    private static (DateTimeOffset From, DateTimeOffset Until)? PeriodOf(IServiceProvider services, string period)
    {
        var calendar = services.GetRequiredService<BusinessCalendar>();
        var today = calendar.BusinessDayOf(services.GetRequiredService<TimeProvider>().GetUtcNow());
        var monday = BusinessCalendar.WeekStartOf(today);
        return period switch
        {
            Daily => (calendar.StartOf(today), calendar.StartOf(today.AddDays(1))),
            Weekly => (calendar.StartOf(monday), calendar.StartOf(monday.AddDays(7))),
            _ => null,
        };
    }

    /// <summary>
    /// Tài Xỉu's net winners of the business day, or of its week so far (<paramref name="week"/>): <see cref="TaiXiuRankingWeek"/>'s nets above
    /// 0, the most first, ties by the lower id.
    /// </summary>
    private static async Task<TopReply> TaiXiuWinnersAsync(IServiceProvider services, bool week, CancellationToken ct)
    {
        var nets = await services.GetRequiredKeyedService<TaiXiuRankingWeek>(TaiXiuClassicGame.GameId).NetsAsync(week, ct);
        return new TopReply(Ok, OkCode, "", [.. nets.Values
            .Where(player => player.Net > 0)
            .OrderByDescending(player => player.Net)
            .ThenBy(player => player.PlayerId)
            .Take(RankingMostRows)
            .Select(player => TopRowOf(player.PlayerId, player.DisplayName, player.Net))]);
    }

    /// <summary>
    /// Tài Xỉu MD5's "Tổng thắng" (Phiếu B M4; HOP-DONG-TAI-XIU-MD5.md §8): its real players' nets of the business day or its week so far as
    /// Tài Xỉu's, ranked together with its virtual top's racers over the same business days — a real player by its real net, a racer by what
    /// it has won so far —, the most first, ties by the lower id, <see cref="RankingMostRows"/> at most. Without racers (the top off, or the
    /// crowd never read) the real players alone.
    /// </summary>
    private static async Task<TopReply> TaiXiuMd5WinnersAsync(IServiceProvider services, bool week, CancellationToken ct)
    {
        var nets = await services.GetRequiredKeyedService<TaiXiuRankingWeek>(TaiXiuMd5Game.GameId).NetsAsync(week, ct);
        var today = services.GetRequiredService<BusinessCalendar>().BusinessDayOf(services.GetRequiredService<TimeProvider>().GetUtcNow());
        var first = week ? BusinessCalendar.WeekStartOf(today) : today;
        var racers = await services.GetRequiredService<TaiXiuMd5RankingRacers>().OverAsync(first, today, ct);
        return new TopReply(Ok, OkCode, "", [.. nets.Values
            .Where(player => player.Net > 0)
            .Select(player => (player.PlayerId, player.DisplayName, Amount: player.Net))
            .Concat(racers.Where(racer => !nets.ContainsKey(racer.PlayerId)).Select(racer => (racer.PlayerId, racer.DisplayName, Amount: racer.Won)))
            .OrderByDescending(row => row.Amount)
            .ThenBy(row => row.PlayerId)
            .Take(RankingMostRows)
            .Select(row => TopRowOf(row.PlayerId, row.DisplayName, row.Amount))]);
    }
}
