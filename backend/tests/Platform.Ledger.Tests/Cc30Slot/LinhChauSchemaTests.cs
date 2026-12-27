using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.LinhChau;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// What V1020 brings in, checked on real PostgreSQL: Linh Châu Ất Tỵ (623) closed, served by each player's own session, with a GRAND
/// pool at every one of its ten bet levels - the seeds and the contribution of its rules, so the table and the code cannot drift apart.
/// Then the pearl itself through the store: it climbs once a paid spin however the spins race, and an operator's levers never make it
/// jump. The family's own guards are Cc30SlotSchemaTests': this version adds no table, no account kind and no trigger of its own.
/// </summary>
public sealed class LinhChauSchemaTests(PostgresFixture fixture)
{
    private const short Gid = LinhChauGame.Gid;

    /// <summary>Bet level 3, extra level 0: a coin of 250 on twenty lines, so 5,000 a spin. The pearl is carried by this level alone.</summary>
    private const string Thirty = "30";

    private const int Level = 3;

    private const long Funds = 100_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Linh_chau_at_ty_comes_in_closed_served_by_sessions_with_a_grand_at_every_bet_level()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        // Closed, as every new game is: an operator opens it (game-switch 623 open).
        Assert.False(await db.ScalarAsync<bool>($"SELECT open FROM game.game_switch WHERE game_id = {Gid}"));

        // No lease drives it - each player's own spin does - so the deploy's probe and the admin read it here
        // (GameStatusCoverageTests, GameAdmin: a game that is neither leased nor a session game is "driven by nobody").
        Assert.True(await db.ScalarAsync<bool>($"SELECT EXISTS (SELECT 1 FROM game.session_game WHERE game_id = {Gid})"));

        // The pools are the rules' (LinhChauGame.Pools and .Ladder), level by level: one GRAND (tier 4) at each of the ten, seeded
        // 10,000 coins of ITS OWN level and fed 100 parts of ten thousand.
        var expected = string.Join(
            ',',
            Enumerable.Range(1, LinhChauGame.Ladder.Coins.Count).SelectMany(level =>
                LinhChauGame.Pools.Tiers.Select(tier =>
                {
                    var bet = LinhChauGame.Ladder.At(level, LinhChauGame.Ladder.FirstExtraKey)
                        ?? throw new InvalidOperationException($"No bet at level {level}.");
                    return $"{level}:{(short)tier}:{LinhChauGame.Pools.Seed(tier, bet)}:{LinhChauGame.Pools.ContributionBp(tier)}";
                })));
        Assert.Equal(
            expected,
            await db.ScalarAsync<string>(
                $"""
                SELECT string_agg(bet_level || ':' || tier || ':' || seed || ':' || contribution_bp, ',' ORDER BY bet_level, tier)
                  FROM game.cc30_slot_pool WHERE game_id = {Gid}
                """));
        Assert.Equal(10L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = {Gid}"));

        // All ten to the coin, as the client's own trial figures name them (T565/Config9848.js:158-169 DEFAULT_TRIAL_JACKPOT, and the
        // recorded session's trialJpl): 9848_1_GRAND 500,000 up to 9848_a_GRAND 500,000,000. Level 4 is the 5,000,000 the recording
        // shows, which its pop then paid out as 5,000,100 - the seed and the one per cent of the one paid spin before it.
        Assert.Equal(
            "500000,1000000,2500000,5000000,10000000,25000000,50000000,100000000,250000000,500000000",
            await db.ScalarAsync<string>($"SELECT string_agg(seed::text, ',' ORDER BY bet_level) FROM game.cc30_slot_pool WHERE game_id = {Gid}"));

        // Not a spin game: its pools are the family's, never game.slot_pool, and no account stands for a pool it does not have.
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.slot_pool WHERE game_id = {Gid}"));
        Assert.Equal(
            0L,
            await db.ScalarAsync<long>(
                "SELECT count(*) FROM ledger.account AS a WHERE a.kind = 67 AND NOT EXISTS (SELECT 1 FROM game.cc30_slot_pool AS p WHERE p.id = a.owner_id)"));
    }

    /// <summary>
    /// 🔴 The pearl climbs at most one level a paid spin, and no climb is lost, however the spins race: two paid spins of one bet
    /// level are asked at once, over and over, and the carry the store ends with is what replaying the grids those spins really
    /// showed says it must be. A spin that read a stale pearl would end one level low; one counted twice, one level high.
    /// </summary>
    [Fact]
    public async Task The_pearl_climbs_once_a_spin_however_two_spins_of_one_level_race()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        var played = 0;
        for (var round = 0; round < 12; round++)
        {
            // Both ask at once. One may be refused because the other's spin lit the free round and left the session open: the store
            // allows one session of a game at a time, and that refusal is the right answer, not a lost spin.
            var both = await Task.WhenAll(
                world.Store.SpinAsync(await world.SpinOrderAsync(player, Thirty, Ct), Ct),
                world.Store.SpinAsync(await world.SpinOrderAsync(player, Thirty, Ct), Ct));
            foreach (var result in both)
            {
                Assert.True(result.Played is not null || result.Refusal == Cc30SlotRefusal.SessionOpen, $"refused {result.Refusal}");
                played += result.Played is null ? 0 : 1;
            }

            await world.PlayOutAsync(player, 0, Ct);
        }

        // It saw the spins, and each of them opened a session of its own.
        Assert.InRange(played, 12, 24);
        Assert.Equal((long)played, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_session WHERE game_id = {Gid} AND player_id = {player.Id}"));

        // Replay the pearl over the paid spins in the order the store committed them - each holds the player's main account from its
        // locked balance read to its commit, so that order is the order they were written in - from the grids they really showed.
        var shown = await db.ScalarAsync<string>(
            $"""
            SELECT coalesce(string_agg(st.shown::text, E'\x1f' ORDER BY st.created_at, st.session_id), '')
              FROM game.cc30_slot_step AS st JOIN game.cc30_slot_session AS s ON s.id = st.session_id
             WHERE s.game_id = {Gid} AND s.player_id = {player.Id} AND st.version = 1
            """);
        var pearl = LinhChauPearl.FirstLevel;
        var climbs = 0;
        var rounds = 0;
        foreach (var step in shown.Split('\x1f'))
        {
            var spin = LinhChauGame.ReadShown(step);
            Assert.Equal(PlayCommand.NormalSpin, spin.Command);

            // What the rules say this one spin does to the pearl, from where it stood: the round takes it back to its first level,
            // a Wild that wins nothing climbs it one, and nothing else moves it at all.
            var lit = spin.After.FreeLeft > 0;
            var wanted = lit
                ? LinhChauPearl.FirstLevel
                : spin.Spin.Wins.Count == 0 && spin.Spin.HasWild && pearl < LinhChauPearl.Levels ? pearl + 1 : pearl;
            Assert.Equal(wanted, spin.After.Pearl);

            climbs += spin.After.Pearl == pearl + 1 ? 1 : 0;
            rounds += lit ? 1 : 0;
            pearl = spin.After.Pearl;
        }

        Assert.Equal(pearl, LinhChauGame.PearlOf(await world.Store.CarriesOfAsync(player.Id, Gid, Ct), Level));
        Assert.True(climbs > 0, $"In {played} paid spins the pearl climbed at least once.");

        // The pearl of a level the player never played is still its first, and only the level played carries one at all.
        Assert.Equal(LinhChauPearl.FirstLevel, LinhChauGame.PearlOf(await world.Store.CarriesOfAsync(player.Id, Gid, Ct), Level + 1));
        Assert.Equal(
            climbs + rounds == 0 ? 0L : 1L,
            await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_carry WHERE game_id = {Gid} AND player_id = {player.Id}"));
        Assert.Equal(
            0L,
            await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_carry WHERE game_id = {Gid} AND bet_level <> {Level}"));
        await world.AssertBooksBalanceAsync();
    }

    /// <summary>
    /// An operator's levers never move the pearl by a side door: an auto-lose pays nothing, lights no round, lays no money tree and
    /// leaves the pearl exactly where it stood; "nothing" ordered does the same; and the ordered jackpot opens the round - which takes
    /// the pearl back to its first level - and pops on the round's first free spin, for everything the pool holds.
    /// </summary>
    [Fact]
    public async Task An_auto_lose_leaves_the_pearl_and_an_ordered_round_takes_it_back_to_its_first_level()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var bet = LinhChauGame.Ladder.Of(Thirty) ?? throw new InvalidOperationException("Bet \"30\" is a bet of Linh Châu Ất Tỵ.");

        // Climb the pearl above its first level first, so a lever that moved it would be seen whichever way it moved it.
        var climbed = await ClimbAsync(world, player);
        Assert.True(climbed > LinhChauPearl.FirstLevel);

        // Every paid spin an auto-lose: it pays nothing, lights nothing, lays no money tree, and the pearl does not move - a blank
        // spin shows no Wild either, so there is nothing for it to climb on.
        await world.AutoLoseAsync(PayRates.Scale);
        for (var at = 0; at < 20; at++)
        {
            var spin = await world.SpinAsync(player, Thirty, Ct);
            Assert.Equal((true, 0L, 0L, (JackpotTier?)null), (spin.Finished, spin.Paid, spin.SessionWon, spin.JackpotTier));
            var after = LinhChauGame.ReadShown(spin.Shown).After;
            Assert.Equal((LinhChauPhase.Finished, 0, 0, 0), (after.Phase, after.FreeLeft, after.FreeTotal, after.Trees));
            Assert.Equal(climbed, after.Pearl);
        }

        Assert.Equal(climbed, LinhChauGame.PearlOf(await world.Store.CarriesOfAsync(player.Id, Gid, Ct), Level));

        // "Nothing" ordered is that same blank spin by another door, and it too leaves the pearl where it stood.
        await world.AutoLoseAsync(0);
        await world.OrderAsync(player, LinhChauOrders.Nothing, null);
        var nothing = await world.SpinAsync(player, Thirty, Ct);
        Assert.Equal((true, 0L), (nothing.Finished, nothing.Paid));
        Assert.Equal(climbed, LinhChauGame.ReadShown(nothing.Shown).After.Pearl);
        Assert.Equal(climbed, LinhChauGame.PearlOf(await world.Store.CarriesOfAsync(player.Id, Gid, Ct), Level));

        // Not one pop in all of that: an auto-lose and a "nothing" never reach a pool.
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_step WHERE jackpot_tier IS NOT NULL"));

        // The ordered jackpot opens the round, which takes the pearl back to its first level and writes that carry in the paid
        // spin's own transaction.
        var held = await world.PoolAsync(Level, JackpotTier.Grand, Ct);
        await world.OrderAsync(player, LinhChauOrders.Jackpot, JackpotTier.Grand);
        var opened = await world.SpinAsync(player, Thirty, Ct);
        Assert.False(opened.Finished);
        Assert.Equal(LinhChauPearl.FirstLevel, LinhChauGame.ReadShown(opened.Shown).After.Pearl);
        Assert.Equal(LinhChauPearl.FirstLevel, LinhChauGame.PearlOf(await world.Store.CarriesOfAsync(player.Id, Gid, Ct), Level));

        // It pops on the round's first free spin, for the pool and the paid spin's own share of it, and the round plays on.
        var round = await world.PlayOutAsync(player, 0, Ct);
        Assert.Equal(LinhChauPearl.FreeSpins, round.Count);
        Assert.Equal(JackpotTier.Grand, round[0].JackpotTier);
        Assert.Equal(held + LinhChauGame.Pools.Contribution(JackpotTier.Grand, bet), round[0].JackpotWon);
        // Three trees pop it; the free reels carry a money tree of their own, so a fourth may fall beside the three the order lays.
        Assert.True(LinhChauGame.ReadShown(round[0].Shown).After.Trees >= LinhChauSpin.TreesForJackpot);
        Assert.All(round[1..], step => Assert.Null(step.JackpotTier));
        Assert.True(LinhChauGame.ReadShown(round[^1].Shown).After.Popped);

        // A free spin pays no pool and takes no pearl: the pool stands at its seed again, the pearl where the round left it.
        Assert.Equal(LinhChauGame.Pools.Seed(JackpotTier.Grand, bet), await world.PoolAsync(Level, JackpotTier.Grand, Ct));
        Assert.Equal(LinhChauPearl.FirstLevel, LinhChauGame.PearlOf(await world.Store.CarriesOfAsync(player.Id, Gid, Ct), Level));
        await world.AssertBooksBalanceAsync();
    }

    /// <summary>Paid spins, each played out, until the pearl stands above its first level: what a player does to climb it.</summary>
    private static async Task<int> ClimbAsync(Cc30SlotWorld world, TestPlayer player)
    {
        for (var at = 0; at < 300; at++)
        {
            await world.SpinAsync(player, Thirty, Ct);
            await world.PlayOutAsync(player, 0, Ct);
            var pearl = LinhChauGame.PearlOf(await world.Store.CarriesOfAsync(player.Id, Gid, Ct), Level);
            if (pearl > LinhChauPearl.FirstLevel)
            {
                return pearl;
            }
        }

        throw new Xunit.Sdk.XunitException("The pearl climbed no level in 300 paid spins.");
    }
}
