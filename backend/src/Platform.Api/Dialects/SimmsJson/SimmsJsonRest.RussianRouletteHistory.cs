using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Games.RussianRoulette;
using Platform.Core.Time;
using Platform.Infrastructure.Games.RussianRoulette;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// Russian Roulette's bet history and ranking (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §10): the game is 98 to its client and runs as 611.
/// <list type="bullet">
/// <item>History (C7a): its popup asks <c>GET {bet_history_url}/?from=&amp;size=6&amp;game_id=vgmn_98</c> (PMG:67; SlotLSCView) — one row a
/// round the player bet in, settled or refunded, newest first. 🔴 Its cell splits <c>created_time</c> before anything else, OUTSIDE its own
/// try (BHI:51-60 <c>created_time.split(" ")</c>), so a row without that field draws nothing at all — this game's rows carry it, and no
/// other game's cell reads it. Its cell parses <c>game_your_bet</c> (BHI:100-108), its detail reads the
/// same string again (BHD:86-138): the round, the hash, the string, each gate's stake and what came back on it, the jackpot share and the
/// whole stake.</item>
/// <item>Ranking (C7c): <c>top/vgmn_98/daily/win</c> (LBD:23-35), the real players' net winnings of the rounds settled in the period, each
/// row <c>{fullname, total}</c> as its popup reads them — not the other games' <see cref="TopRow"/>.</item>
/// </list>
/// </summary>
internal static partial class SimmsJsonRest
{
    /// <summary>Russian Roulette: its popup shows the history of "vgmn_98" (PMG:67) and its leaderboard asks for "vgmn_98" (LBD:23-35).</summary>
    private const string RussianRouletteHistory = "vgmn_98";

    private static async Task<BetHistoryReply> RussianRouletteBetsAsync(
        RussianRouletteHistoryStore store, BusinessCalendar calendar, long playerId, int skip, int take, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        var page = await store.ReadPlayerHistoryAsync(playerId, skip, take, ct);
        return new BetHistoryReply(Ok, OkCode, "", [.. page.Rounds.Select(round => new BetHistoryRow(
            new BetHistorySource(
                round.Counter,
                round.FirstBetAt.ToUnixTimeMilliseconds(),
                round.Stake,
                round.Net,
                RussianRouletteYourBet(round),
                round.Refunded ? Refund : TicketOf(round.Net),
                CreatedTime: RussianRouletteWhen(calendar, round.FirstBetAt)),
            null))], page.Total);
    }

    /// <summary>
    /// A row's <c>created_time</c>: "yyyy-MM-dd HH:mm:ss" of the business day's zone (CLAUDE.md rule 14). The cell takes it apart itself —
    /// the space parts the date from the clock, the hyphens part the date, which it then writes back as dd-MM-yyyy (BHI:51-60).
    /// </summary>
    internal static string RussianRouletteWhen(BusinessCalendar calendar, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        return calendar.LocalTimeOf(at).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// A round's <c>game_your_bet</c>, a JSON string (contract §10):
    /// <c>{sid, md5, rs: {d, t}, bs: [{eid, b, wm}], jpV, tB}</c> for a settled round — the hash its open published, the string it told, the
    /// player's stake on each gate it bet on and 🔴 <c>wm</c>, what came back ON THAT GATE, stake included (BHD:93 shows the gate's profit as
    /// <c>wm − b</c>), the jackpot share and the whole stake —; <c>{sid, pBS: [{eid, v}]}</c> for a refunded one, which never showed an
    /// outcome. Every gate is the client's own <c>eid</c>, in <see cref="Entries.All"/>'s order.
    /// </summary>
    internal static string RussianRouletteYourBet(RussianRoulettePlayerRound round)
    {
        ArgumentNullException.ThrowIfNull(round);
        if (round.Outcome is not { } outcome)
        {
            var refunded = new JsonArray();
            foreach (var gate in round.Gates)
            {
                refunded.Add(new JsonObject { ["eid"] = gate.Entry, ["v"] = gate.Stake });
            }

            return new JsonObject { ["sid"] = round.Counter, ["pBS"] = refunded }.ToJsonString();
        }

        var stakes = new JsonArray();
        foreach (var gate in round.Gates)
        {
            stakes.Add(new JsonObject
            {
                ["eid"] = gate.Entry,
                ["b"] = gate.Stake,
                ["wm"] = Paytable.ReturnOf(gate.Entry, gate.Stake, outcome),
            });
        }

        return new JsonObject
        {
            ["sid"] = round.Counter,
            ["md5"] = round.Md5,
            ["rs"] = new JsonObject
            {
                ["d"] = new JsonArray(outcome.Starter, outcome.Winner, outcome.Chamber),
                ["t"] = round.ResultText,
            },
            ["bs"] = stakes,
            ["jpV"] = round.JackpotShare,
            ["tB"] = round.Stake,
        }.ToJsonString();
    }

    private static void AddRussianRouletteHistory(IServiceCollection services) =>
        services.AddSingleton(provider => new RussianRouletteHistoryStore(provider.GetRequiredService<Npgsql.NpgsqlDataSource>()));
}

/// <summary>Russian Roulette's ranking reply: <see cref="TopReply"/>'s envelope, its rows <see cref="RussianRouletteTopRow"/> (LBD:31-35).</summary>
internal sealed record RussianRouletteTopReply(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("data")] IReadOnlyList<RussianRouletteTopRow> Data);

/// <summary>A row of Russian Roulette's leaderboard as T663/RRPopupLeaderboard.ts reads it: <c>fullname</c>, then <c>total</c>.</summary>
/// <param name="Fullname">The display name: never the login name.</param>
/// <param name="Total">The player's net winnings of the period; above 0.</param>
internal sealed record RussianRouletteTopRow(
    [property: JsonPropertyName("fullname")] string Fullname,
    [property: JsonPropertyName("total")] long Total);
