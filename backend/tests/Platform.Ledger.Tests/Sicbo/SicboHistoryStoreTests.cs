using Games.Sicbo;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Sicbo;

/// <summary>
/// The reads behind Sicbo's history popups (docs/THIET-KE-SICBO.md §4.7), on real PostgreSQL as the runtime role: a round's
/// key never leaves before its result phase, the last bonus and the rounds since it, a player's settled rounds gate by gate,
/// and the top winners of a window. Expected amounts are worked out by hand from the rules image, never by the code under test.
/// </summary>
public sealed class SicboHistoryStoreTests(PostgresFixture fixture)
{
    private const int Tai = 3;
    private const int Xiu = 4;
    private const int DoubleTwo = 6;
    private const int AnyTriple = 11;
    private const int TwoAndFive = 25;
    private const int TotalNine = 44;

    private static readonly Dice TwoTwoFive = new(2, 2, 5);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- The last results ----

    [Fact]
    public async Task A_round_is_listed_with_its_key_only_once_its_result_phase_has_started_and_a_voided_or_open_one_never()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var history = new SicboHistoryStore(db.App, SicboVariants.TaiPhuGameId);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        // Round 1: frozen before its close and refunded; then its whole schedule passes. It has no result to show.
        var voided = await world.OpenAsync(lease, Draw(new Dice(1, 2, 3), null, 'v'), Ct);
        Assert.True(await world.Store.FreezeForVoidAsync(lease, voided.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, voided.Id, Ct));
        await world.ShiftAsync(voided.Id, TimeSpan.FromMinutes(2), Ct);

        // Round 2: open and betting — not listed.
        var round = await world.BettingAsync(lease, Draw(new Dice(6, 6, 5), new RoundBonus(32, 5), 'k'), Ct);
        await AssertNotListedAsync(history, 'v', 'k');

        // Closed, its result phase half a minute away (the round moved into the future after its close) — not listed.
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(-30), Ct);
        await AssertNotListedAsync(history, 'v', 'k');

        // Its result phase has started: listed, closed and not yet settled, with everything the client shows.
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(34), Ct);
        var listed = Assert.Single(await history.ReadLastResultsAsync(100, Ct));
        Assert.Equal(round.Gn, listed.Gn);
        Assert.Equal(new Dice(6, 6, 5), listed.Draw.Dice);
        Assert.Equal(Key('k'), listed.Draw.Key);
        Assert.Equal(await db.ScalarAsync<string>($"SELECT md5 FROM game.sicbo_round WHERE id = {round.Id}"), listed.Draw.Md5);
        Assert.Equal(await db.ScalarAsync<DateTime>($"SELECT opens_at FROM game.sicbo_round WHERE id = {round.Id}"), listed.OpensAt.UtcDateTime);
        Assert.Equal(new RoundBonus(32, 5), listed.LastBonus);
        Assert.Equal(1, listed.LastBonusCount);

        // Settled, it stays; the next round opens and is not listed beside it.
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(30), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(30), Ct);
        await world.OpenAsync(lease, Draw(TwoTwoFive, null, 'z'), Ct);
        Assert.Equal([round.Gn], (await history.ReadLastResultsAsync(100, Ct)).Select(r => r.Gn));
        await AssertNotListedAsync(history, 'v', 'z');
    }

    [Fact]
    public async Task Each_result_carries_the_last_bonus_at_or_before_it_and_the_rounds_since_counting_the_bonus_round_as_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var history = new SicboHistoryStore(db.App, SicboVariants.TaiPhuGameId);
        var start = DateTimeOffset.UtcNow - TimeSpan.FromHours(1);

        // Game numbers 1 to 8, a minute apart: a bonus at 2 (Tổng 9 ×5) and at 6 (Đôi 2 ×10); 4 voided; 9 open.
        for (var gn = 1; gn <= 8; gn++)
        {
            RoundBonus? bonus = gn switch
            {
                2 => new RoundBonus(TotalNine, 5),
                6 => new RoundBonus(DoubleTwo, 10),
                _ => null,
            };
            await InsertRoundAsync(db, gn, gn == 4 ? Ended.Voided : Ended.Settled, Draw(TwoTwoFive, bonus, (char)('a' + gn)), start + TimeSpan.FromMinutes(gn));
        }

        await InsertRoundAsync(db, 9, Ended.Open, Draw(TwoTwoFive, new RoundBonus(TwoAndFive, 88), 'q'), DateTimeOffset.UtcNow);

        // The newest four played rounds: 8, 7, 6 — the bonus of 6 — and 5, whose last bonus is 2's, before the four.
        var newest = await history.ReadLastResultsAsync(4, Ct);
        Assert.Equal(
            [
                (8L, new RoundBonus(DoubleTwo, 10), 3L),
                (7L, new RoundBonus(DoubleTwo, 10), 2L),
                (6L, new RoundBonus(DoubleTwo, 10), 1L),
                (5L, new RoundBonus(TotalNine, 5), 4L),
            ],
            newest.Select(r => (r.Gn, r.LastBonus!.Value, r.LastBonusCount)));

        // Every played round: 4 is not one, but it counts in the rounds since 2 (by game number); 1 has no bonus before it.
        var all = await history.ReadLastResultsAsync(100, Ct);
        Assert.Equal([8L, 7L, 6L, 5L, 3L, 2L, 1L], all.Select(r => r.Gn));
        Assert.Equal([3L, 2L, 1L, 4L, 2L, 1L, 0L], all.Select(r => r.LastBonusCount));
        Assert.Null(all[^1].LastBonus);
        Assert.Equal(new RoundBonus(TotalNine, 5), all[^2].LastBonus);
        Assert.Equal(Key((char)('a' + 8)), all[0].Draw.Key);
        Assert.DoesNotContain(all, r => r.Draw.Key == Key('q') || r.Draw.Key == Key((char)('a' + 4)));
    }

    // ---- A player's history ----

    [Fact]
    public async Task A_players_history_holds_its_settled_rounds_newest_first_each_gate_with_its_stake_and_what_it_returned()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var history = new SicboHistoryStore(db.App, SicboVariants.TaiPhuGameId);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.Players.PlayerAsync(1_000_000, Ct);
        var b = await world.Players.PlayerAsync(1_000_000, Ct);

        // Round 1: 2-2-5 with Tổng 9 ×10. A stakes Tài 10,000 and Tổng 9 3,000 in two requests — 2,000, then a Tổng 9
        // total of 3,000 (the client names totals) —; B Xỉu 5,000.
        var first = await world.BettingAsync(lease, Draw(TwoTwoFive, new RoundBonus(TotalNine, 10), 'a'), Ct);
        await world.BetAsync(first.Id, Ct, SicboWorld.Request(a, 1, (Tai, 10_000), (TotalNine, 2_000)), SicboWorld.Request(b, 1, (Xiu, 5_000)));
        await world.BetAsync(first.Id, Ct, SicboWorld.Request(a, 2, (TotalNine, 3_000)));
        await SettleAsync(world, lease, first.Id);

        // Round 2: 1-1-1. A stakes Bão bất kỳ 1,000 and Xỉu 2,000 (a triple loses it).
        var second = await world.BettingAsync(lease, Draw(new Dice(1, 1, 1), null, 'b'), Ct);
        await world.BetAsync(second.Id, Ct, SicboWorld.Request(a, 1, (AnyTriple, 1_000), (Xiu, 2_000)));
        await SettleAsync(world, lease, second.Id);

        // Round 3: A bets, and the round is not settled — not in its history.
        var third = await world.BettingAsync(lease, Draw(TwoTwoFive, null, 'c'), Ct);
        await world.BetAsync(third.Id, Ct, SicboWorld.Request(a, 1, (Tai, 1_000)));

        var page1 = await history.ReadPlayerHistoryAsync(a.Id, 0, 1, Ct);
        Assert.Equal(2, page1.Total);
        var newest = Assert.Single(page1.Rounds);
        Assert.Equal(second.Gn, newest.Gn);
        Assert.Equal(new Dice(1, 1, 1), newest.Draw.Dice);
        // Bão bất kỳ 1,000 × 31 = 31,000; Xỉu lost.
        Assert.Equal([new SicboGateResult(Xiu, 2_000, 0), new SicboGateResult(AnyTriple, 1_000, 31_000)], newest.Gates);
        Assert.Equal((3_000L, 31_000L, 28_000L), (newest.Stake, newest.Returned, newest.Net));

        var page2 = await history.ReadPlayerHistoryAsync(a.Id, 1, 1, Ct);
        Assert.Equal(2, page2.Total);
        var older = Assert.Single(page2.Rounds);
        Assert.Equal(first.Gn, older.Gn);
        Assert.Equal(Key('a'), older.Draw.Key);
        Assert.Equal(new RoundBonus(TotalNine, 10), older.Draw.Bonus);
        // Tài lost (a total of 9); Tổng 9 3,000 × 7 × 10 = 210,000. B's Xỉu is not A's.
        Assert.Equal([new SicboGateResult(Tai, 10_000, 0), new SicboGateResult(TotalNine, 3_000, 210_000)], older.Gates);
        Assert.Equal((13_000L, 210_000L, 197_000L), (older.Stake, older.Returned, older.Net));
        Assert.Equal([-10_000L, 207_000L], older.Gates.Select(g => g.Net));

        var past = await history.ReadPlayerHistoryAsync(a.Id, 2, 1, Ct);
        Assert.Equal(2, past.Total);
        Assert.Empty(past.Rounds);

        Assert.Equal([second.Gn, first.Gn], (await history.ReadPlayerHistoryAsync(a.Id, 0, 10, Ct)).Rounds.Select(r => r.Gn));
        var other = await history.ReadPlayerHistoryAsync(b.Id, 0, 10, Ct);
        Assert.Equal(1, other.Total);
        Assert.Equal([new SicboGateResult(Xiu, 5_000, 10_000)], Assert.Single(other.Rounds).Gates);
    }

    // ---- The top winners ----

    [Fact]
    public async Task The_top_winners_are_the_positive_nets_of_the_rounds_settled_within_the_window_best_first_without_test_accounts()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var history = new SicboHistoryStore(db.App, SicboVariants.TaiPhuGameId);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.Players.PlayerAsync(1_000_000, Ct);
        var b = await world.Players.PlayerAsync(1_000_000, Ct);
        var c = await world.Players.PlayerAsync(1_000_000, Ct);
        var d = await world.Players.PlayerAsync(1_000_000, Ct);
        var tester = await world.Players.PlayerAsync(1_000_000, Ct);
        // A test account is one of the harness's: its name says so (V011's check).
        await using (var mark = db.Admin.CreateCommand(
            $"UPDATE identity.player SET username = 'e2e' || lpad(id::text, 9, '0'), is_test_account = true WHERE id = {tester.Id}"))
        {
            Assert.Equal(1, await mark.ExecuteNonQueryAsync(Ct));
        }

        // Round 1: 2-2-5 (Xỉu). A Xỉu 10,000: +10,000. C Xỉu 50,000: +50,000.
        var first = await world.BettingAsync(lease, Draw(TwoTwoFive, null, 'a'), Ct);
        await world.BetAsync(first.Id, Ct, SicboWorld.Request(a, 1, (Xiu, 10_000)), SicboWorld.Request(c, 1, (Xiu, 50_000)));
        await SettleAsync(world, lease, first.Id);

        // Round 2: 6-6-5 (Tài). A Tài 10,000: +10,000. B Tài 1,000 and Xỉu 5,000: −4,000. C Xỉu 1,000: −1,000.
        // D Tài 2,000: +2,000. The test account Tài 100,000: +100,000, in nobody's ranking.
        var second = await world.BettingAsync(lease, Draw(new Dice(6, 6, 5), null, 'b'), Ct);
        await world.BetAsync(
            second.Id,
            Ct,
            SicboWorld.Request(a, 1, (Tai, 10_000)),
            SicboWorld.Request(b, 1, (Tai, 1_000), (Xiu, 5_000)),
            SicboWorld.Request(c, 1, (Xiu, 1_000)),
            SicboWorld.Request(d, 1, (Tai, 2_000)),
            SicboWorld.Request(tester, 1, (Tai, 100_000)));
        await SettleAsync(world, lease, second.Id);

        // A window that starts after round 2 opened and before it was settled: round 2 is in it, round 1 is not.
        var secondOpened = new DateTimeOffset(await db.ScalarAsync<DateTime>($"SELECT opens_at FROM game.sicbo_round WHERE id = {second.Id}"), TimeSpan.Zero);
        var later = await history.ReadTopWinnersAsync(secondOpened + TimeSpan.FromMilliseconds(1), DateTimeOffset.UtcNow + TimeSpan.FromHours(1), 10, Ct);
        Assert.Equal([(a.Id, $"name{a.Id}", 10_000L), (d.Id, $"name{d.Id}", 2_000L)], later.Select(w => (w.PlayerId, w.DisplayName, w.Net)));

        // A window that starts between round 1's settlement and round 2's opening: round 1 opened before it — the newest that
        // did — and was settled before it too: not in it.
        var firstSettled = new DateTimeOffset(await db.ScalarAsync<DateTime>($"SELECT settled_at FROM game.sicbo_round WHERE id = {first.Id}"), TimeSpan.Zero);
        Assert.True(firstSettled < secondOpened);
        var between = await history.ReadTopWinnersAsync(firstSettled + TimeSpan.FromMilliseconds(1), DateTimeOffset.UtcNow + TimeSpan.FromHours(1), 10, Ct);
        Assert.Equal([(a.Id, 10_000L), (d.Id, 2_000L)], between.Select(w => (w.PlayerId, w.Net)));

        // Both rounds: C 49,000, A 20,000, D 2,000; B is down 4,000.
        var both = await history.ReadTopWinnersAsync(DateTimeOffset.UtcNow - TimeSpan.FromHours(1), DateTimeOffset.UtcNow + TimeSpan.FromHours(1), 10, Ct);
        Assert.Equal([(c.Id, 49_000L), (a.Id, 20_000L), (d.Id, 2_000L)], both.Select(w => (w.PlayerId, w.Net)));
        Assert.Equal([c.Id], (await history.ReadTopWinnersAsync(DateTimeOffset.UtcNow - TimeSpan.FromHours(1), DateTimeOffset.UtcNow + TimeSpan.FromHours(1), 1, Ct)).Select(w => w.PlayerId));

        // A window that ends before round 2 opened: round 1 alone.
        var earlier = await history.ReadTopWinnersAsync(DateTimeOffset.UtcNow - TimeSpan.FromHours(1), secondOpened, 10, Ct);
        Assert.Equal([(c.Id, 50_000L), (a.Id, 10_000L)], earlier.Select(w => (w.PlayerId, w.Net)));
    }

    // ---- Helpers ----

    private static string Key(char c) => new(c, Commitment.KeyLength);

    private static RoundDraw Draw(Dice dice, RoundBonus? bonus, char key) => new(dice, bonus, Commitment.KeyROf(dice), Key(key));

    [Fact]
    public async Task A_crowd_pool_is_never_a_top_winner()
    {
        // P7c: a crowd pool (kind 3) bets the house's money — on no list of winners, Sicbo's included.
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var history = new SicboHistoryStore(db.App, SicboVariants.TaiPhuGameId);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.Players.PlayerAsync(1_000_000, Ct);
        var pool = await world.Players.PlayerAsync(1_000_000, Ct);
        await using (var crowd = db.Admin.CreateCommand($"UPDATE identity.player SET kind = 3 WHERE id = {pool.Id}"))
        {
            Assert.Equal(1, await crowd.ExecuteNonQueryAsync(Ct));
        }

        await using (var pick = db.Admin.CreateCommand($"UPDATE identity.player SET avatar_id = 37 WHERE id = {a.Id}"))
        {
            Assert.Equal(1, await pick.ExecuteNonQueryAsync(Ct));
        }

        // 2-2-5 (Xỉu): A Xỉu 10,000: +10,000. The pool Xỉu 50,000: +50,000 — the best net, on nobody's list.
        var round = await world.BettingAsync(lease, Draw(TwoTwoFive, null, 'a'), Ct);
        await world.BetAsync(round.Id, Ct, SicboWorld.Request(a, 1, (Xiu, 10_000)), SicboWorld.Request(pool, 1, (Xiu, 50_000)));
        await SettleAsync(world, lease, round.Id);

        var top = await history.ReadTopWinnersAsync(DateTimeOffset.UtcNow - TimeSpan.FromHours(1), DateTimeOffset.UtcNow + TimeSpan.FromHours(1), 10, Ct);

        Assert.Equal([(a.Id, (short?)37)], top.Select(w => (w.PlayerId, w.AvatarId)));
    }

    private static async Task AssertNotListedAsync(SicboHistoryStore history, params char[] keys)
    {
        var results = await history.ReadLastResultsAsync(100, Ct);
        Assert.DoesNotContain(results, r => keys.Any(k => r.Draw.Key == Key(k)));
    }

    /// <summary>Closes the betting round, then settles it once its result has shown; its end then passes, so the next opens.</summary>
    private static async Task SettleAsync(SicboWorld world, SicboLease lease, long roundId)
    {
        await PassAsync(world.Db, TimeSpan.FromSeconds(32));
        Assert.True(await world.Store.CloseAsync(lease, roundId, Ct));
        await PassAsync(world.Db, TimeSpan.FromSeconds(26));
        Assert.True(await world.Store.SettleAsync(lease, roundId, Ct));
        await PassAsync(world.Db, TimeSpan.FromSeconds(30));
    }

    /// <summary>
    /// Time passes for EVERY round — all its instants, settled_at included, move <paramref name="span"/> into the past, and the
    /// lease's stamp with them — as the owner with the triggers off: the rounds keep the order the real ones have (the next
    /// opens after the last was settled), which the top winners' read relies on. (SicboWorld.ShiftAsync moves one round.)
    /// </summary>
    private static async Task PassAsync(TestDatabase db, TimeSpan span)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        string[] statements =
        [
            """
            UPDATE game.sicbo_round
               SET opens_at = opens_at - $1, betting_at = betting_at - $1, closes_at = closes_at - $1, reveals_at = reveals_at - $1,
                   settles_at = settles_at - $1, ends_at = ends_at - $1, closed_at = closed_at - $1, settled_at = settled_at - $1,
                   voided_at = voided_at - $1
            """,
            "UPDATE game.lease SET acquired_at = acquired_at - $1 WHERE game_id = 407",
        ];
        foreach (var statement in statements)
        {
            await using var update = new NpgsqlCommand(statement, connection, transaction);
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Interval, Value = span });
            await update.ExecuteNonQueryAsync(Ct);
        }

        await transaction.CommitAsync(Ct);
    }

    private enum Ended
    {
        Open,
        Settled,
        Voided,
    }

    /// <summary>A round written whole by the owner — its schedule from <paramref name="opensAt"/>, as V014's checks require.</summary>
    private static async Task InsertRoundAsync(TestDatabase db, long gn, Ended ended, RoundDraw draw, DateTimeOffset opensAt)
    {
        await using var command = db.Admin.CreateCommand(
            """
            INSERT INTO game.sicbo_round (game_id, gn, status, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                          closed_at, settled_at, voided_at, die1, die2, die3, bonus_gate, bonus_multiplier, result_key, md5, key_r)
            SELECT 407, $1, $2, 1000, t, t + interval '5 s', t + interval '37 s', t + interval '40 s', t + interval '50 s', t + interval '58 s',
                   CASE WHEN $2 = 1 THEN NULL ELSE t + interval '37 s' END,
                   CASE WHEN $2 = 3 THEN t + interval '50 s' END,
                   CASE WHEN $2 = 4 THEN t + interval '38 s' END,
                   $4, $5, $6, $7, $8, $9, $10, $11
              FROM (SELECT $3::timestamptz AS t) AS v
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = gn });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = ended switch { Ended.Open => (short)1, Ended.Settled => (short)3, _ => (short)4 } });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = opensAt.ToUniversalTime() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)draw.Dice.First });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)draw.Dice.Second });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)draw.Dice.Third });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = draw.Bonus is { } gate ? (short)gate.GateId : DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = draw.Bonus is { } multiplier ? (short)multiplier.Multiplier : DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = draw.Key });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = draw.Md5 });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = draw.KeyR });
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }
}
