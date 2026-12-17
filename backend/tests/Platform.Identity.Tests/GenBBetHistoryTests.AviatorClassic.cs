using System.Globalization;
using System.Text;
using System.Text.Json;
using Games.Aviator;
using Games.Aviator.Classic;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Hosting;
using Platform.Ledger.Tests.Aviator;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// Aviator Classic's bet history (<c>vgmn_221</c>; docs/cong/go88/HOP-DONG-AVIATOR.md §10, §10.2) through the real API of a hitclub portal,
/// its rounds played through the real store of 2506: a row a bet of a round that ended — cashed out, lost or refunded —, none of a round
/// still being played; its <c>game_your_bet</c> the JSON string the cell parses unguarded (LCI:35-50). 🔴 Each row's <c>jackpot</c> is that
/// bet's own share of the pop: the player's share split between its bets by stake, the rows adding up to it to the coin. Its ranking
/// (§10.1): the business day the popup's picker asks, within today and the six days before, with the days on either side.
/// </summary>
public sealed partial class GenBBetHistoryTests
{
    private const short AviatorClassicGameId = ClassicRules.GameId;

    [Fact]
    public async Task Aviator_classic_s_history_is_a_row_a_bet_of_an_ended_round_each_with_its_own_share_of_the_pop()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "histavc01", "histshowav1");
        var other = await SignUpAsync(api, "histavc02", "histshowav2");
        var mine = await BettorAsync(api, me.PlayerId);
        var theirs = await BettorAsync(api, other.PlayerId);
        var world = await AviatorWorld.CreateAsync(api.Db, Ct, AviatorWorld.SignUpClosed, game: AviatorClassicGameId);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var start = await world.BalanceAsync(mine.Main, Ct);

        // A, popped: mine 100,000 by hand (lost at the crash, Classic's rule) and 200,000 at x1.50 (reached: paid), theirs 50,000 by hand.
        var popped = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(mine, 1, 100_000), Ct)).Refusal);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(mine, 2, 200_000, 150), Ct)).Refusal);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(theirs, 1, 50_000), Ct)).Refusal);
        Assert.Equal(JackpotPopAskResult.Asked, (await AviatorWorld.AskPopAsync(api.Db, Ct, AviatorClassicGameId)).Result);
        await world.ShiftAsync(popped.Id, TimeSpan.FromSeconds(12), Ct);
        Assert.True(await world.Store.CloseAsync(lease, popped.Id, Ct));
        Assert.True(await world.Store.FlyAsync(lease, popped.Id, new AviatorFlightDraw(500, 0), JackpotClose.Nothing, Ct));
        await world.ShiftAsync(popped.Id, TimeSpan.FromSeconds(100), Ct);
        await EndAviatorAsync(world, lease, popped.Id);

        // B, ordinary: mine 10,000 at x1.20, reached.
        var ordinary = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(mine, 1, 10_000, 120), Ct)).Refusal);
        await world.LiftAsync(lease, ordinary.Id, 150, cancellationToken: Ct);
        await EndAviatorAsync(world, lease, ordinary.Id);

        // C, refunded: mine 5,000 back.
        var refunded = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(mine, 1, 5_000), Ct)).Refusal);
        Assert.True(await world.Store.FreezeForDrainAsync(lease, refunded.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, refunded.Id, Ct));
        await world.ShiftAsync(refunded.Id, TimeSpan.FromSeconds(60), Ct);

        // D, taking bets: in no history yet.
        await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(mine, 1, 1_000), Ct)).Refusal);

        // The pool A popped, 50,000,000 and 350,000 x 6.5 %, shared by the core between the two players: 42,876,642.86 and 7,146,107.14,
        // the coin left to the larger remainder. Mine split between my two bets by stake: 14,292,214.33 and 28,584,428.67, the coin to
        // eid 2 — the same rule (contract §10.2).
        Assert.Equal(50_022_750, await api.Db.ScalarAsync<long>($"SELECT amount FROM game.jackpot_pop WHERE game_id = {AviatorClassicGameId}"));
        var myShare = await ShareAsync(api, me.PlayerId);
        Assert.Equal((42_876_643L, 7_146_107L), (myShare, await ShareAsync(api, other.PlayerId)));
        // The ledger paid it: A nets 0 (-100,000, +100,000), B +2,000, C 0, D -1,000 held.
        Assert.Equal(start + myShare + 2_000 - 1_000, await world.BalanceAsync(mine.Main, Ct));

        using var page = await HistoryAsync(client, me.Session, from: 0, size: 5, "vgmn_221");
        var (rows, total) = AssertPage(page);
        Assert.Equal(4, total);
        // Newest bet first.
        AssertAviatorRow(rows[0], refunded.Gn, 5_000, 0, "REFUND", $$"""{"sessionId":{{refunded.Gn}}}""");
        AssertAviatorRow(rows[1], ordinary.Gn, 10_000, 2_000, "Win", $$"""{"sessionId":{{ordinary.Gn}},"pEOd":1.2}""");
        AssertAviatorRow(rows[2], popped.Gn, 200_000, 100_000, "Win", $$"""{"sessionId":{{popped.Gn}},"pEOd":1.5,"jackpot":28584429}""");
        AssertAviatorRow(rows[3], popped.Gn, 100_000, -100_000, "Lose", $$"""{"sessionId":{{popped.Gn}},"jackpot":14292214}""");
        // 🔴 The rows of a round add up to the share the ledger paid, to the coin.
        Assert.Equal(myShare, JackpotOf(rows[2]) + JackpotOf(rows[3]));
        Assert.Equal(
            await api.Db.ScalarAsync<long>(
                $"SELECT floor(extract(epoch FROM placed_at) * 1000)::bigint FROM game.aviator_bet WHERE player_id = {me.PlayerId} AND round_id = {refunded.Id}"),
            rows[0].GetProperty("_source").GetProperty("created_time_ts").GetInt64());

        // A page of one, skipping one: the ordinary round's, the same total.
        using var second = await HistoryAsync(client, me.Session, from: 1, size: 1, "vgmn_221");
        var (secondRows, secondTotal) = AssertPage(second);
        Assert.Equal(4, secondTotal);
        Assert.Equal(ordinary.Gn, Assert.Single(secondRows).GetProperty("_source").GetProperty("id").GetInt64());

        // The other player's own: its one bet lost, the share whole.
        using var theirPage = await HistoryAsync(client, other.Session, from: 0, size: 5, "vgmn_221");
        var (theirRows, theirTotal) = AssertPage(theirPage);
        Assert.Equal(1, theirTotal);
        AssertAviatorRow(Assert.Single(theirRows), popped.Gn, 50_000, -50_000, "Lose", $$"""{"sessionId":{{popped.Gn}},"jackpot":7146107}""");
    }

    [Fact]
    public async Task Aviator_classic_s_ranking_is_the_business_day_its_picker_asks_within_the_last_seven_and_today_for_any_other()
    {
        // The last 00:00 in Vietnam (17:00Z) before now. Just before it, today is the business day it ends; at it, the next one.
        var now = TimeProvider.System.GetUtcNow();
        var midnight = new DateTimeOffset(now.UtcDateTime.Date.AddHours(17), TimeSpan.Zero);
        midnight = midnight > now ? midnight.AddDays(-1) : midnight;
        var today = DateOnly.FromDateTime(midnight.UtcDateTime);
        var clock = new SetClock(midnight.AddSeconds(-1));
        await using var api = await AviatorClassicApiAsync(clock);
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "histavr01", "histrankav1");
        var other = await SignUpAsync(api, "histavr02", "histrankav2");
        var mine = await BettorAsync(api, me.PlayerId);
        var theirs = await BettorAsync(api, other.PlayerId);
        var world = await AviatorWorld.CreateAsync(api.Db, Ct, AviatorWorld.SignUpClosed, game: AviatorClassicGameId);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        // Three rounds, all reached at their automatic rates, then laid on the days they test: the range's first day at noon, the last
        // two seconds of today, and the first instant of tomorrow.
        var first = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(mine, 1, 10_000, 120), Ct)).Refusal);
        await world.LiftAsync(lease, first.Id, 150, cancellationToken: Ct);
        await EndAviatorAsync(world, lease, first.Id);
        var late = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(mine, 1, 20_000, 110), Ct)).Refusal);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(theirs, 1, 1_000, 150), Ct)).Refusal);
        await world.LiftAsync(lease, late.Id, 200, cancellationToken: Ct);
        await EndAviatorAsync(world, lease, late.Id);
        var next = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(theirs, 1, 10_000, 130), Ct)).Refusal);
        await world.LiftAsync(lease, next.Id, 150, cancellationToken: Ct);
        await EndAviatorAsync(world, lease, next.Id);
        await EndedAtAsync(api.Db, first.Id, midnight.AddDays(-6).AddHours(-12));
        await EndedAtAsync(api.Db, late.Id, midnight.AddSeconds(-2));
        await EndedAtAsync(api.Db, next.Id, midnight);

        var mineAndTheirs = new[] { (me.PlayerId, "histrankav1", 2_000L), (other.PlayerId, "histrankav2", 500L) };
        // Today, asked or not: no next day; the round that ends at midnight is tomorrow's.
        await AssertDayRankedAsync(client, me.Session, null, today, null, today.AddDays(-1), mineAndTheirs);
        await AssertDayRankedAsync(client, me.Session, DayText(today), today, null, today.AddDays(-1), mineAndTheirs);
        // The range's first day: no day before it. A day of no round is still dated (the client hides an empty list's picker: A6).
        await AssertDayRankedAsync(client, me.Session, DayText(today.AddDays(-6)), today.AddDays(-6), today.AddDays(-5), null, (me.PlayerId, "histrankav1", 2_000L));
        await AssertDayRankedAsync(client, me.Session, DayText(today.AddDays(-3)), today.AddDays(-3), today.AddDays(-2), today.AddDays(-4));
        // 🔴 Out of the range, or not the client's form: today.
        foreach (var asked in new[] { DayText(today.AddDays(-7)), DayText(today.AddDays(1)), today.AddDays(-6).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) })
        {
            await AssertDayRankedAsync(client, me.Session, asked, today, null, today.AddDays(-1), mineAndTheirs);
        }

        // 🔴 Midnight in Vietnam, 17:00Z: tomorrow is today; the range's first day has left it.
        clock.Now = midnight;
        await AssertDayRankedAsync(client, me.Session, null, today.AddDays(1), null, today, (other.PlayerId, "histrankav2", 3_000L));
        await AssertDayRankedAsync(client, me.Session, DayText(today), today, today.AddDays(1), today.AddDays(-1), mineAndTheirs);
        await AssertDayRankedAsync(client, me.Session, DayText(today.AddDays(-6)), today.AddDays(1), null, today, (other.PlayerId, "histrankav2", 3_000L));
    }

    /// <summary>The ranking of <paramref name="asked"/>: every key the popup reads, the three of the picker always, the rows in order.</summary>
    private static async Task AssertDayRankedAsync(
        HttpClient client, string session, string? asked, DateOnly day, DateOnly? next, DateOnly? prev, params (long PlayerId, string Name, long Net)[] rows)
    {
        // As PXH:416, 461 sends it: the day appended as it is, unescaped; none on the first ask of a client without a picker's day.
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            new Uri("/api/history/top?type=turnover&from=0&size=20&gid=vgmn_221" + (asked is null ? "" : "&date=" + asked), UriKind.Relative))
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("X-TOKEN", session);
        using var reply = await ReadAsync(await client.SendAsync(request, Ct));
        var root = reply.RootElement;
        AssertKeys(root, "status", "code", "message", "data", "date", "next", "prev");
        Assert.Equal(
            ("OK", DayText(day), next is { } after ? DayText(after) : null, prev is { } before ? DayText(before) : null),
            (root.GetProperty("status").GetString(), root.GetProperty("date").GetString(), root.GetProperty("next").GetString(), root.GetProperty("prev").GetString()));
        var data = root.GetProperty("data").EnumerateArray().ToList();
        Assert.All(data, row => AssertKeys(row, "uid", "username", "fullname", "game_winlost"));
        Assert.Equal(
            rows.Select(row => ((string?)row.PlayerId.ToString(CultureInfo.InvariantCulture), (string?)row.Name, (string?)row.Name, row.Net)),
            data.Select(row => (row.GetProperty("uid").GetString(), row.GetProperty("username").GetString(), row.GetProperty("fullname").GetString(),
                row.GetProperty("game_winlost").GetInt64())));
    }

    private static string DayText(DateOnly day) => day.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    /// <summary>Every instant of a round that ended moved by the same span, so that it ended at <paramref name="endedAt"/> exactly.</summary>
    private static async Task EndedAtAsync(TestDatabase db, long roundId, DateTimeOffset endedAt)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using var update = new NpgsqlCommand(
            """
            UPDATE game.aviator_round AS r
               SET opens_at = r.opens_at + m.span, closes_at = r.closes_at + m.span, flies_at = r.flies_at + m.span, ends_at = r.ends_at + m.span,
                   closed_at = r.closed_at + m.span, flying_at = r.flying_at + m.span, crash_at = r.crash_at + m.span,
                   settled_at = r.settled_at + m.span, voided_at = r.voided_at + m.span
              FROM (SELECT $2 - coalesce(o.settled_at, o.voided_at) AS span FROM game.aviator_round AS o WHERE o.id = $1) AS m
             WHERE r.id = $1
            """,
            connection,
            transaction);
        update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = roundId });
        update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = endedAt.UtcDateTime });
        Assert.Equal(1, await update.ExecuteNonQueryAsync(Ct));
        await transaction.CommitAsync(Ct);
    }

    /// <summary>A hitclub portal's API on <paramref name="clock"/>: the business day it ranks is the clock's.</summary>
    private async Task<ApiOverDatabase> AviatorClassicApiAsync(TimeProvider clock) =>
        new(
            await fixture.CreateDatabaseAsync(),
            null,
            new Dictionary<string, string?> { [Portal.ConfigurationKey] = "hitclub", ["Identity:RegistrationOpen"] = "false" },
            s =>
            {
                s.AddSingleton<IPortalStampReader>(new HitclubStamp());
                s.AddSingleton(clock);
            });

    /// <summary>The API's clock, held where the test sets it.</summary>
    private sealed class SetClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>A row of Aviator Classic: every key the cell reads and no other (no <c>amount_after</c>: "-"), its round's number, the amounts, the bet.</summary>
    private static void AssertAviatorRow(JsonElement row, long gn, long stake, long net, string ticket, string yourBet)
    {
        AssertKeys(row, "_source");
        var source = row.GetProperty("_source");
        AssertKeys(source, "id", "created_time_ts", "game_stake", "game_winlost", "game_your_bet", "game_ticket_status");
        Assert.Equal(
            (gn, stake, net, ticket, yourBet),
            (source.GetProperty("id").GetInt64(), source.GetProperty("game_stake").GetInt64(), source.GetProperty("game_winlost").GetInt64(),
                source.GetProperty("game_ticket_status").GetString(), source.GetProperty("game_your_bet").GetString()));
    }

    private static long JackpotOf(JsonElement row)
    {
        using var yourBet = JsonDocument.Parse(row.GetProperty("_source").GetProperty("game_your_bet").GetString()!);
        return yourBet.RootElement.GetProperty("jackpot").GetInt64();
    }

    /// <summary>The player's share of 2506's pop, as the store wrote it and the ledger paid it.</summary>
    private static async Task<long> ShareAsync(ApiOverDatabase api, long playerId) =>
        await api.Db.ScalarAsync<long>(
            $"""
            SELECT s.won FROM game.jackpot_share AS s JOIN game.jackpot_pop AS p ON p.id = s.pop_id
             WHERE p.game_id = {AviatorClassicGameId} AND s.player_id = {playerId} AND s.wallet
            """);

    private static async Task EndAviatorAsync(AviatorWorld world, AviatorLease lease, long roundId)
    {
        await world.CrashAsync(lease, roundId, Ct);
        await world.ShiftAsync(roundId, TimeSpan.FromSeconds(60), Ct);
    }
}
