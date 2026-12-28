using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.Witcher;
using static Games.Slots.Tests.WitcherCells;
using static Games.Slots.Witcher.WitcherSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// The grid a step shows an operator (<see cref="ICc30Slot.ReadGrid"/>, docs/cong/go88/THEM-SLOT-KTEK.md §6): the admin page draws
/// the game's own symbols from it, so it must carry the cells the player saw, the cells the ways paid on, and the sub-symbol's
/// cells - and nothing of the version's own JSON, which never leaves the server.
/// </summary>
public sealed class Cc30SlotGridTests
{
    private static readonly WitcherGame Witcher = new();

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

    /// <summary>
    /// Six ways of the Pouch over three reels, and the twin swords on two cells: the lit cells are the Pouches of those three
    /// reels and nothing else, and the marks are where the swords landed.
    /// </summary>
    [Fact]
    public void A_paid_spins_grid_lights_the_cells_its_ways_paid_on_and_marks_the_swords()
    {
        var bet = WitcherGame.Ladder.Of("30")!.Value;
        var matrix = Grid("7", "7", "J", "J", "7", "6", "7", "7", "7", "6", "8", "6", "7", "4", "10");
        var draws = new WitcherDraws().Paid(matrix).Swords(matrix, 1, 7);
        var step = Witcher.Spin(bet, Cc30SlotLevers.None, new WitcherExactly(draws.ToArray()));

        var grid = ((ICc30Slot)Witcher).ReadGrid(step.Shown)!;

        Assert.Equal((Reels, Rows, false), (grid.Reels, grid.Rows, grid.Free));
        Assert.Equal(matrix, grid.Cells);

        // Reels 1-3 pay the Pouch: two cells, one cell, three cells - six ways. Reel 4 holds none, so the run stops there.
        Assert.Equal([0, 1, 4, 6, 7, 8], grid.Lit);
        Assert.All(grid.Lit, at => Assert.Equal(Pouch, grid.Cells[at]));
        Assert.Equal([1, 7], grid.Marks);
    }

    /// <summary>Geralt stands for the Pouch, so his cells light with it: that is what the page draws over a whole reel.</summary>
    [Fact]
    public void Geralt_fills_reel_one_and_lights_with_the_symbol_he_stands_for()
    {
        var bet = WitcherGame.Ladder.Of("10")!.Value;
        var matrix = Grid("K", "K", "K", "J", "7", "6", "7", "7", "7", "6", "8", "6", "7", "4", "10");
        var step = Witcher.Spin(bet, Cc30SlotLevers.None, new WitcherExactly(new WitcherDraws().Paid(matrix).Swords(matrix).ToArray()));

        var grid = ((ICc30Slot)Witcher).ReadGrid(step.Shown)!;

        Assert.Equal([Geralt, Geralt, Geralt], grid.Cells.Take(Rows));
        Assert.Equal([0, 1, 2, 4, 6, 7, 8], grid.Lit);
        Assert.Empty(grid.Marks);
    }

    /// <summary>A free spin is told apart from the paid one, and Geralt fills reel 3 on every one of them (Info_3.png).</summary>
    [Fact]
    public void A_free_spins_grid_says_it_is_a_free_spin()
    {
        var bet = WitcherGame.Ladder.Of("20")!.Value;
        var random = new Xoshiro(620_963);
        var opened = WitcherGame.Opened(bet, WitcherSpin.DrawFreeGame(random), OutcomeSource.Drawn);

        var paid = ((ICc30Slot)Witcher).ReadGrid(opened.Shown)!;
        Assert.False(paid.Free);

        var free = ((ICc30Slot)Witcher).ReadGrid(Witcher.Advance(opened.State, PlayCommand.FreeSpin, 0, random)!.Shown)!;
        Assert.True(free.Free);
        Assert.Equal(Enumerable.Repeat(Geralt, Rows), free.Cells.Skip(2 * Rows).Take(Rows));
    }

    /// <summary>
    /// The read of an OPEN session comes without <c>After</c>: game.slot_admin_seen (V470) cuts it so a page cannot read ahead of
    /// the player. The grid must still come out whole - it is what the player has already seen.
    /// </summary>
    [Fact]
    public void A_grid_reads_the_same_when_what_the_player_has_not_seen_is_cut_out()
    {
        var bet = WitcherGame.Ladder.Of("40")!.Value;
        var matrix = Grid("8", "7", "6", "7", "A", "5", "9", "A", "J", "4", "3", "A", "6", "2", "7");
        var step = Witcher.Spin(bet, Cc30SlotLevers.None, new WitcherExactly(new WitcherDraws().Paid(matrix).Swords(matrix, 3).ToArray()));

        var cut = Seen(step.Shown);
        Assert.Contains("\"After\"", step.Shown, StringComparison.Ordinal);
        Assert.DoesNotContain("\"After\"", cut, StringComparison.Ordinal);

        var seen = ((ICc30Slot)Witcher).ReadGrid(cut)!;
        AssertSame(((ICc30Slot)Witcher).ReadGrid(step.Shown), seen);
        Assert.Equal([3], seen.Marks);
    }

    /// <summary>
    /// Whatever a version draws, its grid has to be drawable: as many cells as reels times rows, and every index it names inside
    /// them, each once, in order. A page that draws a cell outside the grid draws nothing at all. And each step is read twice, whole
    /// and as an OPEN session's step reaches the page (<see cref="Seen"/>): the same grid, or the page of a game being played fails.
    /// </summary>
    [Theory]
    [MemberData(nameof(Versions))]
    public void Every_grid_of_a_version_is_one_a_page_can_draw(short gameId)
    {
        var slot = Cc30Slots.Of(gameId)!;
        var random = new Xoshiro((ulong)gameId);
        var seen = 0;
        foreach (var bet in slot.Bets.All)
        {
            for (var at = 0; at < 40; at++)
            {
                var step = slot.Spin(bet, Cc30SlotCarries.None, Cc30SlotLevers.None, random);
                while (true)
                {
                    if (slot.ReadGrid(step.Shown) is { } grid)
                    {
                        seen++;
                        Assert.InRange(grid.Reels, 1, 10);
                        Assert.InRange(grid.Rows, 1, 10);
                        Assert.Equal(grid.Reels * grid.Rows, grid.Cells.Count);
                        foreach (var named in new[] { grid.Lit, grid.Marks, grid.Gilt ?? [] })
                        {
                            Assert.All(named, cell => Assert.InRange(cell, 0, grid.Cells.Count - 1));
                            Assert.Equal(named.Order().Distinct(), named);

                            // A cell that is not there is drawn as nothing, so it can neither pay nor carry the sub-symbol.
                            Assert.All(named, cell => Assert.NotEqual(Cc30SlotGrid.NoCell, grid.Cells[cell]));
                        }

                        // The second mark is a mark first: a page draws the gilt ones by the frame it already drew for a mark,
                        // so a gilt cell that is not marked would be drawn as a plain cell and the gilding lost.
                        Assert.All(grid.Gilt ?? [], cell => Assert.Contains(cell, grid.Marks));
                    }

                    AssertSame(slot.ReadGrid(step.Shown), slot.ReadGrid(Seen(step.Shown)));
                    if (step.Next is not { } next)
                    {
                        break;
                    }

                    step = Stepped(slot, step.State, next, random);
                }
            }
        }

        Assert.True(seen > 0, "A version of the family that draws no grid at all would leave its page blank.");
    }

    /// <summary>
    /// A version whose reels are not all the same height (Ngũ Long 9987's free game is [3, 4, 4, 4, 3]) sends the grid as a
    /// rectangle as tall as its tallest reel, with <see cref="Cc30SlotGrid.NoCell"/> where a reel has no cell - wherever in the
    /// reel it sits. One index then means one cell everywhere, and a cell that is not there is never lit: the page draws nothing
    /// there and centres what the reel does hold.
    /// </summary>
    [Fact]
    public void A_win_on_reels_of_unequal_height_lights_only_the_cells_that_are_there()
    {
        const short no = Cc30SlotGrid.NoCell;
        const short pouch = 7;
        const short wild = 13;

        // [3, 4, 4, 4, 3], four tall: the first reel is short at the bottom, the last at the top.
        short[] cells =
        [
            pouch, pouch, 4, no,
            wild, 5, 6, 8,
            pouch, 4, 5, 6,
            4, 5, 6, 8,
            no, 4, 5, 6,
        ];

        var table = new WaysTable([(pouch, 10, 20, 50)]);
        var win = Assert.Single(table.Read(cells, 4, wild));

        Assert.Equal((3, 2), (win.Reels, win.Ways));
        Assert.Equal([0, 1, 4, 8], table.Lit(cells, 4, win, [new WildCount(wild, 1)]));
    }

    /// <summary>
    /// A step's shown as game.slot_admin_seen (V470) hands it to a page while its session is open: without the keys After, Winner and
    /// Reveals, at any depth.
    /// </summary>
    private static string Seen(string shown) => Cut(JsonNode.Parse(shown))!.ToJsonString();

    private static JsonNode? Cut(JsonNode? node) => node switch
    {
        JsonObject one => new JsonObject(one
            .Where(item => item.Key is not ("After" or "Winner" or "Reveals"))
            .Select(item => KeyValuePair.Create(item.Key, Cut(item.Value)))),
        JsonArray many => new JsonArray([.. many.Select(Cut)]),
        _ => node?.DeepClone(),
    };

    private static void AssertSame(Cc30SlotGrid? whole, Cc30SlotGrid? seen)
    {
        Assert.Equal((whole?.Reels, whole?.Rows, whole?.Free), (seen?.Reels, seen?.Rows, seen?.Free));
        Assert.Equal(whole?.Cells, seen?.Cells);
        Assert.Equal(whole?.Lit, seen?.Lit);
        Assert.Equal(whole?.Marks, seen?.Marks);
    }

    /// <summary>
    /// The next step of a session, whatever argument its command takes: nothing for a free spin, the bird for a free option, a
    /// coin for a mini game. A version says no to an argument it does not take (<see cref="ICc30Slot.Advance"/>), so the first one
    /// it says yes to is the one to play.
    /// </summary>
    private static Cc30SlotStep Stepped(ICc30Slot slot, string state, PlayCommand command, IRandomSource random)
    {
        for (var argument = 0; argument < 16; argument++)
        {
            if (slot.Advance(state, command, argument, random) is { } step)
            {
                return step;
            }
        }

        throw new InvalidOperationException($"No argument from 0 to 15 moves {slot.GameId} on from {command}.");
    }
}
