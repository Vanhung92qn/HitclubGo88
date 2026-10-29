using System.Globalization;
using System.Text;
using Games.Baccarat;
using Platform.GameHost.Games.Baccarat;
using Platform.Protocol.Cc30;

namespace Platform.GameHost.Tests;

/// <summary>
/// What a Baccarat guest says (<see cref="BaccaratChatComposer"/>), as Sicbo's (SicboChatComposerTests): every line one a
/// player could have sent — one line within the client's 40-character box (ChatPopup3971.ts:39), told back under its
/// writer's id whole (<see cref="BaccaratSession.ChatLine"/>); a call names its own gate and no other; the won, lost and idle
/// words name no gate; a smiley is one of its mood's.
/// </summary>
public sealed class BaccaratChatComposerTests
{
    private const string Writer = "8000000001";

    /// <summary>The words that name a gate, lower case: none may be in a line that is not a call of a gate it names.</summary>
    private static readonly IReadOnlyDictionary<Gate, string[]> GateWords = new Dictionary<Gate, string[]>
    {
        [Gate.Player] = ["con"],
        [Gate.Banker] = ["cái"],
        [Gate.Tie] = ["hoà", "hòa"],
        [Gate.PlayerPair] = ["con", "đôi"],
        [Gate.BankerPair] = ["cái", "đôi"],
    };

    [Fact]
    public void Every_line_is_one_a_player_could_have_sent_within_the_box()
    {
        var random = new Random(1);
        var seen = 0;
        foreach (var line in EveryKindOfLine(random, 2_000))
        {
            seen++;
            Assert.True(line.Length is > 0 and <= BaccaratChatComposer.MaxLength, $"'{line}' is {line.Length} characters");
            Assert.True(line.IsNormalized(NormalizationForm.FormC), $"'{line}' is not written composed (NFC), as the client types it");
            Assert.Equal(line, BaccaratSession.ChatLine(Writer + Cc30Wire.ChatIdSeparator + line, Writer));
            Assert.DoesNotContain(Cc30Wire.ChatIdSeparator, line, StringComparison.Ordinal);
            Assert.True(line.StartsWith(Cc30Wire.EmotionPrefix, StringComparison.Ordinal) || !line.Contains('_', StringComparison.Ordinal), $"'{line}'");
        }

        Assert.True(seen > 10_000, $"only {seen} lines were looked at");
    }

    [Fact]
    public void A_call_names_its_own_gate_and_no_other()
    {
        var random = new Random(2);
        foreach (var gate in Gates.All)
        {
            for (var i = 0; i < 500; i++)
            {
                var line = BaccaratChatComposer.Call((int)gate, slang: i % 2 == 0, random);
                var lower = line.ToLower(CultureInfo.GetCultureInfo("vi-VN"));
                Assert.True(GateWords[gate].Any(word => lower.Contains(word, StringComparison.Ordinal)), $"{gate}: '{line}'");
                foreach (var word in GateWords.Values.SelectMany(words => words).Distinct().Where(word => !GateWords[gate].Contains(word)))
                {
                    Assert.False(lower.Contains(word, StringComparison.Ordinal), $"{gate} reads as another gate ({word}): '{line}'");
                }
            }
        }
    }

    [Fact]
    public void The_won_lost_and_idle_words_name_no_gate()
    {
        string[] pieces =
        [
            .. BaccaratChatComposer.WonWords, .. BaccaratChatComposer.WonSlang, .. BaccaratChatComposer.WonSuggested, .. BaccaratChatComposer.WonTails,
            .. BaccaratChatComposer.LostWords, .. BaccaratChatComposer.LostSlang, .. BaccaratChatComposer.LostSuggested, .. BaccaratChatComposer.LostTails,
            .. BaccaratChatComposer.IdleWords, .. BaccaratChatComposer.IdleSlang, .. BaccaratChatComposer.IdleSuggested, .. BaccaratChatComposer.IdleTails,
        ];
        foreach (var piece in pieces)
        {
            var lower = piece.ToLower(CultureInfo.GetCultureInfo("vi-VN"));
            foreach (var word in GateWords.Values.SelectMany(words => words).Distinct())
            {
                Assert.False(lower.Contains(word, StringComparison.Ordinal), $"'{piece}' names a gate ({word})");
            }
        }

        Assert.True(pieces.Length > 100, $"only {pieces.Length} pieces were looked at");
    }

    [Fact]
    public void A_smiley_is_one_of_its_moods_and_no_two_moods_share_one()
    {
        IReadOnlyList<int>[] moods = [BaccaratChatComposer.WinEmotions, BaccaratChatComposer.LossEmotions, BaccaratChatComposer.ThinkingEmotions, BaccaratChatComposer.IdleEmotions];
        var all = moods.SelectMany(mood => mood).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
        // The table's 30 smileys (Config3971.ts:70 TOTAL_SMILEY).
        Assert.All(all, emotion => Assert.InRange(emotion, 1, 30));

        var random = new Random(4);
        foreach (var mood in moods)
        {
            var drawn = Enumerable.Range(0, 500).Select(_ => BaccaratChatComposer.Emotion(mood, random)).ToHashSet();
            Assert.Equal(mood.Select(emotion => Cc30Wire.EmotionPrefix + emotion.ToString(CultureInfo.InvariantCulture)).Order(), drawn.Order());
        }
    }

    private static IEnumerable<string> EveryKindOfLine(Random random, int each)
    {
        for (var i = 0; i < each; i++)
        {
            var slang = i % 2 == 0;
            foreach (var gate in Gates.All)
            {
                yield return BaccaratChatComposer.Call((int)gate, slang, random);
            }

            yield return BaccaratChatComposer.Won(slang, random);
            yield return BaccaratChatComposer.Lost(slang, random);
            yield return BaccaratChatComposer.Idle(slang, random);
            yield return BaccaratChatComposer.Emotion(BaccaratChatComposer.WinEmotions, random);
            yield return BaccaratChatComposer.Emotion(BaccaratChatComposer.LossEmotions, random);
        }
    }
}
