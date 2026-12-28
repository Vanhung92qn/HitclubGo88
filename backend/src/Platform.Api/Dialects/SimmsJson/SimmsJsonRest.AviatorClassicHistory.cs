using System.Globalization;
using System.Text.Json.Nodes;
using Games.Aviator;
using Games.Aviator.Classic;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Protocol.Aviator.Classic;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// Aviator Classic's bet history (docs/cong/go88/HOP-DONG-AVIATOR.md §10, §10.2): the game is 221 to its client and runs as 2506. Its popup
/// asks <c>GET {bet_history_url}/?from=&amp;size=5&amp;game_id=vgmn_221</c> (PBA:80-100, SLC:57-76) — one row a bet of a round that ended,
/// settled or refunded, newest first. Its cell (LCI:30-94) parses <c>game_your_bet</c> unguarded: a JSON string
/// <c>{sessionId, pEOd?, jackpot?}</c>, <c>pEOd</c> the rate it cashed out at, <c>jackpot</c> its own share of the round's pop — any
/// <c>jackpot</c> not null lights the cell's "Thắng hũ", so it is sent only where there is one. Its ranking (§10.1) is C7b's with the
/// popup's date picker: <c>POST {dua_top_tx}?…&amp;gid=vgmn_221&amp;date=dd/MM/yyyy</c> (PXH:416, 461).
/// </summary>
internal static partial class SimmsJsonRest
{
    /// <summary>Aviator Classic: its menu shows the history of "vgmn_221" (PBA:80-100).</summary>
    private const string AviatorClassicHistory = "vgmn_221";

    /// <summary>The days the ranking's picker may show: today and the six before it, business days (contract §10.1; the lead, 14/12).</summary>
    internal const int AviatorClassicRankingDays = 7;

    /// <summary>A day as the picker reads and sends it back (PXH:559-565, <c>getFormattedDate</c>): two-digit day and month, four-digit year.</summary>
    private const string RankingDayFormat = "dd/MM/yyyy";

    /// <summary>The version's reads under its game id: the history, and the ranking.</summary>
    private static void AddAviatorClassicHistory(IServiceCollection services) =>
        services.AddKeyedSingleton(
            ClassicRules.GameId,
            (provider, _) => new AviatorHistoryStore(provider.GetRequiredService<Npgsql.NpgsqlDataSource>(), ClassicRules.GameId));

    private static async Task<BetHistoryReply> AviatorClassicBetsAsync(AviatorHistoryStore store, long playerId, int skip, int take, CancellationToken ct)
    {
        var page = await store.ReadBetLinesAsync(playerId, skip, take, ct);
        return new BetHistoryReply(Ok, OkCode, "", [.. page.Bets.Select(bet =>
        {
            var net = AviatorClassicNetOf(bet);
            return new BetHistoryRow(
                new BetHistorySource(
                    bet.Gn, bet.PlacedAt.ToUnixTimeMilliseconds(), bet.Stake, net, AviatorClassicYourBet(bet),
                    bet.Status == AviatorBetStatus.Refunded ? Refund : TicketOf(net)),
                null);
        })], page.Total);
    }

    /// <summary>
    /// A bet's net, the contract's <c>game_winlost</c>: what it cashed out at less its stake, its stake lost, 0 refunded. 🔴 A bet still open
    /// in a round that ended is no row this history can show: it throws, never a 0 made up.
    /// </summary>
    internal static long AviatorClassicNetOf(AviatorBetLine bet)
    {
        ArgumentNullException.ThrowIfNull(bet);
        return bet.Status switch
        {
            AviatorBetStatus.CashedOut => bet.Won!.Value - bet.Stake,
            AviatorBetStatus.Lost => -bet.Stake,
            AviatorBetStatus.Refunded => 0,
            _ => throw new InvalidOperationException($"Aviator bet {bet.Eid} of round {bet.Gn} is still open in a round that ended."),
        };
    }

    /// <summary>
    /// A bet's <c>game_your_bet</c> (contract §10): <c>{"sessionId": gn}</c>, <c>pEOd</c> the rate it cashed out at (two decimals) when it
    /// did, and <c>jackpot</c> its own share of the round's pop when it has one (<see cref="AviatorClassicJackpotOfBet"/>).
    /// </summary>
    internal static string AviatorClassicYourBet(AviatorBetLine bet)
    {
        ArgumentNullException.ThrowIfNull(bet);
        var yourBet = new JsonObject { ["sessionId"] = bet.Gn };
        if (bet.Status == AviatorBetStatus.CashedOut)
        {
            yourBet["pEOd"] = AviatorClassicFrames.RateOf(bet.CashRate!.Value);
        }

        if (AviatorClassicJackpotOfBet(bet) is var jackpot and > 0)
        {
            yourBet["jackpot"] = jackpot;
        }

        return yourBet.ToJsonString();
    }

    /// <summary>
    /// 🔴 A bet's own share of its round's pop (contract §10.2; the lead's question 9, 14/12): the jackpot is shared by player, so the
    /// player's share is split between its bets in the round by stake — with the core's own split (<see cref="JackpotShares.Split"/>: each
    /// floored, the coins left one each to the largest remainders, ties to the larger stake, then the lower panel). The rows of a round add up
    /// to the player's share, to the coin; a player of one bet has it whole. 0 for none.
    /// </summary>
    internal static long AviatorClassicJackpotOfBet(AviatorBetLine bet)
    {
        ArgumentNullException.ThrowIfNull(bet);
        if (bet.Share <= 0)
        {
            return 0;
        }

        var split = JackpotShares.Split(bet.Share, [.. bet.RoundStakes.Select(panel => new JackpotStake(panel.Eid, "", panel.Stake, Wallet: true))]);
        return split.Single(share => share.PlayerId == bet.Eid).Won;
    }

    private static readonly RankedGame AviatorClassicBoard = new(ClassicRules.GameId, async (services, from, until, ct) =>
        [.. (await services.GetRequiredKeyedService<AviatorHistoryStore>(ClassicRules.GameId).ReadTopWinnersAsync(from, until, TopMostRows, ct))
            .Select(winner => new RankedRow(winner.PlayerId, winner.DisplayName, winner.Net))]);

    /// <summary>
    /// The games whose ranking popup has the date picker (<c>isEnableChooseDate</c>, T611/PopupXepHangGame.ts:360-362): Aviator, Đào Vàng and Plinko. A
    /// method, not a table: the boards are static fields of other files of this class, whose order of initialisation is not ours to state.
    /// </summary>
    private static RankedGame? DatedTopGameOf(string gid) => gid switch
    {
        AviatorClassicHistory => AviatorClassicBoard,
        DaoVangHistory => DaoVangBoard,
        PlinkoHistory => PlinkoBoard,
        _ => null,
    };

    /// <summary>
    /// The ranking of the business day the picker asked for (contract §10.1): each player's net of the game that day, above 0
    /// (<see cref="AviatorHistoryStore.ReadTopWinnersAsync"/> and its like), ranked together with that day's racers, with the day ranked and
    /// the days on either side.
    /// </summary>
    private static async Task<DatedTopReply> DatedWinnersAsync(IServiceProvider services, RankedGame game, DateOnly today, string asked, int take, CancellationToken ct)
    {
        var day = AviatorClassicRankingDayOf(asked, today);
        var rows = await WinsBoardAsync(services, game, day.Day, day.Day, ct);
        return new DatedTopReply(
            Ok, OkCode, "", [.. rows.Take(take).Select(row => TopRowOf(row.PlayerId, row.DisplayName, row.Amount))],
            RankingDayText(day.Day), day.Next is { } next ? RankingDayText(next) : null, day.Prev is { } prev ? RankingDayText(prev) : null);
    }

    /// <summary>
    /// 🔴 The day the ranking shows for <paramref name="asked"/> (contract §10.1): the day it names, read strictly as <c>dd/MM/yyyy</c>, when
    /// it is <paramref name="today"/> or one of the <see cref="AviatorClassicRankingDays"/> − 1 before; today for anything else — none, a
    /// wrong form, a day out of range (a client clock in another zone, or past its midnight before ours). <c>Next</c> is null on today and
    /// <c>Prev</c> on the range's first day, so the picker never leaves the range.
    /// </summary>
    internal static RankingDay AviatorClassicRankingDayOf(string? asked, DateOnly today)
    {
        var first = today.AddDays(1 - AviatorClassicRankingDays);
        var day = DateOnly.TryParseExact(asked, RankingDayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var read)
            && read >= first && read <= today ? read : today;
        return new RankingDay(day, day < today ? day.AddDays(1) : null, day > first ? day.AddDays(-1) : null);
    }

    private static string RankingDayText(DateOnly day) => day.ToString(RankingDayFormat, CultureInfo.InvariantCulture);

    /// <summary>The day a dated ranking shows, and the days its picker's buttons ask for (null: that button is off).</summary>
    internal readonly record struct RankingDay(DateOnly Day, DateOnly? Next, DateOnly? Prev);
}
