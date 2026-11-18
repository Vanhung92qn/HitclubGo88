using Platform.GameHost.Games.Live.Chat;

namespace Platform.GameHost.Tests;

/// <summary>The shared chatter helpers (the owner, 2026-11-16): whether a bot replies and after how long, and picking one line.</summary>
public sealed class LiveBanterTests
{
    [Fact]
    public void A_zero_or_negative_chance_never_replies()
    {
        var rng = new Random(1);
        for (var i = 0; i < 50; i++)
        {
            Assert.Null(LiveBanter.ReplyAfter(rng, 0, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5)));
            Assert.Null(LiveBanter.ReplyAfter(rng, -10, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5)));
        }
    }

    [Fact]
    public void A_full_chance_always_replies_within_the_delay_window()
    {
        var rng = new Random(2);
        var min = TimeSpan.FromSeconds(2);
        var max = TimeSpan.FromSeconds(6);
        for (var i = 0; i < 100; i++)
        {
            var delay = LiveBanter.ReplyAfter(rng, 100, min, max);
            Assert.NotNull(delay);
            Assert.InRange(delay.Value, min, max);
        }
    }

    [Fact]
    public void An_empty_window_replies_at_its_instant_and_a_window_the_wrong_way_round_throws()
    {
        Assert.Equal(TimeSpan.FromSeconds(3), LiveBanter.ReplyAfter(new Random(3), 100, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3)));
        Assert.Throws<ArgumentOutOfRangeException>(() => LiveBanter.ReplyAfter(new Random(3), 100, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void Pick_returns_an_option_and_the_empty_list_throws()
    {
        var rng = new Random(4);
        string[] options = ["a", "b", "c"];
        for (var i = 0; i < 50; i++)
        {
            Assert.Contains(LiveBanter.Pick(rng, options), options);
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => LiveBanter.Pick(rng, Array.Empty<string>()));
    }
}
