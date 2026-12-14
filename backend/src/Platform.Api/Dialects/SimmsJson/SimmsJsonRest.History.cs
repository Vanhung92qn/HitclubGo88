using System.Globalization;
using System.Text.Json;
using Games.Slots;
using Games.Slots.MiniPoker;
using Games.TaiXiu;
using Games.TaiXiu.Classic;
using Games.TaiXiu.Md5;
using Games.XocDia.LiveSevenGates;
using Platform.Core.Identity;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Games.TrenDuoi;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The generation-B bet history (Pha 3 step 7, C7a; docs/cong/go88/THIET-KE-SOCKET-MINI.md §3.5): the history button of Tài Xỉu, Tài Xỉu
/// MD5 (the lane's M3c), Mini Poker, Kim Cương and Trên Dưới. [H] T075/SlotLSCView.showData: <c>GET {bet_history_url}/?from=&amp;size=&amp;game_id=vgmn_N</c>, the session in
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
/// Contracts: HOP-DONG-TAI-XIU.md §6, HOP-DONG-TAI-XIU-MD5.md §8, HOP-DONG-MINI-SLOT.md §7.1, HOP-DONG-TREN-DUOI.md §7.
/// </summary>
internal static partial class SimmsJsonRest
{
    /// <summary>The history's path; the client appends <c>/?from=…</c> to it.</summary>
    public const string BetHistoryPath = "/api/history/bets";

    /// <summary>The client's page is 6 (Mini Poker, Trên Dưới, Tài Xỉu), 4 or 5 (Kim Cương); anything else is held to what a page bears.</summary>
    private const int BetHistoryMostRows = 10;

    /// <summary>The games the history serves, by the name the client asks with ([H] MessageCardGameHandler.ts:143-144, GameIDLobby).</summary>
    private const string TaiXiuHistory = "vgmn_100";

    /// <summary>Tài Xỉu MD5: its window asks with GameReplace.TaiXiuMD5Variant.gameID (T105/TaiXiuMd5Controller.ts:535), "vgmn_101" unless
    /// gameReplaceConfig says otherwise — we never send it (MessageCardGameHandler.ts:147, T607/GameReplaceVariant.ts:62).</summary>
    private const string TaiXiuMd5History = "vgmn_101";
    private const string MiniPokerHistory = "vgmn_199";
    private const string KimCuongHistory = "vgmn_202";
    private const string TrenDuoiHistory = "vgmn_206";

    private const string Win = "Win";
    private const string Lose = "Lose";
    private const string Draw = "Draw";
    private const string Running = "Running";

    /// <summary>Xóc Đĩa Live's rules: the gates' words, the clients' own.</summary>
    private static readonly XocDiaLiveSevenGatesRules XocDiaLiveRules = new();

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
            TaiXiuHistory => await TaiXiuBetsAsync(
                services.GetRequiredService<TaiXiuBetHistoryStore>(), TaiXiuClassicGame.GameId, withRefunded: false, session.PlayerId, skip, take, ct),
            // A refunded round is a row of its own: the MD5 cell hides the dice of a row without them (T106/LSCTXItemMD5.ts:35-59).
            TaiXiuMd5History => await TaiXiuBetsAsync(
                services.GetRequiredService<TaiXiuBetHistoryStore>(), TaiXiuMd5Game.GameId, withRefunded: true, session.PlayerId, skip, take, ct),
            MiniPokerHistory => await SlotBetsAsync(services.GetRequiredService<SlotHistoryStore>(), session.PlayerId, MiniPokerMachine.Gid, skip, take, ct),
            // The generation-B Kim Cương is 202 to its client and runs as 2202 (docs/cong/go88/THIET-KE-SOCKET-MINI.md §3.1).
            KimCuongHistory => await SlotBetsAsync(services.GetRequiredService<SlotHistoryStore>(), session.PlayerId, SlotMachines.KimCuongAnyTwoGid, skip, take, ct),
            TrenDuoiHistory => await TrenDuoiBetsAsync(services.GetRequiredService<TrenDuoiHistoryStore>(), session.PlayerId, skip, take, ct),
            _ => new BetHistoryReply(Ok, OkCode, "", [], 0),
        };
    }

    private static async Task<BetHistoryReply> TaiXiuBetsAsync(
        TaiXiuBetHistoryStore store, short gameId, bool withRefunded, long playerId, int skip, int take, CancellationToken ct)
    {
        var (items, count) = await store.ReadPageAsync(gameId, withRefunded, playerId, skip, take, ct);
        return new BetHistoryReply(Ok, OkCode, "", [.. items.Select(bet => new BetHistoryRow(
            new BetHistorySource(bet.Sid, bet.PlacedAt.ToUnixTimeMilliseconds(), bet.Stake, bet.Net, TaiXiuYourBet(bet), TicketOf(bet.Net)),
            bet.Dice is { } dice ? new BetHistoryDice(dice.First, dice.Second, dice.Third) : null))], count);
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

    /// <summary>
    /// Xóc Đĩa Live's bet (2306, <c>vgmn_109</c>) as its cell shows it, word for word: the popup has no result column, so the result is in
    /// the text (T774/LSCXDLiveItem.ts:15-19; docs/cong/go88/HOP-DONG-LIVE.md §5, the lead of the portals, 2026-12-14). Two lines: what was
    /// staked — one gate by its name (T774/TableCellLSHXocDiaLive.ts:95-111), two or more as their count and sum, one line whatever the
    /// count —, then the result with Chẵn or Lẻ, a voided round's refund, or "Chờ kết quả" for a round not yet settled. Never a "#": the
    /// cell's detail button splits the text on it (:57-65). Both clients show every line up to 13 digits on two lines, at both widths of
    /// the cell (the client lane's Preview, 2026-12-14).
    /// </summary>
    /// <param name="stakes">The player's stakes on the round, by the rules' gate; at least one above 0.</param>
    /// <param name="resultRaw">The round's result as stored (the red coins, <c>"0"</c>..<c>"4"</c>), null while there is none.</param>
    /// <param name="voided">The round was voided and every stake refunded.</param>
    internal static string XocDiaLiveYourBet(IReadOnlyDictionary<short, long> stakes, string? resultRaw, bool voided)
    {
        ArgumentNullException.ThrowIfNull(stakes);
        var held = stakes.Where(stake => stake.Value > 0).OrderBy(stake => stake.Key).ToList();
        if (held.Count == 0)
        {
            throw new ArgumentException("A bet's row holds at least one gate.", nameof(stakes));
        }

        var total = held.Aggregate(0L, (sum, stake) => checked(sum + stake.Value));
        var staked = held.Count == 1
            ? $"Đặt {XocDiaLiveRules.GateWords(held[0].Key)} {Money(total)}"
            : string.Create(CultureInfo.InvariantCulture, $"Đặt {held.Count} cửa: {Money(total)}");
        string outcome;
        if (voided)
        {
            outcome = $"Ván huỷ - Hoàn trả {Money(total)}";
        }
        else if (XocDiaLiveSevenGatesRules.TryReadReds(resultRaw, out var reds))
        {
            var faces = reds switch
            {
                4 => XocDiaLiveSevenGate.FourRed,
                3 => XocDiaLiveSevenGate.ThreeRed,
                2 => XocDiaLiveSevenGate.DoublePair,
                1 => XocDiaLiveSevenGate.ThreeWhite,
                _ => XocDiaLiveSevenGate.FourWhite,
            };
            var parity = reds % 2 == 0 ? XocDiaLiveSevenGate.Even : XocDiaLiveSevenGate.Odd;
            outcome = $"Kết quả: {XocDiaLiveRules.GateWords((short)faces)} ({XocDiaLiveRules.GateWords((short)parity)})";
        }
        else
        {
            outcome = "Chờ kết quả";
        }

        return staked + "\n" + outcome;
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
