using Games.Aviator.Classic;
using Games.Baccarat.Live;
using Games.BatMon;
using Games.BauCua.Bonus;
using Games.DaoVang;
using Games.Plinko;
using Games.Slots;
using Games.Slots.MiniPoker;
using Games.HacHong;
using Games.RussianRoulette;
using Games.TaiXiu.C5Jackpot;
using Games.TaiXiu.LiveBigSmall;
using Games.TamHoa;
using Games.XocDia;
using Platform.Core.Time;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.BatMon;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Ranking;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Games.HacHong;
using Platform.Infrastructure.Games.RussianRoulette;
using Platform.Infrastructure.Games.TamHoa;
using Platform.Infrastructure.Games.TrenDuoi;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The games the two rankings serve and how a board is made (chat 13, the owner 2026-12-26: every game's ranking has its people): the real
/// players' rows, read at most every <see cref="RankingReads.Keep"/>, ranked together with the game's virtual top (<see cref="CrowdTop"/>) BEFORE
/// the cut to twenty, so a real player keeps its real number at its real place. A game whose bot settings give it no racers shows its real
/// players alone. 🔴 The invented amounts are in the reply and nowhere else.
/// </summary>
internal static partial class SimmsJsonRest
{
    /// <summary>Real net winners of a period, the most first.</summary>
    private delegate Task<IReadOnlyList<RankedRow>> RankingRead(IServiceProvider services, DateTimeOffset from, DateTimeOffset until, CancellationToken ct);

    /// <summary>A game's virtual jackpots of a business day, the ones to come with them.</summary>
    private delegate Task<IReadOnlyList<VirtualWin>> VirtualPopsRead(IServiceProvider services, DateOnly day, CancellationToken ct);

    /// <summary>
    /// A game a ranking serves: its canonical id, who really won, and — of a game whose jackpot history has virtual pops — those pops, whose
    /// winners its board shows too.
    /// </summary>
    private sealed record RankedGame(short GameId, RankingRead Read, VirtualPopsRead? Pops = null);

    /// <summary>
    /// The games of <c>GET {urlRanking}top/{gid}/…</c> besides both Tài Xỉu (<see cref="TaiXiuRankingWeek"/>), by the gid their popups ask with: the
    /// day and the week from Monday.
    /// </summary>
    private static readonly Dictionary<string, RankedGame> WinsTabGames = new(StringComparer.Ordinal)
    {
        // "Xóc Đĩa" and "Bầu Cua" ask from their menus (T611/PopupXepHangGame.ts:237-238, 416-425).
        [XocDiaRanking] = new(XocDiaVariants.SevenGatesGameId, async (services, from, until, ct) =>
            Rows(await services.GetRequiredService<NetWinnersStore>().ReadXocDiaAsync(XocDiaVariants.SevenGatesGameId, from, until, RankingMostRows, ct))),
        [BauCuaRanking] = new(BauCuaFourReelsGameId, (services, from, until, ct) => BauCuaRowsAsync(services, BauCuaFourReelsGameId, from, until, ct)),
        [BauCuaBonusHistory] = new(BauCuaBonusGame.GameId, (services, from, until, ct) => BauCuaRowsAsync(services, BauCuaBonusGame.GameId, from, until, ct)),
        [BatMonHistory] = new(BatMonGame.GameId, async (services, from, until, ct) =>
            [.. (await services.GetRequiredService<BatMonHistoryStore>().ReadTopWinnersAsync(from, until, RankingMostRows, ct))
                .Select(winner => new RankedRow(winner.PlayerId, winner.DisplayName, winner.Net))]),
        [TamHoaHistory] = new(TamHoaGame.GameId, async (services, from, until, ct) =>
            [.. (await services.GetRequiredService<TamHoaHistoryStore>().ReadTopWinnersAsync(from, until, RankingMostRows, ct))
                .Select(winner => new RankedRow(winner.PlayerId, winner.DisplayName, winner.Net))]),
        [HacHongHistory] = new(HacHongGame.GameId, async (services, from, until, ct) =>
            [.. (await services.GetRequiredService<HacHongHistoryStore>().ReadTopWinnersAsync(from, until, RankingMostRows, ct))
                .Select(winner => new RankedRow(winner.PlayerId, winner.DisplayName, winner.Net))]),
        [RussianRouletteHistory] = new(RussianRouletteGame.GameId, async (services, from, until, ct) =>
            [.. (await services.GetRequiredService<RussianRouletteHistoryStore>().ReadTopWinnersAsync(from, until, RankingMostRows, ct))
                .Select(winner => new RankedRow(winner.PlayerId, winner.DisplayName, winner.Net))]),
        // Live Tài Xỉu's own button (onClickRank, T099/TXLiveController.ts:1381 of Go88, :1374 of Hitclub); Live Xóc Đĩa's scene has none.
        [TaiXiuLiveHistory] = new(TaiXiuLiveBigSmallRules.Gid, async (services, from, until, ct) =>
            [.. (await services.GetRequiredService<LiveWinnersReader>().ReadAsync(TaiXiuLiveBigSmallRules.Gid, from, until, RankingMostRows, ct))
                .Select(winner => new RankedRow(winner.PlayerId, winner.DisplayName, winner.Amount))]),
    };

    /// <summary>
    /// The games of <c>POST {dua_top_tx}?…&amp;gid=</c> (T611/PopupXepHangGame.ts:461-463), by the gid their popups ask with: the business day. The
    /// card tables open it from their back popup (InGameBackPopup, RoomController), each under its own vgcg number (MessageCardGameHandler GAMEID).
    /// </summary>
    private static readonly Dictionary<string, RankedGame> DayTopGames = new(StringComparer.Ordinal)
    {
        [MiniPokerHistory] = SlotGame(MiniPokerMachine.Gid),
        [KimCuongHistory] = SlotGame(SlotMachines.KimCuongAnyTwoGid),
        [TrenDuoiHistory] = new(TrenDuoiOptions.GameId, async (services, from, until, ct) =>
            [.. (await services.GetRequiredService<TrenDuoiHistoryStore>().ReadDayWinnersAsync(from, until, TopMostRows, ct))
                .Select(winner => new RankedRow(winner.PlayerId, winner.DisplayName, winner.Net))],
            CrowdDayPopsAsync<TrenDuoiVirtualPops>),
        ["vgcg_1"] = CardGame(2001),
        ["vgcg_2"] = CardGame(2002),
        ["vgcg_4"] = CardGame(2004),
        ["vgcg_5"] = CardGame(2005),
        ["vgcg_6"] = CardGame(6),
        ["vgcg_7"] = CardGame(2007),
        ["vgcg_8"] = CardGame(2008),
        ["vgcg_11"] = CardGame(3001),
        ["vgcg_15"] = CardGame(604),
        ["vgcg_18"] = CardGame(603),
    };

    /// <summary>
    /// The games of <c>GET {urlRanking}top-jp/{gid}/…</c>, the popup's jackpot tab: those with a jackpot among the ones that open it (Bát Môn and
    /// Tam Hoa have popups of their own, without the tab). Of the eight C5 tables, the two whose tab both clients show (T611/PopupXepHangGame.ts
    /// hides the other six's, :427-450): Baccarat Live and Tài Xỉu Jackpot, by their page ids. Their "Tổng thắng" is the game host's.
    /// </summary>
    private static readonly Dictionary<string, RankedGame> JackpotTabGames = new(StringComparer.Ordinal)
    {
        [TaiXiuHistory] = JackpotGame(100),
        [XocDiaRanking] = JackpotGame(XocDiaVariants.SevenGatesGameId),
        [BauCuaRanking] = JackpotGame(BauCuaFourReelsGameId),
        [TaiXiuLiveHistory] = JackpotGame(TaiXiuLiveBigSmallRules.Gid),
        ["lctp_baccarat_77778"] = C5JackpotGame(BaccaratLiveRules.Id),
        ["lctp_sicbo_77782"] = C5JackpotGame(TaiXiuC5JackpotRules.Gid),
    };

    /// <summary>Xóc Đĩa 2009's gid in its ranking popup (GAMEID, T642/MessageCardGameHandler.ts:135).</summary>
    private const string XocDiaRanking = "vgcg_9";

    /// <summary>Bầu Cua 2012's gid in its ranking popup (GAMEID, T642/MessageCardGameHandler.ts:155).</summary>
    private const string BauCuaRanking = "vgcg_14";

    /// <summary>The generation-B Bầu Cua (docs/cong/go88/HOP-DONG-BAU-CUA.md).</summary>
    private const short BauCuaFourReelsGameId = 2012;

    /// <summary>Every board, by its game's canonical id: what <see cref="RankingWarmup"/> works the racers out for.</summary>
    internal static IReadOnlyList<(short GameId, CrowdTopBoard Board)> RankedBoards { get; } =
    [
        (100, CrowdTopBoard.Wins), (2100, CrowdTopBoard.Wins),
        (ClassicRules.GameId, CrowdTopBoard.Wins), (DaoVangGame.GameId, CrowdTopBoard.Wins), (PlinkoGame.GameId, CrowdTopBoard.Wins),
        .. WinsTabGames.Values.Concat(DayTopGames.Values).Select(game => (game.GameId, CrowdTopBoard.Wins)),
        .. JackpotTabGames.Values.Select(game => (game.GameId, CrowdTopBoard.Jackpots)),
    ];

    private static RankedGame CardGame(short gameId) => new(gameId, async (services, from, until, ct) =>
        Rows(await services.GetRequiredService<NetWinnersStore>().ReadCardsAsync(gameId, from, until, TopMostRows, ct)));

    /// <summary>A game's jackpot tab: what its own jackpot's pops shared.</summary>
    private static RankedGame JackpotGame(short gameId) => new(gameId, async (services, from, until, ct) =>
        [.. (await services.GetRequiredService<JackpotStore>().ReadTopWinnersAsync(gameId, from, until, RankingMostRows, ct))
            .Select(winner => new RankedRow(winner.PlayerId, winner.DisplayName, winner.Won))]);

    /// <summary>A C5 table's jackpot tab: what the Dealer's pops shared at our table.</summary>
    private static RankedGame C5JackpotGame(short gameId) => new(gameId, async (services, from, until, ct) =>
        [.. (await services.GetRequiredService<LiveWinnersReader>().ReadJackpotsAsync(gameId, from, until, RankingMostRows, ct))
            .Select(winner => new RankedRow(winner.PlayerId, winner.DisplayName, winner.Amount))]);

    private static async Task<IReadOnlyList<RankedRow>> BauCuaRowsAsync(IServiceProvider services, short gameId, DateTimeOffset from, DateTimeOffset until, CancellationToken ct) =>
        [.. (await services.GetRequiredKeyedService<BauCuaHistoryStore>(gameId).ReadTopWinnersAsync(from, until, RankingMostRows, ct))
            .Select(winner => new RankedRow(winner.PlayerId, winner.DisplayName, winner.Net))];

    private static RankedGame SlotGame(short gameId) => new(
        gameId,
        (services, from, until, ct) => SlotRowsAsync(services, gameId, from, until, ct),
        (services, day, ct) => services.GetRequiredService<SlotVirtualBoards>().DayPopsAsync(gameId, day, ct));

    private static async Task<IReadOnlyList<RankedRow>> SlotRowsAsync(IServiceProvider services, short gameId, DateTimeOffset from, DateTimeOffset until, CancellationToken ct) =>
        [.. (await services.GetRequiredService<SlotHistoryStore>().ReadDayWinnersAsync(gameId, from, until, TopMostRows, ct))
            .Select(winner => new RankedRow(winner.PlayerId, winner.DisplayName, winner.Net))];

    private static IReadOnlyList<RankedRow> Rows(IReadOnlyList<NetWinner> winners) =>
        [.. winners.Select(winner => new RankedRow(winner.PlayerId, winner.DisplayName, winner.Net))];

    /// <summary>A game's board over business days <paramref name="first"/> to <paramref name="last"/>: its real winners among its racers.</summary>
    private static async Task<IReadOnlyList<RankedRow>> WinsBoardAsync(IServiceProvider services, RankedGame game, DateOnly first, DateOnly last, CancellationToken ct)
    {
        var calendar = services.GetRequiredService<BusinessCalendar>();
        var (from, until) = (calendar.StartOf(first), calendar.StartOf(last.AddDays(1)));
        var real = await services.GetRequiredService<RankingReads>().ReadAsync(
            FormattableString.Invariant($"wins {game.GameId} {last.DayNumber - first.DayNumber}"), from, token => game.Read(services, from, until, token), ct);
        var pops = new Dictionary<DateOnly, IReadOnlyList<CrowdTopPop>>();
        for (var day = first; game.Pops is { } read && day <= last; day = day.AddDays(1))
        {
            pops[day] = [.. (await read(services, day, ct)).Select(pop => new CrowdTopPop(pop.NameId, pop.Name, pop.Paid, pop.At))];
        }

        return Mixed(real, await services.GetRequiredService<RankingRacers>().OverAsync(
            game.GameId, CrowdTopBoard.Wins, first, last, ct, day => pops.GetValueOrDefault(day, [])));
    }

    /// <summary>
    /// A game's jackpot tab over business days <paramref name="first"/> to <paramref name="last"/>: what its pops shared to each name, among its
    /// virtual top of jackpots — which goes by the day, not by the pops, so it stands on a day the jackpot does not pop.
    /// </summary>
    private static async Task<IReadOnlyList<RankedRow>> JackpotsBoardAsync(IServiceProvider services, RankedGame game, DateOnly first, DateOnly last, CancellationToken ct)
    {
        var calendar = services.GetRequiredService<BusinessCalendar>();
        var (from, until) = (calendar.StartOf(first), calendar.StartOf(last.AddDays(1)));
        var real = await services.GetRequiredService<RankingReads>().ReadAsync(
            FormattableString.Invariant($"jackpots {game.GameId} {last.DayNumber - first.DayNumber}"), from, token => game.Read(services, from, until, token), ct);
        return Mixed(real, await services.GetRequiredService<RankingRacers>().OverAsync(game.GameId, CrowdTopBoard.Jackpots, first, last, ct));
    }

    /// <summary>
    /// A board of the real rows and the racers, the most first, ties by the lower id, <see cref="RankingMostRows"/> at most. A name with a real
    /// row (one of the crowd's in a jackpot's shares) keeps it.
    /// </summary>
    private static List<RankedRow> Mixed(IReadOnlyList<RankedRow> real, IReadOnlyList<CrowdTopWinner> racers)
    {
        var known = real.Select(row => row.PlayerId).ToHashSet();
        return [.. real
            .Concat(racers.Where(racer => !known.Contains(racer.PlayerId)).Select(racer => new RankedRow(racer.PlayerId, racer.DisplayName, racer.Won)))
            .Where(row => row.Amount > 0)
            .OrderByDescending(row => row.Amount)
            .ThenBy(row => row.PlayerId)
            .Take(RankingMostRows)];
    }

    private static TopReply Ranked(IEnumerable<RankedRow> rows) =>
        new(Ok, OkCode, "", [.. rows.Select(row => TopRowOf(row.PlayerId, row.DisplayName, row.Amount))]);
}
