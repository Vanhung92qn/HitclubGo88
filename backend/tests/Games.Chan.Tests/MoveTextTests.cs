namespace Games.Chan.Tests;

/// <summary>Every move of 500 played rounds survives its text form, and the rounds replay from the parsed moves (the database's record, docs/THIET-KE-CHAN.md §6).</summary>
public sealed class MoveTextTests
{
    [Fact]
    public void Moves_round_trip_through_text_and_replay()
    {
        var kinds = new HashSet<string>();
        for (var i = 0; i < 500; i++)
        {
            var random = new Random(i);
            var setup = RandomRounds.Setup(random, 2 + (i % 3));
            var (round, calls, _) = RandomRounds.Play(random, setup);
            var parsed = calls.Select(call => call is Call.Play play
                ? play with { Move = MoveText.Parse(MoveText.Format(play.Move)) }
                : call).ToList();
            foreach (var play in calls.OfType<Call.Play>())
            {
                var text = MoveText.Format(play.Move);
                Assert.Equal(text, MoveText.Format(MoveText.Parse(text)));
                kinds.Add(text.Split(':')[0]);
            }

            Assert.Equal(RandomRounds.Fingerprint(round), RandomRounds.Fingerprint(RandomRounds.Replay(setup, parsed)));
        }

        Assert.True(kinds.Count >= 12, string.Join(',', kinds));
        Assert.Throws<FormatException>(() => MoveText.Parse("jump"));
        Assert.Throws<FormatException>(() => MoveText.Parse("call:17"));
    }

    [Fact]
    public void The_shuffle_uses_every_card_once()
    {
        var deck = Shuffle.Deck(new CryptoRandomSource());
        Assert.Equal(100, deck.Distinct().Count());
    }
}
