using Games.Plinko;
using Platform.Infrastructure.Games.Plinko;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// Plinko's jackpot board and ranking (docs/cong/go88/HOP-DONG-PLINKO.md §13, §13.1): 270 to its client and 608 here. The scene's own button loads
/// <c>Slots/LSHView_Plinko</c> and asks <c>GET {jackpot_history_url}?game_id=270&amp;offset=&amp;limit=</c> with no session
/// (go88 T649/PlinkoController.ts:462-479 → T648/LSHPlinko → T074/SlotLSHView.ts:43; hitclub T650/PlinkoController.ts the same
/// through T649/LSHPlinko) — the path every generation-B game shares.
/// <list type="bullet">
/// <item>The rows are the spins whose jackpot paid, read straight from <c>game.plinko_spin</c>, as a mini slot's are read from its
/// own spin table: Plinko's jackpot is money of its own account (<see cref="Platform.Core.Ledger.AccountKind.PlinkoJackpot"/>),
/// not the shared pool of <c>game.jackpot_pop</c>, which is a number beside a game and never money (V031).</item>
/// <item>A spin of either kind is listed: the mini game a won "Thử Vận May" opened pops the jackpot too and stakes nothing. Its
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

    /// <summary>Plinko's gid in its ranking popup (GAMEID.PLINKO, T642/MessageCardGameHandler.ts:179).</summary>
    private const string PlinkoRanking = "vgs_270";

    private static async Task<JackpotHistoryReply> PlinkoPopsAsync(PlinkoHistoryStore store, int asked, int skip, int take, CancellationToken ct)
    {
        var (items, count) = await store.ReadPopLinesAsync(PlinkoGame.GameId, take, skip, ct);
        return new JackpotHistoryReply(Ok, OkCode, "", [.. items.Select(pop => new JackpotHistoryRow(
            pop.At.ToUnixTimeMilliseconds(),
            new JackpotHistoryContent(pop.DisplayName, pop.Stake, pop.JackpotWon, asked, pop.SpinId, Symbols: null, TotalBet: pop.TotalBet)))], count);
    }

    private static readonly RankedGame PlinkoBoard = new(PlinkoGame.GameId, async (services, from, until, ct) =>
        [.. (await services.GetRequiredService<PlinkoHistoryStore>().ReadDayWinnersAsync(PlinkoGame.GameId, from, until, TopMostRows, ct))
            .Select(winner => new RankedRow(winner.PlayerId, winner.DisplayName, winner.Net))]);
}
