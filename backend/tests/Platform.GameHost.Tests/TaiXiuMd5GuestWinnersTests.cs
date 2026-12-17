using System.Globalization;
using Games.TaiXiu;
using Games.TaiXiu.Md5;
using Microsoft.Extensions.Configuration;
using Platform.Core.Time;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu.Md5;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu.Md5;

namespace Platform.GameHost.Tests;

/// <summary>
/// Phiếu A F4, MD5's part (the lead's way B, 2026-12-17; docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §3.11): the virtual table's guests who won a settled
/// round, for the lobby's ticker — pure, from the session's plan alone. A known session tells its winning guests by name, each with what its chips
/// return as the game pays a bet (<see cref="Md5Settlement.ReturnOf"/>) less its stake; a guest of the losing side never; two tables drawing the
/// same session tell the same; off, or a round without its dice, nobody.
/// </summary>
public sealed class TaiXiuMd5GuestWinnersTests
{
    private const long Sid = 77_001;
    private static readonly TimeSpan Betting = TimeSpan.FromSeconds(50);
    private static readonly DateTimeOffset OpensAt = new(2026, 12, 17, 13, 0, 0, TimeSpan.Zero);
    private static readonly BusinessCalendar Vietnam = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static readonly IReadOnlyList<TaiXiuMd5Guest> Guests =
        [.. Enumerable.Range(1, 80).Select(i => new TaiXiuMd5Guest(20_000 + i, $"guest{i:00}"))];

    [Fact]
    public void A_known_session_tells_its_winning_guests_by_name_with_their_chips_return_less_their_stake()
    {
        var plan = TaiXiuMd5VirtualPlan.ForRound(Sid, Betting, Guests);
        var drawn = new TaiXiuMd5DrawnRound(plan, Guests);
        var dice = new Dice(6, 6, 5);

        var winners = drawn.WinnersOf(dice);

        // By hand: every chip of the window is a whole thousand, so 1.98 of it is whole — no rounding to argue about.
        var expected = plan.Bets.Where(bet => bet.Side == Side.Tai).GroupBy(bet => bet.PlayerId).ToDictionary(
            chips => $"guest{chips.Key - 20_000:00}",
            chips => chips.Sum(bet => (bet.Amount * 198 / 100) - bet.Amount));
        Assert.All(plan.Bets, bet => Assert.Equal(0, bet.Amount % 1_000));
        Assert.Equal(expected.OrderBy(w => w.Key, StringComparer.Ordinal), winners.Select(w => KeyValuePair.Create(w.DisplayName, w.Net)).OrderBy(w => w.Key, StringComparer.Ordinal));
        // Session 77,001 as it is drawn: its biggest winners, as the ticker tells them (≥ 5,000,000, five at most, biggest first).
        Assert.Equal(
            [("guest49", 29_400_000L), ("guest31", 9_800_000L)],
            TaiXiuBigWins.Pick(winners).Select(w => (w.DisplayName, w.Net)));
    }

    [Fact]
    public void A_guest_of_the_losing_side_is_never_told_and_every_winning_guest_is()
    {
        var told = 0;
        for (var session = 1L; session <= 200; session++)
        {
            var plan = TaiXiuMd5VirtualPlan.ForRound(session, Betting, Guests);
            var drawn = new TaiXiuMd5DrawnRound(plan, Guests);
            foreach (var dice in new[] { new Dice(6, 6, 5), new Dice(1, 2, 3) })
            {
                var winners = drawn.WinnersOf(dice);
                var onWinningSide = plan.Bets.Where(bet => bet.Side == dice.Winner).Select(bet => drawn.NameOf(bet.PlayerId)).ToHashSet(StringComparer.Ordinal);
                var onLosingSide = plan.Bets.Where(bet => bet.Side != dice.Winner).Select(bet => drawn.NameOf(bet.PlayerId)).ToHashSet(StringComparer.Ordinal);

                Assert.Equal(onWinningSide.Order(StringComparer.Ordinal), winners.Select(w => w.DisplayName).Order(StringComparer.Ordinal));
                Assert.All(winners, w => Assert.DoesNotContain(w.DisplayName, onLosingSide));
                Assert.All(winners, w => Assert.True(w.Net > 0, $"{w.DisplayName} won {w.Net}"));
                told += winners.Count;
            }
        }

        // Seen: guests were there on both sides to tell apart (a plan read wrongly would pass on nobody).
        Assert.True(told > 1_000, $"{told} winning guests in 400 rounds");
    }

    [Fact]
    public void Two_tables_drawing_the_same_session_tell_the_same_winners_and_off_or_without_dice_nobody()
    {
        var settled = Settled(new Dice(2, 2, 1));
        var one = Table(enabled: true);
        var another = Table(enabled: true);

        var once = one.WinnersOf(settled);
        var again = another.WinnersOf(settled);

        Assert.NotEmpty(once);
        Assert.Equal(once, again);
        Assert.Equal(once, one.WinnersOf(settled));
        Assert.Empty(Table(enabled: false).WinnersOf(settled));
        Assert.Empty(one.WinnersOf(settled with { Dice = null }));
    }

    private static RoundRecord Settled(Dice dice) =>
        new(1, Sid, RoundStatus.Settled, new RoundParameters(Betting, TimeSpan.FromSeconds(15), 0, 1_000), OpensAt, OpensAt + Betting,
            OpensAt + Betting, OpensAt + Betting + TimeSpan.FromSeconds(1), null, dice, 0);

    /// <summary>A table whose crowd has read its names, as each host's does: the same names, its own plans.</summary>
    private static TaiXiuMd5VirtualTable Table(bool enabled)
    {
        var crowd = new TaiXiuMd5Crowd(new TaiXiuMd5BotOptions { Enabled = enabled }, Uses(), Vietnam);
        crowd.Know([.. Enumerable.Range(1, 40).Select(i => new TaiXiuMd5CrowdName(600 + i, "name" + i.ToString(CultureInfo.InvariantCulture), DateTimeOffset.UnixEpoch))]);
        return new TaiXiuMd5VirtualTable(crowd);
    }

    private static CrowdUses Uses() => CrowdUses.From(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            [CrowdUses.ReserveKey] = "40",
            // The guests stand for their whole stint: as many at the table at any hour.
            [$"{CrowdUses.UsesKey}:{TaiXiuMd5Game.GameId}:Guests:Size"] = "30",
            [$"{CrowdUses.UsesKey}:{TaiXiuMd5Game.GameId}:Guests:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
        })
        .Build());
}
