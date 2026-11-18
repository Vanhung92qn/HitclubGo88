namespace Games.Volta.Tests;

/// <summary>
/// The 313 page's selections (docs/HOP-DONG-VOLTA.md §5.1): its bet names the match only through the selection, so a selection reads back to
/// exactly the match and gate it was made of, and anything else — the empty string the page sends when it had no prices — names nothing.
/// </summary>
public sealed class VoltaSelectionsTests
{
    [Fact]
    public void The_odds_line_is_the_providers_shape_with_the_paid_rate()
    {
        // The provider's line, game-live 2026-11-18: "1.98*406203h 1.98*406203a" — split on ' ' then '*' (r006/VoltaSocket.ts:131-147).
        Assert.Equal("1.98*406203h 1.98*406203a", VoltaSelections.OddsLine(406203));
    }

    [Theory]
    [InlineData(406203L, VoltaGate.Home, "406203h")]
    [InlineData(406203L, VoltaGate.Away, "406203a")]
    [InlineData(1L, VoltaGate.Home, "1h")]
    [InlineData(999_999_999_999_999_999L, VoltaGate.Away, "999999999999999999a")]
    public void A_selection_reads_back_to_its_match_and_gate(long eventId, VoltaGate gate, string selection)
    {
        Assert.Equal(selection, VoltaSelections.Of(eventId, gate));
        Assert.True(VoltaSelections.TryRead(selection, out var readId, out var readGate));
        Assert.Equal(eventId, readId);
        Assert.Equal(gate, readGate);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("h")]
    [InlineData("406203")]
    [InlineData("406203H")]
    [InlineData("406203x")]
    [InlineData("406203ha")]
    [InlineData("-406203h")]
    [InlineData("+406203h")]
    [InlineData("0h")]
    [InlineData("0406203h")]
    [InlineData(" 406203h")]
    [InlineData("40 6203h")]
    [InlineData("1000000000000000000h")]
    public void Anything_else_names_no_selection(string? selection) =>
        Assert.False(VoltaSelections.TryRead(selection, out _, out _));

    [Fact]
    public void No_selection_is_made_for_a_match_without_a_number() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => VoltaSelections.Of(0, VoltaGate.Home));
}
