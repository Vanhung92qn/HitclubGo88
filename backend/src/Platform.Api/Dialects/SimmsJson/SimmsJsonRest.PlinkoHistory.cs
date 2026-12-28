using System.Text.Json.Nodes;
using Games.Plinko;
using Platform.Infrastructure.Games.Plinko;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// Plinko's three popups (docs/cong/go88/HOP-DONG-PLINKO.md §12.1, §13, §13.1): 270 to its client and 608 here, all opened from the scene itself.
/// <list type="bullet">
/// <item>Bet history: the menu's "Lịch sử cược" (T650/PopupBackPlinko.ts <c>onClickLSC</c>, prefab <c>LSC/LSCPlinko</c>) asks
/// <c>GET {bet_history_url}/?from=&amp;size=6&amp;game_id=vgs_270</c> as every generation-B game's (T075/SlotLSCView.ts) — the player's own spins and,
/// among them, its "Thử Vận May" that lost: the cell words a <c>game_stake</c> of 0 "Thử vận may" and, <c>"Lose"</c> with it, prints a 0 and turns
/// its detail button off (T648/LSCPlinkoItem.ts:40-49). Its detail popup reads <c>game_your_bet</c> (<see cref="PlinkoBetDetail"/>).</item>
/// <item>Jackpot history: the scene's own button loads <c>Slots/LSHView_Plinko</c> and asks <c>GET {jackpot_history_url}?game_id=270&amp;offset=&amp;limit=</c>
/// with no session (go88 T649/PlinkoController.ts:462-479 → T648/LSHPlinko → T074/SlotLSHView.ts:43; hitclub T650/PlinkoController.ts the same
/// through T649/LSHPlinko). The rows are the spins whose jackpot paid, read straight from <c>game.plinko_spin</c>, as a mini slot's are read
/// from its own spin table: Plinko's jackpot is money of its own account (<see cref="Platform.Core.Ledger.AccountKind.PlinkoJackpot"/>),
/// not the shared pool of <c>game.jackpot_pop</c>, which is a number beside a game and never money (V031). Among them by time, the game's
/// virtual ones (<see cref="PlinkoVirtualPops"/>).</item>
/// <item>A spin of either kind is listed there: the mini game a won "Thử Vận May" opened pops the jackpot too and stakes nothing. Its
/// row carries <c>totalBet</c> 0, which the cell words "Thử vận may" (go88 T648/LSHPlinkoItem.ts:29-33).</item>
/// <item>The cell reads <c>jackpotWin</c>, then <c>jackpot</c>, then <c>jackpotCredit</c> (LSHPlinkoItem.ts:34-45): the row
/// carries <c>jackpot</c>, the cell of every other game's board.</item>
/// <item>Ranking: <c>showPopupXepHangGame(GAME.PLINKO)</c> (T650/PopupBackPlinko.ts:79) is the popup with the date picker, Aviator's and
/// Đào Vàng's (T611/PopupXepHangGame.ts:224-225, :360-362): it asks <c>…&amp;gid=vgs_270&amp;date=dd/MM/yyyy</c>.</item>
/// </list>
/// </summary>
internal static partial class SimmsJsonRest
{
    /// <summary>Plinko's jackpot history, by the number its client asks with: GAME.PLINKO (go88 T642/MessageCardGameHandler.ts:116).</summary>
    private const int PlinkoPops = 270;

    /// <summary>Plinko's gid in its bet history and its ranking popup (GAMEID.PLINKO, T642/MessageCardGameHandler.ts:179).</summary>
    private const string PlinkoHistory = "vgs_270";

    /// <summary>
    /// The columns of the bet history's detail, by how far from the middle a bin is: the client's names of the seven that pay, x0.2 to x1000
    /// (T648/LSCPlinkoDetailItem.ts <c>setupHeSo</c>, which reads every one of them unguarded).
    /// </summary>
    private static readonly string[] PlinkoBinColumns = ["wA02M", "wA05M", "wA2M", "wA6M", "wA25M", "wA150M", "wA1000M"];

    private static async Task<BetHistoryReply> PlinkoBetsAsync(PlinkoHistoryStore store, long playerId, int skip, int take, CancellationToken ct)
    {
        var (items, count) = await store.ReadPlayerBetsAsync(playerId, PlinkoGame.GameId, skip, take, ct);
        return new BetHistoryReply(Ok, OkCode, "", [.. items.Select(PlinkoRow)], count);
    }

    /// <summary>
    /// A line as the cell reads it: the spin's number is <c>game_your_bet</c>'s <c>sid</c> (:36), <c>game_bet_value</c> the bet on one ball,
    /// <c>game_stake</c> the bet on all of them. A "Thử Vận May" that lost has no spin, so no number and no detail.
    /// </summary>
    internal static BetHistoryRow PlinkoRow(PlinkoBetLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var net = line.Won - line.TotalBet;
        return new BetHistoryRow(
            new BetHistorySource(
                line.SpinId ?? 0,
                line.At.ToUnixTimeMilliseconds(),
                line.TotalBet,
                net,
                line.SpinId is { } spin ? PlinkoBetDetail(spin, line) : null,
                line.SpinId is null ? Lose : TicketOf(net),
                GameBetValue: line.Stake),
            null);
    }

    /// <summary>
    /// A spin as the detail popup reads it (T648/LSCPlinkoDetail.ts <c>setupDetail</c>, LSCPlinkoDetailItem.ts), a JSON string: <c>sid</c>,
    /// <c>b</c> the bet on one ball, <c>tWA</c> all it paid, <c>jpa</c> the jackpot; <c>mG</c> its own drop — a paid spin's alone, a won "Thử Vận
    /// May" has none —; <c>mNs.mNG1</c> and <c>mNG2</c> a row a level of each mini game round, <c>cLv</c> counted from one.
    /// <para>A row: <c>nB</c> its balls and, of <see cref="PlinkoBinColumns"/>, how many of them fell in each paying bin (all printed as they
    /// stand, where money goes through the client's formatter); <c>wA</c> what the bins paid; <c>wALw</c> and <c>lWBns</c> what its lucky wheel
    /// paid and at what multiplier — none without a wheel, 0 for the main wheel's BONUS, which the row words "Bonus Game" —; <c>Js</c> the
    /// jackpot, on the level that popped it.</para>
    /// </summary>
    private static string PlinkoBetDetail(long spin, PlinkoBetLine line)
    {
        var json = new JsonObject { ["sid"] = spin, ["b"] = line.Stake, ["tWA"] = line.Won, ["jpa"] = line.JackpotWon };
        if (line.Steps.Count > 0)
        {
            json["mG"] = PlinkoDetailRow(line.Steps, line.BinsWon, line.Wheel, line.WheelWon);
        }

        if (line.Mini is { } mini)
        {
            var rounds = new JsonObject { ["mNG1"] = PlinkoDetailLevels(mini.First, line.JackpotWon) };
            if (mini.Second is { } second)
            {
                rounds["mNG2"] = PlinkoDetailLevels(second, line.JackpotWon);
            }

            json["mNs"] = rounds;
        }

        return AllGamesJson(json);
    }

    private static JsonArray PlinkoDetailLevels(MiniGameRound round, long jackpot) =>
        new([.. round.Levels.Select(level =>
        {
            var row = PlinkoDetailRow([.. level.Falls.Select(fall => fall.Step)], level.BallsPaid, level.Wheel, level.WheelPay);
            row["cLv"] = level.Level + 1;
            if (level.Jackpot)
            {
                row["Js"] = jackpot;
            }

            return row;
        })]);

    private static JsonObject PlinkoDetailRow(IReadOnlyList<int> steps, long paid, WheelSlice? wheel, long wheelPaid)
    {
        var row = new JsonObject { ["nB"] = steps.Count, ["wA"] = paid, ["wALw"] = wheelPaid };
        for (var column = 0; column < PlinkoBinColumns.Length; column++)
        {
            row[PlinkoBinColumns[column]] = steps.Count(step => step == column + 1);
        }

        if (wheel is { } slice)
        {
            row["lWBns"] = LuckyWheel.MultiplierOf(slice);
        }

        return row;
    }

    private static async Task<JackpotHistoryReply> PlinkoPopsAsync(IServiceProvider services, int skip, int take, CancellationToken ct)
    {
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        var invented = (await CrowdPopsAsync<PlinkoVirtualPops>(services, ct)).Where(pop => pop.At <= now)
            .Select(pop => new PlinkoPopLine(pop.SessionId, pop.Stake, PlinkoVirtualPops.TotalBetOf(pop), pop.Name, pop.Paid, pop.At)).ToList();
        var (real, realCount) = await services.GetRequiredService<PlinkoHistoryStore>().ReadPopLinesAsync(PlinkoGame.GameId, skip + take, 0, ct);
        var items = real.Concat(invented).OrderByDescending(pop => pop.At).ThenByDescending(pop => pop.SpinId).Skip(skip).Take(take);
        return new JackpotHistoryReply(Ok, OkCode, "", [.. items.Select(pop => new JackpotHistoryRow(
            pop.At.ToUnixTimeMilliseconds(),
            new JackpotHistoryContent(pop.DisplayName, pop.Stake, pop.JackpotWon, PlinkoPops, pop.SpinId, Symbols: null, TotalBet: pop.TotalBet)))], realCount + invented.Count);
    }

    private static readonly RankedGame PlinkoBoard = new(
        PlinkoGame.GameId,
        async (services, from, until, ct) =>
            [.. (await services.GetRequiredService<PlinkoHistoryStore>().ReadDayWinnersAsync(PlinkoGame.GameId, from, until, TopMostRows, ct))
                .Select(winner => new RankedRow(winner.PlayerId, winner.DisplayName, winner.Net))],
        CrowdDayPopsAsync<PlinkoVirtualPops>);
}
