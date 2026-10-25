using System.Globalization;
using Games.TaiXiu;
using Npgsql;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Security;

/// <summary>
/// Attacks on a round's positions and bets through raw SQL, bypassing the store — by the RUNTIME role, whose column
/// privileges allow every one of these statements, and by the OWNER, whom no privilege stops (V009, review P5.6 round 1,
/// M-2). What a player was told when a round closed is what the settlement pays: the database itself must refuse to
/// rewrite it, and refuse any position or bet written into a round that is no longer open. Every refusal is checked
/// twice: the error, and that no row changed.
/// </summary>
public sealed class RoundBypassTests(PostgresFixture fixture)
{
    /// <summary>A row written into, or changed in, a round that is not open.</summary>
    private const string NotOpen = "GAM03";

    /// <summary>A value that never changes — or a stored outcome — was rewritten.</summary>
    private const string Final = "GAM04";

    private static readonly Dice Thirteen = new(2, 5, 6);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// The finding itself: a closed round, winner told 9,900 and loser 0; one statement of the runtime role swaps them.
    /// Every sum of the round stays what it was — the escrow brake and the reconciler's totals would both let it through,
    /// and the loser would be paid.
    /// </summary>
    [Fact]
    public async Task The_runtime_role_cannot_swap_a_closed_rounds_payouts_between_winner_and_loser()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await ReachAsync(db, RoundStatus.Closed);
        var before = await RowsAsync(db, played.RoundId);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(
            db.App, $"UPDATE game.round_player SET payout = 9900 - payout, rake = 100 - rake WHERE round_id = {played.RoundId}"));

        Assert.Equal(Final, refused.SqlState);
        Assert.Equal(before, await RowsAsync(db, played.RoundId));
        Assert.True(await played.World.Store.SettleAsync(played.Lease, played.RoundId, Ct));
        Assert.Equal(10_000 - 5_000 + 9_900, await played.World.BalanceAsync(played.Tai.Main, Ct));
        Assert.Equal(10_000 - 5_000, await played.World.BalanceAsync(played.Xiu.Main, Ct));
    }

    public static TheoryData<bool, RoundStatus, string> RewritesOfAStoredOutcome()
    {
        string[] statements =
        [
            "UPDATE game.round_player SET payout = payout + 1 WHERE round_id = {0}",
            "UPDATE game.round_player SET payout = payout - 1, rake = rake + 1 WHERE round_id = {0} AND payout > 0",
            "UPDATE game.round_player SET stake = stake + 1, refund = refund + 1 WHERE round_id = {0}",
            "UPDATE game.round_player SET bets = bets + 1 WHERE round_id = {0}",
            "UPDATE game.round_player SET refund = NULL, payout = NULL, rake = NULL WHERE round_id = {0}",
            "UPDATE game.bet SET refund = refund + 1 WHERE round_id = {0}",
            "UPDATE game.bet SET refund = NULL WHERE round_id = {0}",
        ];
        var data = new TheoryData<bool, RoundStatus, string>();
        foreach (var asOwner in new[] { false, true })
        {
            foreach (var status in new[] { RoundStatus.Closed, RoundStatus.Settled })
            {
                foreach (var statement in statements)
                {
                    data.Add(asOwner, status, statement);
                }
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(RewritesOfAStoredOutcome))]
    public async Task A_stored_outcome_is_never_rewritten_by_the_runtime_role_or_the_owner(bool asOwner, RoundStatus status, string statement)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await ReachAsync(db, status);
        var before = await RowsAsync(db, played.RoundId);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(Role(db, asOwner), Format(statement, played)));

        Assert.Equal(Final, refused.SqlState);
        Assert.Equal(before, await RowsAsync(db, played.RoundId));
    }

    public static TheoryData<bool, RoundStatus, string> WritesIntoARoundNotOpen()
    {
        // {0} the round, {1} a player without a position in it, {2} a player with one (on Tài), {3} that player's login.
        string[] anyFrozenRound =
        [
            "INSERT INTO game.round_player (round_id, player_id, side, stake, bets) VALUES ({0}, {1}, 2, 1000, 1)",
            "INSERT INTO game.bet (request_id, round_id, player_id, login_id, side, amount) VALUES (gen_random_uuid(), {0}, {2}, {3}, 1, 1000)",
        ];
        // A round frozen to be refunded has no outcome, so these are not rewrites: only the round's status refuses them.
        string[] roundWithoutOutcome =
        [
            "UPDATE game.round_player SET stake = stake + 1, bets = bets + 1 WHERE round_id = {0}",
            "UPDATE game.round_player SET refund = 0, payout = 0, rake = 0 WHERE round_id = {0}",
            "UPDATE game.bet SET refund = 0 WHERE round_id = {0}",
        ];
        var data = new TheoryData<bool, RoundStatus, string>();
        foreach (var asOwner in new[] { false, true })
        {
            foreach (var status in new[] { RoundStatus.Closed, RoundStatus.Settled, RoundStatus.Voiding, RoundStatus.Voided })
            {
                foreach (var statement in anyFrozenRound)
                {
                    data.Add(asOwner, status, statement);
                }
            }

            foreach (var status in new[] { RoundStatus.Voiding, RoundStatus.Voided })
            {
                foreach (var statement in roundWithoutOutcome)
                {
                    data.Add(asOwner, status, statement);
                }
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(WritesIntoARoundNotOpen))]
    public async Task A_round_that_is_no_longer_open_takes_no_position_no_bet_and_no_change_of_them(bool asOwner, RoundStatus status, string statement)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await ReachAsync(db, status);
        var before = await RowsAsync(db, played.RoundId);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(Role(db, asOwner), Format(statement, played)));

        Assert.Equal(NotOpen, refused.SqlState);
        Assert.Equal(before, await RowsAsync(db, played.RoundId));
    }

    /// <summary>
    /// "Once" holds inside the round's open time too — where the close itself writes: after the one write of an outcome,
    /// the same transaction can change neither it nor the stake it was computed from.
    /// </summary>
    [Theory]
    [InlineData(false, "UPDATE game.round_player SET refund = 0, payout = 0, rake = 0 WHERE round_id = {0}", "UPDATE game.round_player SET payout = 1 WHERE round_id = {0}")]
    [InlineData(true, "UPDATE game.round_player SET refund = 0, payout = 0, rake = 0 WHERE round_id = {0}", "UPDATE game.round_player SET payout = 1 WHERE round_id = {0}")]
    [InlineData(false, "UPDATE game.round_player SET refund = 0, payout = 0, rake = 0 WHERE round_id = {0}", "UPDATE game.round_player SET stake = stake + 1 WHERE round_id = {0}")]
    [InlineData(false, "UPDATE game.bet SET refund = 0 WHERE round_id = {0}", "UPDATE game.bet SET refund = 1 WHERE round_id = {0}")]
    [InlineData(true, "UPDATE game.bet SET refund = 0 WHERE round_id = {0}", "UPDATE game.bet SET refund = 1 WHERE round_id = {0}")]
    public async Task An_outcome_is_written_once_even_while_its_round_is_still_open(bool asOwner, string write, string rewrite)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await ReachAsync(db, RoundStatus.Open);
        await using var connection = await Role(db, asOwner).OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var first = new NpgsqlCommand(Format(write, played), connection, transaction))
        {
            // The one write, as the close makes it: allowed.
            Assert.Equal(2, await first.ExecuteNonQueryAsync(Ct));
        }

        await using var second = new NpgsqlCommand(Format(rewrite, played), connection, transaction);
        var refused = await Assert.ThrowsAsync<PostgresException>(() => second.ExecuteNonQueryAsync(Ct));

        Assert.Equal(Final, refused.SqlState);
    }

    /// <summary>
    /// What no privilege of the runtime role reaches, the owner can try: a position's round, player, side and first bet
    /// time, and everything of a bet but its refund, never change — even in an open round, before any outcome.
    /// </summary>
    [Theory]
    [InlineData("UPDATE game.round_player SET side = 3 - side WHERE round_id = {0} AND player_id = {2}")]
    [InlineData("UPDATE game.round_player SET placed_at = placed_at - interval '1 hour' WHERE round_id = {0} AND player_id = {2}")]
    [InlineData("UPDATE game.round_player SET player_id = {1} WHERE round_id = {0} AND player_id = {2}")]
    [InlineData("UPDATE game.bet SET amount = amount + 1 WHERE round_id = {0}")]
    [InlineData("UPDATE game.bet SET login_id = login_id + 1 WHERE round_id = {0}")]
    [InlineData("UPDATE game.bet SET request_id = gen_random_uuid() WHERE round_id = {0}")]
    [InlineData("UPDATE game.bet SET placed_at = placed_at - interval '1 hour' WHERE round_id = {0}")]
    [InlineData("UPDATE game.bet SET id = DEFAULT WHERE round_id = {0}")]
    public async Task What_identifies_a_position_or_a_bet_never_changes_even_for_the_owner_in_an_open_round(string statement)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await ReachAsync(db, RoundStatus.Open);
        var before = await RowsAsync(db, played.RoundId);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(db.Admin, Format(statement, played)));

        Assert.Equal(Final, refused.SqlState);
        Assert.Equal(before, await RowsAsync(db, played.RoundId));
    }

    /// <summary>
    /// The assertion holds when the transaction COMMITS, not only when its statement ran: the triggers read the round FOR
    /// SHARE, as a bet batch does. A position written — or changed — beside a close in progress waits for it, and is
    /// refused once the round is frozen. Read without the lock, the round would still look open, and the write would
    /// land in a frozen round.
    /// </summary>
    [Theory]
    [InlineData("INSERT INTO game.round_player (round_id, player_id, side, stake, bets) VALUES ({0}, {1}, 2, 1000, 1)")]
    [InlineData("UPDATE game.round_player SET stake = stake + 1000, bets = bets + 1 WHERE round_id = {0} AND player_id = {2}")]
    public async Task A_position_written_beside_a_close_in_progress_waits_for_it_and_is_then_refused(string statement)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await ReachAsync(db, RoundStatus.Open);
        var before = await RowsAsync(db, played.RoundId);
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var closing = await connection.BeginTransactionAsync(Ct);
        await using (var claim = new NpgsqlCommand($"SELECT 1 FROM game.round WHERE id = {played.RoundId} FOR NO KEY UPDATE", connection, closing))
        {
            await claim.ExecuteNonQueryAsync(Ct);
        }

        var write = ExecuteAsync(db.App, Format(statement, played));
        await Task.Delay(TimeSpan.FromMilliseconds(500), Ct);
        Assert.False(write.IsCompleted, "The position was written while the round row was held by a close.");

        await using (var freeze = new NpgsqlCommand($"UPDATE game.round SET status = 5, closed_at = now() WHERE id = {played.RoundId}", connection, closing))
        {
            await freeze.ExecuteNonQueryAsync(Ct);
        }

        await closing.CommitAsync(Ct);
        var refused = await Assert.ThrowsAsync<PostgresException>(() => write);

        Assert.Equal(NotOpen, refused.SqlState);
        Assert.Equal(before, await RowsAsync(db, played.RoundId));
    }

    /// <summary>
    /// The one way past the triggers is the replica role the tests use on purpose (as the owner). The runtime role
    /// cannot set it.
    /// </summary>
    [Fact]
    public async Task The_runtime_role_cannot_switch_the_triggers_off()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var connection = await db.App.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using var command = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }

    /// <summary>
    /// Production already holds rounds when V009 arrives: the triggers guard the rows written before them, and an open
    /// round goes on taking positions.
    /// </summary>
    [Fact]
    public async Task Rounds_that_existed_before_the_migration_are_guarded_by_it()
    {
        await fixture.MigrateThroughAsync(
            "20261009200000_TaiXiuRanking",
            async owner =>
            {
                await ExecuteAsync(
                    owner,
                    """
                    INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
                    VALUES (1, 1, 'winner0001', 'winnershow01', repeat('h', 20), 'wxyzab23', '1'),
                           (2, 1, 'loser00002', 'losershow002', repeat('h', 20), 'nxyzab34', '2');
                    INSERT INTO game.round (game_id, sid, bet_ms, pay_ms, rake_bp, min_stake, opens_at, closes_at)
                    VALUES (100, 1, 50000, 15000, 200, 1000, now() - interval '1 hour', now() - interval '1 hour' + interval '50 seconds');
                    INSERT INTO game.round_player (round_id, player_id, side, stake, bets, refund, payout, rake)
                    VALUES (1, 1, 1, 5000, 1, 0, 9900, 100), (1, 2, 2, 5000, 1, 0, 0, 0);
                    INSERT INTO game.bet (request_id, round_id, player_id, login_id, side, amount, refund)
                    VALUES (gen_random_uuid(), 1, 1, 1, 1, 5000, 0), (gen_random_uuid(), 1, 2, 2, 2, 5000, 0);
                    UPDATE game.round SET status = 2, closed_at = closes_at, die1 = 2, die2 = 5, die3 = 6, matched = 5000 WHERE id = 1;
                    UPDATE game.round SET status = 3, settled_at = closed_at + interval '6 seconds' WHERE id = 1;
                    INSERT INTO game.round (game_id, sid, bet_ms, pay_ms, rake_bp, min_stake, opens_at, closes_at)
                    VALUES (100, 2, 50000, 15000, 200, 1000, now(), now() + interval '50 seconds');
                    INSERT INTO game.round_player (round_id, player_id, side, stake, bets) VALUES (2, 1, 1, 5000, 1)
                    """);
            },
            async owner =>
            {
                var rewrite = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(
                    owner, "UPDATE game.round_player SET payout = 9900 - payout, rake = 100 - rake WHERE round_id = 1"));
                var late = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(
                    owner, "INSERT INTO game.bet (request_id, round_id, player_id, login_id, side, amount) VALUES (gen_random_uuid(), 1, 1, 1, 1, 1000)"));
                await ExecuteAsync(owner, "INSERT INTO game.round_player (round_id, player_id, side, stake, bets) VALUES (2, 2, 2, 5000, 1)");
                await ExecuteAsync(owner, "UPDATE game.round_player SET stake = stake + 1000, bets = bets + 1 WHERE round_id = 2 AND player_id = 1");

                Assert.Equal((Final, NotOpen), (rewrite.SqlState, late.SqlState));
            });
    }

    /// <summary>
    /// A round in <see cref="Status"/> with a winner on Tài and a loser on Xỉu, 5,000 each, and a player who did not bet.
    /// </summary>
    private sealed record Played(TaiXiuWorld World, TaiXiuLease Lease, long RoundId, TestPlayer Tai, TestPlayer Xiu, TestPlayer Bystander);

    private static async Task<Played> ReachAsync(TestDatabase db, RoundStatus status)
    {
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var tai = await world.PlayerAsync(10_000, Ct);
        var xiu = await world.PlayerAsync(10_000, Ct);
        var bystander = await world.PlayerAsync(10_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(tai, Side.Tai, 5_000), TaiXiuWorld.Bet(xiu, Side.Xiu, 5_000)), Ct);
        if (status is RoundStatus.Closed or RoundStatus.Settled)
        {
            await world.MakeDueAsync(round.Id, Ct);
            Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
            if (status == RoundStatus.Settled)
            {
                Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
            }
        }
        else if (status is RoundStatus.Voiding or RoundStatus.Voided)
        {
            Assert.True(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
            if (status == RoundStatus.Voided)
            {
                Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));
            }
        }

        return new Played(world, lease, round.Id, tai, xiu, bystander);
    }

    private static NpgsqlDataSource Role(TestDatabase db, bool asOwner) => asOwner ? db.Admin : db.App;

    private static string Format(string statement, Played played) => string.Format(
        CultureInfo.InvariantCulture, statement, played.RoundId, played.Bystander.Id, played.Tai.Id, played.Tai.LoginId);

    /// <summary>Every position and bet of the round, as text: equal before and after means no row changed.</summary>
    private static Task<string> RowsAsync(TestDatabase db, long roundId) => db.ScalarAsync<string>(
        $"""
        SELECT (SELECT string_agg(p::text, '|' ORDER BY p.player_id) FROM game.round_player AS p WHERE p.round_id = {roundId})
               || ' / ' ||
               (SELECT string_agg(b::text, '|' ORDER BY b.id) FROM game.bet AS b WHERE b.round_id = {roundId})
        """);

    private static async Task ExecuteAsync(NpgsqlDataSource dataSource, string sql)
    {
        await using var command = dataSource.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
