using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json.Nodes;
using Games.Baccarat;
using Games.Baccarat.Live;
using Games.Baccarat.LongBao;
using Games.BauCua.Live;
using Games.RongHo.Live;
using Games.Roulette;
using Games.Roulette.Live;
using Games.Sicbo.Live;
using Games.TaiXiu.C5Jackpot;
using Games.XocDia.C5;
using Games.XocDia.C5Live;
using Platform.Core.Live;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using XocDiaGate = Games.XocDia.Gate;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The generation-B history of the eight C5 tables (docs/cong/THIET-KE-C5-DOI-B.md §2.9, C6): the page asks with its own id
/// (<c>game_id=lctp_*</c>, T075/SlotLSCView.ts:57-68) and its cell reads ONE gate a row — <c>Cược: &lt;gate&gt;</c> — and the row's own
/// money (T066/C5*BetHistoryItem.ts). So a row is one gate of one round (Q1): its stake, what that gate brought back priced by the rules
/// (<see cref="LiveSettlement.GateReturns"/>, the seats' own pricing) and its net; <c>total</c> counts (round, gate) pairs, what the page
/// count is drawn from (SlotLSCView.ts:111-123).
/// <list type="bullet">
/// <item>A settled round whose gates do not add up to what it returned is ONE row — the round's stake and net, its gates listed — at its
/// first gate, never a guess, with a warning that names the game and the round (<see cref="C5HistoryWarnings"/>). The page holding it is
/// that much shorter.</item>
/// <item>A round in play is "Running" (the cells' "Đang chờ kết quả"); a refunded one "Draw" (their "Hoà"), or "Cancel" at the two tables
/// drawn by the Sicbo cell (its "Huỷ", T066/C5SicboBigWinBetHistoryItem.ts:37-38) — its stake back, net 0.</item>
/// <item><c>current_result</c> only where a cell reads one: Sicbo's and Tài Xỉu Jackpot's dice, Xóc Đĩa's reds, Bầu Cua's faces,
/// Roulette's number and lucky numbers. Baccarat and Rồng Hổ read the result from the text alone.</item>
/// <item>A tip to the table's dealer is a row too (C6c), merged by time: "Tip" with "Tip &lt;amount&gt; to &lt;dealer&gt;" and the Dealer
/// round in <c>current_result.number</c> — what six cells read (T066/C5XocDiaBigWinBetHistoryItem.ts:75-81, 222-230 and the others,
/// §2.9). Roulette's cell has no branch for it and shows the raw words, without an error (T066/C5RouletteBetHistoryItem.ts:69-81).</item>
/// </list>
/// </summary>
internal static partial class SimmsJsonRest
{
    private const string Cancel = "Cancel";

    /// <summary>A tip's row status, as the C5 cells test it (T066/C5*BetHistoryItem.ts: <c>"Tip" == e.game_ticket_status</c>).</summary>
    private const string TipTicket = "Tip";

    /// <summary>The rules the money settled each table on: the same catalog, so a gate is priced here as it was paid.</summary>
    private static readonly LiveRulesCatalog C5Rules = new();

    /// <summary>
    /// The eight tables, by the id their page asks with ([G] T642/MessageCardGameHandler.ts:198-205, [H] T643/MessageCardGameHandler.ts
    /// the same ids).
    /// </summary>
    private static readonly FrozenDictionary<string, C5History> C5Histories = new Dictionary<string, C5History>
    {
        // Rồng Hổ: the cell draws the two cards from "Rồng (K♠)" and "Hổ (5♥)" (T066/C5RongHoBetHistoryItem.ts:157-181); the store keeps
        // the winning side alone (docs/HOP-DONG-RONG-HO-LIVE.md: no card in result_raw), so the cell draws none and the text says the side.
        ["lctp_dragontiger_314"] = new(RongHoLiveRules.Id, Draw, raw =>
            RongHoLiveGates.WinnerOf(raw) is { } winner ? new C5Result(RongHoLiveGates.WordOf(winner), null) : null),
        // Xóc Đĩa: "Kết quả: <face>" read against the cell's five faces, lower-cased (T066/C5XocDiaBigWinBetHistoryItem.ts:128-155, 179-181),
        // and the reds in current_result.result (:184-191).
        ["lctp_xocdia_77786"] = new(XocDiaC5LiveRules.Id, Draw, raw =>
            XocDiaC5Gates.TryReadReds(raw, out var reds)
                ? new C5Result(XocDiaC5Gates.Words(FaceOf(reds)), C5Json(new JsonObject { ["result"] = reds }))
                : null),
        // Sicbo: three digits in current_result.result (T066/C5SicboBigWinBetHistoryItem.ts:67-77); refunded = Cancel (:37-38).
        ["lctp_sicbo_77783"] = new(SicboLiveRules.Id, Cancel, raw => SicboLiveGates.DiceOf(raw) is { } dice ? Dice(dice.First, dice.Second, dice.Third) : null),
        // Bầu Cua: the faces by their English names in current_result.faces (T066/C5BauCuaBetHistoryItem.ts:9, 26-30, 38-46).
        ["lctp_baucua_77784"] = new(BauCuaLiveRules.Id, Draw, raw =>
            BauCuaLiveAnimals.DiceOf(raw) is { } dice
                ? new C5Result(
                    string.Join('-', BauCuaLiveAnimals.WordOf(dice.First), BauCuaLiveAnimals.WordOf(dice.Second), BauCuaLiveAnimals.WordOf(dice.Third)),
                    C5Json(new JsonObject
                    {
                        ["faces"] = new JsonArray(
                            BauCuaLiveAnimals.NameOf(dice.First), BauCuaLiveAnimals.NameOf(dice.Second), BauCuaLiveAnimals.NameOf(dice.Third)),
                    }))
                : null),
        // Baccarat and Long Bảo: the hands from "Nhà con (…)" and "Nhà cái (…)" (T066/C5BaccaratLongBaoBetHistoryItem.ts:120-173).
        ["lctp_baccarat_77778"] = new(BaccaratLiveRules.Id, Draw, raw => BaccaratLiveResult.TryRead(raw) is { } result ? Hands(result.Coup) : null),
        // Tài Xỉu Jackpot: drawn by the Sicbo cell, as Sicbo (T625/LSCAllItem.ts:184-191 lists it with the C5 tables).
        ["lctp_sicbo_77782"] = new(TaiXiuC5JackpotRules.Gid, Cancel, raw =>
            TaiXiuC5JackpotRules.TryReadDice(raw) is { } dice ? Dice(dice.First, dice.Second, dice.Third) : null),
        ["lctp_baccarat_77779"] = new(BaccaratLongBaoRules.Id, Draw, raw => BaccaratLongBaoResult.TryRead(raw) is { } result ? Hands(result.Coup) : null),
        // Roulette: the number and the lucky numbers, paid (straight:N = M, the whole return) in current_result (T066/C5RouletteBetHistoryItem.ts:14-43).
        ["lctp_roulette_77886"] = new(RouletteLiveRules.Id, Draw, RouletteResult),
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private static async Task<BetHistoryReply> C5BetsAsync(
        IServiceProvider services, string pageId, C5History table, long playerId, int skip, int take, CancellationToken ct)
    {
        var rules = C5Rules.RulesOf(table.Game) ?? throw new InvalidOperationException($"No live rules for game {table.Game}.");
        var page = await services.GetRequiredService<LivePlayerRoundReader>().ReadHistoryAsync(table.Game, playerId, skip, take, ct);
        var rows = new List<BetHistoryRow>(page.Rows.Count);
        foreach (var row in page.Rows)
        {
            if (row is LivePlayerTip tip)
            {
                rows.Add(TipRow(pageId, tip));
                continue;
            }

            var (round, gate) = (LivePlayerGate)row;
            var stake = round.Stakes[gate];
            switch (round.Status)
            {
                case LiveBetRoundStatus.Settled:
                    var result = round.ResultRaw is { } raw ? table.Result(raw) : null;
                    var returns = round is { ResultRaw: { } priced, Returned: { } returned }
                        ? LiveSettlement.GateReturns(rules, priced, round.Stakes, returned)
                        : null;
                    if (returns is null)
                    {
                        // Never a guess: the round once, at its first gate, as a whole.
                        if (gate == round.Stakes.Keys.Min())
                        {
                            services.GetRequiredService<C5HistoryWarnings>().GatesDoNotAddUp(table.Game, round.RoundId);
                            var net = round.Net ?? 0;
                            rows.Add(C5Row(pageId, round, [.. round.Stakes.Keys.Order()], rules, round.Stake, net, TicketOf(net), result));
                        }

                        continue;
                    }

                    var gateNet = returns[gate] - stake;
                    rows.Add(C5Row(pageId, round, [gate], rules, stake, gateNet, TicketOf(gateNet), result));
                    break;
                case LiveBetRoundStatus.Voided:
                    rows.Add(C5Row(pageId, round, [gate], rules, stake, 0, table.Voided, null));
                    break;
                default:
                    rows.Add(C5Row(pageId, round, [gate], rules, stake, 0, Running, null));
                    break;
            }
        }

        return new BetHistoryReply(Ok, OkCode, "", rows, page.Count);
    }

    /// <summary>
    /// A tip's row (C6c): what the cells read of it — "Tip", "Tip &lt;amount&gt; to &lt;dealer&gt;" (<c>/Tip \d+ to (.+)/</c>, the amount
    /// a plain integer: Bầu Cua names the gift by it), the Dealer round as <c>id</c> and <c>current_result.number</c>, and the amount as a
    /// loss (the cells show its absolute value; Bầu Cua and Roulette colour it as a loss). No stake: the cells write "0". No dealer or round
    /// known: left empty, never made up (the lead, 2026-12-15) — <c>id</c> 0 shows as nothing (<c>String(e.id || "")</c>).
    /// </summary>
    private static BetHistoryRow TipRow(string pageId, LivePlayerTip tip) => new(
        new BetHistorySource(
            tip.DealerSessionId ?? 0,
            tip.TippedAt.ToUnixTimeMilliseconds(),
            0,
            -tip.Amount,
            string.Create(CultureInfo.InvariantCulture, $"Tip {tip.Amount} to {tip.DealerName}"),
            TipTicket,
            C5Json(tip.DealerSessionId is { } number ? new JsonObject { ["number"] = number } : new JsonObject()),
            pageId),
        null);

    /// <summary>
    /// A row: "Cược: &lt;gate&gt;" — the cells' bet (T066/C5*BetHistoryItem.ts: <c>/Cược:\s*([^;…]+)/</c>) — and, settled, "; Kết quả: …".
    /// </summary>
    private static BetHistoryRow C5Row(
        string pageId, LivePlayerRound round, IReadOnlyList<short> gates, ILiveRules rules, long stake, long net, string ticket, C5Result? result)
    {
        var bet = "Cược: " + string.Join(", ", gates.Select(gate => C5GateWords(rules, gate)));
        var text = result is null ? bet : $"{bet}; Kết quả: {result.Words}";
        return new BetHistoryRow(
            new BetHistorySource(
                round.SessionId, round.FirstBetAt.ToUnixTimeMilliseconds(), stake, net, text, ticket, result?.Current, pageId),
            null);
    }

    /// <summary>
    /// A gate's words, the rules' own — but Roulette's straight bet, "Cược đơn (N)": the one shape its cell prices a lucky number by
    /// (T066/C5RouletteBetHistoryItem.ts:44-47, 63-66).
    /// </summary>
    private static string C5GateWords(ILiveRules rules, short gate) =>
        rules.GameId == RouletteLiveRules.Id && RouletteLiveGates.IsValid(gate) && RouletteLiveGates.InfoOf(gate) is { Group: GateGroup.Straight } straight
            ? $"Cược đơn ({straight.Numbers[0].ToString(CultureInfo.InvariantCulture)})"
            : rules.GateWords(gate);

    private static XocDiaGate FaceOf(int reds) => reds switch
    {
        4 => XocDiaGate.FourRed,
        3 => XocDiaGate.ThreeRed,
        2 => XocDiaGate.DoublePair,
        1 => XocDiaGate.ThreeWhite,
        _ => XocDiaGate.FourWhite,
    };

    private static C5Result Dice(int first, int second, int third) => new(
        string.Create(CultureInfo.InvariantCulture, $"{first}-{second}-{third}"),
        C5Json(new JsonObject { ["result"] = string.Create(CultureInfo.InvariantCulture, $"{first},{second},{third}") }));

    private static C5Result Hands(Coup coup) => new($"Nhà con ({Cards(coup.Player)}), Nhà cái ({Cards(coup.Banker)})", null);

    /// <summary>"K♠, 5♥": a rank A, 2-10, J, Q, K and a suit symbol, as the cell reads a card (T066/C5BaccaratLongBaoBetHistoryItem.ts:134-140).</summary>
    private static string Cards(IReadOnlyList<Card> cards) => string.Join(", ", cards.Select(card =>
        (card.Rank switch { 1 => "A", 11 => "J", 12 => "Q", 13 => "K", _ => card.Rank.ToString(CultureInfo.InvariantCulture) })
        + card.Suit switch { Suit.Heart => "♥", Suit.Diamond => "♦", Suit.Club => "♣", _ => "♠" }));

    private static C5Result? RouletteResult(string raw)
    {
        if (RouletteLiveResult.TryRead(raw) is not { } result)
        {
            return null;
        }

        var current = new JsonObject { ["result"] = result.Number };
        if (result.Lucky.Count > 0)
        {
            var multipliers = new JsonObject();
            foreach (var (number, multiplier) in result.Lucky.OrderBy(lucky => lucky.Key))
            {
                multipliers[string.Create(CultureInfo.InvariantCulture, $"straight:{number}")] = multiplier;
            }

            current["multipliers"] = multipliers;
        }

        return new C5Result(result.Number.ToString(CultureInfo.InvariantCulture), C5Json(current));
    }

    private static string C5Json(JsonObject value) => value.ToJsonString();

    /// <param name="Game">The table's gid.</param>
    /// <param name="Voided">A refunded row's ticket: "Draw", or "Cancel" where the Sicbo cell draws it.</param>
    /// <param name="Result">A settled round's result: its words and the cell's current_result; null when it cannot be read.</param>
    private sealed record C5History(short Game, string Voided, Func<string, C5Result?> Result);

    /// <param name="Words">What follows "Kết quả: ".</param>
    /// <param name="Current">The JSON string of current_result, or null where the cell reads none.</param>
    private sealed record C5Result(string Words, string? Current);
}

/// <summary>
/// The C5 history's warnings (docs/cong/THIET-KE-C5-DOI-B.md §2.9, Q1): a round whose gates do not add up to what it returned is shown as
/// one row and said here, naming the game and the round — at most one line a <see cref="Window"/>, the lines held back meanwhile counted
/// into the next. The game host's own throttle (LogThrottle) is internal to it; this is the API's.
/// </summary>
internal sealed partial class C5HistoryWarnings(TimeProvider time, ILogger<C5HistoryWarnings> logger)
{
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly Lock _lock = new();
    private bool _started;
    private long _nextAt;
    private long _heldBack;

    /// <summary>Says that <paramref name="roundId"/> of <paramref name="gameId"/> was shown whole, unless a line was written within the window.</summary>
    public void GatesDoNotAddUp(short gameId, long roundId)
    {
        long heldBack;
        lock (_lock)
        {
            var now = time.GetTimestamp();
            if (_started && now < _nextAt)
            {
                _heldBack++;
                return;
            }

            _started = true;
            _nextAt = now + (long)(Window.TotalSeconds * time.TimestampFrequency);
            heldBack = _heldBack;
            _heldBack = 0;
        }

        DoNotAddUp(logger, gameId, roundId, heldBack);
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "C5 history: the gates of round {RoundId} of game {GameId} do not add up to what it returned; shown as one row ({HeldBack} more held back)")]
    private static partial void DoNotAddUp(ILogger logger, short gameId, long roundId, long heldBack);
}
