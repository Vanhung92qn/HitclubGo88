using Games.Slots.Cc30;
using Games.Slots.Witcher;

namespace Games.Slots.Tests;

/// <summary>
/// What an operator may order of the family's versions (<see cref="ICc30Slot.Orders"/>, docs/cong/go88/THEM-SLOT-KTEK.md §6): the
/// list the admin page offers must be exactly the orders the version takes. One it offers that no bet takes
/// (<see cref="ICc30Slot.Fits"/>) would wait for a spin that never comes - Cc30SlotAdmin refuses to lay it, so the page would offer
/// a button that always fails; one the version takes but does not declare can never be laid at all.
/// </summary>
public sealed class Cc30SlotOrdersTests
{
    /// <summary>Every kind a version could read, far past what any of them uses, and every tier an order may name.</summary>
    private static readonly short[] Kinds = [.. Enumerable.Range(0, 32).Select(kind => (short)kind)];

    private static readonly JackpotTier?[] Tiers = [null, .. JackpotTiers.All.Cast<JackpotTier?>()];

    public static TheoryData<short> Versions
    {
        get
        {
            var data = new TheoryData<short>();
            foreach (var slot in Cc30Slots.All)
            {
                data.Add(slot.GameId);
            }

            return data;
        }
    }

    [Fact]
    public void Every_version_of_the_family_has_a_gid_and_a_service_of_its_own()
    {
        Assert.NotEmpty(Cc30Slots.All);
        Assert.Equal(Cc30Slots.All.Count, Cc30Slots.All.Select(slot => slot.GameId).Distinct().Count());
        Assert.Equal(Cc30Slots.All.Count, Cc30Slots.All.Select(slot => slot.ServiceId).Distinct().Count());
        Assert.All(Cc30Slots.All, slot => Assert.Same(slot, Cc30Slots.Of(slot.GameId)));
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public void A_version_offers_every_order_it_takes_and_only_those(short gameId)
    {
        var slot = Cc30Slots.Of(gameId)!;
        var offered = slot.Orders.Select(order => (order.Kind, order.Tier)).ToList();
        Assert.NotEmpty(offered);
        Assert.Equal(offered.Count, offered.Distinct().Count());

        var taken = from kind in Kinds
                    from tier in Tiers
                    let order = new Cc30SlotOrder(kind, tier)
                    where slot.Bets.All.Any(bet => slot.Fits(order, bet))
                    select (order.Kind, order.Tier);
        Assert.Equal(
            taken.OrderBy(order => order.Kind).ThenBy(order => order.Tier).ToList(),
            offered.OrderBy(order => order.Kind).ThenBy(order => order.Tier).ToList());
    }

    /// <summary>
    /// The list's order is the page's: the operator reads it as the version's rules declare it, so a version says what comes first.
    /// The Witcher: the pop of its one jackpot, the free game, then the spin that pays nothing.
    /// </summary>
    [Fact]
    public void The_Witcher_offers_the_pop_then_the_free_game_then_nothing()
    {
        Assert.Equal(
            [new Cc30SlotOrder(WitcherOrders.Jackpot, JackpotTier.Grand), new(WitcherOrders.FreeGame, null), new(WitcherOrders.Nothing, null)],
            Cc30Slots.Of(WitcherGame.Gid)!.Orders);
    }
}
