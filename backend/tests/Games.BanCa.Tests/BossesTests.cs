namespace Games.BanCa.Tests;

/// <summary>
/// Rooms 3 and 4's rules (Bosses.cs, docs/THIET-KE-BAN-CA.md §10.1): the jackpots' share of a bullet and their pop drawn against
/// their size; the dragon's balls by the bullet's level, each paying the room's return over its chance; the golden frog's stages,
/// coins and critical shot; the frog gun's multipliers. Every hit on a boss returns the room's return on average: exactly by
/// construction for the balls and the pops, measured over ten million hits on the frog.
/// </summary>
public sealed class BossesTests
{
    private const int Rtp = 9_600;

    [Fact]
    public void A_bullet_puts_one_percent_rounded_down_into_its_rooms_jackpot()
    {
        Assert.Equal(50_000_000, BossJackpots.Seed);
        Assert.Equal(10, BossJackpots.ContributionOf(1_000));
        Assert.Equal(9, BossJackpots.ContributionOf(999));
        Assert.Equal(10_000, BossJackpots.ContributionOf(1_000_000));
    }

    /// <summary>A pop's chance is share × bullet / jackpot, drawn over 2^30: one draw below the line pops, the next does not.</summary>
    [Fact]
    public void A_pop_is_drawn_against_the_jackpots_size()
    {
        const int scale = 1 << 30;
        // 1M against 50M at 96%: 1.92% of the draws.
        var line = (int)Math.Floor((double)Rtp * 1_000_000 / (10_000.0 * 50_000_000) * scale);
        Assert.InRange(line, (int)(0.0191 * scale), (int)(0.0193 * scale));
        Assert.True(BossJackpots.Pops(1_000_000, 50_000_000, Rtp, new Scripted(line - 1)));
        Assert.False(BossJackpots.Pops(1_000_000, 50_000_000, Rtp, new Scripted(line)));
        // A bullet bigger than the jackpot over the return: certain.
        Assert.True(BossJackpots.Pops(100_000_000, 50_000_000, Rtp, new Scripted(scale - 1)));
        Assert.False(BossJackpots.Pops(1_000, 50_000_000, 0, new Scripted(0)));
    }

    [Fact]
    public void A_dragon_ball_is_likelier_for_a_bigger_bullet_and_pays_the_return_over_its_chance()
    {
        Assert.Equal([200, 250, 300, 350, 400, 450, 500, 550, 600, 650], Enumerable.Range(0, 10).Select(DragonBalls.ChanceOf));
        Assert.Equal(48_000, DragonBalls.PayOf(1_000, DragonBalls.ChanceOf(0), Rtp));
        Assert.Equal(14_769_230, DragonBalls.PayOf(1_000_000, DragonBalls.ChanceOf(9), Rtp));
        foreach (var level in Enumerable.Range(0, 10))
        {
            // chance × pay is the return of the bullet, less than a coin's worth of rounding over the chance.
            var chance = DragonBalls.ChanceOf(level);
            var returned = (decimal)chance / 10_000 * DragonBalls.PayOf(1_000_000, chance, Rtp);
            Assert.InRange(1_000_000m * Rtp / 10_000 - returned, 0m, 1m);
        }

        Assert.True(DragonBalls.Drops(200, new Scripted(199)));
        Assert.False(DragonBalls.Drops(200, new Scripted(200)));
        Assert.Throws<ArgumentOutOfRangeException>(() => DragonBalls.ChanceOf(10));
    }

    [Fact]
    public void The_frog_pops_at_its_last_stage_crits_coins_and_steps_before_it()
    {
        Assert.Equal(9_191, GoldenFrog.StageShare(Rtp));
        Assert.Equal([60, 140, 220], new[] { FrogStage.LeftArmorGone, FrogStage.RightArmorGone, FrogStage.ArmorGone }.Select(GoldenFrog.WorthOf));

        // Armor gone: only the pop, at the room's return.
        Assert.Equal(FrogHitKind.Jackpot, GoldenFrog.Hit(FrogStage.ArmorGone, 1_000_000, 50_000_000, Rtp, new Scripted(0)).Kind);
        Assert.Equal(FrogHit.Nothing, GoldenFrog.Hit(FrogStage.ArmorGone, 1_000_000, 50_000_000, Rtp, new Scripted((1 << 30) - 1)));

        // Before it: a critical shot first, then a coin, then the next stage.
        Assert.Equal(new FrogHit(FrogHitKind.Jackpot, 0, Critical: true), GoldenFrog.Hit(FrogStage.Armored, 1_000_000, 50_000_000, Rtp, new Scripted(0)));
        Assert.Equal(new FrogHit(FrogHitKind.Coin, 5, Critical: false), GoldenFrog.Hit(FrogStage.Armored, 1_000_000, 50_000_000, Rtp, new Scripted(1 << 29, 0, 2)));
        Assert.Equal(new FrogHit(FrogHitKind.Stage, 140, Critical: false), GoldenFrog.Hit(FrogStage.LeftArmorGone, 1_000_000, 50_000_000, Rtp, new Scripted(1 << 29, 50, 0)));
        Assert.Equal(FrogHit.Nothing, GoldenFrog.Hit(FrogStage.LeftArmorGone, 1_000_000, 50_000_000, Rtp, new Scripted(1 << 29, 50, 9_191)));
    }

    /// <summary>Ten million hits on the frog at 1M against a 50M jackpot, its stages and pops as they come: the return is 96% within 3σ.</summary>
    [Fact]
    public void Ten_million_hits_on_the_frog_return_the_rooms_return()
    {
        const int hits = 10_000_000;
        const long bet = 1_000_000;
        const long jackpot = 50_000_000;
        var random = new Seeded(0x6464);
        var stage = FrogStage.Armored;
        double returned = 0;
        double squares = 0;
        for (var i = 0; i < hits; i++)
        {
            var hit = GoldenFrog.Hit(stage, bet, jackpot, Rtp, random);
            double pay = hit.Kind switch
            {
                FrogHitKind.Jackpot => jackpot,
                FrogHitKind.Coin or FrogHitKind.Stage => (double)hit.Multiplier * bet,
                _ => 0,
            };
            stage = hit.Kind switch
            {
                FrogHitKind.Jackpot => FrogStage.Armored,
                FrogHitKind.Stage => stage + 1,
                _ => stage,
            };
            returned += pay / bet;
            squares += (pay / bet) * (pay / bet);
        }

        var mean = returned / hits;
        var error = Math.Sqrt(((squares / hits) - (mean * mean)) / hits);
        TestContext.Current.TestOutputHelper?.WriteLine($"{hits} hits on the frog: return {mean:P4} ± {error:P4} (1σ)");
        Assert.InRange(mean, 0.96 - (3 * error), 0.96 + (3 * error));
    }

    [Fact]
    public void The_frog_gun_draws_its_multiplier_by_weight()
    {
        Assert.Equal((64, 100, 300_000), (FrogCannon.SkillId, FrogCannon.Bullets, FrogCannon.LastsMs));
        Assert.Equal(2, FrogCannon.DrawMultiplier(new Scripted(0)));
        Assert.Equal(2, FrogCannon.DrawMultiplier(new Scripted(39)));
        Assert.Equal(5, FrogCannon.DrawMultiplier(new Scripted(40)));
        Assert.Equal(88, FrogCannon.DrawMultiplier(new Scripted(99)));
        Assert.Equal(973, FrogCannon.Multipliers.Sum(entry => entry.Multiplier * entry.Weight));
    }

    /// <summary>Draws given in order, for scripted outcomes.</summary>
    private sealed class Scripted(params int[] draws) : IRandomSource
    {
        private int _next;

        public int NextBelow(int exclusiveMax)
        {
            var draw = draws[_next++];
            Assert.InRange(draw, 0, exclusiveMax - 1);
            return draw;
        }
    }

    /// <summary>A reproducible source for simulations.</summary>
    private sealed class Seeded(ulong seed) : IRandomSource
    {
        private ulong _state = seed;

        public int NextBelow(int exclusiveMax)
        {
            _state ^= _state << 13;
            _state ^= _state >> 7;
            _state ^= _state << 17;
            return (int)(_state % (ulong)exclusiveMax);
        }
    }

    [Fact]
    public void The_dragon_page_shows_what_one_to_six_balls_pay_at_the_rooms_highest_level()
    {
        var page = DragonBalls.InfoPage(Rooms.Of(Rooms.Defaults, RoomKind.Dragon));

        // ×14.77 a ball at 1 000 000 (6.5 %, 96 %), rounded down.
        Assert.Equal([14_769_230L, 29_538_460L, 44_307_690L, 59_076_920L, 73_846_150L, 88_615_380L], page);
    }

}
