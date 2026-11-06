using Platform.GameHost.Games.Cc30;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// The token a slot client keeps (docs/THIET-KE-SLOT-CC30.md Q14): the slot family's GameStateManager reads the token once and names
/// it in every request after (gameStateSlot.ts:381, 742), so the socket answers to it for its life — while the host renews the
/// socket's token for the lobby's popups as it does for every game at a table. Only a token the socket answers to now is pinned.
/// </summary>
public sealed class Cc30SlotTokenTests
{
    [Fact]
    public void A_pinned_token_is_answered_after_two_renewals()
    {
        var tokens = new Cc30Tokens("first", TimeProvider.System);
        tokens.Pin("first");
        tokens.Renewed("second");
        tokens.Renewed("third");

        Assert.True(tokens.Accepts("first"));
        Assert.True(tokens.Accepts("second"));
        Assert.True(tokens.Accepts("third"));
        Assert.False(tokens.Accepts("another"));
        Assert.False(tokens.Accepts(null));
    }

    [Fact]
    public void Without_a_pin_the_oldest_token_goes_as_it_always_has()
    {
        var tokens = new Cc30Tokens("first", TimeProvider.System);
        tokens.Renewed("second");
        tokens.Renewed("third");

        Assert.False(tokens.Accepts("first"));
        Assert.True(tokens.Accepts("second"));
    }

    [Fact]
    public void Only_a_token_the_socket_answers_to_is_pinned_and_the_first_pin_stays()
    {
        var tokens = new Cc30Tokens("first", TimeProvider.System);
        tokens.Pin("someone-else's");
        tokens.Renewed("second");
        tokens.Renewed("third");
        Assert.False(tokens.Accepts("someone-else's"));

        tokens.Pin("third");
        tokens.Pin("second");
        tokens.Renewed("fourth");
        tokens.Renewed("fifth");
        Assert.True(tokens.Accepts("third"));
        Assert.False(tokens.Accepts("second"));
    }
}
