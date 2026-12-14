using System.Globalization;
using System.Text.Json;
using Games.Slots;
using Games.Slots.MiniPoker;
using Games.TaiXiu;
using Platform.Core.Identity;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Games.TrenDuoi;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The generation-B bet history (Pha 3 step 7, C7a; docs/cong/go88/THIET-KE-SOCKET-MINI.md §3.5): the history button of Tài Xỉu, Mini Poker,
/// Kim Cương and Trên Dưới. [H] T075/SlotLSCView.showData: <c>GET {bet_history_url}/?from=&amp;size=&amp;game_id=vgmn_N</c>, the session in
/// <c>X-TOKEN</c> (T606/GameHTTPManager.sendGetHttpRequestWithToken). The client reads <c>data</c> (null ⇒ "Không thể kết nối đến máy chủ,
/// xin thử lại.") and <c>total</c>, its page count; each row's <c>_source</c> and, for Tài Xỉu, <c>result</c> (SlotLSCView.reloadWithData).
/// <list type="bullet">
/// <item>Only the session's own rows: the player is the session's, never a parameter.</item>
/// <item>A session the server does not know is a reply without <c>data</c>, as the safe's: the client says it cannot connect.</item>
/// <item>A game this history does not serve is an empty page: the client shows "no data".</item>
/// <item><c>game_winlost</c> is a net (what the row gave back, less its stake): the cells paint it green above 0, red below, "Hoà" at 0
/// (T090/TableCellLSCKimCuong.ts:30, T093/TableCellLSCMiniPoker.ts:39). <c>game_ticket_status</c> follows it; a Trên Dưới session still
/// open is "Running" (the cell: "Chưa Có Kết Quả").</item>
/// </list>
/// Contracts: HOP-DONG-TAI-XIU.md §6, HOP-DONG-MINI-SLOT.md §7.1, HOP-DONG-TREN-DUOI.md §7.
/// </summary>
internal static partial class SimmsJsonRest
{
    /// <summary>The history's path; the client appends <c>/?from=…</c> to it.</summary>
    public const string BetHistoryPath = "/api/history/bets";

    /// <summary>The client's page is 6 (Mini Poker, Trên Dưới, Tài Xỉu), 4 or 5 (Kim Cương); anything else is held to what a page bears.</summary>
    private const int BetHistoryMostRows = 10;

    /// <summary>The games the history serves, by the name the client asks with ([H] MessageCardGameHandler.ts:143-144, GameIDLobby).</summary>
    private const string TaiXiuHistory = "vgmn_100";
    private const string MiniPokerHistory = "vgmn_199";
    private const string KimCuongHistory = "vgmn_202";
    private const string TrenDuoiHistory = "vgmn_206";

    private const string Win = "Win";
    private const string Lose = "Lose";
    private const string Draw = "Draw";
    private const string Running = "Running";

    private static void AddBetHistory(IServiceCollection services)
    {
        services.AddSingleton<TaiXiuBetHistoryStore>();
        services.AddSingleton(provider => new SlotHistoryStore(provider.GetRequiredService<Npgsql.NpgsqlDataSource>()));
        services.AddSingleton<TrenDuoiHistoryStore>();
    }

    private static async Task<object> BetHistoryAsync(HttpContext http, IIdentityService identity, CancellationToken ct)
    {
        var session = await identity.AuthenticateSessionAsync(SessionOf(http) ?? "", ct);
        if (session is null)
        {
            return Error(SessionEndedCode, IdentityMessages.SessionEnded);
        }

        var query = http.Request.Query;
        var take = int.TryParse(query["size"].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var size) ? Math.Clamp(size, 1, BetHistoryMostRows) : 6;
        var skip = int.TryParse(query["from"].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var from) ? Math.Clamp(from, 0, 1_000_000) : 0;
        var services = http.RequestServices;
        return query["game_id"].ToString() switch
        {
            TaiXiuHistory => await TaiXiuBetsAsync(services.GetRequiredService<TaiXiuBetHistoryStore>(), session.PlayerId, skip, take, ct),
            MiniPokerHistory => await SlotBetsAsync(services.GetRequiredService<SlotHistoryStore>(), session.PlayerId, MiniPokerMachine.Gid, skip, take, ct),
            // The generation-B Kim Cương is 202 to its client and runs as 2202 (docs/cong/go88/THIET-KE-SOCKET-MINI.md §3.1).
            KimCuongHistory => await SlotBetsAsync(services.GetRequiredService<SlotHistoryStore>(), session.PlayerId, SlotMachines.KimCuongAnyTwoGid, skip, take, ct),
            TrenDuoiHistory => await TrenDuoiBetsAsync(services.GetRequiredService<TrenDuoiHistoryStore>(), session.PlayerId, skip, take, ct),
            _ => new BetHistoryReply(Ok, OkCode, "", [], 0),
        };
    }

    private static async Task<BetHistoryReply> TaiXiuBetsAsync(TaiXiuBetHistoryStore store, long playerId, int skip, int take, CancellationToken ct)
    {
        var (items, count) = await store.ReadPageAsync(playerId, skip, take, ct);
        return new BetHistoryReply(Ok, OkCode, "", [.. items.Select(bet => new BetHistoryRow(
            new BetHistorySource(bet.Sid, bet.PlacedAt.ToUnixTimeMilliseconds(), bet.Stake, bet.Net, TaiXiuYourBet(bet), TicketOf(bet.Net)),
            new BetHistoryDice(bet.Dice.First, bet.Dice.Second, bet.Dice.Third)))], count);
    }

    /// <summary>
    /// Tài Xỉu's bet as the cell reads it: text it breaks at "Tổng đặt", "Nhận " and "Jackpot" (T097/LSCTXItem.ts:27-45). The original's
    /// wording has no source [SUY]: this one names each amount after its word, as the client formats money ("30,000",
    /// StringUtil.formatMoneyNumberWithColom).
    /// </summary>
    internal static string TaiXiuYourBet(TaiXiuBetLine bet)
    {
        var side = bet.Side == Side.Tai ? "Tài" : "Xỉu";
        var text = $"Tổng đặt {side} {Money(bet.Stake)} - Hoàn trả {Money(bet.Refund)} - Nhận {Money(bet.Payout)}";
        return bet.JackpotWon > 0 ? $"{text} - Jackpot {Money(bet.JackpotWon)}" : text;
    }

    private static async Task<BetHistoryReply> SlotBetsAsync(SlotHistoryStore store, long playerId, short gameId, int skip, int take, CancellationToken ct)
    {
        var machine = SlotMachines.Of(gameId) ?? throw new InvalidOperationException($"No machine runs the game {gameId}.");
        var (items, count) = await store.ReadHistoryAsync(playerId, gameId, take, skip, ct);
        return new BetHistoryReply(Ok, OkCode, "", [.. items.Select(spin =>
        {
            // What left the wallet (nothing for a free spin), and what the spin paid in all: its lines and its pop.
            var net = spin.Paid - spin.TotalBet;
            var symbols = JsonSerializer.Serialize(new SlotYourBet(machine.HistorySymbols(spin.Symbols)), Json);
            return new BetHistoryRow(new BetHistorySource(spin.SpinId, spin.At.ToUnixTimeMilliseconds(), spin.TotalBet, net, symbols, TicketOf(net)), null);
        })], count);
    }

    private static async Task<BetHistoryReply> TrenDuoiBetsAsync(TrenDuoiHistoryStore store, long playerId, int skip, int take, CancellationToken ct)
    {
        var (items, count) = await store.ReadPlayerSessionsAsync(playerId, take, skip, ct);
        return new BetHistoryReply(Ok, OkCode, "", [.. items.Select(line =>
        {
            var open = line.Status == 1;
            var net = open ? 0 : line.Net;
            return new BetHistoryRow(
                new BetHistorySource(line.SessionId, line.StartedAt.ToUnixTimeMilliseconds(), line.Stake, net, null, open ? Running : TicketOf(net)), null);
        })], count);
    }

    private static string TicketOf(long net) => net > 0 ? Win : net < 0 ? Lose : Draw;

    private static string Money(long amount) => amount.ToString("#,0", CultureInfo.InvariantCulture);
}
