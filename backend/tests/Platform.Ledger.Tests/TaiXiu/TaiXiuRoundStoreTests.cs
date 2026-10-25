using Games.TaiXiu;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.TaiXiu;

/// <summary>
/// Tài Xỉu's rounds in the database (docs/THIET-KE-P5.md §4.2–4.8): the lease and its fence, opening, bets, closing,
/// settlement, voids, the escrow brake and the transition trigger — on real PostgreSQL, through the runtime role, with
/// every money result checked in the ledger itself.
/// </summary>
public sealed class TaiXiuRoundStoreTests(PostgresFixture fixture)
{
    private static readonly Dice Thirteen = new(2, 5, 6);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- The lease ----

    [Fact]
    public async Task Another_host_takes_the_lease_only_once_it_is_offered_and_the_old_holder_can_no_longer_renew_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var a = await world.LeaseAsync("host-a", Ct);

        var refused = await world.Store.TryAcquireLeaseAsync("host-b", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct);
        Assert.True(await world.Store.OfferLeaseAsync(a, Ct));
        var b = await world.Store.TryAcquireLeaseAsync("host-b", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct);

        Assert.Null(refused);
        Assert.NotNull(b);
        Assert.Equal(a.Epoch + 1, b.Epoch);
        Assert.False(await world.Store.RenewLeaseAsync(a, TimeSpan.FromMinutes(5), Ct));
        Assert.True(await world.Store.RenewLeaseAsync(b, TimeSpan.FromMinutes(5), Ct));
    }

    [Fact]
    public async Task A_restarted_container_takes_its_lease_back_at_once_under_a_new_epoch()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var before = await world.LeaseAsync("host-a", Ct);

        var after = await world.Store.TryAcquireLeaseAsync("host-a", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct);

        Assert.NotNull(after);
        Assert.Equal(before.Epoch + 1, after.Epoch);
        Assert.False(await world.Store.RenewLeaseAsync(before, TimeSpan.FromMinutes(5), Ct));
    }

    [Fact]
    public async Task An_expired_lease_is_free_and_once_taken_its_old_holder_cannot_renew_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lapsing = await world.Store.TryAcquireLeaseAsync("host-a", Guid.NewGuid(), TimeSpan.FromMilliseconds(1), Ct);
        await Task.Delay(TimeSpan.FromMilliseconds(50), Ct);

        Assert.NotNull(lapsing);
        var taken = await world.Store.TryAcquireLeaseAsync("host-b", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct);
        Assert.NotNull(taken);
        Assert.Equal(lapsing.Epoch + 1, taken.Epoch);
        Assert.False(await world.Store.RenewLeaseAsync(lapsing, TimeSpan.FromMinutes(5), Ct));
        Assert.True(await world.Store.RenewLeaseAsync(taken, TimeSpan.FromMinutes(5), Ct));
    }

    /// <summary>
    /// An expired lease that nobody took is still its holder's to renew (review P5.6 round 1, D-2): a database that was
    /// away longer than the lease lasts, with the same driver alive when it returns and no other host, must not turn that
    /// driver into a newcomer. While it is expired it fences nothing through — every transition is refused — and the
    /// renewal brings back the SAME epoch.
    /// </summary>
    [Fact]
    public async Task An_expired_lease_nobody_took_does_nothing_until_its_holder_renews_it_under_the_same_epoch()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lapsing = await world.Store.TryAcquireLeaseAsync("host-a", Guid.NewGuid(), TimeSpan.FromMilliseconds(1), Ct);
        await Task.Delay(TimeSpan.FromMilliseconds(50), Ct);

        Assert.NotNull(lapsing);
        Assert.Null(await world.Store.OpenAsync(lapsing, TaiXiuWorld.Parameters, Ct));
        Assert.False(await world.Store.OfferLeaseAsync(lapsing, Ct));
        Assert.True(await world.Store.RenewLeaseAsync(lapsing, TimeSpan.FromMinutes(5), Ct));

        Assert.Equal(lapsing.Epoch, await db.ScalarAsync<long>("SELECT epoch FROM game.lease WHERE game_id = 100"));
        Assert.NotNull(await world.Store.OpenAsync(lapsing, TaiXiuWorld.Parameters, Ct));
    }

    [Fact]
    public async Task A_holder_that_lost_the_lease_cannot_open_close_freeze_settle_or_void()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var a = await world.LeaseAsync("host-a", Ct);
        var open = await world.OpenAsync(a, Ct);
        // Handed over while the round still takes bets: the new holder is there when it has to close.
        await world.Store.OfferLeaseAsync(a, Ct);
        var b = await world.LeaseAsync("host-b", Ct);
        // Not yet due: the lease alone keeps the first holder from the freeze of a stop (a due round would refuse it anyway).
        Assert.False(await world.Store.FreezeForVoidAsync(a, open.Id, Ct));
        await world.MakeDueAsync(open.Id, Ct);

        Assert.False(await world.Store.CloseAsync(a, open.Id, Thirteen, Ct));
        Assert.False(await world.Store.FreezeMissedCloseAsync(a, open.Id, Ct));
        Assert.True(await world.Store.CloseAsync(b, open.Id, Thirteen, Ct));
        Assert.False(await world.Store.SettleAsync(a, open.Id, Ct));
        Assert.True(await world.Store.SettleAsync(b, open.Id, Ct));
        // The paying time over: only the lease keeps the first holder from opening the next round.
        await world.MakePaidAsync(Ct);
        Assert.Null(await world.Store.OpenAsync(a, TaiXiuWorld.Parameters, Ct));
        Assert.NotNull(await world.Store.OpenAsync(b, TaiXiuWorld.Parameters, Ct));
    }

    /// <summary>
    /// The owner's E7, held by the database (review P5.6 round 1, D-3): a round whose close no driver was present for is
    /// refunded whole, never played late. The lease remembers when it was taken, on the database's clock; one taken AFTER
    /// a round's close time cannot close that round, whatever its driver believes or forgot — nothing of the attempt is
    /// kept — and can only freeze it, to refund it.
    /// </summary>
    [Fact]
    public async Task A_lease_taken_after_a_rounds_close_time_cannot_close_it_only_refund_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var a = await world.LeaseAsync("host-a", Ct);
        var round = await world.OpenAsync(a, Ct);
        var player = await world.PlayerAsync(10_000, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(player, Side.Tai, 5_000)), Ct);
        // The close time passes and nobody closes: the round's driver is gone, and its lease runs out. Then another host
        // takes the lease. (An OFFERED lease would not be handed over now: its holder closes the round first.)
        await world.MakeDueAsync(round.Id, Ct);
        await world.ExpireLeaseAsync(Ct);
        var b = await world.LeaseAsync("host-b", Ct);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        Assert.False(await world.Store.CloseAsync(b, round.Id, Thirteen, Ct));

        var open = await world.Store.ReadRoundAsync(round.Id, Ct);
        Assert.Equal((RoundStatus.Open, (Dice?)null), (open!.Status, open.Dice));
        Assert.Equal(new PositionRecord(player.Id, Side.Tai, 5_000, null, null, null), await world.Store.ReadPositionAsync(round.Id, player.Id, Ct));
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.True(await world.Store.FreezeMissedCloseAsync(b, round.Id, Ct));
        Assert.Equal(RoundStatus.Voiding, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        Assert.True(await world.Store.VoidAsync(b, round.Id, Ct));
        Assert.Equal(10_000, await world.BalanceAsync(player.Main, Ct));
    }

    /// <summary>
    /// The other half: a driver that held the lease when the round had to close closes it — an hour late here — and cannot
    /// have it refunded as "missed". For one round and one lease, exactly one of the two applies.
    /// </summary>
    [Fact]
    public async Task A_lease_held_at_a_rounds_close_time_closes_it_however_late_and_cannot_freeze_it_as_missed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.MakeDueAsync(round.Id, Ct);

        Assert.False(await world.Store.FreezeMissedCloseAsync(lease, round.Id, Ct));

        Assert.Equal(RoundStatus.Open, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
    }

    /// <summary>
    /// A hand-over never turns a round into a missed close (review P5.6 round 2, D2-1 and D2-2, at the database). A
    /// draining driver offers its lease while the round takes bets; the database then goes away for everybody until
    /// after the round's close time — or the offer itself only arrives then. The successor asking first used to be given
    /// the lease, stamped after the close time: "nobody was there", and the round was refunded — with the driver that
    /// WAS there alive, its lease good, about to close the round late. An offered lease is not handed over while an open
    /// round is past its close time: its holder closes the round first, and then the hand-over goes through.
    /// </summary>
    [Fact]
    public async Task An_offered_lease_is_not_handed_over_while_an_open_round_is_past_its_close_time_only_once_its_holder_closed_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var draining = await world.LeaseAsync("host-blue", Ct);
        var round = await world.OpenAsync(draining, Ct);
        var player = await world.PlayerAsync(10_000, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(player, Side.Tai, 5_000)), Ct);
        // Offered, and nobody could ask until the close time had passed.
        Assert.True(await world.Store.OfferLeaseAsync(draining, Ct));
        await world.MakeDueAsync(round.Id, Ct);

        var refused = await world.Store.TryAcquireLeaseAsync("host-green", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct);

        Assert.Null(refused);
        Assert.Equal(draining.Epoch, await db.ScalarAsync<long>("SELECT epoch FROM game.lease WHERE game_id = 100"));
        Assert.True(await world.Store.CloseAsync(draining, round.Id, Thirteen, Ct));
        var successor = await world.Store.TryAcquireLeaseAsync("host-green", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct);
        Assert.NotNull(successor);
        Assert.True(await world.Store.SettleAsync(successor, round.Id, Ct));
        Assert.Equal(RoundStatus.Settled, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    /// <summary>
    /// The other side, unchanged: a lease that EXPIRED is anybody's at any time. Its holder is gone, by the lease's own
    /// definition; a round whose close time passed meanwhile had no driver there, and whoever takes the lease refunds it.
    /// An offer left on the row by a host that died changes nothing in that.
    /// </summary>
    [Fact]
    public async Task An_expired_lease_is_taken_whatever_the_round_even_one_its_dead_holder_had_offered()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var dead = await world.LeaseAsync("host-blue", Ct);
        var round = await world.OpenAsync(dead, Ct);
        Assert.True(await world.Store.OfferLeaseAsync(dead, Ct));
        await world.MakeDueAsync(round.Id, Ct);
        await world.ExpireLeaseAsync(Ct);

        var taken = await world.Store.TryAcquireLeaseAsync("host-green", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct);

        Assert.NotNull(taken);
        Assert.False(await world.Store.CloseAsync(taken, round.Id, Thirteen, Ct));
        Assert.True(await world.Store.FreezeMissedCloseAsync(taken, round.Id, Ct));
    }

    /// <summary>
    /// What the two decisions read: the lease is stamped when it is taken, on the database's clock, and a renewal — the
    /// same holder going on — leaves the stamp alone. A round opened before the lease was taken, but closing after, is not
    /// a missed close; nor is one that is not due yet.
    /// </summary>
    [Fact]
    public async Task The_lease_remembers_when_it_was_taken_and_a_renewal_does_not_move_that()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var before = await db.ScalarAsync<DateTime>("SELECT clock_timestamp()");
        var first = await world.LeaseAsync("host-a", Ct);
        var taken = await db.ScalarAsync<DateTime>("SELECT acquired_at FROM game.lease WHERE game_id = 100");
        var round = await world.OpenAsync(first, Ct);

        Assert.True(await world.Store.RenewLeaseAsync(first, TimeSpan.FromMinutes(5), Ct));
        Assert.True(await world.Store.OfferLeaseAsync(first, Ct));

        Assert.InRange(taken, before, await db.ScalarAsync<DateTime>("SELECT clock_timestamp()"));
        Assert.Equal(taken, await db.ScalarAsync<DateTime>("SELECT acquired_at FROM game.lease WHERE game_id = 100"));
        // Another host takes it, mid-betting: stamped anew — and still before this round's close time.
        var second = await world.LeaseAsync("host-b", Ct);
        Assert.True(await db.ScalarAsync<DateTime>("SELECT acquired_at FROM game.lease WHERE game_id = 100") > taken);
        Assert.False(await world.Store.FreezeMissedCloseAsync(second, round.Id, Ct));
        Assert.Equal(RoundStatus.Open, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    /// <summary>
    /// The acquisition is idempotent for its own holder (review P5.6 round 4, D4-1). A host takes an offered lease while
    /// the round takes bets; the database applies it and the answer never reaches the host — the statement's two
    /// seconds ran out on a COMMIT that stalled, or the answer was lost. Past the close time the same process asks
    /// again: the same host AND the same holder id, the row unexpired. The lease keeps the time it was FIRST taken — its
    /// holder was there when the round had to close: it closes it, and cannot have it refunded as "missed". The epoch
    /// moves all the same: the process never heard of the one before. The second ask used to stamp the lease anew,
    /// after the close time, and the round a healthy switch had handed over was refunded.
    /// </summary>
    [Fact]
    public async Task An_acquisition_asked_again_by_its_own_holder_keeps_the_time_the_lease_was_first_taken()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var blue = await world.LeaseAsync("host-blue", Ct);
        var round = await world.OpenAsync(blue, Ct);
        Assert.True(await world.Store.OfferLeaseAsync(blue, Ct));
        var green = Guid.NewGuid();
        // Applied — and, for the host that asked, never answered.
        var unheard = await world.Store.TryAcquireLeaseAsync("host-green", green, TimeSpan.FromMinutes(5), Ct);
        var taken = await db.ScalarAsync<DateTime>("SELECT acquired_at FROM game.lease WHERE game_id = 100");
        // The round's close time comes: now, after the lease was taken.
        await world.CloseInAsync(round.Id, TimeSpan.Zero, Ct);

        var again = await world.Store.TryAcquireLeaseAsync("host-green", green, TimeSpan.FromMinutes(5), Ct);

        Assert.NotNull(unheard);
        Assert.NotNull(again);
        Assert.Equal(unheard.Epoch + 1, again.Epoch);
        Assert.False(await world.Store.FreezeMissedCloseAsync(again, round.Id, Ct));
        Assert.Equal(RoundStatus.Open, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        Assert.True(await world.Store.CloseAsync(again, round.Id, Thirteen, Ct));
        Assert.Equal(taken, await db.ScalarAsync<DateTime>("SELECT acquired_at FROM game.lease WHERE game_id = 100"));
        // The ask that was not heard of is of an older epoch: whatever was sent under it is refused.
        Assert.False(await world.Store.RenewLeaseAsync(unheard, TimeSpan.FromMinutes(5), Ct));
    }

    /// <summary>
    /// What must still move the stamp (D4-1, the other side): a RESTARTED container — the same host name, another
    /// process, so another holder id — takes its lease back under the same-host arm and is stamped anew. The process
    /// that held the lease at the round's close time is dead; the one that asks was not there, and can only refund the
    /// round. (The acquisition keeps the stamp for the holder id it finds on the row, never for the host name.)
    /// </summary>
    [Fact]
    public async Task A_restarted_container_is_another_holder_and_its_lease_is_stamped_anew()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var before = await world.LeaseAsync("host-a", Ct);
        var round = await world.OpenAsync(before, Ct);
        var taken = await db.ScalarAsync<DateTime>("SELECT acquired_at FROM game.lease WHERE game_id = 100");
        await world.CloseInAsync(round.Id, TimeSpan.Zero, Ct);

        var restarted = await world.Store.TryAcquireLeaseAsync("host-a", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct);

        Assert.NotNull(restarted);
        Assert.Equal(before.Epoch + 1, restarted.Epoch);
        Assert.True(await db.ScalarAsync<DateTime>("SELECT acquired_at FROM game.lease WHERE game_id = 100") > taken);
        Assert.False(await world.Store.CloseAsync(restarted, round.Id, Thirteen, Ct));
        Assert.True(await world.Store.FreezeMissedCloseAsync(restarted, round.Id, Ct));
    }

    /// <summary>
    /// A lease that EXPIRED before its own holder asked again (review P5.6 round 5, D5-3 — the lead's ruling, which
    /// REVERSES what this test pinned in round 4): the row still names this holder id, so nobody else took the lease in
    /// between — the row would name them — and the stamp is kept, expired or not. One rule with the renewal, which has
    /// always revived a lapsed lease nobody took under its old stamp ("the database was away, the driver was there"):
    /// the same process in the same outage used to end its round PLAYED when its first answer had been heard (its
    /// renewal revived the lease) and REFUNDED when it had not (its re-acquisition stamped the lease anew). Now both
    /// close the round, late, and play it.
    /// </summary>
    [Fact]
    public async Task An_expired_lease_taken_again_by_the_holder_the_row_still_names_keeps_its_stamp()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var holder = Guid.NewGuid();
        var unheard = await world.Store.TryAcquireLeaseAsync("host-a", holder, TimeSpan.FromMinutes(5), Ct);
        Assert.NotNull(unheard);
        var round = await world.OpenAsync(unheard, Ct);
        var taken = await db.ScalarAsync<DateTime>("SELECT acquired_at FROM game.lease WHERE game_id = 100");
        await world.CloseInAsync(round.Id, TimeSpan.Zero, Ct);
        await world.ExpireLeaseAsync(Ct);

        var again = await world.Store.TryAcquireLeaseAsync("host-a", holder, TimeSpan.FromMinutes(5), Ct);

        Assert.NotNull(again);
        Assert.Equal(unheard.Epoch + 1, again.Epoch);
        Assert.False(await world.Store.FreezeMissedCloseAsync(again, round.Id, Ct));
        Assert.True(await world.Store.CloseAsync(again, round.Id, Thirteen, Ct));
        Assert.Equal(taken, await db.ScalarAsync<DateTime>("SELECT acquired_at FROM game.lease WHERE game_id = 100"));
    }

    /// <summary>
    /// What still stamps an expired lease anew (D5-3, the other side): any holder id the row does NOT name. A restarted
    /// container — the same host, another process — that finds its predecessor's lease expired was not there, exactly
    /// as when it finds it unexpired: the round is refunded. (Another HOST taking an expired lease:
    /// <see cref="An_expired_lease_is_taken_whatever_the_round_even_one_its_dead_holder_had_offered"/>.)
    /// </summary>
    [Fact]
    public async Task An_expired_lease_taken_by_another_process_of_the_same_host_is_stamped_anew()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var before = await world.LeaseAsync("host-a", Ct);
        var round = await world.OpenAsync(before, Ct);
        var taken = await db.ScalarAsync<DateTime>("SELECT acquired_at FROM game.lease WHERE game_id = 100");
        await world.CloseInAsync(round.Id, TimeSpan.Zero, Ct);
        await world.ExpireLeaseAsync(Ct);

        var restarted = await world.Store.TryAcquireLeaseAsync("host-a", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct);

        Assert.NotNull(restarted);
        Assert.True(await db.ScalarAsync<DateTime>("SELECT acquired_at FROM game.lease WHERE game_id = 100") > taken);
        Assert.False(await world.Store.CloseAsync(restarted, round.Id, Thirteen, Ct));
        Assert.True(await world.Store.FreezeMissedCloseAsync(restarted, round.Id, Ct));
    }

    /// <summary>
    /// The lease and the newest round in one statement (review P5.6 round 3, D3-4): what a draining driver's last line
    /// is made of. Before the first acquisition there is no holder; then the holder, its epoch and its stamp, the offer,
    /// the newest round — and, for a round found open past its close, whether the lease's holder was there at its close
    /// time (it closes the round) or took the lease after (it can only refund it): the store's own two conditions.
    /// </summary>
    [Fact]
    public async Task The_standing_of_the_game_is_its_lease_and_its_newest_round_at_one_reading()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);

        var untaken = await world.Store.ReadStandingAsync(Ct);
        Assert.Null(untaken.Holder);
        Assert.Null(untaken.Round);
        Assert.False(untaken.OnlyARefundIsLeft);

        var first = await world.LeaseAsync("host-a", Ct);
        var round = await world.OpenAsync(first, Ct);
        Assert.True(await world.Store.OfferLeaseAsync(first, Ct));
        var offered = await world.Store.ReadStandingAsync(Ct);
        Assert.Equal(first, offered.Holder);
        Assert.True(offered.IsHeldAs(first));
        Assert.True(offered.Offered);
        Assert.Equal(round, offered.Round);
        Assert.InRange(offered.At, offered.AcquiredAt, offered.ExpiresAt);
        Assert.False(offered.OnlyARefundIsLeft);

        // Taken while the round takes bets, then the round comes due: its new holder was there, and closes it.
        var second = await world.LeaseAsync("host-b", Ct);
        await world.MakeDueAsync(round.Id, Ct);
        var present = await world.Store.ReadStandingAsync(Ct);
        Assert.False(present.IsHeldAs(first));
        Assert.True(present.IsHeldAs(second));
        Assert.False(present.Offered);
        Assert.Equal(RoundStatus.Open, present.Round!.Status);
        Assert.True(present.Round.ClosesAt < present.At);
        Assert.False(present.OnlyARefundIsLeft);

        // Lapsed and taken after the close time: nobody was there. The store says the same: no close, only the freeze.
        await world.ExpireLeaseAsync(Ct);
        var third = await world.LeaseAsync("host-c", Ct);
        var absent = await world.Store.ReadStandingAsync(Ct);
        Assert.True(absent.IsHeldAs(third));
        Assert.True(absent.OnlyARefundIsLeft);
        Assert.False(await world.Store.CloseAsync(third, round.Id, Thirteen, Ct));
        Assert.True(await world.Store.FreezeMissedCloseAsync(third, round.Id, Ct));

        var frozen = await world.Store.ReadStandingAsync(Ct);
        Assert.Equal(RoundStatus.Voiding, frozen.Round!.Status);
        Assert.True(frozen.OnlyARefundIsLeft);
        Assert.True(await world.Store.VoidAsync(third, round.Id, Ct));
        Assert.False((await world.Store.ReadStandingAsync(Ct)).OnlyARefundIsLeft);

        // The NEWEST round, of however many.
        var next = await world.OpenAsync(third, Ct);
        Assert.Equal(next, (await world.Store.ReadStandingAsync(Ct)).Round);
    }

    // ---- Opening ----

    /// <summary>
    /// A round opens without an escrow account (review P5.6 round 2, M2-6): its first bet batch opens it — and holds the
    /// stake in it.
    /// </summary>
    [Fact]
    public async Task A_round_opens_with_session_one_its_parameters_two_side_totals_and_its_escrow_comes_with_its_first_bet()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        var round = await world.OpenAsync(lease, Ct);

        Assert.Equal(1, round.Sid);
        Assert.Equal(RoundStatus.Open, round.Status);
        Assert.Equal(TaiXiuWorld.Parameters.Betting, round.Parameters.Betting);
        Assert.Equal(TaiXiuWorld.Parameters.Paying, round.Parameters.Paying);
        Assert.Equal(200, round.Parameters.RakeBasisPoints);
        Assert.Equal(round.OpensAt + TimeSpan.FromSeconds(50), round.ClosesAt);
        Assert.Null(round.Dice);
        Assert.Equal(2, await db.ScalarAsync<long>($"SELECT count(*) FROM game.round_side WHERE round_id = {round.Id} AND stake = 0 AND players = 0"));
        Assert.Null(await db.Ledger.FindBalanceAsync(AccountKind.RoundEscrow, round.Id, Ct));
        var player = await world.PlayerAsync(10_000, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(player, Side.Tai, 4_000)), Ct);
        Assert.Equal(4_000, await db.Ledger.FindBalanceAsync(AccountKind.RoundEscrow, round.Id, Ct));
    }

    /// <summary>
    /// Opening a round takes one connection at a time (review P5.6 round 1, M-8). It used to keep the connection of its
    /// transaction after COMMIT while asking the pool for another — for the escrow account, then to read the round back:
    /// on a pool with nothing to spare the round was committed and the call still failed, after the pool's whole timeout.
    /// </summary>
    [Fact]
    public async Task A_round_opens_on_a_pool_of_one_connection()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await using var single = new OneConnectionStore(db);

        var round = await single.Store.OpenAsync(lease, TaiXiuWorld.Parameters, Ct);

        Assert.NotNull(round);
        Assert.Equal((1L, RoundStatus.Open), (round.Sid, round.Status));
        Assert.Equal(round, await world.Store.ReadRoundAsync(round.Id, Ct));
    }

    /// <summary>
    /// Nothing is left to do once the round is committed (review P5.6 round 2, M2-6; CLAUDE.md §3.3: after a COMMIT,
    /// nothing that may throw or wait). The opening used to open the round's escrow account after its COMMIT, on a
    /// connection asked of the pool anew: a pool busy for longer than its timeout, or a database that restarted just
    /// then, and the call threw for a round that EXISTS — its "opened" line and its count never written. Here the pool's
    /// one connection is taken away the moment the round's transaction gives it back, and kept: the opening answers
    /// all the same, with its round.
    /// </summary>
    [Fact]
    public async Task An_opening_needs_nothing_more_of_the_database_once_its_round_is_committed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await using var single = new OneConnectionStore(db);

        var (opening, held) = await single.StopAfterFirstStatementAsync(store => store.OpenAsync(lease, TaiXiuWorld.Parameters, Ct), Ct);
        await using (held)
        {
            // Committed — and from here on the pool has nothing to give until the opening has answered.
            Assert.Equal(1, await db.ScalarAsync<long>("SELECT count(*) FROM game.round WHERE status = 1"));

            var round = await opening;

            Assert.NotNull(round);
            Assert.Equal(round, await world.Store.ReadRoundAsync(round.Id, Ct));
        }
    }

    [Fact]
    public async Task No_round_opens_while_one_is_live_and_the_next_takes_the_next_session_number()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var first = await world.OpenAsync(lease, Ct);

        Assert.Null(await world.Store.OpenAsync(lease, TaiXiuWorld.Parameters, Ct));
        await world.MakeDueAsync(first.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, first.Id, Thirteen, Ct));
        Assert.Null(await world.Store.OpenAsync(lease, TaiXiuWorld.Parameters, Ct)); // closed is still live: not paid yet
        Assert.True(await world.Store.SettleAsync(lease, first.Id, Ct));
        var second = await world.OpenAsync(lease, Ct);

        Assert.Equal(2, second.Sid);
    }

    // ---- Bets ----

    [Fact]
    public async Task Taken_bets_move_their_stakes_to_the_escrow_and_answer_with_the_totals()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.PlayerAsync(100_000, Ct);
        var b = await world.PlayerAsync(100_000, Ct);
        var first = TaiXiuWorld.Bet(a, Side.Tai, 30_000);
        var second = TaiXiuWorld.Bet(a, Side.Tai, 20_000);
        var third = TaiXiuWorld.Bet(b, Side.Xiu, 10_000);

        var outcome = await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, first, second, third), Ct);

        Assert.Empty(outcome.Refused);
        Assert.Equal(new BetReceipt(50_000, 50_000, 1), outcome.Taken[first.RequestId]);
        Assert.Equal(new BetReceipt(50_000, 50_000, 1), outcome.Taken[second.RequestId]);
        Assert.Equal(new BetReceipt(10_000, 10_000, 1), outcome.Taken[third.RequestId]);
        Assert.Equal(50_000, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(90_000, await world.BalanceAsync(b.Main, Ct));
        Assert.Equal(60_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(3, await db.ScalarAsync<long>($"SELECT count(*) FROM game.bet WHERE round_id = {round.Id} AND refund IS NULL"));
        await LedgerProbe.AssertReconciledAsync(db, expectedTransactions: 3, Ct);
    }

    [Fact]
    public async Task Each_refused_bet_says_why_and_the_rest_of_the_batch_is_taken()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.PlayerAsync(10_000, Ct);
        var b = await world.PlayerAsync(10_000, Ct);
        var c = await world.PlayerAsync(10_000, Ct);
        var ended = await world.PlayerAsync(10_000, Ct);
        await world.RevokeAsync(ended.LoginId, Ct);
        var taken = TaiXiuWorld.Bet(a, Side.Tai, 6_000);
        var otherSide = TaiXiuWorld.Bet(a, Side.Xiu, 1_000);
        var tooMuch = TaiXiuWorld.Bet(a, Side.Tai, 5_000);
        var tooSmall = TaiXiuWorld.Bet(b, Side.Xiu, 999);
        var sessionEnded = TaiXiuWorld.Bet(ended, Side.Xiu, 1_000);
        var alsoTaken = TaiXiuWorld.Bet(c, Side.Xiu, 10_000);

        var outcome = await world.Store.PostBetBatchAsync(
            TaiXiuWorld.Batch(round.Id, taken, otherSide, tooMuch, tooSmall, sessionEnded, alsoTaken), Ct);

        Assert.Equal(new HashSet<Guid> { taken.RequestId, alsoTaken.RequestId }, outcome.Taken.Keys.ToHashSet());
        Assert.Equal(BetRefusal.OtherSide, outcome.Refused[otherSide.RequestId]);
        Assert.Equal(BetRefusal.InsufficientFunds, outcome.Refused[tooMuch.RequestId]);
        Assert.Equal(BetRefusal.BelowMinimum, outcome.Refused[tooSmall.RequestId]);
        Assert.Equal(BetRefusal.SessionEnded, outcome.Refused[sessionEnded.RequestId]);
        Assert.Equal(4_000, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(10_000, await world.BalanceAsync(b.Main, Ct));
        Assert.Equal(10_000, await world.BalanceAsync(ended.Main, Ct));
        Assert.Equal(0, await world.BalanceAsync(c.Main, Ct));
        Assert.Equal(16_000, await world.EscrowAsync(round.Id, Ct));
    }

    /// <summary>
    /// The third money check asks whose the login is, not only whether it lives (review P5.6 round 1, M-9): a bet that
    /// names one player and carries another player's live login is refused, in a batch where that login's own bet — and
    /// the named player's own — are taken. Nothing on the wire can build such a bet today; a later caller must not be able to.
    /// </summary>
    [Fact]
    public async Task A_bet_carrying_another_players_live_login_is_refused_as_a_session_that_ended()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.PlayerAsync(10_000, Ct);
        var b = await world.PlayerAsync(10_000, Ct);
        var borrowed = new BetRequest(Guid.NewGuid(), b.LoginId, a.Id, Side.Tai, 5_000);
        var ownOfA = TaiXiuWorld.Bet(a, Side.Tai, 1_000);
        var ownOfB = TaiXiuWorld.Bet(b, Side.Xiu, 2_000);

        var outcome = await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, borrowed, ownOfA, ownOfB), Ct);

        Assert.Equal(BetRefusal.SessionEnded, Assert.Contains(borrowed.RequestId, outcome.Refused));
        Assert.Equal(new HashSet<Guid> { ownOfA.RequestId, ownOfB.RequestId }, outcome.Taken.Keys.ToHashSet());
        Assert.Equal(10_000 - 1_000, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(10_000 - 2_000, await world.BalanceAsync(b.Main, Ct));
        Assert.Equal(3_000, await world.EscrowAsync(round.Id, Ct));
    }

    [Fact]
    public async Task A_batch_whose_every_bet_is_refused_applies_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.PlayerAsync(1_000, Ct);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        var bet = TaiXiuWorld.Bet(a, Side.Tai, 5_000);

        var outcome = await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, bet), Ct);

        Assert.Empty(outcome.Taken);
        Assert.Equal(BetRefusal.InsufficientFunds, outcome.Refused[bet.RequestId]);
        // Nothing moved: no transaction, no entry, no message, and every balance as it was. One row is new — the round's
        // escrow account, empty: its first batch opens it before its transaction, taken or refused (review P5.6 round 2,
        // M2-6: the opening no longer does, after its COMMIT).
        var after = await LedgerProbe.SnapshotAsync(db, Ct);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.RoundEscrow, round.Id, Ct);
        Assert.Equal(before.Counts, after.Counts);
        Assert.Equal(before.Balances.Append(KeyValuePair.Create(escrow.Value, 0L)).OrderBy(b => b.Key), after.Balances);
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.bet"));
    }

    [Fact]
    public async Task A_round_past_its_close_time_takes_no_bet_even_before_it_is_closed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.PlayerAsync(10_000, Ct);
        await world.MakeDueAsync(round.Id, Ct);
        var bet = TaiXiuWorld.Bet(a, Side.Tai, 5_000);

        var outcome = await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, bet), Ct);

        Assert.Equal(BetRefusal.BettingClosed, outcome.Refused[bet.RequestId]);
        Assert.Equal(10_000, await world.BalanceAsync(a.Main, Ct));
    }

    [Fact]
    public async Task A_batch_resent_under_its_key_is_not_applied_twice_and_reads_back_what_went_in()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.PlayerAsync(10_000, Ct);
        var taken = TaiXiuWorld.Bet(a, Side.Tai, 6_000);
        var refused = TaiXiuWorld.Bet(a, Side.Tai, 6_000);
        var batch = TaiXiuWorld.Batch(round.Id, taken, refused);

        var first = await world.Store.PostBetBatchAsync(batch, Ct);
        var again = await world.Store.PostBetBatchAsync(batch, Ct);

        Assert.Equal(BetRefusal.InsufficientFunds, first.Refused[refused.RequestId]);
        Assert.Equal(first.Taken, again.Taken);
        Assert.Null(again.Refused[refused.RequestId]); // refused the first time; why was not kept
        Assert.Equal(4_000, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(6_000, await world.EscrowAsync(round.Id, Ct));
    }

    // ---- The fate of a batch whose outcome was not known (review P5.6 round 2, M2-1) ----

    /// <summary>
    /// While the round is open nothing is sealed — an attempt in flight may commit yet, a resend may take the bets — and
    /// the fate is not told: not for a batch that was never applied, and not for one that was.
    /// </summary>
    [Fact]
    public async Task The_fate_of_a_batch_is_not_told_while_its_round_is_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.PlayerAsync(10_000, Ct);
        var applied = TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(a, Side.Tai, 6_000));
        var never = TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(a, Side.Tai, 1_000));
        await world.Store.PostBetBatchAsync(applied, Ct);

        Assert.Null(await world.Store.ReadBetBatchFateAsync(applied, Ct));
        Assert.Null(await world.Store.ReadBetBatchFateAsync(never, Ct));
        // Past its close time and not yet closed, the round is still open to an attempt that read it before: not sealed.
        await world.MakeDueAsync(round.Id, Ct);
        Assert.Null(await world.Store.ReadBetBatchFateAsync(applied, Ct));
    }

    /// <summary>
    /// Review P5.6 round 3, M3-6: the status and the bets are read in ONE statement, of one snapshot. Here the read
    /// meets the round's table locked — and behind that lock a bet of the batch goes into the round and the round is
    /// frozen, in one transaction, the way a batch and the freeze behind it end before anybody sees the new status.
    /// The read, once it is let through, sees both or neither: the round is no longer open, and the bet is in it. A
    /// read that fetched the bets FIRST and the status after — every other test of the fate passes with that — finds
    /// no bet (before the lock) and then "not open" (after it): a bet that is in the round answered "not taken".
    /// </summary>
    [Fact]
    public async Task The_fate_read_sees_the_status_and_the_bets_of_one_instant()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.PlayerAsync(10_000, Ct);
        var bet = TaiXiuWorld.Bet(a, Side.Tai, 4_000);
        var batch = TaiXiuWorld.Batch(round.Id, bet);

        await using var writer = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await writer.BeginTransactionAsync(Ct);
        async Task WriteAsync(string sql)
        {
            await using var command = new NpgsqlCommand(sql, writer, transaction);
            await command.ExecuteNonQueryAsync(Ct);
        }

        // Only the round's own table: the bets, the positions and the sides can be read meanwhile.
        await WriteAsync("LOCK TABLE game.round IN ACCESS EXCLUSIVE MODE");
        var reading = world.Store.ReadBetBatchFateAsync(batch, Ct);
        Assert.Equal(1L, await Backends.WaitForBlockedAsync(db.Admin, writer.ProcessID, 1, Ct));

        // The batch's rows and the freeze, as the owner (the guards that hold the game's own statements to the round's
        // status are off: this is what two of its transactions leave together, not one of them).
        await WriteAsync("SET LOCAL session_replication_role = replica");
        await WriteAsync($"INSERT INTO game.round_player (round_id, player_id, side, stake, bets) VALUES ({round.Id}, {a.Id}, 1, 4000, 1)");
        await WriteAsync(
            $"INSERT INTO game.bet (request_id, round_id, player_id, login_id, side, amount) VALUES ('{bet.RequestId}', {round.Id}, {a.Id}, {a.LoginId}, 1, 4000)");
        await WriteAsync($"UPDATE game.round_side SET stake = 4000, players = 1 WHERE round_id = {round.Id} AND side = 1");
        await WriteAsync($"UPDATE game.round SET status = 5, closed_at = clock_timestamp() WHERE id = {round.Id}");
        await transaction.CommitAsync(Ct);

        var fate = await reading.WaitAsync(TimeSpan.FromSeconds(10), Ct);

        Assert.NotNull(fate);
        Assert.Equal(new BetReceipt(4_000, 4_000, 1), fate.Taken[bet.RequestId]);
        Assert.Empty(fate.Refused);
    }

    /// <summary>
    /// Once the round is no longer open — closed, settled, frozen or refunded — the fate is what the round holds: each
    /// bet of the batch that is in it, by request id, with the totals as they stand; the others not taken (why is not
    /// kept). It is a read: nothing is posted, no key claimed.
    /// </summary>
    [Theory]
    [InlineData(RoundStatus.Closed)]
    [InlineData(RoundStatus.Settled)]
    [InlineData(RoundStatus.Voiding)]
    [InlineData(RoundStatus.Voided)]
    public async Task The_fate_of_a_batch_is_read_once_its_round_is_no_longer_open(RoundStatus ended)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.PlayerAsync(10_000, Ct);
        var b = await world.PlayerAsync(10_000, Ct);
        var taken = TaiXiuWorld.Bet(a, Side.Tai, 6_000);
        var refused = TaiXiuWorld.Bet(a, Side.Tai, 6_000);
        var applied = TaiXiuWorld.Batch(round.Id, taken, refused);
        var never = TaiXiuWorld.Bet(b, Side.Xiu, 2_000);
        var lost = TaiXiuWorld.Batch(round.Id, never);
        await world.Store.PostBetBatchAsync(applied, Ct);
        if (ended is RoundStatus.Closed or RoundStatus.Settled)
        {
            await world.MakeDueAsync(round.Id, Ct);
            Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
            Assert.Equal(ended == RoundStatus.Settled, ended == RoundStatus.Settled && await world.Store.SettleAsync(lease, round.Id, Ct));
        }
        else
        {
            Assert.True(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
            Assert.Equal(ended == RoundStatus.Voided, ended == RoundStatus.Voided && await world.Store.VoidAsync(lease, round.Id, Ct));
        }

        Assert.Equal(ended, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var fate = await world.Store.ReadBetBatchFateAsync(applied, Ct);
        var nothing = await world.Store.ReadBetBatchFateAsync(lost, Ct);

        Assert.NotNull(fate);
        Assert.Equal(new BetReceipt(6_000, 6_000, 1), Assert.Single(fate.Taken, t => t.Key == taken.RequestId).Value);
        Assert.Null(Assert.Single(fate.Refused, r => r.Key == refused.RequestId).Value);
        Assert.NotNull(nothing);
        Assert.Empty(nothing.Taken);
        Assert.Null(Assert.Single(nothing.Refused, r => r.Key == never.RequestId).Value);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(1, await db.ScalarAsync<long>($"SELECT count(*) FROM game.bet WHERE round_id = {round.Id}"));
    }

    // ---- Closing and settling ----

    /// <summary>The worked example of THIET-KE-P5 §4.1, end to end through the ledger.</summary>
    [Fact]
    public async Task A_round_closes_with_its_outcome_stored_and_settles_exactly_that_outcome()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.PlayerAsync(1_000_000, Ct);
        var b = await world.PlayerAsync(1_000_000, Ct);
        var c = await world.PlayerAsync(1_000_000, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(a, Side.Tai, 100_000)), Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(b, Side.Xiu, 60_000)), Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(c, Side.Xiu, 50_000)), Ct);
        await world.MakeDueAsync(round.Id, Ct);

        Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
        var closed = await world.Store.ReadRoundAsync(round.Id, Ct);
        // Closing moves no money: the stakes are all still in the escrow.
        Assert.Equal(210_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(RoundStatus.Closed, closed!.Status);
        Assert.Equal(Thirteen, closed.Dice);
        Assert.Equal(100_000, closed.Matched);
        Assert.Equal(10_000, await db.ScalarAsync<long>($"SELECT refund FROM game.bet WHERE player_id = {c.Id}"));
        Assert.Equal(198_000, await db.ScalarAsync<long>($"SELECT payout FROM game.round_player WHERE player_id = {a.Id}"));

        var houseBefore = await world.HouseRakeAsync(Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        Assert.Equal(1_000_000 - 100_000 + 198_000, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(1_000_000 - 60_000, await world.BalanceAsync(b.Main, Ct));
        Assert.Equal(1_000_000 - 50_000 + 10_000, await world.BalanceAsync(c.Main, Ct));
        Assert.Equal(houseBefore + 2_000, await world.HouseRakeAsync(Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(RoundStatus.Settled, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        // 3 coin issues, 3 bets, 1 settlement.
        await LedgerProbe.AssertReconciledAsync(db, expectedTransactions: 7, Ct);
    }

    /// <summary>
    /// Balancing refunds "from the newest bet back", and inside ONE batch the newest is the bet that ARRIVED last — whoever
    /// placed it (review P5.6 round 1, M-10). Three players' bets on the heavier side, in an arrival order that is neither
    /// their ids' nor their amounts': 150,000 on Tài against 80,000 leaves 70,000 to give back — the last bet whole
    /// (40,000), 30,000 of the one before, nothing of the first. Any other order of the batch's rows refunds somebody else.
    /// </summary>
    [Fact]
    public async Task Inside_one_batch_the_bets_that_arrived_last_are_the_ones_balancing_refunds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.PlayerAsync(1_000_000, Ct);
        var b = await world.PlayerAsync(1_000_000, Ct);
        var c = await world.PlayerAsync(1_000_000, Ct);
        var d = await world.PlayerAsync(1_000_000, Ct);
        var first = TaiXiuWorld.Bet(c, Side.Tai, 50_000);
        var other = TaiXiuWorld.Bet(b, Side.Xiu, 80_000);
        var second = TaiXiuWorld.Bet(a, Side.Tai, 60_000);
        var last = TaiXiuWorld.Bet(d, Side.Tai, 40_000);

        Assert.Empty((await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, first, other, second, last), Ct)).Refused);
        await world.MakeDueAsync(round.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));

        async Task<long> RefundAsync(BetRequest bet) =>
            await db.ScalarAsync<long>($"SELECT refund FROM game.bet WHERE request_id = '{bet.RequestId}'");
        Assert.Equal((0L, 0L, 30_000L, 40_000L), (await RefundAsync(first), await RefundAsync(other), await RefundAsync(second), await RefundAsync(last)));
        // The bets' ids — what balancing orders by — follow the arrival.
        Assert.Equal(
            new[] { first.RequestId, other.RequestId, second.RequestId, last.RequestId },
            await db.ScalarAsync<Guid[]>($"SELECT array_agg(request_id ORDER BY id) FROM game.bet WHERE round_id = {round.Id}"));
        Assert.Equal(80_000, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Matched);
    }

    /// <summary>What the narrator reads (§4.9): results oldest first, never an open or refunded round; totals; positions.</summary>
    [Fact]
    public async Task The_narrators_reads_show_results_oldest_first_the_live_totals_and_each_players_position()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.PlayerAsync(100_000, Ct);
        var b = await world.PlayerAsync(100_000, Ct);
        var settled = await world.OpenAsync(lease, Ct);
        await ReachAsync(world, lease, settled.Id, RoundStatus.Settled);
        var refunded = await world.OpenAsync(lease, Ct);
        await ReachAsync(world, lease, refunded.Id, RoundStatus.Voided);
        var round = await world.OpenAsync(lease, Ct);

        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(a, Side.Tai, 5_000), TaiXiuWorld.Bet(b, Side.Xiu, 3_000)), Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(a, Side.Tai, 1_000)), Ct);

        Assert.Equal(new SideTotals(6_000, 1, 3_000, 1), await world.Store.ReadSideTotalsAsync(round.Id, Ct));
        Assert.Equal(new PositionRecord(a.Id, Side.Tai, 6_000, null, null, null), await world.Store.ReadPositionAsync(round.Id, a.Id, Ct));
        Assert.Null(await world.Store.ReadPositionAsync(round.Id, a.Id + 1_000, Ct));
        Assert.Equal([1L], (await world.Store.ReadHistoryAsync(100, Ct)).Select(r => r.Sid));

        await ReachAsync(world, lease, round.Id, RoundStatus.Closed);

        Assert.Equal(
            [new PositionRecord(a.Id, Side.Tai, 6_000, 3_000, 5_940, 60), new PositionRecord(b.Id, Side.Xiu, 3_000, 0, 0, 0)],
            await world.Store.ReadPositionsAsync(round.Id, Ct));
        var history = await world.Store.ReadHistoryAsync(100, Ct);
        Assert.Equal([settled.Sid, round.Sid], history.Select(r => r.Sid));
        Assert.Equal([Thirteen, Thirteen], history.Select(r => r.Dice!.Value));
        Assert.Equal([round.Sid], (await world.Store.ReadHistoryAsync(1, Ct)).Select(r => r.Sid));
    }

    /// <summary>
    /// 1007 (§4.9, E9): a settled round, its newest bets in placement order, each with its own refund — and not a round
    /// closed but not settled yet, whose dice the client is still shaking (review P5.6, N-2).
    /// </summary>
    [Fact]
    public async Task A_session_detail_shows_a_settled_round_and_its_newest_bets_in_placement_order()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.PlayerAsync(100_000, Ct);
        var b = await world.PlayerAsync(100_000, Ct);
        var refunded = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(refunded.Id, TaiXiuWorld.Bet(a, Side.Tai, 1_000)), Ct);
        await ReachAsync(world, lease, refunded.Id, RoundStatus.Voided);
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(a, Side.Tai, 5_000)), Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(b, Side.Xiu, 3_000)), Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(a, Side.Tai, 1_000)), Ct);

        Assert.Null(await world.Store.ReadSessionDetailAsync(round.Sid, 2_000, Ct));
        await ReachAsync(world, lease, round.Id, RoundStatus.Closed);
        Assert.Null(await world.Store.ReadSessionDetailAsync(round.Sid, 2_000, Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        var detail = await world.Store.ReadSessionDetailAsync(round.Sid, 2_000, Ct);

        Assert.Equal(round.Id, detail!.Round.Id);
        Assert.Equal(Thirteen, detail.Round.Dice);
        // Balancing gave back Tài's 3,000 over, from the last bet back: all of the 1,000, then 2,000 of the 5,000.
        Assert.Equal(
            [(Side.Tai, $"name{a.Id}", 5_000L, 2_000L), (Side.Xiu, $"name{b.Id}", 3_000L, 0L), (Side.Tai, $"name{a.Id}", 1_000L, 1_000L)],
            detail.Bets.Select(bet => (bet.Side, bet.DisplayName, bet.Amount, bet.Refund)));
        Assert.True(detail.Bets[0].PlacedAt <= detail.Bets[1].PlacedAt && detail.Bets[1].PlacedAt <= detail.Bets[2].PlacedAt);
        Assert.Equal([3_000L, 1_000L], (await world.Store.ReadSessionDetailAsync(round.Sid, 2, Ct))!.Bets.Select(bet => bet.Amount));
        Assert.Null(await world.Store.ReadSessionDetailAsync(refunded.Sid, 2_000, Ct));
        Assert.Null(await world.Store.ReadSessionDetailAsync(round.Sid + 1, 2_000, Ct));
    }

    /// <summary>
    /// The newest round as a host's view reads it (review P5.6 round 2, NC-4): with the database's own clock in that
    /// read — the clock that stamped the round's times — so that "how long ago" never compares two machines' clocks.
    /// </summary>
    [Fact]
    public async Task The_newest_round_is_read_with_the_databases_clock_in_that_read()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        // Before the game's first round: no round, and the clock all the same.
        var before = await world.Store.ReadLatestRoundSeenAsync(Ct);
        Assert.Null(before.Round);

        // A first round, refunded: the NEWEST round is read, not the first.
        var refunded = await world.OpenAsync(lease, Ct);
        await ReachAsync(world, lease, refunded.Id, RoundStatus.Voided);
        var round = await world.OpenAsync(lease, Ct);
        var open = await world.Store.ReadLatestRoundSeenAsync(Ct);
        Assert.Equal(round, open.Round);
        Assert.True(open.SeenAt >= round.OpensAt && open.SeenAt >= before.SeenAt, $"Read at {open.SeenAt:O}: before the round opened ({round.OpensAt:O}) or before the read before it ({before.SeenAt:O}).");

        await ReachAsync(world, lease, round.Id, RoundStatus.Closed);
        var closed = await world.Store.ReadLatestRoundSeenAsync(Ct);
        var after = await db.ScalarAsync<DateTime>("SELECT clock_timestamp()");
        Assert.Equal(await world.Store.ReadLatestRoundAsync(Ct), closed.Round);
        Assert.Equal((round.Id, RoundStatus.Closed), (closed.Round!.Id, closed.Round.Status));
        Assert.True(closed.SeenAt >= closed.Round.ClosedAt && closed.SeenAt >= open.SeenAt, $"Read at {closed.SeenAt:O}: before the close it shows ({closed.Round.ClosedAt:O}).");
        Assert.True(closed.SeenAt.UtcDateTime <= after, $"Read at {closed.SeenAt:O}: after the database's clock said {after:O}.");
    }

    /// <summary>
    /// 1007 for a refunded session (review P5.6, C-12): it has nothing to show and never will, and the client's "&lt;" asked
    /// for it again at every click — a wall in its statistics popup. The newest settled session before it is served, under
    /// its own number, which the client takes from the answer (TaiXiuSessionAnalyticsView.ts:270).
    /// </summary>
    [Fact]
    public async Task A_refunded_session_asked_for_is_answered_with_the_newest_settled_session_before_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.PlayerAsync(100_000, Ct);
        var older = await world.OpenAsync(lease, Ct);
        await ReachAsync(world, lease, older.Id, RoundStatus.Settled);
        var settled = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(settled.Id, TaiXiuWorld.Bet(a, Side.Tai, 1_000)), Ct);
        await ReachAsync(world, lease, settled.Id, RoundStatus.Settled);
        var refunded = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(refunded.Id, TaiXiuWorld.Bet(a, Side.Tai, 2_000)), Ct);
        await ReachAsync(world, lease, refunded.Id, RoundStatus.Voided);
        var refundedToo = await world.OpenAsync(lease, Ct);
        await ReachAsync(world, lease, refundedToo.Id, RoundStatus.Voided);
        var later = await world.OpenAsync(lease, Ct);
        await ReachAsync(world, lease, later.Id, RoundStatus.Settled);
        var freezing = await world.OpenAsync(lease, Ct);
        await ReachAsync(world, lease, freezing.Id, RoundStatus.Voiding);

        // The session before the refunded one — not the older one, and not the one settled after it.
        var detail = await world.Store.ReadSessionDetailAsync(refunded.Sid, 2_000, Ct);
        Assert.NotNull(detail);
        Assert.Equal((settled.Id, settled.Sid), (detail.Round.Id, detail.Round.Sid));
        Assert.Equal([(Side.Tai, $"name{a.Id}", 1_000L)], detail.Bets.Select(bet => (bet.Side, bet.DisplayName, bet.Amount)));
        // Two refunds in a row are passed in one step.
        Assert.Equal(settled.Sid, (await world.Store.ReadSessionDetailAsync(refundedToo.Sid, 2_000, Ct))!.Round.Sid);
        // A settled session is itself, whatever was refunded around it.
        Assert.Equal(later.Sid, (await world.Store.ReadSessionDetailAsync(later.Sid, 2_000, Ct))!.Round.Sid);
        // A session still being refunded has not ended; refunded, it too leads back to the newest settled one before it.
        Assert.Null(await world.Store.ReadSessionDetailAsync(freezing.Sid, 2_000, Ct));
        Assert.True(await world.Store.VoidAsync(lease, freezing.Id, Ct));
        Assert.Equal(later.Sid, (await world.Store.ReadSessionDetailAsync(freezing.Sid, 2_000, Ct))!.Round.Sid);
        // No such session: nothing.
        Assert.Null(await world.Store.ReadSessionDetailAsync(freezing.Sid + 1, 2_000, Ct));
    }

    /// <summary>
    /// The bettors of refunded rounds (review P5.6, C-6), for the notice a bettor who was away is owed: the rounds refunded
    /// since a moment, among a range of sessions — never a round played out, never one still open.
    /// </summary>
    [Fact]
    public async Task The_bettors_of_the_rounds_refunded_since_a_moment_are_read_for_a_range_of_sessions()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.PlayerAsync(100_000, Ct);
        var b = await world.PlayerAsync(100_000, Ct);
        var c = await world.PlayerAsync(100_000, Ct);
        var played = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(played.Id, TaiXiuWorld.Bet(a, Side.Tai, 1_000)), Ct);
        await ReachAsync(world, lease, played.Id, RoundStatus.Settled);
        var first = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(first.Id, TaiXiuWorld.Bet(b, Side.Xiu, 3_000), TaiXiuWorld.Bet(a, Side.Tai, 5_000)), Ct);
        await ReachAsync(world, lease, first.Id, RoundStatus.Voided);
        var second = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(second.Id, TaiXiuWorld.Bet(c, Side.Tai, 2_000)), Ct);
        await ReachAsync(world, lease, second.Id, RoundStatus.Voided);
        // Refunded with no bet in it: nobody to tell.
        var empty = await world.OpenAsync(lease, Ct);
        await ReachAsync(world, lease, empty.Id, RoundStatus.Voided);
        var open = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(open.Id, TaiXiuWorld.Bet(a, Side.Tai, 1_000)), Ct);
        var firstRefundedAt = (await world.Store.ReadRoundAsync(first.Id, Ct))!.VoidedAt!.Value;
        var secondRefundedAt = (await world.Store.ReadRoundAsync(second.Id, Ct))!.VoidedAt!.Value;
        var before = firstRefundedAt - TimeSpan.FromHours(1);
        async Task<(long Sid, long PlayerId)[]> BettorsAsync(long fromSid, long untilSid, DateTimeOffset since) =>
            [.. (await world.Store.ReadRefundedBettorsAsync(fromSid, untilSid, since, Ct)).Select(bettor => (bettor.Sid, bettor.PlayerId))];

        // Every session: the two refunded rounds with a bet, by session then by player.
        var all = await world.Store.ReadRefundedBettorsAsync(played.Sid, open.Sid, before, Ct);
        Assert.Equal([(first.Sid, a.Id), (first.Sid, b.Id), (second.Sid, c.Id)], all.Select(bettor => (bettor.Sid, bettor.PlayerId)));
        Assert.Equal([firstRefundedAt, firstRefundedAt, secondRefundedAt], all.Select(bettor => bettor.VoidedAt));

        // The range of sessions, both ends included.
        Assert.Equal([(first.Sid, a.Id), (first.Sid, b.Id)], await BettorsAsync(played.Sid, first.Sid, before));
        Assert.Equal([(second.Sid, c.Id)], await BettorsAsync(second.Sid, open.Sid, before));
        Assert.Empty(await BettorsAsync(empty.Sid, open.Sid, before));
        // Since a moment, that moment included.
        Assert.Equal([(second.Sid, c.Id)], await BettorsAsync(played.Sid, open.Sid, secondRefundedAt));
        Assert.Empty(await BettorsAsync(played.Sid, open.Sid, secondRefundedAt + TimeSpan.FromMilliseconds(1)));
    }

    /// <summary>1009 (§4.9, E9): settled rounds only, newest first, the outcome stored and the time of the first bet.</summary>
    [Fact]
    public async Task A_players_bet_history_holds_its_settled_rounds_newest_first_with_the_time_of_its_first_bet()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.PlayerAsync(100_000, Ct);
        var b = await world.PlayerAsync(100_000, Ct);
        var first = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(first.Id, TaiXiuWorld.Bet(a, Side.Tai, 4_000), TaiXiuWorld.Bet(b, Side.Xiu, 3_000)), Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(first.Id, TaiXiuWorld.Bet(a, Side.Tai, 1_000)), Ct);
        await ReachAsync(world, lease, first.Id, RoundStatus.Settled);
        var refunded = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(refunded.Id, TaiXiuWorld.Bet(a, Side.Xiu, 2_000)), Ct);
        await ReachAsync(world, lease, refunded.Id, RoundStatus.Voided);
        var last = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(last.Id, TaiXiuWorld.Bet(a, Side.Xiu, 2_000), TaiXiuWorld.Bet(b, Side.Tai, 2_000)), Ct);
        await ReachAsync(world, lease, last.Id, RoundStatus.Closed);

        // Closed is not settled yet: only the first round shows.
        var history = await world.Store.ReadBetHistoryAsync(a.Id, 0, 500, Ct);
        var item = Assert.Single(history);
        Assert.Equal((first.Sid, Side.Tai, Thirteen, 5_000L, 2_000L, 5_940L), (item.Sid, item.Side, item.Dice, item.Stake, item.Refund, item.Payout));
        Assert.Equal(
            await db.ScalarAsync<DateTime>($"SELECT min(placed_at) FROM game.bet WHERE round_id = {first.Id} AND player_id = {a.Id}"),
            item.PlacedAt.UtcDateTime);

        Assert.True(await world.Store.SettleAsync(lease, last.Id, Ct));
        Assert.Equal([last.Sid, first.Sid], (await world.Store.ReadBetHistoryAsync(a.Id, 0, 500, Ct)).Select(i => i.Sid));
        Assert.Equal([first.Sid], (await world.Store.ReadBetHistoryAsync(a.Id, 1, 500, Ct)).Select(i => i.Sid));
        Assert.Equal([last.Sid], (await world.Store.ReadBetHistoryAsync(a.Id, 0, 1, Ct)).Select(i => i.Sid));
        Assert.Equal(0L, (await world.Store.ReadBetHistoryAsync(a.Id, 0, 500, Ct))[0].Payout);
    }

    [Fact]
    public async Task The_runtime_role_cannot_rewrite_when_a_player_first_bet_in_a_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var command = db.App.CreateCommand("UPDATE game.round_player SET placed_at = now()");

        var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }

    [Fact]
    public async Task A_round_does_not_close_before_its_time()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);

        Assert.False(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
        Assert.Equal(RoundStatus.Open, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    [Fact]
    public async Task A_round_without_bets_closes_and_settles_without_a_ledger_transaction()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.MakeDueAsync(round.Id, Ct);

        Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        var settled = await world.Store.ReadRoundAsync(round.Id, Ct);
        Assert.Equal(RoundStatus.Settled, settled!.Status);
        Assert.Equal(0, settled.Matched);
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction"));
    }

    [Fact]
    public async Task Settling_again_moves_nothing_and_an_open_round_cannot_be_settled()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.PlayerAsync(10_000, Ct);
        var b = await world.PlayerAsync(10_000, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(a, Side.Tai, 5_000), TaiXiuWorld.Bet(b, Side.Xiu, 5_000)), Ct);

        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
        await world.MakeDueAsync(round.Id, Ct);
        await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        var after = await LedgerProbe.SnapshotAsync(db, Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        LedgerProbe.AssertUnchanged(after, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(10_000 - 5_000 + 9_900, await world.BalanceAsync(a.Main, Ct));
    }

    /// <summary>
    /// The settlement's time is checked where the close's is — in the statement, on the database's clock (review P5.6
    /// round 1, D-5 / M-7): asked before the delay is over, with or without bets, the round stays closed and no coin moves;
    /// asked for "now" (a game that stops for good), it is settled.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_closed_round_is_not_settled_before_the_delay_it_is_asked_with_has_passed(bool withBets)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.PlayerAsync(10_000, Ct);
        var b = await world.PlayerAsync(10_000, Ct);
        if (withBets)
        {
            await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(a, Side.Tai, 5_000), TaiXiuWorld.Bet(b, Side.Xiu, 5_000)), Ct);
        }

        await world.MakeDueAsync(round.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        Assert.False(await world.Store.SettleAsync(lease, round.Id, TimeSpan.FromSeconds(30), Ct));

        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(RoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, TimeSpan.Zero, Ct));
        Assert.Equal(RoundStatus.Settled, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        Assert.Equal(withBets ? 1 : 0, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE kind = {(short)TransactionKind.Settle}"));
        // Emptied, when there were bets; a round nobody bet in never had an escrow account to empty.
        Assert.Equal(withBets ? 0 : null, await world.EscrowAsync(round.Id, Ct));
    }

    /// <summary>
    /// The other side of the delay: once it HAS passed since the close on the database's clock, the settlement applies —
    /// the database asks for no more than it was asked to hold. The round closed nine seconds ago; asked with nine
    /// seconds, it is settled. (Asked with more than has passed, it is not: the test above.)
    /// </summary>
    [Fact]
    public async Task A_closed_round_is_settled_as_soon_as_the_delay_it_is_asked_with_has_passed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.PlayerAsync(10_000, Ct);
        var b = await world.PlayerAsync(10_000, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(a, Side.Tai, 5_000), TaiXiuWorld.Bet(b, Side.Xiu, 5_000)), Ct);
        await world.MakeDueAsync(round.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
        // As the OWNER with the triggers off (a closed round keeps its close time for everyone else): closed nine seconds ago.
        await TamperAsync(db, $"UPDATE game.round SET closed_at = closed_at - interval '9 seconds' WHERE id = {round.Id}");

        Assert.True(await world.Store.SettleAsync(lease, round.Id, TimeSpan.FromSeconds(9), Ct));

        var settled = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal(RoundStatus.Settled, settled.Status);
        Assert.True(settled.SettledAt - settled.ClosedAt >= TimeSpan.FromSeconds(9));
        Assert.Equal(10_000 - 5_000 + 9_900, await world.BalanceAsync(a.Main, Ct));
    }

    /// <summary>
    /// "Not yet" costs one statement that locks nothing (review P5.6 round 2, M2-3). The time condition sits in the
    /// transition, the first statement INSIDE the ledger transaction — after every player's account was locked: a
    /// settlement asked before it was due (a host whose clock runs ahead of the database's asks every 100 ms until the
    /// database agrees) read every position, locked every account, learnt "not yet" and rolled back, each time. Here a
    /// player's account is locked by somebody else (a transfer in flight): the early settlement answers "not yet" all
    /// the same, at once — it never came near an account.
    /// </summary>
    [Fact]
    public async Task A_settlement_asked_before_it_is_due_answers_without_locking_an_account()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.PlayerAsync(10_000, Ct);
        var b = await world.PlayerAsync(10_000, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(a, Side.Tai, 5_000), TaiXiuWorld.Bet(b, Side.Xiu, 5_000)), Ct);
        await world.MakeDueAsync(round.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        await using var other = await db.Admin.OpenConnectionAsync(Ct);
        await using var holding = await other.BeginTransactionAsync(Ct);
        await using (var hold = new NpgsqlCommand($"SELECT 1 FROM ledger.account WHERE id = {a.Main.Value} FOR UPDATE", other, holding))
        {
            await hold.ExecuteScalarAsync(Ct);
        }

        Assert.False(await world.Store.SettleAsync(lease, round.Id, TimeSpan.FromSeconds(30), Ct));

        await holding.RollbackAsync(Ct);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, TimeSpan.Zero, Ct));
        // Asked again with a delay that is not over: found applied under its key, as ever — the look answers only for a
        // round that is still closed.
        Assert.True(await world.Store.SettleAsync(lease, round.Id, TimeSpan.FromHours(1), Ct));
    }

    /// <summary>
    /// That look is a filter, not the fence: the transition keeps the time condition itself, in the statement that moves
    /// the money. Here the look sees a round long due (its close stamped an hour back); between the look and the
    /// transaction the stamp is put back, as if the look had been wrong; the settlement is refused all the same and no
    /// coin moves.
    /// </summary>
    [Fact]
    public async Task A_settlement_is_held_to_its_delay_by_its_own_statement_whatever_the_look_before_it_saw()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.PlayerAsync(10_000, Ct);
        var b = await world.PlayerAsync(10_000, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(a, Side.Tai, 5_000), TaiXiuWorld.Bet(b, Side.Xiu, 5_000)), Ct);
        await world.MakeDueAsync(round.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
        await TamperAsync(db, $"UPDATE game.round SET closed_at = closed_at - interval '1 hour' WHERE id = {round.Id}");
        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        await using var single = new OneConnectionStore(db);

        var (settling, gate) = await single.StopAfterFirstStatementAsync(
            store => store.SettleAsync(lease, round.Id, TimeSpan.FromMinutes(30), Ct), Ct);
        await using (gate)
        {
            Assert.False(settling.IsCompleted, "the settlement was to be stopped after its look at the due time");
            await TamperAsync(db, $"UPDATE game.round SET closed_at = closed_at + interval '1 hour' WHERE id = {round.Id}");
        }

        Assert.False(await settling);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(RoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    /// <summary>
    /// The next round opens no earlier than the last one's close plus its paying time, on the database's clock — the
    /// client counts the paying time down to the new round. A refunded round has no paying time: the next opens at once.
    /// </summary>
    [Fact]
    public async Task The_next_round_does_not_open_inside_the_paying_time_of_a_settled_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var first = await world.OpenAsync(lease, Ct);
        await world.MakeDueAsync(first.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, first.Id, Thirteen, Ct));
        Assert.True(await world.Store.SettleAsync(lease, first.Id, Ct));

        // Settled a moment ago, paying time 15 s: not yet.
        Assert.Null(await world.Store.OpenAsync(lease, TaiXiuWorld.Parameters, Ct));
        Assert.Equal(1, await db.ScalarAsync<long>("SELECT count(*) FROM game.round"));
        await world.MakePaidAsync(Ct);
        var second = await world.Store.OpenAsync(lease, TaiXiuWorld.Parameters, Ct);

        Assert.NotNull(second);
        var settled = await world.Store.ReadRoundAsync(first.Id, Ct);
        Assert.True(second.OpensAt >= settled!.ClosedAt!.Value + settled.Parameters.Paying);
        // After a refund the next round opens at once.
        Assert.True(await world.Store.FreezeForVoidAsync(lease, second.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, second.Id, Ct));
        Assert.NotNull(await world.Store.OpenAsync(lease, TaiXiuWorld.Parameters, Ct));
    }

    /// <summary>
    /// The same rule while the last round's settlement is IN FLIGHT (review P5.6 round 2, M2-4): its UPDATE to "settled"
    /// is not committed yet, so the opening's statement still sees the round closed. The rule used to look only at a
    /// round it saw settled and left a live one to the unique index — whose check WAITS for the settlement, finds no live
    /// round once it has committed, and lets the insert through: the next round opened the instant the last was settled,
    /// seconds inside the paying time the client is counting down. The rule refuses a live newest round itself: the
    /// opening answers "not yet" from what its own statement sees, without waiting.
    /// </summary>
    [Fact]
    public async Task The_next_round_does_not_open_while_the_settlement_of_the_last_one_is_in_flight()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var first = await world.OpenAsync(lease, Ct);
        await world.MakeDueAsync(first.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, first.Id, Thirteen, Ct));

        // The settlement of a round nobody bet in, as the store issues it, held just before its COMMIT.
        await using var settling = await db.Admin.OpenConnectionAsync(Ct);
        await using var settlement = await settling.BeginTransactionAsync(Ct);
        await using (var settle = new NpgsqlCommand(
            $"UPDATE game.round SET status = 3, settled_at = clock_timestamp() WHERE id = {first.Id} AND status = 2",
            settling,
            settlement))
        {
            Assert.Equal(1, await settle.ExecuteNonQueryAsync(Ct));
        }

        var opening = world.Store.OpenAsync(lease, TaiXiuWorld.Parameters, Ct);
        // Until the opening has answered — or is seen waiting for the settlement's row, as it did when the unique index
        // was all that stopped it: then only the COMMIT lets it go on.
        while (!opening.IsCompleted
               && await db.ScalarAsync<long>("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'") == 0)
        {
            await Task.Delay(10, Ct);
        }

        await settlement.CommitAsync(Ct);

        Assert.Null(await opening);
        Assert.Equal(1, await db.ScalarAsync<long>("SELECT count(*) FROM game.round"));
        // And once the paying time is over the next round opens, as ever.
        await world.MakePaidAsync(Ct);
        Assert.NotNull(await world.Store.OpenAsync(lease, TaiXiuWorld.Parameters, Ct));
    }

    // ---- Voids ----

    [Fact]
    public async Task A_frozen_round_takes_no_more_bets_and_its_void_refunds_every_stake_whole()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.PlayerAsync(10_000, Ct);
        var b = await world.PlayerAsync(10_000, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(a, Side.Tai, 7_000), TaiXiuWorld.Bet(b, Side.Xiu, 2_000)), Ct);

        Assert.True(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
        var late = TaiXiuWorld.Bet(a, Side.Tai, 1_000);
        Assert.Equal(BetRefusal.BettingClosed, (await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, late), Ct)).Refused[late.RequestId]);
        Assert.False(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
        Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));

        Assert.Equal(10_000, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(10_000, await world.BalanceAsync(b.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(RoundStatus.Voided, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        await LedgerProbe.AssertReconciledAsync(db, expectedTransactions: 4, Ct);
    }

    [Fact]
    public async Task A_round_with_dice_is_never_frozen_to_void()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.MakeDueAsync(round.Id, Ct);
        await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct);

        Assert.False(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
        Assert.False(await world.Store.VoidAsync(lease, round.Id, Ct));
        Assert.Equal(RoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    /// <summary>
    /// What one lease can do with one open round is decided by the DATABASE, each statement holding its own half (review
    /// P5.6 round 3, D3-2). A round not yet due on the database's clock is not closed — and may be frozen for a stop,
    /// stamped before its close time. A round that is due is not frozen for a stop, whoever asks and in whatever order:
    /// its driver was there, and closes it. The freeze used to have no condition of its own: a stop's refund was kept
    /// from a due round only by the driver asking the close first, and by what it took a refused close to mean.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_stop_freezes_an_open_round_only_while_it_is_not_yet_due_and_a_due_round_is_closed(bool due)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        if (due)
        {
            await world.MakeDueAsync(round.Id, Ct);
        }

        // Asked in the order that used to refund a due round: the freeze of a stop first.
        var frozen = await world.Store.FreezeForVoidAsync(lease, round.Id, Ct);
        var missed = await world.Store.FreezeMissedCloseAsync(lease, round.Id, Ct);
        var closed = await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct);

        Assert.Equal((!due, false, due), (frozen, missed, closed));
        var ended = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal(due ? RoundStatus.Closed : RoundStatus.Voiding, ended.Status);
        // One reading of the clock decided and stamped: a round frozen for a stop was frozen before its close time.
        Assert.Equal(due, ended.ClosedAt >= ended.ClosesAt);
    }

    // ---- The escrow brake ----

    [Fact]
    public async Task An_outcome_that_does_not_add_up_to_the_escrow_is_never_paid()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.PlayerAsync(10_000, Ct);
        var b = await world.PlayerAsync(10_000, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(a, Side.Tai, 5_000), TaiXiuWorld.Bet(b, Side.Xiu, 5_000)), Ct);
        await world.MakeDueAsync(round.Id, Ct);
        await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct);
        await TamperAsync(db, $"UPDATE game.round_player SET payout = payout + 1 WHERE player_id = {a.Id}");

        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        await Assert.ThrowsAsync<EscrowMismatchException>(() => world.Store.SettleAsync(lease, round.Id, Ct));

        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(RoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    [Fact]
    public async Task An_escrow_that_does_not_hold_every_stake_is_never_paid_out()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.PlayerAsync(10_000, Ct);
        var b = await world.PlayerAsync(10_000, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(a, Side.Tai, 5_000), TaiXiuWorld.Bet(b, Side.Xiu, 5_000)), Ct);
        await world.MakeDueAsync(round.Id, Ct);
        await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct);
        // The stored outcome still adds up — one more staked, one more refunded — but the escrow never received that coin.
        await TamperAsync(db, $"UPDATE game.round_player SET stake = stake + 1, refund = refund + 1 WHERE player_id = {b.Id}");

        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        await Assert.ThrowsAsync<EscrowMismatchException>(() => world.Store.SettleAsync(lease, round.Id, Ct));

        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(RoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    // ---- A crash inside the money transitions (V5, database side) ----

    public static TheoryData<LedgerFaultPoint> EveryFaultPoint => new(Enum.GetValues<LedgerFaultPoint>());

    /// <summary>
    /// "Settled" and "paid" are one transaction: a crash at any point leaves the round closed and every coin where it was,
    /// and the next attempt settles it. A settlement split in two — the status first, the money after — would leave a
    /// round settled that nobody was paid for.
    /// </summary>
    [Theory]
    [MemberData(nameof(EveryFaultPoint))]
    public async Task A_crash_inside_the_settlement_leaves_the_round_closed_and_its_money_where_it_was(LedgerFaultPoint point)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.PlayerAsync(10_000, Ct);
        var b = await world.PlayerAsync(10_000, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(a, Side.Tai, 5_000), TaiXiuWorld.Bet(b, Side.Xiu, 5_000)), Ct);
        await world.MakeDueAsync(round.Id, Ct);
        await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        db.Ledger.FaultInjector = (at, _, _) => at == point ? throw new IOException($"crash at {at}") : Task.CompletedTask;

        await Assert.ThrowsAnyAsync<Exception>(() => world.Store.SettleAsync(lease, round.Id, Ct));

        db.Ledger.FaultInjector = null;
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(RoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    [Theory]
    [MemberData(nameof(EveryFaultPoint))]
    public async Task A_crash_inside_the_void_leaves_the_round_frozen_and_its_money_where_it_was(LedgerFaultPoint point)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.PlayerAsync(10_000, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(a, Side.Tai, 5_000)), Ct);
        await world.Store.FreezeForVoidAsync(lease, round.Id, Ct);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        db.Ledger.FaultInjector = (at, _, _) => at == point ? throw new IOException($"crash at {at}") : Task.CompletedTask;

        await Assert.ThrowsAnyAsync<Exception>(() => world.Store.VoidAsync(lease, round.Id, Ct));

        db.Ledger.FaultInjector = null;
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(RoundStatus.Voiding, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));
        Assert.Equal(10_000, await world.BalanceAsync(a.Main, Ct));
    }

    // ---- The transition trigger ----

    [Theory]
    [InlineData(1, 3)]
    [InlineData(1, 4)]
    [InlineData(1, 1)]
    [InlineData(2, 4)]
    [InlineData(2, 5)]
    [InlineData(2, 2)]
    [InlineData(3, 4)]
    [InlineData(3, 1)]
    [InlineData(5, 2)]
    [InlineData(4, 5)]
    public async Task No_other_transition_is_possible_even_for_the_owner(short from, short to)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        await ReachAsync(world, lease, round.Id, (RoundStatus)from);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => SetStatusAsOwnerAsync(db, round.Id, to));

        Assert.Equal("GAM01", refused.SqlState);
    }

    [Fact]
    public async Task The_dice_of_a_closed_round_cannot_change_on_its_way_to_settled()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        await ReachAsync(world, lease, round.Id, RoundStatus.Closed);

        await using var command = db.Admin.CreateCommand(
            $"UPDATE game.round SET status = 3, settled_at = now(), die1 = 6 WHERE id = {round.Id}");
        var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));

        Assert.Equal("GAM02", refused.SqlState);
    }

    [Fact]
    public async Task The_runtime_role_cannot_insert_a_round_past_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var command = db.App.CreateCommand(
            """
            INSERT INTO game.round (game_id, sid, status, bet_ms, pay_ms, rake_bp, min_stake, opens_at, closes_at)
            VALUES (100, 1, 3, 1000, 15000, 0, 1, now(), now() + interval '1 second')
            """);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }

    private static async Task ReachAsync(TaiXiuWorld world, TaiXiuLease lease, long roundId, RoundStatus status)
    {
        if (status == RoundStatus.Open)
        {
            return;
        }

        if (status is RoundStatus.Voiding or RoundStatus.Voided)
        {
            Assert.True(await world.Store.FreezeForVoidAsync(lease, roundId, Ct));
            if (status == RoundStatus.Voided)
            {
                Assert.True(await world.Store.VoidAsync(lease, roundId, Ct));
            }

            return;
        }

        await world.MakeDueAsync(roundId, Ct);
        Assert.True(await world.Store.CloseAsync(lease, roundId, Thirteen, Ct));
        if (status == RoundStatus.Settled)
        {
            Assert.True(await world.Store.SettleAsync(lease, roundId, Ct));
        }
    }

    /// <summary>
    /// Rewrites a stored outcome as the owner with the triggers switched off on purpose: since V009 the database refuses
    /// such a rewrite from every role, so this is the only way left to build the state the escrow brake exists for.
    /// </summary>
    private static async Task TamperAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }

    /// <summary>Sets the status with whatever the target status's constraints need, so only the trigger can refuse.</summary>
    private static async Task SetStatusAsOwnerAsync(TestDatabase db, long roundId, short to)
    {
        var columns = to switch
        {
            1 => "closed_at = NULL, settled_at = NULL, voided_at = NULL, die1 = NULL, die2 = NULL, die3 = NULL, matched = NULL",
            2 => "closed_at = coalesce(closed_at, now()), settled_at = NULL, voided_at = NULL, die1 = 2, die2 = 5, die3 = 6, matched = coalesce(matched, 0)",
            3 => "closed_at = coalesce(closed_at, now()), settled_at = now(), voided_at = NULL, die1 = coalesce(die1, 2), die2 = coalesce(die2, 5), die3 = coalesce(die3, 6), matched = coalesce(matched, 0)",
            4 => "closed_at = coalesce(closed_at, now()), settled_at = NULL, voided_at = now(), die1 = NULL, die2 = NULL, die3 = NULL, matched = NULL",
            _ => "closed_at = coalesce(closed_at, now()), settled_at = NULL, voided_at = NULL, die1 = NULL, die2 = NULL, die3 = NULL, matched = NULL",
        };
        await using var command = db.Admin.CreateCommand($"UPDATE game.round SET status = {to}, {columns} WHERE id = {roundId}");
        await command.ExecuteNonQueryAsync(Ct);
    }

    // ---- Admin set-result (chỉnh cầu, V037) ----

    [Fact]
    public async Task A_pending_result_override_forces_the_dice_of_the_next_close()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync("host-a", Ct);
        var round = await world.OpenAsync(lease, Ct);
        await SetOverrideAsync(db, 6, 6, 6);
        await world.MakeDueAsync(round.Id, Ct);

        // The crypto roll would be 2-5-6, the override is 6-6-6; no real player bet, so the override wins — and the stored
        // outcome settlement pays is the forced one.
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));

        Assert.Equal("6-6-6", await db.ScalarAsync<string>($"SELECT die1 || '-' || die2 || '-' || die3 FROM game.round WHERE id = {round.Id}"));
        Assert.Equal(1, await db.ScalarAsync<int>(
            $"SELECT count(*)::int FROM game.taixiu_result_override WHERE game_id = 100 AND status = 2 AND applied_round_id = {round.Id} AND applied_at IS NOT NULL"));
    }

    [Fact]
    public async Task A_kind_1_bettor_does_not_block_the_override_in_the_lab()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync("host-a", Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.PlayerAsync(100_000, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(player, Side.Tai, 1_000)), Ct);
        Assert.Equal(1, await db.ScalarAsync<int>(
            $"SELECT count(*)::int FROM game.round_player WHERE round_id = {round.Id} AND player_id = {player.Id}"));
        await SetOverrideAsync(db, 6, 6, 6);
        await world.MakeDueAsync(round.Id, Ct);

        // V043: the real-bettor block is retired in the lab — while sign-up is closed (TaiXiuWorld sets
        // Identity:RegistrationOpen = false) every kind-1 account is the owner's own, so game.round_has_blocking_stake is
        // constant false and the override wins even though a kind-1 player is betting: 6-6-6 is forced, override applied.
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));

        Assert.Equal("6-6-6", await db.ScalarAsync<string>($"SELECT die1 || '-' || die2 || '-' || die3 FROM game.round WHERE id = {round.Id}"));
        Assert.Equal(1, await db.ScalarAsync<int>(
            $"SELECT count(*)::int FROM game.taixiu_result_override WHERE game_id = 100 AND status = 2 AND applied_round_id = {round.Id} AND applied_at IS NOT NULL"));
    }

    /// <summary>A pending override for Tài Xỉu (gid 100), written as the OWNER — the admin service's own write path has its own tests.</summary>
    private static async Task SetOverrideAsync(TestDatabase db, int die1, int die2, int die3)
    {
        await using var insert = db.Admin.CreateCommand(
            $"INSERT INTO game.taixiu_result_override (game_id, die1, die2, die3, created_by) VALUES (100, {die1}, {die2}, {die3}, 'admin:tester')");
        await insert.ExecuteNonQueryAsync(Ct);
    }
}
