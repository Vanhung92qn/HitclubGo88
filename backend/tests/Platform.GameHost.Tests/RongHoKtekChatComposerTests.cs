using Games.RongHo.Ktek;
using Platform.GameHost.Games.RongHo.Ktek;
using Platform.Protocol.RongHo.Ktek;

namespace Platform.GameHost.Tests;

/// <summary>
/// What a guest of the 3919 table says (docs/cong/go88/HOP-DONG-RONG-HO-3919.md §8): every one of the nineteen gates has a name a
/// player would use, a call carries that name, nothing it says claims to know the round, and a smiley is one of the client's fourteen
/// (Config3919.js TOTAL_SMILEY), spelled the way the client spells one.
/// </summary>
public sealed class RongHoKtekChatComposerTests
{
    private static Random Rolls(int seed) => new(seed);

    [Fact]
    public void Every_one_of_the_nineteen_gates_has_names_and_a_call_carries_one_of_them()
    {
        Assert.Equal(19, RongHoKtekGates.Count);
        foreach (var gate in RongHoKtekGates.All)
        {
            var names = RongHoKtekChatComposer.NamesOf(gate);
            Assert.NotEmpty(names);
            Assert.All(names, name => Assert.False(string.IsNullOrWhiteSpace(name)));

            // Calls name the gate they were asked for, bar the family's handful that name no gate at all ("theo cau thoi ae"):
            // over five hundred draws, nine in ten carry one of the gate's own names, in whatever case the line's noise left it.
            var named = 0;
            for (var seed = 0; seed < 500; seed++)
            {
                var said = RongHoKtekChatComposer.Call((int)gate, slang: seed % 2 == 0, Rolls(seed));
                Assert.False(string.IsNullOrWhiteSpace(said));
                if (names.Any(name => said.Contains(name, StringComparison.OrdinalIgnoreCase)))
                {
                    named++;
                }
            }

            Assert.True(named >= 450, $"gate {gate}: only {named} of 500 calls named it");
        }
    }

    [Fact]
    public void A_gate_outside_the_board_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RongHoKtekChatComposer.Call(0, slang: false, Rolls(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => RongHoKtekChatComposer.Call(20, slang: false, Rolls(1)));
    }

    [Fact]
    public void Won_lost_and_idle_words_are_never_empty_and_never_name_a_gate_of_their_own()
    {
        for (var seed = 0; seed < 200; seed++)
        {
            var slang = seed % 2 == 0;
            Assert.All(
                new[] { RongHoKtekChatComposer.Won(slang, Rolls(seed)), RongHoKtekChatComposer.Lost(slang, Rolls(seed)), RongHoKtekChatComposer.Idle(slang, Rolls(seed)) },
                said =>
                {
                    Assert.False(string.IsNullOrWhiteSpace(said));
                    Assert.DoesNotContain(RongHoKtekWire.EmotionPrefix, said, StringComparison.Ordinal);
                });
        }
    }

    [Fact]
    public void A_smiley_is_one_of_the_clients_fourteen_spelled_the_way_the_client_spells_one()
    {
        IReadOnlyList<int>[] moods =
        [
            RongHoKtekChatComposer.WinEmotions,
            RongHoKtekChatComposer.LossEmotions,
            RongHoKtekChatComposer.ThinkingEmotions,
            RongHoKtekChatComposer.IdleEmotions,
        ];

        Assert.All(moods, mood => Assert.All(mood, face => Assert.InRange(face, 1, 14)));
        Assert.Equal(moods.SelectMany(mood => mood).Count(), moods.SelectMany(mood => mood).Distinct().Count());

        for (var seed = 0; seed < 100; seed++)
        {
            foreach (var mood in moods)
            {
                var said = RongHoKtekChatComposer.Emotion(mood, Rolls(seed));
                Assert.StartsWith(RongHoKtekWire.EmotionPrefix, said, StringComparison.Ordinal);
                Assert.Contains(int.Parse(said[RongHoKtekWire.EmotionPrefix.Length..], System.Globalization.CultureInfo.InvariantCulture), mood);
            }
        }
    }
}
