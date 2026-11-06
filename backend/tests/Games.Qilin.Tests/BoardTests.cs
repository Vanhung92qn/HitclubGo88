namespace Games.Qilin.Tests;

/// <summary>The board against the client's tile table and the guide picture (docs/HOP-DONG-QILIN.md §7).</summary>
public sealed class BoardTests
{
    [Fact]
    public void Every_tile_has_the_colour_of_the_clients_table()
    {
        foreach (var tile in Board.Tiles)
        {
            Assert.Equal(Oracle.Colour(tile), Board.ColourOf(tile));
        }

        Assert.Equal(32, Board.Tiles.Count);
    }

    [Theory]
    [InlineData(Gate.Yellow, 3)]
    [InlineData(Gate.Pink, 3)]
    [InlineData(Gate.Red, 6)]
    [InlineData(Gate.Purple, 10)]
    [InlineData(Gate.Blue, 10)]
    public void Each_colour_has_the_guides_count_of_tiles(Gate colour, int tiles) =>
        Assert.Equal(tiles, Board.Tiles.Count(tile => Board.ColourOf(tile) == colour));

    /// <summary>Owner Q3: a tile's parity is its number's — tile 24 is even, though the client's unused isEven says odd.</summary>
    [Fact]
    public void A_tiles_parity_is_its_numbers()
    {
        foreach (var tile in Board.Tiles)
        {
            Assert.Equal(tile % 2 == 0 ? Gate.Even : Gate.Odd, Board.ParityOf(tile));
        }

        Assert.Equal(Gate.Even, Board.ParityOf(24));
        Assert.Equal(16, Board.Tiles.Count(tile => Board.ParityOf(tile) == Gate.Even));
    }

    [Fact]
    public void Every_walk_from_every_tile_stops_where_counting_tile_by_tile_does()
    {
        var walks = 0;
        foreach (var start in Board.Tiles)
        {
            foreach (var (d1, d2, d3) in Oracle.Throws())
            {
                var walk = new Walk(start, new Dice(d1, d2, d3));
                Assert.Equal(Oracle.Stop(start, d1, d2, d3), walk.End);
                Assert.Equal([Board.ParityOf(walk.End), Board.ColourOf(walk.End)], walk.Winning);
                walks++;
            }
        }

        Assert.Equal(32 * 216, walks);
    }

    [Fact]
    public void From_every_tile_sixteen_tiles_are_reachable_and_among_them_every_gate()
    {
        foreach (var start in Board.Tiles)
        {
            var reachable = Board.Reachable(start);
            Assert.Equal(16, reachable.Distinct().Count());
            Assert.DoesNotContain(start, reachable);
            foreach (var gate in Gates.All)
            {
                Assert.Contains(reachable, tile => Board.Wins(gate, tile));
            }
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(33)]
    public void A_tile_off_the_board_is_refused(int tile)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Board.ColourOf(tile));
        Assert.Throws<ArgumentOutOfRangeException>(() => Board.Walk(tile, 10));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(19)]
    public void The_qilin_walks_three_to_eighteen_tiles(int steps) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Board.Walk(1, steps));
}
