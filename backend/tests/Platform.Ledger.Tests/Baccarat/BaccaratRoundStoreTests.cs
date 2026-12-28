using System.Globalization;
using Games.Baccarat;
using Animal = Games.BauCua.Animal;
using Dice = Games.BauCua.Dice;
using Npgsql;
using Platform.Infrastructure.Games.Baccarat;
using Platform.Ledger.Tests.BauCua;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Baccarat;

/// <summary>
/// Baccarat's rounds in the database (docs/THIET-KE-BACCARAT.md §4.3–4.6, §4.11): the coup, key and MD5 at the open, bets
/// named as totals and taken whole and never twice, the close — and the admin's set result and auto-lose in it —, a
/// settlement against the house to the coin, voids, and the escrow brake; on real PostgreSQL, through the runtime role,
/// every money result read back from the ledger. Expected amounts are worked out by hand from the approved paytable (Player
/// 2x, Banker 1.95x, Tie 9x, each pair 12x, a tie hands Player and Banker their stakes back), never by the code under test.
/// </summary>
public sealed class BaccaratRoundStoreTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;

    // Player 4♥ 5♦ = 9, a natural, against Banker K♠ 7♣ = 7: the Player wins, no pair.
    private static readonly Coup PlayerNatural = BaccaratWorld.Deal("4h 5d", "Ks 7c");

    // Player 2♣ 3♦ = 5 against Banker 4♥ 4♠ = 8, a natural: nobody draws, the Banker wins on a pair.
    private static readonly Coup BankerPairNatural = BaccaratWorld.Deal("2c 3d", "4h 4s");

    // Player 3♥ 4♣ = 7 against Banker 2♦ 5♠ = 7: both stand, a tie.
    private static readonly Coup Sevens = BaccaratWorld.Deal("3h 4c", "2d 5s");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- Keys ----

    /// <summary>
    /// Round N of Baccarat settles whatever Bầu Cua's round N did (B5, THIET-KE-P7B §3): two sequences hand out the same ids, and
    /// Baccarat's keys were once Bầu Cua's ("bc:settle:N") — the second round to settle met the first's key with another intent, a
    /// conflict, and could never settle. Baccarat's are its own ("bac:").
    /// </summary>
    [Fact]
    public async Task A_round_settles_whatever_Bau_Cua_round_has_its_id()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var bauCua = await BauCuaWorld.CreateAsync(db, Ct);
        var bauCuaLease = await bauCua.LeaseAsync(cancellationToken: Ct);
        var world = await BaccaratWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        var bauCuaRound = await bauCua.BettingAsync(bauCuaLease, new Dice(Animal.Deer, Animal.Deer, Animal.Crab), Ct);
        await bauCua.BetAsync(bauCuaRound.Id, Ct, BauCuaWorld.Request(player, 1, ((int)Animal.Deer, 1_000)));
        await bauCua.ShiftAsync(bauCuaRound.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.True(await bauCua.Store.CloseAsync(bauCuaLease, bauCuaRound.Id, Ct));
        await bauCua.ShiftAsync(bauCuaRound.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await bauCua.Store.SettleAsync(bauCuaLease, bauCuaRound.Id, Ct));

        // Baccarat's next round takes the same id.
        await using (var restart = db.Admin.CreateCommand(string.Create(CultureInfo.InvariantCulture, $"ALTER TABLE game.baccarat_round ALTER COLUMN id RESTART WITH {bauCuaRound.Id}")))
        {
            await restart.ExecuteNonQueryAsync(Ct);
        }

        var round = await world.BettingAsync(lease, PlayerNatural, Ct);
        Assert.Equal(bauCuaRound.Id, round.Id);
        await world.BetAsync(round.Id, Ct, BaccaratWorld.Request(player, 1, (Gate.Player, 2_000)));
        await world.CloseAndSettleAsync(lease, round.Id, Ct);

        // Bầu Cua: deer 1,000 back 3x; Baccarat: Player 2,000 back 2x.
        Assert.Equal(Funds - 1_000 + 3_000 - 2_000 + 4_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    // ---- Opening ----

    [Fact]
    public async Task A_round_opens_with_its_coup_key_md5_and_schedule_and_no_second_opens_beside_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BaccaratWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        var round = await world.OpenAsync(lease, PlayerNatural, Ct);

        Assert.Equal(1, round.Gn);
        Assert.Equal(BaccaratRoundStatus.Open, round.Status);
        Assert.Equal(PlayerNatural, round.Coup);
        Assert.Equal(BaccaratWorld.Key, round.Key);
        Assert.Equal(BaccaratWorld.KeyIndex, round.KeyIndex);
        Assert.Equal(Commitment.Md5Of(PlayerNatural, BaccaratWorld.Key, BaccaratWorld.KeyIndex), round.Md5);
        Assert.False(round.Steered);
        // Four cards: 1 + 20 + 2 + 6 + 2 s.
        Assert.Equal(TimeSpan.FromSeconds(31), round.Times.Ends - round.Times.Opens);
        Assert.Null(await world.Store.OpenAsync(lease, BaccaratWorld.Schedule, BaccaratWorld.MinimumStake, BaccaratWorld.Draw(Sevens), Ct));
    }

    [Fact]
    public async Task A_coup_with_a_third_card_lasts_longer_in_its_result_phase()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BaccaratWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        // Player A♥ 2♣ = 3 draws 5♦ (8); Banker K♦ Q♠ = 0 draws on anything: 6 cards.
        var round = await world.OpenAsync(lease, BaccaratWorld.Deal("Ah 2c 5d", "Kd Qs 9h"), Ct);

        Assert.Equal(TimeSpan.FromSeconds(12), round.Times.Settles - round.Times.Reveals);
    }

    [Fact]
    public async Task A_closed_switch_opens_no_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BaccaratWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await new Platform.Infrastructure.Games.GameSwitchStore(db.App).SetAsync(BaccaratWorld.GameId, open: false, "the tests", "closed", Ct);

        Assert.Null(await world.Store.OpenAsync(lease, BaccaratWorld.Schedule, BaccaratWorld.MinimumStake, BaccaratWorld.Draw(Sevens), Ct));
    }

    // ---- Settlement ----

    [Fact]
    public async Task A_player_round_pays_the_player_twofold_and_balances_to_the_coin()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BaccaratWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, PlayerNatural, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        var p2 = await world.Players.PlayerAsync(Funds, Ct);
        var p3 = await world.Players.PlayerAsync(Funds, Ct);
        var house = await world.HouseCapitalAsync();

        await world.BetAsync(
            round.Id,
            Ct,
            BaccaratWorld.Request(p1, 1, (Gate.Player, 10_000), (Gate.PlayerPair, 2_000)),
            BaccaratWorld.Request(p2, 1, (Gate.Banker, 20_000)),
            BaccaratWorld.Request(p3, 1, (Gate.Tie, 5_000)));
        Assert.Equal(37_000, await world.EscrowAsync(round.Id, Ct));

        await world.CloseAndSettleAsync(lease, round.Id, Ct);

        // p1: 10,000 x 2 = 20,000 back of 12,000 (the pair lost). p2, p3: nothing back.
        Assert.Equal(108_000, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(80_000, await world.BalanceAsync(p2.Main, Ct));
        Assert.Equal(95_000, await world.BalanceAsync(p3.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(house + 17_000, await world.HouseCapitalAsync());
        Assert.Equal(20_000, await db.ScalarAsync<long>($"SELECT returned FROM game.baccarat_round_player WHERE round_id = {round.Id} AND player_id = {p1.Id}"));
        Assert.Equal(BaccaratRoundStatus.Settled, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    [Fact]
    public async Task A_banker_round_pays_one_ninety_five_and_its_pair_twelvefold()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BaccaratWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, BankerPairNatural, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        var p2 = await world.Players.PlayerAsync(Funds, Ct);
        var house = await world.HouseCapitalAsync();

        await world.BetAsync(
            round.Id,
            Ct,
            BaccaratWorld.Request(p1, 1, (Gate.Banker, 10_000), (Gate.BankerPair, 2_000)),
            BaccaratWorld.Request(p2, 1, (Gate.Player, 10_000)));

        await world.CloseAndSettleAsync(lease, round.Id, Ct);

        // p1: 10,000 x 1.95 = 19,500 + 2,000 x 12 = 24,000: 43,500 back of 12,000. p2: nothing. The house pays 21,500.
        Assert.Equal(131_500, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(90_000, await world.BalanceAsync(p2.Main, Ct));
        Assert.Equal(house - 21_500, await world.HouseCapitalAsync());
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    [Fact]
    public async Task A_tie_pays_the_tie_ninefold_and_hands_player_and_banker_their_stakes_back()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BaccaratWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Sevens, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        var p2 = await world.Players.PlayerAsync(Funds, Ct);
        var house = await world.HouseCapitalAsync();

        await world.BetAsync(
            round.Id,
            Ct,
            BaccaratWorld.Request(p1, 1, (Gate.Player, 10_000), (Gate.Tie, 1_000)),
            BaccaratWorld.Request(p2, 1, (Gate.Banker, 4_000), (Gate.PlayerPair, 1_000)));

        await world.CloseAndSettleAsync(lease, round.Id, Ct);

        // p1: 10,000 back (refund) + 1,000 x 9 = 19,000 of 11,000. p2: 4,000 back (refund), the pair lost. The house pays 7,000.
        Assert.Equal(108_000, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(99_000, await world.BalanceAsync(p2.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(house - 7_000, await world.HouseCapitalAsync());
    }

    [Fact]
    public async Task The_days_winners_come_best_first_with_the_face_each_picked()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BaccaratWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var small = await world.Players.PlayerAsync(Funds, Ct);
        var large = await world.Players.PlayerAsync(Funds, Ct);
        var loser = await world.Players.PlayerAsync(Funds, Ct);
        await using (var pick = db.Admin.CreateCommand($"UPDATE identity.player SET avatar_id = 37 WHERE id = {large.Id}"))
        {
            Assert.Equal(1, await pick.ExecuteNonQueryAsync(Ct));
        }

        // The Player wins twofold: +1,000 and +2,000; the Banker's backer loses and is on no list.
        var round = await world.BettingAsync(lease, PlayerNatural, Ct);
        await world.BetAsync(
            round.Id,
            Ct,
            BaccaratWorld.Request(small, 1, (Gate.Player, 1_000)),
            BaccaratWorld.Request(large, 1, (Gate.Player, 2_000)),
            BaccaratWorld.Request(loser, 1, (Gate.Banker, 5_000)));
        await world.CloseAndSettleAsync(lease, round.Id, Ct);

        var history = new BaccaratHistoryStore(db.App, BaccaratWorld.GameId);
        var top = await history.ReadTopWinnersAsync(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddHours(1), 10, Ct);

        Assert.Equal(
            [(large.Id, $"name{large.Id}", 2_000L, (short?)37), (small.Id, $"name{small.Id}", 1_000L, null)],
            top.Select(winner => (winner.PlayerId, winner.DisplayName, winner.Net, winner.AvatarId)));
    }

    [Fact]
    public async Task A_round_is_settled_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BaccaratWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, PlayerNatural, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, BaccaratWorld.Request(p1, 1, (Gate.Player, 10_000)));
        await world.CloseAndSettleAsync(lease, round.Id, Ct);

        // A settlement sent again meets its own key: the ledger answers "already applied" (the resend contract, CLAUDE.md
        // §3.3) and nothing moves. A void of a settled round is no transition at all.
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.False(await world.Store.VoidAsync(lease, round.Id, Ct));
        Assert.Equal(110_000, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = 11 AND reference_id = {round.Id} AND kind = 21"));
    }

    [Fact]
    public async Task A_round_closes_and_settles_only_at_its_times()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BaccaratWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, PlayerNatural, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, BaccaratWorld.Request(p1, 1, (Gate.Player, 10_000)));

        // Betting time: no close, no settlement.
        Assert.False((await world.Store.CloseAsync(lease, round.Id, BaccaratWorld.Schedule, Ct)).Closed);
        // Past the close (22 s in) but before the settlement (29 s in): it closes, it does not settle.
        await world.CloseAsync(lease, round.Id, Ct);
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(90_000, await world.BalanceAsync(p1.Main, Ct));
    }

    // ---- Bets: totals ----

    [Fact]
    public async Task A_request_names_totals_and_takes_only_what_they_add()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BaccaratWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, PlayerNatural, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);

        var first = BaccaratWorld.Request(p1, 1, (Gate.Banker, 5_000));
        Assert.Equal(BaccaratBetFate.Taken, (await world.BetAsync(round.Id, Ct, first)).Answers[first.RequestId].Fate);

        // The client doubles its chips: the next request names the Banker at 10,000 — it takes 5,000 more — and a Tie.
        var second = BaccaratWorld.Request(p1, 2, (Gate.Banker, 10_000), (Gate.Tie, 1_000));
        var answer = (await world.BetAsync(round.Id, Ct, second)).Answers[second.RequestId];
        Assert.Equal(BaccaratBetFate.Taken, answer.Fate);
        Assert.Equal(new Dictionary<int, long> { [(int)Gate.Banker] = 10_000, [(int)Gate.Tie] = 1_000 }, answer.Stakes);
        Assert.Equal(89_000, answer.Balance);

        // The same number sent again with the same totals: a resend — nothing taken. With more: another request under a
        // number the round holds, refused.
        var resent = second with { RequestId = Guid.NewGuid() };
        Assert.Equal(BaccaratBetFate.AlreadyTaken, (await world.BetAsync(round.Id, Ct, resent)).Answers[resent.RequestId].Fate);
        var more = BaccaratWorld.Request(p1, 2, (Gate.Banker, 50_000));
        var refused = (await world.BetAsync(round.Id, Ct, more)).Answers[more.RequestId];
        Assert.Equal(BaccaratBetFate.Refused, refused.Fate);
        Assert.Equal(BetRefusal.Malformed, refused.Refusal);

        // The very same batch, key and all: the ledger applied it once; its answers are read back.
        var batch = BaccaratWorld.Batch(round.Id, BaccaratWorld.Request(p1, 3, (Gate.PlayerPair, 1_000)));
        Assert.Equal(BaccaratBetFate.Taken, (await world.Store.PostBetBatchAsync(batch, GateLimits.Approved, Ct)).Answers[batch.Requests[0].RequestId].Fate);
        Assert.Equal(BaccaratBetFate.Taken, (await world.Store.PostBetBatchAsync(batch, GateLimits.Approved, Ct)).Answers[batch.Requests[0].RequestId].Fate);

        Assert.Equal(88_000, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(12_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(
            new Dictionary<int, long> { [(int)Gate.Banker] = 10_000, [(int)Gate.Tie] = 1_000, [(int)Gate.PlayerPair] = 1_000 },
            await world.Store.ReadGateTotalsAsync(round.Id, Ct));
        Assert.Equal(3, (await world.Store.ReadPlayerRoundAsync(round.Id, p1.Id, Ct)).LastIndex);
    }

    [Fact]
    public async Task A_player_may_back_both_player_and_banker()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BaccaratWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, PlayerNatural, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);

        var both = BaccaratWorld.Request(p1, 1, (Gate.Player, 10_000), (Gate.Banker, 10_000));
        Assert.Equal(BaccaratBetFate.Taken, (await world.BetAsync(round.Id, Ct, both)).Answers[both.RequestId].Fate);
        await world.CloseAndSettleAsync(lease, round.Id, Ct);

        // 20,000 back of 20,000.
        Assert.Equal(Funds, await world.BalanceAsync(p1.Main, Ct));
    }

    [Theory]
    [InlineData(1_500)]
    [InlineData(500)]
    public async Task A_stake_that_is_not_whole_chips_is_refused_and_moves_nothing(long amount)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BaccaratWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, PlayerNatural, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);

        var odd = BaccaratWorld.Request(p1, 1, (Gate.Player, amount));
        var answer = (await world.BetAsync(round.Id, Ct, odd)).Answers[odd.RequestId];

        Assert.Equal(BaccaratBetFate.Refused, answer.Fate);
        Assert.Equal(BetRefusal.Malformed, answer.Refusal);
        Assert.Equal(Funds, await world.BalanceAsync(p1.Main, Ct));
    }

    [Fact]
    public async Task A_bet_after_the_close_time_is_refused_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BaccaratWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, PlayerNatural, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(20), Ct);

        var late = BaccaratWorld.Request(p1, 1, (Gate.Player, 5_000));
        var answer = (await world.BetAsync(round.Id, Ct, late)).Answers[late.RequestId];

        Assert.Equal(BaccaratBetFate.Refused, answer.Fate);
        Assert.Equal(BetRefusal.BettingClosed, answer.Refusal);
        Assert.Equal(Funds, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.baccarat_bet WHERE round_id = {round.Id}"));
    }

    [Fact]
    public async Task Parallel_batches_of_two_players_all_land_once_and_the_round_still_balances()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BaccaratWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, PlayerNatural, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        var p2 = await world.Players.PlayerAsync(Funds, Ct);
        var house = await world.HouseCapitalAsync();

        // Ten batches each, sent at once; each names a total one chip above the last on its own idx — whichever lands, the
        // player ends holding the highest, and pays for it once.
        await Task.WhenAll(Enumerable.Range(1, 10).SelectMany(i => new[]
        {
            world.BetAsync(round.Id, Ct, BaccaratWorld.Request(p1, i, (Gate.Banker, 1_000 * i))),
            world.BetAsync(round.Id, Ct, BaccaratWorld.Request(p2, i, (Gate.Player, 1_000 * i))),
        }));

        var stakes = await world.Store.ReadPlayerStakesAsync(round.Id, [p1.Id, p2.Id], Ct);
        var banker = stakes[p1.Id][(int)Gate.Banker];
        var player = stakes[p2.Id][(int)Gate.Player];
        Assert.Equal(banker + player, await world.EscrowAsync(round.Id, Ct));
        await world.CloseAndSettleAsync(lease, round.Id, Ct);

        // The Player wins: p2's stake comes back twofold, p1's is lost.
        Assert.Equal(Funds - banker, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(Funds + player, await world.BalanceAsync(p2.Main, Ct));
        Assert.Equal(house + banker - player, await world.HouseCapitalAsync());
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    // ---- Voids and the brake ----

    [Fact]
    public async Task A_frozen_round_refunds_every_stake()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BaccaratWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Sevens, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, BaccaratWorld.Request(p1, 1, (Gate.Tie, 3_000), (Gate.Banker, 2_000)));

        Assert.True(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));

        Assert.Equal(Funds, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(BaccaratRoundStatus.Voided, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    [Fact]
    public async Task An_escrow_that_does_not_hold_the_stakes_stops_the_settlement_and_nothing_is_paid()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BaccaratWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, PlayerNatural, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, BaccaratWorld.Request(p1, 1, (Gate.Player, 10_000)));
        await world.CloseAsync(lease, round.Id, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(20), Ct);

        // Tamper: bump the position's stake (owner, triggers off) so the positions no longer match the escrow.
        await using (var connection = await db.Admin.OpenConnectionAsync(Ct))
        {
            await using var transaction = await connection.BeginTransactionAsync(Ct);
            await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
            {
                await replica.ExecuteNonQueryAsync(Ct);
            }

            await using (var bump = new NpgsqlCommand($"UPDATE game.baccarat_round_player SET stake = stake + 1000 WHERE round_id = {round.Id}", connection, transaction))
            {
                Assert.Equal(1, await bump.ExecuteNonQueryAsync(Ct));
            }

            await transaction.CommitAsync(Ct);
        }

        await Assert.ThrowsAsync<BaccaratEscrowMismatchException>(() => world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(90_000, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(BaccaratRoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    // ---- The admin's levers at the close ----

    [Fact]
    public async Task A_set_result_lays_a_coup_of_its_class_at_the_close_marks_it_steered_and_pays_by_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BaccaratWorld.CreateAsync(db, Ct, BaccaratWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, PlayerNatural, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, BaccaratWorld.Request(p1, 1, (Gate.Player, 10_000), (Gate.Tie, 2_000), (Gate.BankerPair, 1_000)));
        var asked = await world.SetResultAsync(Winner.Tie, playerPair: false, bankerPair: true);

        var close = await world.CloseAndSettleAsync(lease, round.Id, Ct);

        var settled = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal(new OutcomeClass(Winner.Tie, false, true), OutcomeClass.Of(settled.Coup));
        Assert.True(settled.Steered);
        Assert.Equal(BaccaratLever.SetResult, close.Steer!.Lever);
        Assert.Equal([new OutcomeClass(Winner.Tie, false, true)], close.Steer.Asked);
        Assert.True(close.Steer.Steered);
        // The MD5 shown before the bets is the dealt coup's: it no longer opens with the laid one.
        Assert.Equal(round.Md5, settled.Md5);
        Assert.NotEqual(Commitment.Md5Of(settled.Coup, settled.Key, settled.KeyIndex), settled.Md5);
        // The result phase as long as the laid coup's cards need.
        Assert.Equal(BaccaratWorld.Schedule.RevealFor(settled.Coup.CardCount), settled.Times.Settles - settled.Times.Reveals);
        Assert.Equal(BaccaratWorld.Schedule.Finish, settled.Times.Ends - settled.Times.Settles);
        // 10,000 back (a tie's refund) + 2,000 x 9 + 1,000 x 12 = 40,000 of 13,000.
        Assert.Equal(127_000, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(round.Id, await db.ScalarAsync<long>($"SELECT applied_round_id FROM game.baccarat_result_override WHERE id = {asked} AND status = 2"));
    }

    [Fact]
    public async Task A_set_result_the_dealt_coup_already_meets_steers_nothing_and_is_applied()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BaccaratWorld.CreateAsync(db, Ct, BaccaratWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, PlayerNatural, Ct);
        var asked = await world.SetResultAsync(Winner.Player, playerPair: false, bankerPair: false);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        var closed = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal(PlayerNatural, closed.Coup);
        Assert.False(closed.Steered);
        Assert.False(close.Steer!.Steered);
        Assert.Equal(round.Id, await db.ScalarAsync<long>($"SELECT applied_round_id FROM game.baccarat_result_override WHERE id = {asked} AND status = 2"));
    }

    [Fact]
    public async Task A_set_result_waits_while_public_sign_up_is_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BaccaratWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, PlayerNatural, Ct);
        var asked = await world.SetResultAsync(Winner.Tie, playerPair: true, bankerPair: true);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Null(close.Steer);
        Assert.Equal(PlayerNatural, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Coup);
        Assert.Equal((short)1, await db.ScalarAsync<short>($"SELECT status FROM game.baccarat_result_override WHERE id = {asked}"));
    }

    [Fact]
    public async Task Auto_lose_at_full_strength_lays_a_coup_the_bets_lose_on()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BaccaratWorld.CreateAsync(db, Ct, BaccaratWorld.SignUpClosed);
        await world.ArmAutoLoseAsync(100, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, PlayerNatural, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, BaccaratWorld.Request(p1, 1, (Gate.Player, 10_000)));

        var close = await world.CloseAndSettleAsync(lease, round.Id, Ct);

        // Only the Player is backed: the house keeps the most when the Banker wins (a tie would hand the stake back).
        var settled = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal(Winner.Banker, settled.Coup.Winner);
        Assert.True(settled.Steered);
        Assert.Equal(BaccaratLever.AutoLose, close.Steer!.Lever);
        Assert.Equal(90_000, await world.BalanceAsync(p1.Main, Ct));
    }

    [Fact]
    public async Task Auto_lose_off_keeps_the_dealt_coup()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BaccaratWorld.CreateAsync(db, Ct, BaccaratWorld.SignUpClosed);
        await world.ArmAutoLoseAsync(0, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, PlayerNatural, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, BaccaratWorld.Request(p1, 1, (Gate.Player, 10_000)));

        var close = await world.CloseAndSettleAsync(lease, round.Id, Ct);

        Assert.Null(close.Steer);
        Assert.Equal(PlayerNatural, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Coup);
        Assert.Equal(110_000, await world.BalanceAsync(p1.Main, Ct));
    }

    /// <summary>
    /// The levers cannot be read (their grants gone): the close still closes, on the dealt coup — the levers are undone to
    /// their savepoint, never the round left open past its time (Rồng Hổ's review of 2026-10-28).
    /// </summary>
    [Fact]
    public async Task Levers_that_cannot_be_read_close_the_round_on_the_dealt_coup()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BaccaratWorld.CreateAsync(db, Ct, BaccaratWorld.SignUpClosed);
        await world.ArmAutoLoseAsync(100, Ct);
        await using (var revoke = db.Admin.CreateCommand("REVOKE SELECT ON game.baccarat_result_override FROM platform_app"))
        {
            await revoke.ExecuteNonQueryAsync(Ct);
        }

        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, PlayerNatural, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, BaccaratWorld.Request(p1, 1, (Gate.Player, 10_000)));

        var close = await world.CloseAndSettleAsync(lease, round.Id, Ct);

        Assert.Null(close.Steer);
        Assert.Equal(PlayerNatural, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Coup);
        Assert.Equal(110_000, await world.BalanceAsync(p1.Main, Ct));
    }

    // ---- What the table is shown ----

    [Fact]
    public async Task The_road_shows_a_round_only_once_its_coup_is_shown()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BaccaratWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, PlayerNatural, Ct);

        Assert.Empty(await world.Store.ReadShownRoundsAsync(10, Ct));
        await world.CloseAsync(lease, round.Id, Ct);
        // Closed, the reveal 1 s away: still secret.
        Assert.Empty(await world.Store.ReadShownRoundsAsync(10, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(2), Ct);
        Assert.Equal([round.Id], (await world.Store.ReadShownRoundsAsync(10, Ct)).Select(shown => shown.Id));
    }
}
