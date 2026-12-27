using Games.RongHo;
using Games.RongHo.Ktek;
using Npgsql;
using Platform.Infrastructure.Games.RongHo;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.RongHo;

/// <summary>
/// The Ktek bundle (2507) on the family's tables (V100 widened by V1075): nineteen gates, no slot gems, an MD5 published at
/// the open, and the bundle's OWN paytable. On real PostgreSQL, through the runtime role, every money result read back from
/// the ledger. The amounts are worked out by hand from docs/cong/go88/HOP-DONG-RONG-HO-3919.md §2.2 — Rồng/Hổ 2 with half
/// back on a tie, Hoà 16, colour 1.95, Tài/Xỉu 2.1, a suit 3.9 — never by the code under test.
/// </summary>
public sealed class RongHoKtekRoundStoreTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;

    /// <summary>The Dragon's king of spades against the Tiger's nine of hearts: the Dragon wins.</summary>
    private static readonly Coup DragonOnABlackKing = RongHoWorld.Deal("ks", "9h");

    /// <summary>Sevens: a tie, and a rank that is neither Tài nor Xỉu.</summary>
    private static readonly Coup Sevens = RongHoWorld.Deal("7s", "7h");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<RongHoWorld> KtekAsync(TestDatabase db) =>
        RongHoWorld.CreateAsync(db, Ct, version: RongHoWorld.KtekGameId);

    // ---- The commitment ----

    [Fact]
    public async Task A_round_opens_with_its_hash_and_without_the_other_versions_gems()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KtekAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        var round = await world.OpenAsync(lease, DragonOnABlackKing, Ct);

        Assert.Null(round.Gems);
        Assert.False(round.Steered);
        Assert.True(round.Commitment.HasValue);
        var commitment = round.Commitment.Value;
        Assert.Equal(RongHoWorld.Key, commitment.Key);
        Assert.Equal(5, commitment.KeyIndex);
        Assert.Equal(RongHoKtekCommitment.Md5Of(DragonOnABlackKing, RongHoWorld.Key, 5), commitment.Md5);

        // The row itself: the database checked the hash against the cards (V1075's ck_rongho_round_commitment).
        Assert.Equal(commitment.Md5, await db.ScalarAsync<string>($"SELECT md5 FROM game.rongho_round WHERE id = {round.Id}"));
        Assert.Equal(1, await db.ScalarAsync<long>(
            $"SELECT count(*)::bigint FROM game.rongho_round WHERE id = {round.Id} AND gem1 IS NULL AND gem5 IS NULL AND NOT steered"));
    }

    /// <summary>🔴 The hash the database checks is the BUNDLE's splice — at keyI, not one character later, and over the
    /// bundle's own card numbers. A round whose md5 is Baccarat Kim Tài's splice of the same key is refused.</summary>
    [Fact]
    public async Task A_hash_spliced_the_other_bundles_way_is_refused_by_the_database()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KtekAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        const int keyIndex = 5;

        // Splicing at keyIndex + 1 is exactly what Baccarat Kim Tài's BTMD5v2 does with keyI = keyIndex, so this IS the hash
        // a store that copied the other bundle's rule would publish for this round.
        var wrong = RongHoKtekCommitment.Md5Of(DragonOnABlackKing, RongHoWorld.Key, keyIndex + 1);
        Assert.NotEqual(RongHoKtekCommitment.Md5Of(DragonOnABlackKing, RongHoWorld.Key, keyIndex), wrong);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => world.Store.OpenAsync(
            lease, RongHoWorld.Schedule, RongHoWorld.MinimumStake, DragonOnABlackKing,
            gems: null, new RoundCommitment(RongHoWorld.Key, keyIndex, wrong), Ct));
        Assert.Equal("ck_rongho_round_commitment", refused.ConstraintName);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(37)]
    public async Task A_key_index_outside_the_key_is_refused(int keyIndex)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KtekAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        // The rules layer refuses it before the database ever sees it...
        Assert.Throws<ArgumentOutOfRangeException>(() => new RongHoKtekDraw(DragonOnABlackKing, RongHoWorld.Key, keyIndex));

        // ... and the database refuses it too, whatever the host believes (V1075: key_index BETWEEN 0 AND 36).
        var refused = await Assert.ThrowsAsync<PostgresException>(() => world.Store.OpenAsync(
            lease, RongHoWorld.Schedule, RongHoWorld.MinimumStake, DragonOnABlackKing,
            gems: null, new RoundCommitment(RongHoWorld.Key, keyIndex, new string('a', 32)), Ct));
        Assert.Equal("ck_rongho_round_key_index", refused.ConstraintName);
    }

    // ---- The nineteen gates ----

    /// <summary>🔴 The gate ids are the VERSION's, not the table's: 2507 takes a bet on gate 19, 507 refuses the same bet.</summary>
    [Fact]
    public async Task A_gate_of_this_version_is_taken_and_the_other_version_refuses_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var ktek = await KtekAsync(db);
        var ktekLease = await ktek.LeaseAsync(cancellationToken: Ct);
        var ktekRound = await ktek.BettingAsync(ktekLease, DragonOnABlackKing, Ct);
        var p1 = await ktek.Players.PlayerAsync(Funds, Ct);

        var onNineteen = RongHoWorld.RequestOn(p1, 1, ((int)RongHoKtekGate.TigerSpade, 1_000));
        Assert.Null((await ktek.BetAsync(ktekRound.Id, Ct, onNineteen)).Answers[onNineteen.RequestId].Refusal);

        var dual = await RongHoWorld.CreateAsync(db, Ct);
        var dualLease = await dual.LeaseAsync("host-b", Ct);
        var dualRound = await dual.BettingAsync(dualLease, DragonOnABlackKing, Ct);
        var p2 = await dual.Players.PlayerAsync(Funds, Ct);

        foreach (var gate in new[] { 8, 12, 19 })
        {
            var tooHigh = RongHoWorld.RequestOn(p2, gate, (gate, 1_000));
            Assert.Equal(BetRefusal.Malformed, (await dual.BetAsync(dualRound.Id, Ct, tooHigh)).Answers[tooHigh.RequestId].Refusal);
        }

        Assert.Equal(Funds, await dual.BalanceAsync(p2.Main, Ct));
    }

    /// <summary>The limits carry the version they number: a store handed the other version's refuses the whole batch.</summary>
    [Fact]
    public async Task The_other_versions_gate_limits_are_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KtekAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);

        var batch = RongHoWorld.Batch(round.Id, RongHoWorld.KtekRequest(p1, 1, (RongHoKtekGate.Dragon, 1_000)));
        await Assert.ThrowsAsync<ArgumentException>(() => world.Store.PostBetBatchAsync(batch, GateLimits.Default, Ct));
        Assert.Equal(Funds, await world.BalanceAsync(p1.Main, Ct));
    }

    // ---- Settlement by THIS version's paytable ----

    [Fact]
    public async Task A_dragon_round_pays_this_versions_rates_and_balances_to_the_coin()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KtekAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        var p2 = await world.Players.PlayerAsync(Funds, Ct);
        var p3 = await world.Players.PlayerAsync(Funds, Ct);
        var house = await world.HouseCapitalAsync();

        await world.BetAsync(
            round.Id,
            Ct,
            RongHoWorld.KtekRequest(p1, 1, (RongHoKtekGate.Dragon, 10_000), (RongHoKtekGate.DragonSpade, 2_001)),
            RongHoWorld.KtekRequest(p2, 1, (RongHoKtekGate.Tiger, 50_000)),
            RongHoWorld.KtekRequest(p3, 1, (RongHoKtekGate.Tie, 5_000), (RongHoKtekGate.TigerRed, 3_000)));
        Assert.Equal(70_001, await world.EscrowAsync(round.Id, Ct));

        await world.CloseAndSettleAsync(lease, round.Id, Ct);

        // p1: 10,000 x 2 = 20,000, and 2,001 x 3.9 = 7,803.9 rounded DOWN to 7,803 — 27,803 back of 12,001.
        // p2: the Tiger lost, nothing. p3: the tie gate lost; the Tiger's nine of hearts is red, 3,000 x 1.95 = 5,850.
        Assert.Equal(115_802, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(50_000, await world.BalanceAsync(p2.Main, Ct));
        Assert.Equal(97_850, await world.BalanceAsync(p3.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));

        // The coin the floor dropped goes to the house with the rest: 70,001 in, 33,653 out.
        Assert.Equal(house + 36_348, await world.HouseCapitalAsync());
        Assert.Equal(27_803, await db.ScalarAsync<long>(
            $"SELECT returned FROM game.rongho_round_player WHERE round_id = {round.Id} AND player_id = {p1.Id}"));
    }

    /// <summary>A tie gives a main gate HALF its stake back (not all of it, as the Dual bundle does), pays Hoà 16, and a
    /// seven loses Tài and Xỉu alike.</summary>
    [Fact]
    public async Task A_tie_refunds_half_of_a_main_stake_and_a_seven_loses_both_high_and_low()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KtekAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Sevens, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        var p2 = await world.Players.PlayerAsync(Funds, Ct);
        var house = await world.HouseCapitalAsync();

        await world.BetAsync(
            round.Id,
            Ct,
            RongHoWorld.KtekRequest(p1, 1, (RongHoKtekGate.Dragon, 10_000), (RongHoKtekGate.Tie, 1_000)),
            RongHoWorld.KtekRequest(p2, 1, (RongHoKtekGate.TigerRed, 4_000), (RongHoKtekGate.DragonLow, 2_000), (RongHoKtekGate.DragonHigh, 2_000)));

        await world.CloseAndSettleAsync(lease, round.Id, Ct);

        // p1: half of 10,000 back = 5,000, and 1,000 x 16 = 16,000 — 21,000 of 11,000 staked.
        // p2: the Tiger's seven of hearts is red, 4,000 x 1.95 = 7,800; both seven gates lose — 7,800 of 8,000 staked.
        Assert.Equal(110_000, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(99_800, await world.BalanceAsync(p2.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(house - 9_800, await world.HouseCapitalAsync());
    }

    // ---- No jackpot ----

    /// <summary>The bundle has no jackpot: a settled round leaves no pool, no pop and no share behind.</summary>
    [Fact]
    public async Task A_settled_round_contributes_nothing_to_any_jackpot()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KtekAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RongHoWorld.KtekRequest(p1, 1, (RongHoKtekGate.Dragon, 10_000)));

        await world.CloseAndSettleAsync(lease, round.Id, Ct);

        Assert.Equal(0, await db.ScalarAsync<long>(
            $"SELECT coalesce(sum(amount), 0)::bigint FROM game.jackpot_pool WHERE game_id = {RongHoWorld.KtekGameId}"));
        Assert.Equal(0, await db.ScalarAsync<long>(
            $"SELECT count(*)::bigint FROM game.jackpot_pool WHERE game_id = {RongHoWorld.KtekGameId}"));
        Assert.Equal(0, await db.ScalarAsync<long>(
            $"SELECT count(*)::bigint FROM game.jackpot_pop WHERE game_id = {RongHoWorld.KtekGameId}"));
        Assert.Equal(Funds + 10_000, await world.BalanceAsync(p1.Main, Ct));
    }

    // ---- Auto-lose ----

    /// <summary>
    /// Auto-lose lays another coup, and the round says so: steered is set, the published hash stays as it was, and the
    /// settlement pays what the cards on the table say.
    /// </summary>
    [Fact]
    public async Task Auto_lose_lays_another_coup_marks_the_round_steered_and_keeps_the_published_hash()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct, RongHoWorld.SignUpClosed, RongHoWorld.KtekGameId);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.ArmAutoLoseAsync(100, Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        var published = round.Commitment!.Value.Md5;
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RongHoWorld.KtekRequest(p1, 1, (RongHoKtekGate.Dragon, 10_000)));

        await world.CloseAndSettleAsync(lease, round.Id, Ct);

        var closed = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.True(closed.Steered);
        Assert.Equal(published, closed.Commitment!.Value.Md5);

        // Every coup the house does best on here is one the Dragon loses, so the bet gets nothing back.
        Assert.Equal(Winner.Tiger, closed.Coup.Winner);
        Assert.Equal(Funds - 10_000, await world.BalanceAsync(p1.Main, Ct));
        Assert.NotEqual(published, RongHoKtekCommitment.Md5Of(closed.Coup, RongHoWorld.Key, 5));
    }

    /// <summary>A round nobody forced keeps steered false, and its hash still opens with its cards.</summary>
    [Fact]
    public async Task A_round_no_lever_touched_is_not_marked_steered()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KtekAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RongHoWorld.KtekRequest(p1, 1, (RongHoKtekGate.Dragon, 10_000)));

        await world.CloseAndSettleAsync(lease, round.Id, Ct);

        var settled = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.False(settled.Steered);
        Assert.Equal(DragonOnABlackKing, settled.Coup);
        Assert.Equal(settled.Commitment!.Value.Md5, RongHoKtekCommitment.Md5Of(settled.Coup, RongHoWorld.Key, 5));
    }

    // ---- The history reads the round back under the SAME version ----

    /// <summary>
    /// What the player's history shows is worked out again from the bets and the cards: under THIS version's paytable it
    /// adds up to what the settlement wrote, and the read fails loudly if it ever does not.
    /// </summary>
    [Fact]
    public async Task The_history_works_a_settled_round_out_again_under_this_version()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KtekAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(
            round.Id, Ct, RongHoWorld.KtekRequest(p1, 1, (RongHoKtekGate.DragonHigh, 4_000), (RongHoKtekGate.TigerHeart, 1_000)));

        await world.CloseAndSettleAsync(lease, round.Id, Ct);

        var page = await world.History.ReadPlayerHistoryAsync(p1.Id, 0, 10, Ct);
        var played = Assert.Single(page.Rounds);

        // The king is Tài: 4,000 x 2.1 = 8,400. The Tiger's nine of hearts: 1,000 x 3.9 = 3,900.
        Assert.Equal(5_000, played.Stake);
        Assert.Equal(12_300, played.Returned);
        Assert.Equal(
            [((int)RongHoKtekGate.DragonHigh, 4_000L, 8_400L), ((int)RongHoKtekGate.TigerHeart, 1_000L, 3_900L)],
            [.. played.Gates.Select(gate => (gate.Gate, gate.Stake, gate.Returned))]);

        // The results the table shows carry no gems for this version.
        var results = await world.History.ReadLastResultsAsync(5, Ct);
        Assert.Null(Assert.Single(results).Gems);
        Assert.Equal(round.Gn, results[0].Gn);
    }
}
