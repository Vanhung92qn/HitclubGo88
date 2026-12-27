using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Games.BauCua.Live;
using Games.LoDe;
using Games.XocDia.C5;
using Platform.Infrastructure.Games.LoDe;
using Platform.Infrastructure.Lobby;
using Platform.Protocol.Aviator.Classic;
using Platform.Protocol.BauCua.FourReels;
using BauCuaAnimal = Games.BauCua.Animal;
using XocDiaGate = Games.XocDia.Gate;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// How the all-games cell reads a row's detail, by the client's id of its game (G T625/LSCAllItem.ts:82-204, H T626 the same): which
/// <c>game_your_bet</c> the server sends, and whether a <c>current_result</c> goes with it (ticket C, C2b-2; docs/cong/go88/HOP-DONG-DANG-NHAP.md
/// §4.9). An id the cell does not read (not in allowShowGameYourBet, T607/RMCGameYourBetOK.ts:4-33, nor a C5 table) gets none: its "-".
/// </summary>
internal enum AllGamesCell
{
    /// <summary>Nothing sent: the cell writes "-" (the lead, plan C2b Q6 A).</summary>
    None,

    /// <summary>The lobby history's words, which the cell prints (LSCAllItem.ts:126-131, 161-165, 194-195).</summary>
    Text,

    /// <summary><c>{betlines, paylines}</c>: the cell counts them, "Đặt N Dòng, Trúng M Dòng." (:99-105).</summary>
    SpinLines,

    /// <summary><c>{pEOd, sessionId}</c>, a pop's <c>{sessionId}</c> (showDetailAviator, :248-263).</summary>
    Aviator,

    /// <summary><c>{r, pBS: [{bE, v}], tR}</c>, a pop's <c>{jpE, jpR, tR}</c> (convertDataXDJson, T625/LSCAllItemXD.ts:12-35).</summary>
    XocDia,

    /// <summary>The same shape, the animals (convertDataBCJson, T625/LSCAllItemBC.ts:12-35).</summary>
    BauCua,

    /// <summary>Bầu Cua Bonus's own history JSON (BauCuaBonusFormatHistory, G T010/BauCuaBonusUtils.ts:146-217).</summary>
    BauCuaBonus,

    /// <summary><c>{sessionId, currOdd}</c> and <c>aco</c>, the factor a session ended at (showDetailDaoVang, :256-273).</summary>
    DaoVang,

    /// <summary>A Lô Đề Siêu Tốc draw's tickets as the cell cuts them (:144-154).</summary>
    LoDe,

    /// <summary>A Plinko spin: <c>sm</c> and the figures the cell's other branch writes its own words from (showDetailPlinko, :347-386).</summary>
    Plinko,

    /// <summary>"Cược: …; Kết quả: …" and <c>current_result</c>, as the C5 tables' own history writes them (showDetailGameC5, :449-488).</summary>
    C5,
}

internal static partial class SimmsJsonRest
{
    /// <summary>The C5 tables by their gid: the history each one's own page answers with (<see cref="C5Histories"/>).</summary>
    private static FrozenDictionary<short, C5History> C5HistoriesByGame => C5ByGame.Tables;

    /// <summary>Built on first use: it reads <see cref="C5Histories"/>, a field of another part of this class, whose order of initialisation is none.</summary>
    private static class C5ByGame
    {
        internal static readonly FrozenDictionary<short, C5History> Tables = C5Histories.Values.ToFrozenDictionary(table => table.Game);
    }

    /// <summary>
    /// A row's <c>game_your_bet</c> and <c>current_result</c> as its cell reads them; nulls where the cell reads none, or where the line has
    /// not what the cell needs (a pop of a game whose cell names no pop): the cell's "-", never a guess.
    /// </summary>
    private static (string? YourBet, string? CurrentResult) AllGamesDetailOf(AllGamesLine line, AllGamesCell cell) => (cell, line.Detail) switch
    {
        (AllGamesCell.Text, _) => (AllGamesYourBet(line), null),
        (AllGamesCell.SpinLines, SpinLinesDetail spin) => (AllGamesJson(new JsonObject
        {
            ["betlines"] = new JsonArray([.. spin.Lines.Select(number => JsonValue.Create(number))]),
            ["paylines"] = new JsonArray([.. spin.PaidLines.Select(number => JsonValue.Create(number))]),
        }), null),
        (AllGamesCell.Aviator, CashOutDetail cashOut) => (AllGamesJson(new JsonObject
        {
            // The highest rate cashed out at; 0 when none was (the cell's "-"): one row a round (the lead, C2b Q4).
            ["pEOd"] = cashOut.BestRate is { } rate ? JsonValue.Create(AviatorClassicFrames.RateOf(rate)) : JsonValue.Create(0),
            ["sessionId"] = cashOut.Gn,
        }), null),
        // A pop's row: no pEOd, the cell's "Thắng hũ" (the lead, C2b Q5).
        (AllGamesCell.Aviator, PopDetail pop) => (AllGamesJson(new JsonObject { ["sessionId"] = pop.Gn }), null),
        (AllGamesCell.XocDia, GateStakesDetail round) => (GatesJson(line, round, XocDiaResultWords, gate => XocDiaC5Gates.Words((XocDiaGate)gate), gate => gate), null),
        (AllGamesCell.XocDia, PopDetail pop) => (PopJson(line, XocDiaC5Gates.Words((XocDiaGate)pop.Gate)), null),
        (AllGamesCell.BauCua, GateStakesDetail round) => (GatesJson(
            line, round, faces => [.. faces.Select(AnimalWord)], AnimalWord, gate => BauCuaFourReelsWire.EidOf(gate)), null),
        (AllGamesCell.BauCua, PopDetail pop) => (PopJson(line, AnimalWord(pop.Gate)), null),
        (AllGamesCell.BauCuaBonus, BauCuaBonusDetail bonus) => (BauCuaBonusYourBet(bonus.Round), null),
        (AllGamesCell.DaoVang, DaoVangDetail session) => (DaoVangYourBet(session.Session), null),
        (AllGamesCell.LoDe, LoDeTicketsDetail draw) => (LoDeTicketsText(draw.Tickets), null),
        (AllGamesCell.Plinko, PlinkoDetail spin) => (PlinkoYourBet(line, spin), null),
        (AllGamesCell.C5, LiveGatesDetail live) => C5Detail(line.Game, live),
        _ => (null, null),
    };

    /// <summary>
    /// A Plinko spin as its cell reads it (showDetailPlinko, G T625/LSCAllItem.ts:347-386, H T626 the same). The cell has two branches and
    /// this sends what both of them read:
    /// <list type="bullet">
    /// <item><c>sm</c>, the words the cell prints as they stand - the branch it takes while <c>plinkoConfig.isGYBUseFE</c> is off
    /// (T607/RMCPlinkoConfig.ts:3-7: off by default, and no <c>plinkoConfig</c> is sent).</item>
    /// <item>the figures the other branch writes its own words from: <c>b</c> the bet level, <c>nB</c> the balls (0 for the mini game a won
    /// "Thử Vận May" opened - the branch that says "Thử vận may" and reads <c>tWA</c> for won or lost), <c>mG.wA</c> and <c>mG.wALw</c> what
    /// the main game's bins and its lucky wheel paid, <c>tWA</c> what the spin paid in all, <c>mNs.mNG1</c> and <c>mNs.mNG2</c> a pay for
    /// every level of each mini game round ("Thắng Bonus" is their sum), and <c>jpa</c> the jackpot.</item>
    /// </list>
    /// </summary>
    private static string PlinkoYourBet(AllGamesLine line, PlinkoDetail spin)
    {
        var mini = spin.FirstMiniGame.Sum() + spin.SecondMiniGame.Sum();
        var json = new JsonObject
        {
            ["sm"] = AllGamesYourBet(line),
            ["b"] = spin.Stake,
            ["nB"] = spin.Balls,
            ["tWA"] = spin.BinsWon + spin.WheelWon + mini + spin.JackpotWon,
            ["mG"] = new JsonObject { ["wA"] = spin.BinsWon, ["wALw"] = spin.WheelWon },
        };
        if (spin.FirstMiniGame.Count > 0)
        {
            var rounds = new JsonObject { ["mNG1"] = PlinkoLevels(spin.FirstMiniGame) };
            if (spin.SecondMiniGame.Count > 0)
            {
                rounds["mNG2"] = PlinkoLevels(spin.SecondMiniGame);
            }

            json["mNs"] = rounds;
        }

        if (spin.JackpotWon > 0)
        {
            json["jpa"] = spin.JackpotWon;
        }

        return AllGamesJson(json);
    }

    /// <summary>One mini game round's levels, each with what it paid: what the cell adds up for its "Thắng Bonus" (:362-375).</summary>
    private static JsonArray PlinkoLevels(IReadOnlyList<long> levels) =>
        new([.. levels.Select(pay => new JsonObject { ["wA"] = pay })]);

    /// <summary>
    /// A gated round: <c>r</c> its result in words (none when voided), <c>pBS</c> each gate the player bet on in the client's order with its
    /// stake (<c>bE</c>, <c>v</c>), <c>tR</c> what came back — stake and win, or the stake refunded (the line's stake and net). A pop is a row
    /// of its own, so the round's row names none (the lead, C2b Q5 A).
    /// </summary>
    private static string GatesJson(
        AllGamesLine line, GateStakesDetail round, Func<IReadOnlyList<short>, IReadOnlyList<string>> result, Func<short, string> word, Func<short, int> order)
    {
        var json = new JsonObject();
        if (round.Faces.Count > 0)
        {
            json["r"] = new JsonArray([.. result(round.Faces).Select(text => JsonValue.Create(text))]);
        }

        json["pBS"] = new JsonArray([.. round.Bets.OrderBy(bet => order(bet.Gate)).Select(bet => new JsonObject { ["bE"] = word(bet.Gate), ["v"] = bet.Amount })]);
        json["tR"] = line.Stake + line.Net;
        return AllGamesJson(json);
    }

    /// <summary>A pop's row: the gate it popped on, and the share the player got, which is all the row moved ("Nổ hũ: …, Thắng hũ: …, Nhận: …").</summary>
    private static string PopJson(AllGamesLine line, string gate) => AllGamesJson(new JsonObject { ["jpE"] = gate, ["jpR"] = line.Net, ["tR"] = line.Net });

    /// <summary>Xóc Đĩa's four coins (1 white) as the cell's result: the parity, then the face — "Chẵn", "Sấp Đôi" (HOP-DONG-XOC-DIA.md §3).</summary>
    private static IReadOnlyList<string> XocDiaResultWords(IReadOnlyList<short> coins)
    {
        var whites = coins.Count(coin => coin == 1);
        var face = whites switch
        {
            0 => XocDiaGate.FourRed,
            1 => XocDiaGate.ThreeRed,
            2 => XocDiaGate.DoublePair,
            3 => XocDiaGate.ThreeWhite,
            _ => XocDiaGate.FourWhite,
        };
        return [XocDiaC5Gates.Words(whites % 2 == 0 ? XocDiaGate.Even : XocDiaGate.Odd), XocDiaC5Gates.Words(face)];
    }

    private static string AnimalWord(short gate) => BauCuaLiveAnimals.WordOf((BauCuaAnimal)gate);

    /// <summary>
    /// A Lô Đề draw's tickets, joined by "; " (the lead, C2b Q7 A). The cell cuts the FIRST ticket's "&lt;name&gt; đánh &lt;number&gt;
    /// &lt;stake&gt;, …, rate &lt;rate&gt;" into "&lt;name&gt; đánh 12 - 34, 10000/con, tỷ lệ thắng &lt;rate&gt;" (LSCAllItem.ts:144-154): the
    /// next ones are sent in that shape already, so every ticket reads alike. Money is a plain integer, since the cell strips every ".0"
    /// (:153); a rate is the pages' own (<see cref="Price.RateText"/>).
    /// </summary>
    private static string LoDeTicketsText(IReadOnlyList<LoDeTicketLine> tickets)
    {
        var text = new StringBuilder();
        for (var at = 0; at < tickets.Count; at++)
        {
            var (ticket, _, name) = tickets[at];
            // A number a ticket is charged per is an item of its own; a ticket of several numbers together (xiên) one item, "12-34-56".
            IReadOnlyList<string> numbers = BetKinds.CostsPerNumber(ticket.Kind) ? ticket.Numbers : [string.Join("-", ticket.Numbers)];
            var stake = ticket.UnitStake.ToString(CultureInfo.InvariantCulture);
            var rate = Price.RateText(ticket.Price.RateBp);
            if (at > 0)
            {
                text.Append("; ");
            }

            text.Append(name).Append(" đánh ");
            if (at == 0)
            {
                text.Append(string.Join(", ", numbers.Select(number => number + " " + stake))).Append(", rate ").Append(rate);
            }
            else
            {
                text.Append(string.Join(" - ", numbers.Select(number => number.Replace("-", " - ", StringComparison.Ordinal))))
                    .Append(", ").Append(stake).Append("/con, tỷ lệ thắng ").Append(rate);
            }
        }

        return text.ToString();
    }

    /// <summary>
    /// A C5 table's round as its own history writes a row (<see cref="C5Row"/>): "Cược: &lt;every gate bet&gt;" and, settled, "; Kết quả:
    /// …" with the table's <c>current_result</c> — one row a round, its gates listed (the round's line is the ledger's).
    /// </summary>
    private static (string? YourBet, string? CurrentResult) C5Detail(short game, LiveGatesDetail live)
    {
        if (!C5HistoriesByGame.TryGetValue(game, out var table))
        {
            return (null, null);
        }

        var rules = C5Rules.RulesOf(game) ?? throw new InvalidOperationException($"No live rules for game {game}.");
        var bet = "Cược: " + string.Join(", ", live.Gates.Select(gate => C5GateWords(rules, gate)));
        var result = live.ResultRaw is { } raw ? table.Result(raw) : null;
        return result is null ? (bet, null) : ($"{bet}; Kết quả: {result.Words}", result.Current);
    }

    private static string AllGamesJson(JsonObject value) => value.ToJsonString();
}
