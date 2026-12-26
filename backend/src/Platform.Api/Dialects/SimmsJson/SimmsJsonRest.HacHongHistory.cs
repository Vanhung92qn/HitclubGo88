using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Platform.Infrastructure.Games.HacHong;
using Platform.Protocol.HacHong;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// Hắc Hồng's bet history and ranking (docs/cong/go88/HOP-DONG-HAC-HONG.md §10): the game is 88 to its client and runs as 610.
/// <list type="bullet">
/// <item>History (C7a): its popup asks <c>GET {bet_history_url}/?from=&amp;size=6&amp;game_id=vgmn_88</c> (MCH:178; SLC:57-76) — one row a
/// round the player bet in, settled or refunded, newest first. Its cell reads the row's own keys (HBI:35-90) and shows a "chi tiết" button
/// only for a round that was played out; its detail panel parses <c>game_your_bet</c> (HBD:112-185): the hash and the round's string, the
/// three cards, and for each of the nine entries what was staked and what came back.</item>
/// <item>Ranking (C7c): <c>top/vgmn_88/daily/win</c> (HBX:25-38), the real players' net winnings of the rounds settled in the period, each
/// row <c>{fullname, total}</c> as its popup reads them (HBX:39-45) — not the other games' <see cref="TopRow"/>.</item>
/// </list>
/// </summary>
internal static partial class SimmsJsonRest
{
    /// <summary>Hắc Hồng: its client names the game "vgmn_88" (MCH:178) and its ranking popup asks for "vgmn_88" (HBX:25-28).</summary>
    private const string HacHongHistory = "vgmn_88";

    private static async Task<BetHistoryReply> HacHongBetsAsync(HacHongHistoryStore store, long playerId, int skip, int take, CancellationToken ct)
    {
        var page = await store.ReadPlayerHistoryAsync(playerId, skip, take, ct);
        return new BetHistoryReply(Ok, OkCode, "", [.. page.Rounds.Select(round => new BetHistoryRow(
            new BetHistorySource(
                round.Counter,
                round.FirstBetAt.ToUnixTimeMilliseconds(),
                round.Stake,
                round.Net,
                HacHongYourBet(round),
                round.Refunded ? Refund : TicketOf(round.Net)),
            null))], page.Total);
    }

    /// <summary>
    /// A round's <c>game_your_bet</c>, a JSON string (contract §10): <c>{sid, md5, rs: {t, d}, bs: [{eid, b, wm}], tB, tW, jpV?}</c> for a
    /// settled round — the hash it was committed to, its string and its three cards, the player's stake on each entry it bet on with what
    /// that entry gave back, the round's stake and return, and a jackpot share only when there was one (HBD:117-184: the panel writes
    /// <c>jpV</c> only if the key is there) —; <c>{sid, md5, bs}</c> for a refunded one, whose row shows no "chi tiết" button at all
    /// (HBI:78-88: a REFUND row hides it), so the panel never reads a round without <c>rs</c>. Every entry as the client's eid
    /// (<see cref="HacHongWire.EidOf"/>), which is the family's own number.
    /// </summary>
    internal static string HacHongYourBet(HacHongPlayerRound round)
    {
        ArgumentNullException.ThrowIfNull(round);
        var stakes = new JsonArray();
        foreach (var entry in round.Entries.OrderBy(entry => HacHongWire.EidOf(entry.Entry)))
        {
            stakes.Add(round.Refunded
                ? new JsonObject { ["eid"] = HacHongWire.EidOf(entry.Entry), ["b"] = entry.Stake }
                : new JsonObject { ["eid"] = HacHongWire.EidOf(entry.Entry), ["b"] = entry.Stake, ["wm"] = entry.Returned });
        }

        if (round.Cards is not { } cards || round.ResultText is not { } text)
        {
            return new JsonObject { ["sid"] = round.Counter, ["md5"] = round.Md5, ["bs"] = stakes }.ToJsonString();
        }

        var body = new JsonObject
        {
            ["sid"] = round.Counter,
            ["md5"] = round.Md5,
            ["rs"] = new JsonObject
            {
                ["t"] = text,
                ["d"] = new JsonArray([.. cards.Cards.Select(card => JsonValue.Create(card))]),
            },
            ["bs"] = stakes,
            ["tB"] = round.Stake,
            ["tW"] = round.Returned,
        };

        if (round.JackpotShare > 0)
        {
            body["jpV"] = round.JackpotShare;
        }

        return body.ToJsonString();
    }

    private static void AddHacHongHistory(IServiceCollection services) =>
        services.AddSingleton(provider => new HacHongHistoryStore(provider.GetRequiredService<Npgsql.NpgsqlDataSource>()));
}

/// <summary>Hắc Hồng's ranking reply: <see cref="TopReply"/>'s envelope, its rows <see cref="HacHongTopRow"/> (HBX:31-32 reads <c>code</c>, <c>data</c>).</summary>
internal sealed record HacHongTopReply(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("data")] IReadOnlyList<HacHongTopRow> Data);

/// <summary>A row of Hắc Hồng's ranking as T124/HHPopupBXH.ts:39-45 reads it: <c>e.fullname</c>, then <c>e.total</c>.</summary>
/// <param name="Fullname">The display name: never the login name.</param>
/// <param name="Total">The player's net winnings of the period; above 0.</param>
internal sealed record HacHongTopRow(
    [property: JsonPropertyName("fullname")] string Fullname,
    [property: JsonPropertyName("total")] long Total);
