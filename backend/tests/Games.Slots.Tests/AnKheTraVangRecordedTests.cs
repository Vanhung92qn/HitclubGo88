using System.Globalization;
using Games.Slots.AnKheTraVang;
using Games.Slots.Cc30;
using static Games.Slots.Tests.AnKheTraVangCells;
using static Games.Slots.AnKheTraVang.AnKheTraVangSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// The two sessions the vendor's server played for the client's tutorial (ktek_slot_9998/_frompack/TutorialData9998b.json,
/// game_user2; docs/cong/go88/HOP-DONG-AN-KHE-TRA-VANG.md §5), played again through <see cref="AnKheTraVangGame"/> with draws
/// scripted to lay the same cells: every way, count and amount must come out as that server sent it. CI has no client repository,
/// so the recorded cells and numbers are copied here.
///
/// They are what pins three readings that nothing else would catch: the grid on the wire is laid out BY ROW, one wild cell counts
/// for the whole multiplier inside the ways rather than multiplying the win afterwards, and the ten pays of 9998_Info_3.png belong
/// to the client's names in the order written in <see cref="AnKheTraVangSymbols"/>. The recording was played at <c>betDenom</c>
/// 4,000, which is the dearest bet of the ladder.
/// </summary>
public sealed class AnKheTraVangRecordedTests
{
    private static readonly AnKheTraVangGame Game = new();

    /// <summary>The recording's bet: a coin of 4,000, so a spin of 100,000.</summary>
    private static readonly CoinBet Bet = AnKheTraVangGame.Ladder.Of("50")!.Value;

    /// <summary>The recorded free spins, in order, each with what the server said they paid (<c>payLines</c>).</summary>
    private static readonly (string[] Wire, string[] Pays)[] FreeSpins =
    [
        (["2", "3", "4", "3", "10", "J", "J", "K", "8", "10", "J", "7", "6", "5", "5"], ["J;2560000.00;3;16;40"]),
        (["3", "4", "5", "10", "9", "9", "4", "3", "4", "10", "5", "2", "2", "6", "2"], []),
        (["3", "J", "9", "2", "6", "5", "4", "3", "8", "5", "7", "5", "10", "A", "7"], []),
        (["6", "K", "2", "4", "9", "8", "K", "8", "2", "8", "J", "2", "4", "3", "7"], ["8;256000.00;3;16;4"]),
        (["3", "4", "5", "3", "9", "7", "6", "J", "10", "9", "2", "8", "4", "6", "4"], []),
        (["7", "J", "9", "10", "5", "4", "2", "3", "2", "2", "9", "5", "8", "4", "3"], []),
        (["5", "9", "7", "6", "2", "J", "8", "A", "4", "4", "8", "5", "8", "10", "6"], ["8;16000.00;3;1;4"]),
        (["4", "7", "7", "3", "10", "7", "8", "J", "7", "J", "2", "9", "7", "7", "9"], ["7;640000.00;4;4;40"]),
        (["10", "10", "8", "10", "7", "9", "2", "K", "4", "2", "2", "8", "6", "3", "4"], ["10;5376000.00;4;8;168", "2;192000.00;3;8;6"]),
        (["7", "10", "9", "3", "5", "3", "4", "4", "J", "7", "4", "K", "7", "2", "6"], ["4;72000.00;3;9;2", "7;960000.00;3;8;30"]),
        (["3", "9", "2", "4", "J", "6", "10", "J", "8", "4", "8", "5", "8", "9", "3"], []),
        (["10", "10", "J", "3", "10", "J", "10", "K", "K", "10", "8", "7", "10", "10", "5"], ["10;502848000.00;5;324;388"]),
        (["5", "6", "6", "2", "6", "7", "7", "8", "J", "4", "6", "J", "10", "3", "5"], ["6;40000.00;3;1;10"]),
        (["2", "8", "5", "5", "10", "9", "9", "6", "4", "8", "8", "5", "7", "4", "6"], []),
    ];

    [Fact]
    public void The_recordings_bet_is_the_amount_the_vendors_server_charged()
    {
        Assert.Equal((100_000L, 4_000L, 25), (Bet.TotalBet, Bet.Coin, Bet.Coins));
    }

    /// <summary>Session 1's paid spin: three Scatters on reels 2, 3 and 4, nothing paid, and the three birds offered.</summary>
    [Fact]
    public void Session_1_opens_the_free_game_with_three_scatters_and_pays_nothing()
    {
        var matrix = Wire("2", "5", "7", "3", "2", "3", "A", "A", "A", "K", "7", "4", "7", "2", "2");
        var step = Play(new AnKheTraVangDraws().Paid(matrix), random => Game.Spin(Bet, Cc30SlotLevers.None, random));
        var spin = AnKheTraVangGame.ReadShown(step.Shown).Spin!;

        Assert.Equal(matrix, spin.Matrix);
        Assert.Equal(3, spin.Scatters);                   // lastEvent.normalSpinResult.freeSpinOption [1, 2, 3]
        Assert.True(spin.OpensFreeGame);
        Assert.Empty(spin.Wins);                          // no payLines, no winAmount
        Assert.Equal(0, step.Won);
        Assert.Null(step.Pop);
        Assert.Equal(PlayCommand.FreeSpinOption, step.Next);
    }

    /// <summary>
    /// Session 1 played out: the red bird gave twelve spins at ×8 (<c>freeSpinOptionResult</c>), two Scatters along the way made it
    /// fourteen, and the free game paid 512,960,000 in all.
    /// </summary>
    [Fact]
    public void Session_1_plays_the_red_birds_fourteen_free_spins_for_what_the_server_paid()
    {
        var opened = Wire("2", "5", "7", "3", "2", "3", "A", "A", "A", "K", "7", "4", "7", "2", "2");
        var step = Play(new AnKheTraVangDraws().Paid(opened), random => Game.Spin(Bet, Cc30SlotLevers.None, random));

        // The red bird is the third, and its band's last multiplier is the ×8 the server drew.
        step = Play(new AnKheTraVangDraws().Chance(2), random => Game.Advance(step.State, PlayCommand.FreeSpinOption, AnKheTraVangFreeOptions.Red, random)!);
        var choice = AnKheTraVangGame.ReadShown(step.Shown).Choice!;
        Assert.Equal(new AnKheTraVangChoice(AnKheTraVangFreeOptions.Red, 12, 8), choice);
        Assert.Equal(0, step.Won);
        Assert.Equal(PlayCommand.FreeSpin, step.Next);
        Assert.Equal((12, 12), (AnKheTraVangGame.Read(step.State).FreeLeft, AnKheTraVangGame.Read(step.State).FreeTotal));

        long won = 0;
        var left = new List<int>();
        for (var at = 0; at < FreeSpins.Length; at++)
        {
            var (wire, pays) = FreeSpins[at];
            var matrix = Wire(wire);
            var state = step.State;
            step = Play(new AnKheTraVangDraws().Free(matrix), random => Game.Advance(state, PlayCommand.FreeSpin, 0, random)!);
            var free = AnKheTraVangGame.ReadShown(step.Shown).Free!;

            Assert.Equal(matrix, free.Matrix);
            Assert.Equal(8, free.Multiplier);
            Assert.Equal(Expected(pays), free.Wins.OrderBy(win => win.Symbol).ToList());
            Assert.Equal(pays.Sum(Money), Bet.Pay(free.WonCoins));
            Assert.Equal(pays.Sum(Money), step.Won);
            won += step.Won;
            left.Add(free.Left);
        }

        // The recording's freeSpinRemain, spin by spin: two Scatters each gave one more, so 10 comes twice and 7 comes twice.
        Assert.Equal([11, 10, 10, 9, 8, 7, 7, 6, 5, 4, 3, 2, 1, 0], left);
        Assert.Equal(512_960_000, won);                   // the last frame's winAmount
        Assert.Equal(14, AnKheTraVangGame.Read(step.State).FreeTotal);   // freeSpinCount 14
        Assert.Null(step.Next);                           // isFinished true
    }

    /// <summary>Session 2's paid spin: three Bonuses on reels 2, 3 and 4, nothing paid, and the mini game opens.</summary>
    [Fact]
    public void Session_2_opens_the_mini_game_with_three_bonuses()
    {
        var matrix = Wire("4", "5", "R", "5", "2", "7", "8", "10", "R", "8", "8", "R", "J", "4", "2");
        var step = Play(new AnKheTraVangDraws().Paid(matrix), random => Game.Spin(Bet, Cc30SlotLevers.None, random));
        var spin = AnKheTraVangGame.ReadShown(step.Shown).Spin!;

        Assert.Equal(matrix, spin.Matrix);
        Assert.Equal(3, spin.Bonuses);                    // lastEvent.normalSpinResult.miniGame 1
        Assert.True(spin.OpensMiniGame);
        Assert.False(spin.OpensFreeGame);
        Assert.Empty(spin.Wins);
        Assert.Equal(0, step.Won);
        Assert.Equal(PlayCommand.MiniGame, step.Next);
    }

    /// <summary>
    /// Session 2 played out: seven coins came out — Minor, Grand, Grand, Mini, Major, Major, Grand — and the third Grand won it
    /// (<c>miniGameMatrix</c> [2, 4, 4, 1, 3, 3, 4], <c>jackpotId</c> "AKTV_JP_400_GRAND").
    /// </summary>
    [Fact]
    public void Session_2_turns_over_seven_coins_and_the_third_grand_pops_the_jackpot()
    {
        var opened = Wire("4", "5", "R", "5", "2", "7", "8", "10", "R", "8", "8", "R", "J", "4", "2");
        var step = Play(new AnKheTraVangDraws().Paid(opened), random => Game.Spin(Bet, Cc30SlotLevers.None, random));

        JackpotTier[] recorded =
        [
            JackpotTier.Minor, JackpotTier.Grand, JackpotTier.Grand, JackpotTier.Mini,
            JackpotTier.Major, JackpotTier.Major, JackpotTier.Grand,
        ];
        for (var at = 0; at < recorded.Length; at++)
        {
            var state = step.State;
            var picks = AnKheTraVangGame.Read(state).Picks;
            step = Play(
                new AnKheTraVangDraws().Chance(Walk(picks, recorded[at])),
                random => Game.Advance(state, PlayCommand.MiniGame, at, random)!);
            var shown = AnKheTraVangGame.ReadShown(step.Shown);

            Assert.Equal(recorded[at], shown.Pick);
            Assert.Equal(0, step.Won);                    // the board pays nothing of its own: the pool pays
            Assert.Equal(at + 1, shown.After.Picks.Count);
        }

        Assert.Equal(recorded.Select(tier => (short)tier), AnKheTraVangGame.Read(step.State).Picks);
        Assert.Equal(new JackpotPop(JackpotTier.Grand, 0), step.Pop);
        Assert.Null(step.Next);                           // isFinished true

        // The pool it popped was level 400's Grand, seeded 100,000 coins of a 4,000 coin: the 400,000,000 the frame's jackpot held,
        // over the 600 the pool had taken in since it was last won (jackpot 400,000,600).
        Assert.Equal(400_000_000, AnKheTraVangGame.Pools.Seed(JackpotTier.Grand, Bet));
    }

    /// <summary>The draw that turns over a coin of this jackpot, with those already out.</summary>
    private static int Walk(IReadOnlyList<short> picks, JackpotTier tier)
    {
        var draw = 0;
        foreach (var candidate in JackpotTiers.All)
        {
            if (candidate == tier)
            {
                return draw;
            }

            draw += AnKheTraVangMiniGame.OfEachTier - AnKheTraVangMiniGame.Opened(picks, candidate);
        }

        throw new ArgumentOutOfRangeException(nameof(tier), tier, "Not a jackpot of the game.");
    }

    /// <summary>The wins a recorded <c>payLines</c> tells, by symbol: "&lt;name&gt;;&lt;money&gt;;&lt;reels&gt;;&lt;ways&gt;;&lt;pay&gt;" (utils.js:544-565).</summary>
    private static List<WayWin> Expected(string[] pays) =>
    [
        .. pays.Select(entry =>
        {
            var parts = entry.Split(';');
            return new WayWin(
                Parse(parts[0]),
                int.Parse(parts[2], CultureInfo.InvariantCulture),
                int.Parse(parts[3], CultureInfo.InvariantCulture),
                int.Parse(parts[4], CultureInfo.InvariantCulture));
        }).OrderBy(win => win.Symbol),
    ];

    private static long Money(string entry) => (long)decimal.Parse(entry.Split(';')[1], CultureInfo.InvariantCulture);

    /// <summary>Plays the step with exactly these draws: the rules must take every one of them, and no more.</summary>
    private static Cc30SlotStep Play(AnKheTraVangDraws draws, Func<IRandomSource, Cc30SlotStep> step)
    {
        var random = new AnKheTraVangExactly(draws.ToArray());
        var played = step(random);
        Assert.True(random.Spent, $"The rules took {random.Taken} of the script's {draws.ToArray().Length} draws.");
        return played;
    }
}
