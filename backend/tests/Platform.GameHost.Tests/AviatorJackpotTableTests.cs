using Platform.Core.Time;
using Platform.GameHost.Games.Aviator;
using Platform.GameHost.Games.Aviator.SunPhung;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// What Aviator's virtual table gives the jackpot at a take-off (docs/THIET-KE-AVIATOR.md §17): its guests' stakes on the one gate, and
/// 🔴 nothing at all when it cannot say — a round it has not begun, or whose betting's end it was not told — rather than a part of them.
/// </summary>
public sealed class AviatorJackpotTableTests
{
    private static readonly TimeSpan Betting = TimeSpan.FromSeconds(8);
    private static readonly IReadOnlyList<AviatorBot> Fifty = [.. Enumerable.Range(1, 50).Select(id => new AviatorBot(id, $"guest{id}"))];

    private static AviatorSunPhungVirtualTable Table() => new(
        new AviatorSunPhungCrowd(new AviatorSunPhungBotOptions(true, false, 0, false), CrowdUses.None, BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId)),
        AviatorSunPhungGame.Production);

    [Fact]
    public void The_table_gives_its_guests_stakes_only_once_it_was_told_the_betting_end()
    {
        var table = Table();
        Assert.Null(table.ShownToTheClose(7));

        table.Begin(7, 7, Betting, Fifty);
        Assert.Null(table.ShownToTheClose(7));
        table.Advance(7, (long)Betting.TotalMilliseconds / 2, null);
        Assert.True(table.Totals.Staked > 0, "half the betting shows some bets");
        Assert.Null(table.ShownToTheClose(7));

        table.Advance(7, (long)Betting.TotalMilliseconds, null);
        var shown = table.ShownToTheClose(7)!;
        var names = shown.NamesByGate[AviatorRoundStore.JackpotGate];
        Assert.NotEmpty(names);
        Assert.Equal(table.Totals.Staked, shown.VirtualStake);
        Assert.Equal(shown.VirtualStake, names.Sum(name => name.Amount));
        Assert.Equal(names.Count, names.Select(name => name.PlayerId).Distinct().Count());
        Assert.All(names, name => Assert.False(name.Wallet));

        // Another round than the one it shows: nothing.
        Assert.Null(table.ShownToTheClose(8));
    }
}
