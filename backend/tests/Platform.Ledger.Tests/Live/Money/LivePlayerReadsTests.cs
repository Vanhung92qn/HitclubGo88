using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Live.Money.LiveWorld;

namespace Platform.Ledger.Tests.Live.Money;

/// <summary>
/// What the live lanes read of the players (live-core-2, asked by the 305, 306 and 323 lanes through the lead, 2026-11-12): how many bet in
/// the round in play — on the round and on each gate, in the one statement a table is read in — and a player's in-game bet history, their
/// rounds of one game, newest first, paged and counted, their own only: ended ones, or with the ones still in play.
/// </summary>
public sealed class LivePlayerReadsTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;

    private const short OtherGame = 323;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_table_counts_the_players_of_its_round_and_of_each_gate_a_player_once_whatever_their_bets()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var alice = await world.Players.PlayerAsync(Funds, Ct);
        var bob = await world.Players.PlayerAsync(Funds, Ct);
        await world.Players.PlayerAsync(Funds, Ct);

        // No round of ours yet: nobody.
        var before = await world.Store.ReadTableAsync(GameId, Ct);
        Assert.Equal((0, 0), (before.Players, before.PlayersByGate.Count));

        var round = await world.OpenAsync(lease, 1, Ct);
        // Alice on A twice — two requests — and on Tie; Bob on A; the third player sits out.
        Taken(await world.BetAsync(round.Id, Ct, Request(alice, (A, 1_000), (Tie, 1_000)), Request(bob, (A, 3_000))));
        Taken(await world.BetAsync(round.Id, Ct, Request(alice, (A, 2_000))));

        var read = await world.Store.ReadTableAsync(GameId, Ct);

        Assert.Equal(2, read.Players);
        Assert.Equal(new Dictionary<short, int> { [A] = 2, [Tie] = 1 }, read.PlayersByGate);
        Assert.Equal(new Dictionary<short, long> { [A] = 6_000, [Tie] = 1_000 }, read.Totals);
        // A read is the same table only with the same players.
        Assert.False(read.SameAs(read with { Players = 3 }));
        Assert.True(read.SameAs(await world.Store.ReadTableAsync(GameId, Ct)));
    }

    [Fact]
    public async Task A_players_history_is_their_own_rounds_of_the_game_newest_first_paged_and_counted_with_or_without_those_in_play()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var alice = await world.Players.PlayerAsync(Funds, Ct);
        var bob = await world.Players.PlayerAsync(Funds, Ct);

        // 1: settled on A — Alice's A 2,000 (in two requests) is paid 3,900, her Tie 1,000 lost.
        var settled = await world.OpenAsync(lease, 1, Ct);
        Taken(await world.BetAsync(settled.Id, Ct, Request(alice, (A, 1_000), (Tie, 1_000))));
        Taken(await world.BetAsync(settled.Id, Ct, Request(alice, (A, 1_000))));
        await world.CloseAndSettleOnAsync(lease, settled, "A", Ct);
        // 2: refunded, no Dealer result in time.
        var refunded = await world.OpenAsync(lease, 2, Ct);
        Taken(await world.BetAsync(refunded.Id, Ct, Request(alice, (A, 2_000))));
        await world.CloseAsync(lease, refunded.Id, Ct);
        await world.ShiftAsync(refunded.Id, TimeSpan.FromMinutes(11), Ct);
        Assert.True(await world.Store.FreezeAsync(lease, refunded.Id, LiveVoidReason.NoResultInTime, Timing, null, Ct));
        Assert.True(await world.Store.RefundAsync(lease, refunded.Id, Ct));
        // 3: Bob's alone. 4: Alice's, closed and waiting for its result. 5: Alice's, open.
        var bobs = await world.OpenAsync(lease, 3, Ct);
        Taken(await world.BetAsync(bobs.Id, Ct, Request(bob, (B, 3_000))));
        await world.CloseAndSettleOnAsync(lease, bobs, "B", Ct);
        var closed = await world.OpenAsync(lease, 4, Ct);
        Taken(await world.BetAsync(closed.Id, Ct, Request(alice, (B, 1_000))));
        await world.CloseAsync(lease, closed.Id, Ct);
        var open = await world.OpenAsync(lease, 5, Ct);
        Taken(await world.BetAsync(open.Id, Ct, Request(alice, (A, 2_000))));
        // Another live game's round of Alice's, settled: not this game's history.
        await AnotherGamesRoundAsync(db, alice);

        var history = await world.Store.ReadPlayerRoundsAsync(GameId, alice.Id, 0, 20, inPlayToo: false, Ct);

        Assert.Equal(2, history.Count);
        Assert.Equal([refunded.Id, settled.Id], history.Rounds.Select(r => r.RoundId));
        var newest = history.Rounds[0];
        Assert.Equal((2L, LiveBetRoundStatus.Voided, (LiveVoidReason?)LiveVoidReason.NoResultInTime), (newest.SessionId, newest.Status, newest.VoidReason));
        Assert.Equal((2_000L, (long?)2_000L, (long?)0L, (long?)0L, (string?)null), (newest.Stake, newest.Returned, newest.Rake, newest.Net, newest.ResultRaw));
        Assert.Equal(new Dictionary<short, long> { [A] = 2_000 }, newest.Stakes);
        var oldest = history.Rounds[1];
        Assert.Equal((1L, LiveBetRoundStatus.Settled, "A"), (oldest.SessionId, oldest.Status, oldest.ResultRaw));
        Assert.Equal(new Dictionary<short, long> { [A] = 2_000, [Tie] = 1_000 }, oldest.Stakes);
        Assert.Equal((3_000L, (long?)3_900L, (long?)0L, (long?)900L), (oldest.Stake, oldest.Returned, oldest.Rake, oldest.Net));
        Assert.True(oldest.FirstBetAt <= oldest.EndedAt);

        // Paged: one at a time, and a page past the end — the count stays.
        var second = await world.Store.ReadPlayerRoundsAsync(GameId, alice.Id, 1, 1, inPlayToo: false, Ct);
        Assert.Equal((2L, settled.Id), (second.Count, second.Rounds.Single().RoundId));
        var past = await world.Store.ReadPlayerRoundsAsync(GameId, alice.Id, 2, 1, inPlayToo: false, Ct);
        Assert.Equal((2L, 0), (past.Count, past.Rounds.Count));

        // With the rounds in play too: Alice's open and closed rounds come first, nothing back from them yet — hers, and only hers.
        var all = await world.Store.ReadPlayerRoundsAsync(GameId, alice.Id, 0, 20, inPlayToo: true, Ct);
        Assert.Equal(4, all.Count);
        Assert.Equal([open.Id, closed.Id, refunded.Id, settled.Id], all.Rounds.Select(r => r.RoundId));
        Assert.Equal([(LiveBetRoundStatus.Open, 2_000L), (LiveBetRoundStatus.Closed, 1_000L)], all.Rounds.Take(2).Select(r => (r.Status, r.Stake)));
        Assert.All(all.Rounds.Take(2), r => Assert.Equal(
            ((long?)null, (long?)null, (long?)null, (DateTimeOffset?)null, (string?)null), (r.Returned, r.Rake, r.Net, r.EndedAt, r.ResultRaw)));
        Assert.Equal(new Dictionary<short, long> { [B] = 1_000 }, all.Rounds[1].Stakes);

        // Bob's: his one round; nobody else's round shows, in play or not, nor another game's.
        Assert.Equal([bobs.Id], (await world.Store.ReadPlayerRoundsAsync(GameId, bob.Id, 0, 20, inPlayToo: true, Ct)).Rounds.Select(r => r.RoundId));
        Assert.Equal(1, (await world.Store.ReadPlayerRoundsAsync(OtherGame, alice.Id, 0, 20, inPlayToo: true, Ct)).Count);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => world.Store.ReadPlayerRoundsAsync(GameId, alice.Id, 0, LiveBetStore.MostPlayerRoundsPerPage + 1, inPlayToo: false, Ct));
    }

    [Fact]
    public async Task A_rounds_bets_are_read_once_its_betting_is_over_in_the_order_taken_with_display_names_and_no_more_than_asked()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var alice = await world.Players.PlayerAsync(Funds, Ct);
        var bob = await world.Players.PlayerAsync(Funds, Ct);
        // A test account's bets are the round's like anyone's: shown (a ranking leaves it out, the round does not).
        await using (var mark = db.Admin.CreateCommand($"UPDATE identity.player SET username = 'e2e' || lpad(id::text, 9, '0'), is_test_account = true WHERE id = {bob.Id}"))
        {
            Assert.Equal(1, await mark.ExecuteNonQueryAsync(Ct));
        }

        var round = await world.OpenAsync(lease, 7, Ct);
        Taken(await world.BetAsync(round.Id, Ct, Request(alice, (A, 1_000), (Tie, 2_000)), Request(bob, (B, 3_000))));
        Taken(await world.BetAsync(round.Id, Ct, Request(alice, (A, 4_000))));

        // While it takes bets, nobody sees who bet what.
        Assert.Null(await world.Store.ReadRoundBetsAsync(GameId, 7, 10, Ct));

        await world.CloseAsync(lease, round.Id, Ct);
        var read = await world.Store.ReadRoundBetsAsync(GameId, 7, 10, Ct);

        Assert.NotNull(read);
        Assert.Equal((round.Id, LiveBetRoundStatus.Closed, false), (read.RoundId, read.Status, read.More));
        Assert.Equal(read.Bets.Select(b => b.BetId).Order(), read.Bets.Select(b => b.BetId));
        var aliceName = await db.ScalarAsync<string>($"SELECT display_name FROM identity.player WHERE id = {alice.Id}");
        var bobName = await db.ScalarAsync<string>($"SELECT display_name FROM identity.player WHERE id = {bob.Id}");
        Assert.Equal(
            [(alice.Id, aliceName, A, 1_000L), (alice.Id, aliceName, A, 4_000L), (bob.Id, bobName, B, 3_000L), (alice.Id, aliceName, Tie, 2_000L)],
            read.Bets.Select(b => (b.PlayerId, b.DisplayName, b.Gate, b.Amount)).OrderBy(b => b.Gate).ThenBy(b => b.Amount));
        // The latest request came last.
        Assert.Equal((alice.Id, A, 4_000L), (read.Bets[^1].PlayerId, read.Bets[^1].Gate, read.Bets[^1].Amount));
        Assert.All(read.Bets, b => Assert.True(b.PlacedAt <= DateTimeOffset.UtcNow.AddMinutes(1)));

        // No more than asked: the first ones taken, and word that there are others.
        var two = await world.Store.ReadRoundBetsAsync(GameId, 7, 2, Ct);
        Assert.Equal((true, 2), (two!.More, two.Bets.Count));
        Assert.Equal(read.Bets.Take(2).Select(b => b.BetId), two.Bets.Select(b => b.BetId));
        Assert.False((await world.Store.ReadRoundBetsAsync(GameId, 7, 4, Ct))!.More);

        // Settled, it is read as settled, the same bets.
        Assert.Equal(LiveSettleResult.Settled, (await world.DealerResultAsync(7, "A", Ct)).Result);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        var settled = await world.Store.ReadRoundBetsAsync(GameId, 7, 10, Ct);
        Assert.Equal(LiveBetRoundStatus.Settled, settled!.Status);
        Assert.Equal(read.Bets.Select(b => b.BetId), settled.Bets.Select(b => b.BetId));

        // A round with no bets reads empty; no round of ours on that number, or another game's: none.
        var empty = await world.OpenAsync(lease, 8, Ct);
        await world.CloseAsync(lease, empty.Id, Ct);
        var none = await world.Store.ReadRoundBetsAsync(GameId, 8, 10, Ct);
        Assert.Equal((empty.Id, 0, false), (none!.RoundId, none.Bets.Count, none.More));
        Assert.Null(await world.Store.ReadRoundBetsAsync(GameId, 99, 10, Ct));
        Assert.Null(await world.Store.ReadRoundBetsAsync(OtherGame, 7, 10, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => world.Store.ReadRoundBetsAsync(GameId, 7, 0, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => world.Store.ReadRoundBetsAsync(GameId, 7, LiveBetStore.MostRoundBets + 1, Ct));
    }

    private static void Taken(LiveBetBatchOutcome outcome) =>
        Assert.All(outcome.Answers.Values, answer => Assert.Equal(LiveBetFate.Taken, answer.Fate));

    /// <summary>A round of Bầu Cua live (323) for <paramref name="player"/>, settled on A, played through the store as that game's own.</summary>
    private static async Task AnotherGamesRoundAsync(TestDatabase db, TestPlayer player)
    {
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(OtherGame, open: true, "the tests", "open for the tests", Ct));
        var store = new LiveBetStore(db.App, db.Ledger, new TestCatalog(new TestRules(0, OtherGame)), TimeProvider.System);
        var lease = await store.TryAcquireLeaseAsync(OtherGame, "host-a", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct)
            ?? throw new InvalidOperationException("No lease for the other game.");
        await using (var dealer = db.Admin.CreateCommand(
            """
            INSERT INTO game.live_round (game_id, session_id, phase, bet_open_at, bet_close_at, time_bet)
            VALUES ($1, 9, 1, clock_timestamp(), clock_timestamp() + interval '1 minute', 60)
            """))
        {
            dealer.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = (int)OtherGame });
            Assert.Equal(1, await dealer.ExecuteNonQueryAsync(Ct));
        }

        var round = await store.OpenNextAsync(lease, Timing, Ct) ?? throw new InvalidOperationException("The other game's round did not open.");
        Taken(await store.PostBetBatchAsync(Batch(round.Id, Request(player, (A, 1_000))), Ct));
        // Its close come, as the owner with the triggers off (LiveWorld.ShiftAsync's way).
        await using (var connection = await db.Admin.OpenConnectionAsync(Ct))
        await using (var transaction = await connection.BeginTransactionAsync(Ct))
        {
            await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
            {
                await replica.ExecuteNonQueryAsync(Ct);
            }

            await using (var shift = new NpgsqlCommand(
                $"UPDATE game.live_bet_round SET opens_at = opens_at - interval '2 minutes', closes_at = closes_at - interval '2 minutes', dealer_closes_at = dealer_closes_at - interval '2 minutes' WHERE id = {round.Id}",
                connection,
                transaction))
            {
                Assert.Equal(1, await shift.ExecuteNonQueryAsync(Ct));
            }

            await transaction.CommitAsync(Ct);
        }

        Assert.Equal(1, await store.CloseDueAsync(lease, Ct));
        await new LiveRoundStore(db.App).SettleAsync(OtherGame, 9, "A", null, null, null, false, DateTimeOffset.UtcNow, Ct);
        Assert.True(await store.SettleAsync(lease, round.Id, Ct));
    }
}
