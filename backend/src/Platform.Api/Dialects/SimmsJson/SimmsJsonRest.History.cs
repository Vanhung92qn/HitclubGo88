using System.Globalization;
using System.Text.Json;
using Games.Aviator.Classic;
using Games.Slots;
using Games.Slots.MiniPoker;
using Games.TaiXiu;
using Games.TaiXiu.Classic;
using Games.TaiXiu.LiveBigSmall;
using Games.TaiXiu.Md5;
using Games.XocDia.LiveSevenGates;
using Platform.Core.Identity;
using Platform.Core.Live;
using Platform.Core.Time;
using Platform.Infrastructure.Games.BatMon;
using Platform.Infrastructure.Games.HacHong;
using Platform.Infrastructure.Games.RussianRoulette;
using Platform.Infrastructure.Games.LongTu;
using Platform.Infrastructure.Games.TamHoa;
using Platform.Infrastructure.Games.BauCua.Bonus;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Plinko;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Games.TrenDuoi;
using Games.Aviator;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.DaoVang;
using Platform.Infrastructure.Lobby;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The generation-B bet history (Pha 3 step 7, C7a; docs/cong/go88/THIET-KE-SOCKET-MINI.md §3.5): the history button of Tài Xỉu, Tài Xỉu
/// MD5 (the lane's M3c), Mini Poker, Kim Cương and Trên Dưới, and of the gen-B Live games, Tài Xỉu Live and Xóc Đĩa Live
/// (docs/cong/go88/HOP-DONG-LIVE.md §5), and the eight C5 tables (one gate a row: SimmsJsonRest.C5History.cs). [H] T075/SlotLSCView.showData: <c>GET {bet_history_url}/?from=&amp;size=&amp;game_id=vgmn_N</c>, the session in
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
/// Contracts: HOP-DONG-TAI-XIU.md §6, HOP-DONG-TAI-XIU-MD5.md §8, HOP-DONG-MINI-SLOT.md §7.1, HOP-DONG-TREN-DUOI.md §7, HOP-DONG-LIVE.md §5.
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
    private const string TaiXiuLiveHistory = "vgmn_110";
    private const string XocDiaLiveHistory = "vgmn_109";

    private const string Win = "Win";
    private const string Lose = "Lose";
    private const string Draw = "Draw";
    private const string Running = "Running";

    /// <summary>Xóc Đĩa Live's rules: the gates' words, the clients' own.</summary>
    private static readonly XocDiaLiveSevenGatesRules XocDiaLiveRules = new();

    /// <summary>Tài Xỉu Live's rules: the gates' words, "Tài" and "Xỉu" as its cell writes them (T101/LSCTXLiveItem.ts:43).</summary>
    private static readonly TaiXiuLiveBigSmallRules TaiXiuLiveRules = new();

    private static void AddBetHistory(IServiceCollection services)
    {
        AddHistorySetting(services);
        services.AddSingleton<TaiXiuBetHistoryStore>();
        services.TryAddSingleton<SlotVirtualBoards>();
        services.AddSingleton(provider => new SlotHistoryStore(provider.GetRequiredService<Npgsql.NpgsqlDataSource>(), provider.GetRequiredService<SlotVirtualBoards>()));
        services.AddSingleton<TrenDuoiHistoryStore>();
        services.AddSingleton<TrenDuoiVirtualPops>();
        services.AddSingleton<PlinkoHistoryStore>();
        services.AddSingleton<PlinkoVirtualPops>();
        services.AddSingleton<LivePlayerRoundReader>();
        services.AddSingleton<C5HistoryWarnings>();
        services.TryAddSingleton<GameHistory>();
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
        object reply = query["game_id"].ToString() switch
        {
            TaiXiuHistory => await TaiXiuBetsAsync(
                services.GetRequiredService<TaiXiuBetHistoryStore>(), TaiXiuClassicGame.GameId, withRefunded: false, session.PlayerId, skip, take, ct),
            // A refunded round is a row of its own: the MD5 cell hides the dice of a row without them (T106/LSCTXItemMD5.ts:35-59).
            TaiXiuMd5History => await TaiXiuBetsAsync(
                services.GetRequiredService<TaiXiuBetHistoryStore>(), TaiXiuMd5Game.GameId, withRefunded: true, session.PlayerId, skip, take, ct),
            MiniPokerHistory => await SlotBetsAsync(services.GetRequiredService<SlotHistoryStore>(), session.PlayerId, MiniPokerMachine.Gid, skip, take, ct),
            // The generation-B Kim Cương is 202 to its client and runs as 2202 (docs/cong/go88/THIET-KE-SOCKET-MINI.md §3.1).
            KimCuongHistory => await SlotBetsAsync(services.GetRequiredService<SlotHistoryStore>(), session.PlayerId, SlotMachines.KimCuongAnyTwoGid, skip, take, ct),
            // The generation-B Thần Tài is 204 to its client and runs as 2204 (SimmsJsonRest.BigSlotHistory.cs).
            ThanTaiHistory => await BigSlotBetsAsync(services.GetRequiredService<SlotHistoryStore>(), session.PlayerId, SlotMachines.ThanTaiWildPopsGid, skip, take, ct),
            // Tây Du Ký is 218 to its client and runs as 606 (SimmsJsonRest.BigSlotHistory.cs).
            TayDuKyHistory => await BigSlotBetsAsync(services.GetRequiredService<SlotHistoryStore>(), session.PlayerId, SlotMachines.TayDuKyGid, skip, take, ct),

            // Mèo Tài Lộc is 224 to its client and runs as 605: its rows carry the tumble (SimmsJsonRest.MeoTaiLocHistory.cs).
            MeoTaiLocHistory => await MeoTaiLocBetsAsync(services.GetRequiredService<SlotHistoryStore>(), session.PlayerId, skip, take, ct),
            TrenDuoiHistory => await TrenDuoiBetsAsync(services.GetRequiredService<TrenDuoiHistoryStore>(), session.PlayerId, skip, take, ct),
            // The gen-B Live games are 110 and 109 to their client and run as 2305 and 2306 (docs/cong/go88/HOP-DONG-LIVE.md §5).
            TaiXiuLiveHistory => await LiveBetsAsync(
                services.GetRequiredService<LivePlayerRoundReader>(), session.PlayerId, TaiXiuLiveBigSmallRules.Gid, skip, take, TaiXiuLiveRow, ct),
            XocDiaLiveHistory => await LiveBetsAsync(
                services.GetRequiredService<LivePlayerRoundReader>(), session.PlayerId, XocDiaLiveSevenGatesRules.Gid, skip, take, XocDiaLiveRow, ct),
            // Bầu Cua Bonus is 97 to its client and runs as 3012: a row a round, settled or refunded (SimmsJsonRest.BauCuaBonusHistory.cs).
            BauCuaBonusHistory => await BauCuaBonusBetsAsync(services.GetRequiredService<BauCuaBonusHistoryStore>(), session.PlayerId, skip, take, ct),
            // Bát Môn is 99 to its client and runs as 601: a row a round, settled or refunded (SimmsJsonRest.BatMonHistory.cs).
            BatMonHistory => await BatMonBetsAsync(services.GetRequiredService<BatMonHistoryStore>(), session.PlayerId, skip, take, ct),
            // Tam Hoa is 89 to its client and runs as 602: a row a round, settled or refunded (SimmsJsonRest.TamHoaHistory.cs).
            TamHoaHistory => await TamHoaBetsAsync(services.GetRequiredService<TamHoaHistoryStore>(), session.PlayerId, skip, take, ct),
            // Hắc Hồng is 88 to its client and runs as 610: a row a round, settled or refunded (SimmsJsonRest.HacHongHistory.cs).
            HacHongHistory => await HacHongBetsAsync(services.GetRequiredService<HacHongHistoryStore>(), session.PlayerId, skip, take, ct),
            // Cò Quay Nga is 98 to its client and runs as 611: a row a round, settled or refunded (SimmsJsonRest.RussianRouletteHistory.cs).
            RussianRouletteHistory => await RussianRouletteBetsAsync(
                services.GetRequiredService<RussianRouletteHistoryStore>(), services.GetRequiredService<BusinessCalendar>(), session.PlayerId, skip, take, ct),
            // Long Tu is "vgmn_203" to its client and runs as 612: a row a round, settled or refunded (SimmsJsonRest.LongTuHistory.cs).
            LongTuHistory => await LongTuBetsAsync(services.GetRequiredService<LongTuHistoryStore>(), session.PlayerId, skip, take, ct),
            // Aviator Classic is 221 to its client and runs as 2506: a row a bet of a round that ended (SimmsJsonRest.AviatorClassicHistory.cs).
            AviatorClassicHistory => await AviatorClassicBetsAsync(
                services.GetRequiredKeyedService<AviatorHistoryStore>(ClassicRules.GameId), session.PlayerId, skip, take, ct),
            // Đào Vàng is 230 to its client and runs as 607: a row a session that ended (SimmsJsonRest.DaoVangHistory.cs).
            DaoVangHistory => await DaoVangBetsAsync(services.GetRequiredService<DaoVangHistoryStore>(), session.PlayerId, skip, take, ct),
            // Plinko is 270 to its client and runs as 608: a row a spin, and a "Thử Vận May" that lost (SimmsJsonRest.PlinkoHistory.cs).
            PlinkoHistory => await PlinkoBetsAsync(services.GetRequiredService<PlinkoHistoryStore>(), session.PlayerId, skip, take, ct),
            // The eight C5 tables, one gate a row (docs/cong/THIET-KE-C5-DOI-B.md §2.9).
            var page when C5Histories.TryGetValue(page, out var c5) => await C5BetsAsync(services, page, c5, session.PlayerId, skip, take, ct),
            // The account popup's all-games tab: no game_id, no prefix (SlotLSCView.ts:62-68; ticket C, C2a, SimmsJsonRest.AllGamesHistory.cs).
            "" when string.IsNullOrEmpty(query["prefix"].ToString()) => await AllGamesBetsAsync(services, session.PlayerId, skip, take, ct),
            // Any other game, and the all-games "Live Casino" tab (prefix=lc, no game_id: SlotLSCView.ts:63-66; Q3, C6), an empty page.
            _ => new BetHistoryReply(Ok, OkCode, "", [], 0),
        };
        // 🔴 The ONE place a player's own history is cut (ticket 06 item 5, the lead's way C): the lines they asked to be left out, of every
        // game alike. Nothing is deleted, and no other reader of these rows is touched.
        return await HideOldAsync(services, session.PlayerId, skip, reply, ct);
    }

    /// <summary>
    /// A page without the lines the player asked to be left out of their own history (<see cref="HistoryWindowStore.CutAsync"/>): those
    /// placed at or before the cut. Every one of these pages is newest-first (the stores order by the round or the spin, descending), so a
    /// page that lost a line is the last one there is: its <c>total</c> becomes what the player has seen, which is what turns the "next page"
    /// button off (<c>totalPage = ceil(total / numItemPerPage)</c>, T075/SlotLSCView.ts:101-104, :127-134).
    /// </summary>
    private static async Task<object> HideOldAsync(IServiceProvider services, long playerId, int skip, object reply, CancellationToken ct)
    {
        if (await services.GetRequiredService<HistoryWindowStore>().CutAsync(playerId, ct) is not { } cut)
        {
            return reply;
        }

        var cutMs = cut.ToUnixTimeMilliseconds();
        return reply switch
        {
            BetHistoryReply bets when Kept(bets.Data, row => row.Source.CreatedTimeTs, cutMs) is { } kept =>
                bets with { Data = kept, Total = skip + kept.Count },
            AllGamesHistoryReply all when Kept(all.Data, row => row.Source.CreatedTimeTs, cutMs) is { } kept =>
                all with { Data = kept, Total = skip + kept.Count },
            _ => reply,
        };
    }

    /// <summary>The rows still shown, or null where every one of them is: the page then goes out as it was built.</summary>
    private static List<T>? Kept<T>(IReadOnlyList<T> rows, Func<T, long> placedAt, long cutMs)
    {
        var kept = rows.Where(row => placedAt(row) > cutMs).ToList();
        return kept.Count == rows.Count ? null : kept;
    }

    /// <summary>
    /// A page of Tài Xỉu's (or MD5's) rows. A row with dice has an empty <c>game_your_bet</c>: both cells draw their text and their dice in
    /// the same place (prefabs <c>contentLsc</c>, <c>contentLsc_portrait</c>, <c>contentLscMD5</c> of both clients: the text's label spans
    /// the dice at both widths), so the dice and "10\nXỉu" alone (T097/LSCTXItem.ts:27-28, 49-75; T106/LSCTXItemMD5.ts:26-27, 35-61). A row
    /// without dice — an MD5 round refunded whole — keeps its text (the lead of the portals, 2026-12-17, way A).
    /// </summary>
    private static async Task<BetHistoryReply> TaiXiuBetsAsync(
        TaiXiuBetHistoryStore store, short gameId, bool withRefunded, long playerId, int skip, int take, CancellationToken ct)
    {
        var (items, count) = await store.ReadPageAsync(gameId, withRefunded, playerId, skip, take, ct);
        return new BetHistoryReply(Ok, OkCode, "", [.. items.Select(bet => new BetHistoryRow(
            new BetHistorySource(
                bet.Sid, bet.PlacedAt.ToUnixTimeMilliseconds(), bet.Stake, bet.Net, bet.Dice is null ? TaiXiuYourBet(bet) : "", TicketOf(bet.Net)),
            bet.Dice is { } dice ? new BetHistoryDice(dice.First, dice.Second, dice.Third) : null))], count);
    }

    /// <summary>
    /// Tài Xỉu's bet as the cell reads it, sent only for a row without dice (<see cref="TaiXiuBetsAsync"/>): text it breaks at "Tổng đặt",
    /// "Nhận " and "Jackpot" (T097/LSCTXItem.ts:27-45). The original's wording has no source [SUY]: this one names each amount after its
    /// word, as the client formats money ("30,000", StringUtil.formatMoneyNumberWithColom).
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
        string? result = null;
        if (XocDiaLiveSevenGatesRules.TryReadReds(resultRaw, out var reds))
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
            result = $"Kết quả: {XocDiaLiveRules.GateWords((short)faces)} ({XocDiaLiveRules.GateWords((short)parity)})";
        }

        return LiveYourBet(stakes, XocDiaLiveRules.GateWords, voided, settled: result is not null, result);
    }

    /// <summary>
    /// Tài Xỉu Live's bet (2305, <c>vgmn_110</c>) as its cell shows it, word for word (T101/LSCTXLiveItem.ts:15-20, width 450 without
    /// <c>tsId</c>), in Xóc Đĩa Live's shape (the lead of the portals, L4d question 5): "Đặt Tài 10,000" — one side a round, the rules' — and,
    /// only when the row has no dice to show, a second line: a voided round's refund, or "Chờ kết quả". A settled round's dice are the cell's
    /// own (<c>result</c>, :22-43).
    /// </summary>
    /// <param name="stakes">The player's stakes on the round, by the rules' gate; at least one above 0.</param>
    /// <param name="settled">The round was settled on dice the rules read: the row carries them.</param>
    /// <param name="voided">The round was voided and every stake refunded.</param>
    internal static string TaiXiuLiveYourBet(IReadOnlyDictionary<short, long> stakes, bool settled, bool voided) =>
        LiveYourBet(stakes, TaiXiuLiveRules.GateWords, voided, settled, resultLine: null);

    /// <summary>
    /// The gen-B Live games' bet, one shape for both: what was staked — one gate by its name, two or more as their count and sum —, then a
    /// voided round's refund, the result line of a settled round (none where the cell shows the result itself), or "Chờ kết quả". Money as
    /// every history writes it (<see cref="Money"/>); never a "#".
    /// </summary>
    private static string LiveYourBet(
        IReadOnlyDictionary<short, long> stakes, Func<short, string> gateWords, bool voided, bool settled, string? resultLine)
    {
        ArgumentNullException.ThrowIfNull(stakes);
        var held = stakes.Where(stake => stake.Value > 0).OrderBy(stake => stake.Key).ToList();
        if (held.Count == 0)
        {
            throw new ArgumentException("A bet's row holds at least one gate.", nameof(stakes));
        }

        var total = held.Aggregate(0L, (sum, stake) => checked(sum + stake.Value));
        var staked = held.Count == 1
            ? $"Đặt {gateWords(held[0].Key)} {Money(total)}"
            : string.Create(CultureInfo.InvariantCulture, $"Đặt {held.Count} cửa: {Money(total)}");
        var outcome = voided ? $"Ván huỷ - Hoàn trả {Money(total)}" : settled ? resultLine : "Chờ kết quả";
        return outcome is null ? staked : staked + "\n" + outcome;
    }

    /// <summary>
    /// A page of the player's rounds of a gen-B Live game, newest first, those still in play among them (the cells say "Chờ kết quả"), each
    /// as <paramref name="rowOf"/> writes it. The player is the session's alone: the reader reads nobody else's round.
    /// </summary>
    private static async Task<BetHistoryReply> LiveBetsAsync(
        LivePlayerRoundReader reader, long playerId, short gameId, int skip, int take, Func<LivePlayerRound, BetHistoryRow> rowOf, CancellationToken ct)
    {
        var page = await reader.ReadAsync(gameId, playerId, skip, take, inPlayToo: true, ct);
        return new BetHistoryReply(Ok, OkCode, "", [.. page.Rounds.Select(rowOf)], page.Count);
    }

    /// <summary>A Tài Xỉu Live round: its dice once settled (the cell draws them and writes Tài or Xỉu), its bet as <see cref="TaiXiuLiveYourBet"/>.</summary>
    internal static BetHistoryRow TaiXiuLiveRow(LivePlayerRound round)
    {
        ArgumentNullException.ThrowIfNull(round);
        var dice = round.Status == LiveBetRoundStatus.Settled ? TaiXiuLiveBigSmallRules.TryReadDice(round.ResultRaw) : null;
        return new BetHistoryRow(
            LiveSourceOf(round, TaiXiuLiveYourBet(round.Stakes, dice is not null, round.Status == LiveBetRoundStatus.Voided)),
            dice is { } shown ? new BetHistoryDice(shown.First, shown.Second, shown.Third) : null);
    }

    /// <summary>
    /// A Xóc Đĩa Live round: never a <c>result</c> — its cell would read the dice of Tài Xỉu (T774/LSCXDLiveItem.ts:22-43) —, the result in
    /// its bet's text (<see cref="XocDiaLiveYourBet"/>).
    /// </summary>
    internal static BetHistoryRow XocDiaLiveRow(LivePlayerRound round)
    {
        ArgumentNullException.ThrowIfNull(round);
        return new BetHistoryRow(LiveSourceOf(round, XocDiaLiveYourBet(round.Stakes, round.ResultRaw, round.Status == LiveBetRoundStatus.Voided)), null);
    }

    /// <summary>
    /// The cell's fields of a Live round: the Dealer's round number (the "#" players see), when the player first bet on it, all it staked and
    /// the net — 0 while in play ("Running"), 0 for a refunded round (a draw: the stake came back whole).
    /// </summary>
    private static BetHistorySource LiveSourceOf(LivePlayerRound round, string yourBet)
    {
        var net = round.Net ?? 0;
        return new BetHistorySource(
            round.SessionId, round.FirstBetAt.ToUnixTimeMilliseconds(), round.Stake, net, yourBet, round.Net is null ? Running : TicketOf(net));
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
