using System.Collections.Frozen;
using Platform.Infrastructure.Lobby;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The generation-B all-games bet history (ticket C, C2a; docs/cong/go88/HOP-DONG-DANG-NHAP.md §4.9): the account popup's "Lịch sử cược" tab
/// (G T626/PopupUserInfo.ts:289-300, H T627) asks <c>GET {bet_history_url}/?from=N&amp;size=5</c> with no <c>game_id</c> and no <c>prefix</c>
/// (T075/SlotLSCView.ts:56-67), and draws each row with T625/LSCAllItem.ts:46-204 (Hitclub T626, the same contract). One row a round of the
/// player's that has ended in the last 24 hours, the newest 100 (<see cref="GameHistory.ReadAllGamesAsync"/>; the lead, 2026-12-18, plan C
/// Q4), with <c>total</c> the client's page count.
/// <list type="bullet">
/// <item><c>game_name</c> is never null — the cell calls <c>localeCompare</c> on it unguarded (LSCAllItem.ts:229-231) — and is the key
/// gameNameConvert turns into the game's name where it has one (G T606/GamePlayManager.ts:125-158, H :126-159), else the name itself
/// (getNameGame returns what it does not know, :975-977).</item>
/// <item><c>game_id</c> is the client's id of the game (GAMEID, G T642/MessageCardGameHandler.ts:127-205): the cell decides by it whether it
/// shows <c>game_your_bet</c> (allowShowGameYourBet, T607/RMCGameYourBetOK.ts:4-33) and how it reads it.</item>
/// <item><c>game_your_bet</c> as the game's cell reads it (<see cref="AllGamesCell"/>, ticket C, C2b-2): text, a JSON of its own, a Lô Đề
/// draw's tickets; with <c>current_result</c> for a C5 table. A game whose id the cell does not read gets none, and the cell says "-" (the
/// lead, plan C2b Q6 A).</item>
/// <item><c>amount_after</c>: the main balance right after the round; none for a table-stack card round, which moves none (the cell says
/// "-"; the lead, C2a Q-A).</item>
/// <item><c>game_ticket_status</c> Win, Lose or Draw by the net ("Hoà" at 0: a round that netted to nothing is a row — the lead, plan C Q5);
/// "Cancel" for a round voided and refunded, "REFUND" for a Tài Xỉu bet whose whole stake came back unmatched: the cell writes "Huỷ" for
/// either, in white, over the net (LSCAllItem.ts:74-77; the lead, C2b Q1, Q2). Its stake is what was put in; its net 0.</item>
/// </list>
/// </summary>
internal static partial class SimmsJsonRest
{
    /// <summary>The window the all-games history shows: the longest the client's own history settings name (T607/RMCDeleteLSCConfig.ts:5-7).</summary>
    private static readonly TimeSpan AllGamesWindow = TimeSpan.FromHours(24);

    /// <summary>Lô Đề Siêu Tốc MD5 (V680): its rows are named by their line, "Lô đề 1 phút", "Lô đề 3 phút", "Lô đề 5 phút".</summary>
    private const short LoDeMd5Game = 2303;

    /// <summary>
    /// The client's words of each game this wire serves, by its canonical id. A game played here and missing from this table would come out
    /// with no id and its server name (GenBAllGamesGuardTests holds every game of the switch to it).
    /// </summary>
    internal static FrozenDictionary<short, AllGamesGame> AllGamesGames => AllGamesTable.Games;

    /// <summary>Built on first use: it reads <see cref="C5Histories"/>, a field of another part of this class, whose order of initialisation is none.</summary>
    private static class AllGamesTable
    {
        internal static readonly FrozenDictionary<short, AllGamesGame> Games = new Dictionary<short, AllGamesGame>
        {
            // The minis and the jackpot games of the socket mini. GAMEID lines: G T642/MessageCardGameHandler.ts (Hitclub T643, the same).
            [100] = new("vgmn_100", Cell: AllGamesCell.Text),             // :146; the cell breaks the text at "Tổng đặt", "Nhận " (LSCAllItem.ts:126-128)
            [2100] = new("vgmn_101", "Tài Xỉu KCB", AllGamesCell.Text),   // :147; gameNameConvert :144; String(text) (LSCAllItem.ts:129-131)
            [199] = new("vgmn_199"),                                      // :143; JSON {betlines, paylines} (:99-104), not in allowShowGameYourBet
            [2202] = new("vgmn_202", Cell: AllGamesCell.SpinLines),       // :144; JSON {betlines, paylines} (LSCAllItem.ts:99-105)
            [2204] = new("vgs_204", Cell: AllGamesCell.SpinLines),        // :160; the same JSON
            [606] = new("vgs_218"),                                       // :142; not in allowShowGameYourBet
            [605] = new("vgmn_224"),                                      // :178; the cell writes "-" for this id (LSCAllItem.ts:158-160)
            [206] = new("vgmn_206", Cell: AllGamesCell.Text),             // :154; the default: text (LSCAllItem.ts:194-195, TableCell.getNewValueGYB)
            [607] = new("vgmn_230", Cell: AllGamesCell.DaoVang),         // :176; JSON {sessionId, currOdd, aco} (showDetailDaoVang, LSCAllItem.ts:141-143, 256-273)
            [2305] = new("vgmn_110", "Tài Xỉu Live", AllGamesCell.Text),  // :172; gameNameConvert :150; the default: text
            [2306] = new("vgmn_109", "Xóc Đĩa Live", AllGamesCell.Text),  // :173; gameNameConvert :149; the default: text
            [313] = new("sb_volta", Cell: AllGamesCell.Text),             // :185; String(text) (LSCAllItem.ts:161-165)
            [2506] = new("vgmn_221", Cell: AllGamesCell.Aviator),         // :175; JSON (showDetailAviator, LSCAllItem.ts:248-263)
            [2009] = new("vgcg_9", Cell: AllGamesCell.XocDia),            // :135; JSON (convertDataXD, T625/LSCAllItemXD.ts:5-36)
            [2012] = new("vgcg_14", Cell: AllGamesCell.BauCua),           // :155; JSON (convertDataBC, T625/LSCAllItemBC.ts:5-39)
            [3012] = new("vgmn_97", Cell: AllGamesCell.BauCuaBonus),      // :193; its own format (BauCuaBonusFormatHistory)
            [4012] = new("ktmn_5998", Cell: AllGamesCell.Text),          // T589/LobbyConstants.ts; no gameNameConvert key: the name is
                                                                          // HistoryWords'; in allowShowGameYourBet (RMCGameYourBetOK.ts:7)
                                                                          // with no case of its own, so the default: text (LSCAllItem.ts:193-195)
            [608] = new("vgs_270", Cell: AllGamesCell.Plinko),             // :179; its own JSON (showDetailPlinko, LSCAllItem.ts:347-386)
            [601] = new("vgmn_99"),                                       // :174; not in allowShowGameYourBet
            [602] = new("vgmn_89", "Tam Hoa"),                            // :197; gameNameConvert :156; not in allowShowGameYourBet
            [610] = new("vgmn_88"),                                       // :178; no gameNameConvert key: the name is HistoryWords'; not in allowShowGameYourBet
            [611] = new("vgmn_98"),                                       // :196; no gameNameConvert key: the name is HistoryWords'; not in allowShowGameYourBet
            [612] = new("vgmn_203"),                                      // :195; no gameNameConvert key: the name is HistoryWords'; not in allowShowGameYourBet
            [2303] = new("mn_1005", Cell: AllGamesCell.LoDe),             // V680:1, the lobby's tile; named by its line (gameNameConvert :153-155); a ticket's text (LSCAllItem.ts:144-154)
            [302] = new("vgld_1005", "Lotte", AllGamesCell.Text),       // :166; gameNameConvert Lotte (:154); no case of its own, so plain text (LSCAllItem.ts:201-203)
            [2415] = new("vgkn_1003"),                                    // :169; not in allowShowGameYourBet
            [609] = new("vgnb_1002", Cell: AllGamesCell.Text),            // :170; in allowShowGameYourBet (RMCGameYourBetOK.ts:16); the default: text
            [2422] = new("ktc_7994", "Xi Dach"),                          // :167; gameNameConvert :151; not in allowShowGameYourBet
            [620] = new("kts_9985", "TW:The Witcher"),                    // T589/LobbyConstants.ts:49; gameNameConvert :135; not in allowShowGameYourBet
            [621] = new("kts_9831"),                                      // T589/LobbyConstants.ts:61 (WUKONG); no gameNameConvert key: the name is HistoryWords'; not in allowShowGameYourBet
            [622] = new("kts_9906"),                                      // T589/LobbyConstants.ts:55 (MEOU); no gameNameConvert key: the name is HistoryWords'; not in allowShowGameYourBet
            [623] = new("kts_9848"),                                      // T589/LobbyConstants.ts:62 (LINHCHAUATTY), both portals; no gameNameConvert key: the name is HistoryWords'; not in allowShowGameYourBet
            [624] = new("kts_9998", "AKTV:An Khe Tra Vang"),              // T589/LobbyConstants.ts:21; gameNameConvert :129; not in allowShowGameYourBet
            [625] = new("kts_9999", "STTT:Son Tinh Thuy Tinh"),           // T589/LobbyConstants.ts:32; gameNameConvert :128 (Go88 :127); not in allowShowGameYourBet
            [627] = new("kts_9987"),                                      // T589/LobbyConstants.ts:51 (FIVEDRAGON), GAMEID T642:157; no gameNameConvert key: the name is HistoryWords'; not in allowShowGameYourBet
            [628] = new("kts_9991"),                                      // T589/LobbyConstants.ts; no gameNameConvert key: the name is HistoryWords'; not in allowShowGameYourBet
            [629] = new("kts_9968", "FortuneGong:FortuneGong"),         // T589/LobbyConstants.ts:52 (FORTUNE_GONG), GAMEID T642:171; gameNameConvert :141 (Hitclub :142); not in allowShowGameYourBet
            [630] = new("kts_9988", "AiCap:Bi Mat Cleopatra", AllGamesCell.Text), // T589/LobbyConstants.ts:46; gameNameConvert :134; IS in allowShowGameYourBet (T607/RMCGameYourBetOK.ts:13) and has no case of its own, so plain text (LSCAllItem.ts:194-195)
            [631] = new("kts_9710"),                                      // T589/LobbyConstants.ts:63; no gameNameConvert key: the name is HistoryWords'; not in allowShowGameYourBet
            [632] = new("kts_9697"),                                      // the lobby's own tile (no LobbyConstants line); no gameNameConvert key: the name is HistoryWords'; not in allowShowGameYourBet
            [633] = new("kts_9809"),                                      // not in LobbyConstants.ts at all: the id is the captured lobby's (go88 :2409, hitclub :1032); no gameNameConvert key: the name is HistoryWords'; not in allowShowGameYourBet
            [634] = new("kts_9775"),                                      // the lobby's tile (both captures, "Su Tu Ho Ve"); no gameNameConvert key: the name is HistoryWords'; not in allowShowGameYourBet
            [635] = new("gp-slot-aztec"),                                 // not in LobbyConstants.ts at all: the id is the captured lobby's (go88 :2418, hitclub :2454); no gameNameConvert key: the name is HistoryWords'; not in allowShowGameYourBet
            [2400] = new("ktf_1999", "TiPhuDaiDuong"),                    // :159; gameNameConvert :132; not in allowShowGameYourBet
            [2407] = new("ktrng_3998"),                                   // :163 (H T643 :161); no gameNameConvert key: the name is HistoryWords'; not in allowShowGameYourBet
            [2420] = new("ktrng_3997"),                                   // :166 (H T643 :164); no gameNameConvert key: the name is HistoryWords'; not in allowShowGameYourBet
            [2507] = new("ktrng_3919"),                                   // the lobby's tile (both captures): GAMEID has no line for it, nor gameNameConvert a key; not in allowShowGameYourBet
            [3407] = new("ktrng_3932"),                                   // :164 (H T643 :162); no gameNameConvert key: the name is HistoryWords'; not in allowShowGameYourBet
            // The card tables: none is in allowShowGameYourBet (the cell says "-").
            [2001] = new("vgcg_1"),                                       // :131
            [3001] = new("vgcg_11"),                                      // :137
            [2002] = new("vgcg_2"),                                       // :134
            [2004] = new("vgcg_4"),                                       // :130
            [2005] = new("vgcg_5"),                                       // :133 (table stack)
            [6] = new("vgcg_6"),                                          // :132 (table stack)
            [2007] = new("vgcg_7"),                                       // :129 (table stack)
            [2008] = new("vgcg_8"),                                       // :136
            [603] = new("vgcg_18"),                                       // :128
            [604] = new("vgcg_15"),                                       // :127
        }
            // The C5 tables, by the page their own history answers for (SimmsJsonRest.C5History.cs); their cells read JSON (showDetailGameC5).
            .Concat(C5Histories.Select(page => KeyValuePair.Create(page.Value.Game, new AllGamesGame(page.Key, Cell: AllGamesCell.C5))))
            .ToFrozenDictionary();
    }

    private static async Task<AllGamesHistoryReply> AllGamesBetsAsync(IServiceProvider services, long playerId, int skip, int take, CancellationToken ct)
    {
        var since = services.GetRequiredService<TimeProvider>().GetUtcNow() - AllGamesWindow;
        var page = await services.GetRequiredService<GameHistory>().ReadAllGamesAsync(playerId, since, skip, take, ct);
        return new AllGamesHistoryReply(Ok, OkCode, "", [.. page.Lines.Select(line => new AllGamesHistoryRow(AllGamesSourceOf(line)))], page.Total);
    }

    /// <summary>A round as the all-games cell reads it (LSCAllItem.ts:46-82).</summary>
    internal static AllGamesHistorySource AllGamesSourceOf(AllGamesLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var game = AllGamesGames.GetValueOrDefault(line.Game);
        var name = line.Game == LoDeMd5Game && line.Line is { } minutes
            ? $"Lô đề {minutes} phút"
            : game?.NameKey ?? line.Service;
        var (yourBet, current) = AllGamesDetailOf(line, game?.Cell ?? AllGamesCell.None);
        return new AllGamesHistorySource(
            line.Number,
            line.At.ToUnixTimeMilliseconds(),
            name,
            game?.ClientId,
            line.Stake,
            line.Net,
            line.BalanceAfter,
            TicketOf(line),
            yourBet,
            current);
    }

    /// <summary>A round's <c>game_ticket_status</c> (LSCAllItem.ts:71-79): "Cancel" voided, "REFUND" wholly refunded, else by its net.</summary>
    private static string TicketOf(AllGamesLine line) => line.End switch
    {
        HistoryEnd.Voided => Cancel,
        HistoryEnd.WhollyRefunded => Refund,
        _ => TicketOf(line.Net),
    };

    /// <summary>The round's text where the cell prints it: what was put in and, if told, the result — the lobby history's words.</summary>
    private static string AllGamesYourBet(AllGamesLine line) => line.Result is null ? line.Played : line.Played + ", Kết quả : " + line.Result;
}

/// <param name="ClientId">The client's id of the game (GAMEID): what the cell decides by.</param>
/// <param name="NameKey">The key gameNameConvert turns into the game's name; null where it has none (the server's name is sent).</param>
/// <param name="Cell">How the cell reads <c>game_your_bet</c> (and <c>current_result</c>) for this id: what is sent (<see cref="AllGamesCell"/>).</param>
internal sealed record AllGamesGame(string ClientId, string? NameKey = null, AllGamesCell Cell = AllGamesCell.None);
