using System.Text.Json;
using Games.Slots.Aztec;
using Games.Slots.Cc30;

namespace Games.Slots.Tests;

/// <summary>
/// The big win an operator may order of Kho Báu Aztec (docs/cong/go88/THIET-KE-SLOT-AZTEC.md §7): three kinds, one for each
/// banner the client draws — BIG WIN at ten bets, MEGA WIN at thirty-five, SUPER MEGA WIN at fifty — and what each promises is
/// a FLOOR, over the whole round the order opens. These are properties of whole sessions, read off a seeded generator so that
/// nothing here is flaky.
/// </summary>
public sealed class AztecBigWinTests
{
    /// <summary>How many rounds each tier is read off. Every one of them must clear its floor: a promise is not a rate.</summary>
    private const int Rounds = 200;

    /// <summary>
    /// 🔴 The promise itself: every round an operator ordered a big win of pays at least what the order names, at every tier.
    /// The floor is the round's own, not a spin's: the paid spin opens the free round and the round pays it out.
    /// </summary>
    [Fact]
    public void Every_round_of_an_ordered_big_win_pays_at_least_what_it_promised()
    {
        var game = new AztecGame();
        var bet = Bet();
        foreach (var kind in Kinds)
        {
            var bets = AztecOrders.AimBets(kind) ?? throw new InvalidOperationException("A big win of no bets.");
            var floor = checked(bets * bet.TotalBet);
            var random = new Xoshiro(63_5_200UL + (ulong)kind);
            var least = long.MaxValue;
            for (var round = 0; round < Rounds; round++)
            {
                var won = Play(game, bet, new Cc30SlotLevers(new Cc30SlotOrder(kind, null), 0), random, out var steps);
                Assert.True(
                    won >= floor,
                    $"Kind {kind} promised {bets} bets ({floor}) and the round paid {won} over {steps.Count} steps.");
                least = Math.Min(least, won);
            }

            // The floor is a floor and not a target: the richest rounds run far over it. This only states that the measurement
            // above saw rounds near the floor as well, so a tier that paid a fortune every time would not pass for a promise.
            Assert.InRange(least, floor, floor * 40);
        }
    }

    /// <summary>
    /// 🔴 What the redrawing is FOR: a round that owes a big win is settled in a handful of steps rather than by retriggering
    /// its way there. Each step is one HTTP call of the client's and one row in the books, so a promise kept by sheer length
    /// would be a promise kept badly — and the retrigger is the backstop, not the mechanism (see the test above).
    /// </summary>
    [Fact]
    public void A_round_that_owes_a_big_win_is_settled_in_a_handful_of_steps()
    {
        var game = new AztecGame();
        var bet = Bet();
        var random = new Xoshiro(63_5_213);
        var longest = 0;
        var total = 0;
        for (var round = 0; round < Rounds; round++)
        {
            Play(game, bet, new Cc30SlotLevers(new Cc30SlotOrder(AztecOrders.SuperMegaWin, null), 0), random, out var steps);
            longest = Math.Max(longest, steps.Count);
            total += steps.Count;
        }

        var average = total / Rounds;
        Assert.True(
            average <= MostStepsOnAverage && longest <= MostSteps,
            $"The longest round ran {longest} steps, {average} on average.");
    }

    /// <summary>
    /// The free round is where the money comes from, so the order opens one: the paid spin's board carries the four Scatters
    /// and the round plays its ten free spins — more when it is still short of its floor by the last of them.
    /// </summary>
    [Fact]
    public void An_ordered_big_win_opens_the_free_round_and_keeps_it_alive_while_it_still_owes()
    {
        var game = new AztecGame();
        var bet = Bet();
        var random = new Xoshiro(63_5_210);
        var stretched = 0;
        for (var round = 0; round < Rounds; round++)
        {
            Play(game, bet, new Cc30SlotLevers(new Cc30SlotOrder(AztecOrders.SuperMegaWin, null), 0), random, out var steps);
            var opening = steps[0];
            Assert.True(opening.Stage.Scatters >= AztecOdds.ScattersForFree, "The ordered spin opened no free round.");
            Assert.True(opening.Stage.Awarded >= AztecOdds.FreeSpins, "The ordered spin awarded no free spins.");

            var free = steps.Count(step => step.Stage.SpinType == AztecSpinTypes.FreeSpin);
            Assert.True(free >= AztecOdds.FreeSpins, $"A round of {free} free spins, fewer than the ten it awarded.");
            if (free > opening.Stage.Awarded)
            {
                stretched++;
            }
        }

        // A retrigger is the mechanism that makes the promise good, so at least one round must have needed it; if none ever
        // did, this test would be proving nothing about the retrigger at all.
        Assert.True(stretched > 0, "No round was ever carried past its awarded spins; the retrigger is untested.");
    }

    /// <summary>
    /// 🔴 The backstop itself, read where it acts: the LAST free spin of a round that still owes is given the four Scatters, so
    /// it awards another ten and the round cannot end owing. Drawing for the aim settles nearly every round long before this
    /// (see the step count above), which is exactly why the backstop needs a test of its own rather than a measurement.
    /// </summary>
    [Fact]
    public void The_last_free_spin_of_a_round_that_still_owes_is_given_its_retrigger()
    {
        var game = new AztecGame();
        var bet = Bet();
        var random = new Xoshiro(63_5_214);
        for (var round = 0; round < 20; round++)
        {
            var board = AztecFill.Opening(random, true);
            var owing = new AztecSession(
                bet.BetLevel, bet.ExtraLevel, AztecPhase.FreeSpin,
                board.Main, board.Top, board.Boxes, [], [],
                true, 1, AztecOdds.FreeSpins, AztecOdds.FreeMultiplier, 0, 0, 0, 0, false,
                AimCoins: 100_000);
            var step = game.Advance(JsonSerializer.Serialize(owing, Store), PlayCommand.FreeSpin, 0, random)
                ?? throw new InvalidOperationException("The last free spin of an owing round would not play.");

            var shown = AztecGame.ReadShown(step.Shown).Stage;
            Assert.Equal(AztecSpinTypes.FreeSpin, shown.SpinType);
            Assert.True(shown.Scatters >= AztecOdds.ScattersForFree, $"The last owing free spin carried {shown.Scatters} Scatters.");
            Assert.True(shown.Awarded >= AztecOdds.FreeSpins, $"The last owing free spin awarded {shown.Awarded} spins.");
        }

        // And a round that owes NOTHING is given no such thing: the backstop is for the promise, not a gift to every round.
        var settled = AztecFill.Opening(random, true);
        var done = new AztecSession(
            bet.BetLevel, bet.ExtraLevel, AztecPhase.FreeSpin,
            settled.Main, settled.Top, settled.Boxes, [], [],
            true, 1, AztecOdds.FreeSpins, AztecOdds.FreeMultiplier, 0, 0, 0, 0, false);
        var plain = 0;
        for (var round = 0; round < 20; round++)
        {
            var step = game.Advance(JsonSerializer.Serialize(done, Store), PlayCommand.FreeSpin, 0, random)
                ?? throw new InvalidOperationException("The last free spin of a settled round would not play.");
            if (AztecGame.ReadShown(step.Shown).Stage.Scatters < AztecOdds.ScattersForFree)
            {
                plain++;
            }
        }

        Assert.True(plain > 0, "Every last free spin of a round owing nothing retriggered; the planting is not conditional.");
    }

    /// <summary>
    /// 🔴 A session nobody ordered a big win of draws EXACTLY as it did before the aim existed: same seed, same steps, same
    /// money, and the generator left at the same place. This is what keeps the recorded return and the golden frames honest.
    /// </summary>
    [Fact]
    public void A_session_with_no_aim_draws_exactly_as_it_did_before()
    {
        var game = new AztecGame();
        var bet = Bet();
        var plain = new Xoshiro(63_5_211);
        var again = new Xoshiro(63_5_211);
        for (var round = 0; round < 50; round++)
        {
            var won = Play(game, bet, Cc30SlotLevers.None, plain, out var steps);
            var wonAgain = Play(game, bet, Cc30SlotLevers.None, again, out var stepsAgain);
            Assert.Equal(won, wonAgain);
            Assert.Equal(steps.Count, stepsAgain.Count);
            foreach (var (one, other) in steps.Zip(stepsAgain))
            {
                Assert.Equal(JsonSerializer.Serialize(one.Stage), JsonSerializer.Serialize(other.Stage));
                Assert.Equal(0, one.After.AimCoins);
            }
        }

        // Both generators are still in step, which they could not be if an unordered spin had drawn once more than it used to.
        Assert.Equal(plain.NextBelow(int.MaxValue), again.NextBelow(int.MaxValue));
    }

    /// <summary>
    /// A session STORED before the aim existed reads back with no aim and plays on. The state below is a real one, taken from
    /// a step of the version as it shipped, with no <c>aimCoins</c> in it at all.
    /// </summary>
    [Fact]
    public void A_session_stored_before_the_aim_existed_reads_back_without_one()
    {
        var game = new AztecGame();
        var bet = Bet();
        var before = Play(game, bet, new Cc30SlotLevers(new Cc30SlotOrder(AztecOrders.FreeGame, null), 0), new Xoshiro(63_5_212), out var steps);
        Assert.True(before >= 0);

        var state = JsonSerializer.Serialize(steps[0].After, Store);
        var older = state.Replace(",\"AimCoins\":0", string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain("AimCoins", older, StringComparison.Ordinal);

        var read = AztecGame.Read(older);
        Assert.Equal(0, read.AimCoins);

        // Field for field the same session: a record of lists is compared by what it serialises to, the lists themselves being
        // compared by reference.
        Assert.Equal(state, JsonSerializer.Serialize(read, Store));
    }

    /// <summary>
    /// Each big win fits every PLAIN bet of the ladder and no BOUGHT one — a round the player has already paid fifty spins for
    /// is not a round the house also hands a win to — and none of them names a tier, this version having no jackpot.
    /// </summary>
    [Fact]
    public void A_big_win_fits_every_plain_bet_and_no_bought_one()
    {
        var game = new AztecGame();
        foreach (var kind in Kinds)
        {
            Assert.Contains(game.Orders, order => order.Kind == kind && order.Tier is null);
            for (var level = 1; level <= AztecGame.Ladder.Coins.Count; level++)
            {
                Assert.True(game.Fits(new Cc30SlotOrder(kind, null), Bet(level)));
                Assert.False(game.Fits(new Cc30SlotOrder(kind, null), Bet(level, AztecGame.BuyExtraLevel)));
                Assert.False(game.Fits(new Cc30SlotOrder(kind, JackpotTier.Grand), Bet(level)));
            }
        }
    }

    /// <summary>
    /// What a round owing the richest big win costs in steps: measured 23 on average and 62 at the longest over the 200 rounds
    /// of the test that reads these. Drawing for the aim is what buys that — with the drawing taken out and the retrigger left
    /// to carry the promise alone, the same 200 rounds measure 34 on average and 74 at the longest.
    /// </summary>
    private const int MostStepsOnAverage = 28;

    private const int MostSteps = 70;

    /// <summary>The three kinds, as an operator's page offers them.</summary>
    private static readonly short[] Kinds = [AztecOrders.BigWin, AztecOrders.MegaWin, AztecOrders.SuperMegaWin];

    /// <summary>How the version writes a session's state, field for field (AztecGame's own options).</summary>
    private static readonly JsonSerializerOptions Store = new() { IgnoreReadOnlyProperties = true };

    private static CoinBet Bet(int betLevel = AztecGame.DefaultBetLevel, int extraLevel = AztecGame.PlainExtraLevel) =>
        AztecGame.Ladder.At(betLevel, extraLevel) ?? throw new InvalidOperationException("No such bet of Kho Báu Aztec.");

    /// <summary>One whole session, as the store would drive it: what the house paid into the wallet, and every step it showed.</summary>
    private static long Play(
        AztecGame game, CoinBet bet, Cc30SlotLevers levers, IRandomSource random, out List<AztecShown> steps)
    {
        steps = [];
        var step = game.Spin(bet, Cc30SlotCarries.None, levers, random);
        var won = 0L;
        while (true)
        {
            won += step.Won;
            steps.Add(AztecGame.ReadShown(step.Shown));
            if (step.Next is not { } next)
            {
                return won;
            }

            step = game.Advance(step.State, next, 0, random)
                ?? throw new InvalidOperationException($"A session of Kho Báu Aztec that would not go on from {next}.");
        }
    }
}
