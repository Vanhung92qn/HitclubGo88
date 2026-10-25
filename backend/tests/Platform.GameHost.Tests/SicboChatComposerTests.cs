using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Games.Sicbo;
using Platform.GameHost.Games.Sicbo;
using Platform.Protocol.Sicbo;

namespace Platform.GameHost.Tests;

/// <summary>
/// What a Sicbo bot says (<see cref="SicboChatComposer"/>): every line one a player could have sent — one line within the
/// client's 40-character box (ChatPopup3979.ts:38), told back under its writer's id once (<see cref="SicboSession.ChatLine"/>);
/// a call names its own gate and no other; the won, lost and idle words name no gate and never read as one another, so a bot's
/// line is true to what it did; a smiley is one of its mood's; and the frequent lines vary.
/// </summary>
public sealed class SicboChatComposerTests
{
    private const string Writer = "8000000001";

    /// <summary>The words that name a kind of gate, lower case: none may be in a line that is not a call of that kind.</summary>
    internal static readonly IReadOnlyDictionary<GateKind, string[]> KindWords = new Dictionary<GateKind, string[]>
    {
        [GateKind.Tai] = ["tài"],
        [GateKind.Xiu] = ["xỉu"],
        [GateKind.Even] = ["chẵn"],
        [GateKind.Odd] = ["lẻ"],
        [GateKind.SpecificDouble] = ["đôi"],
        [GateKind.AnyTriple] = ["bão"],
        [GateKind.SpecificTriple] = ["bão", "bộ ba"],
        [GateKind.TwoDiceCombination] = ["cặp"],
        [GateKind.SingleFace] = ["mặt"],
        [GateKind.Total] = ["tổng", "điểm"],
    };

    [Fact]
    public void Every_line_is_one_a_player_could_have_sent_within_the_box()
    {
        var random = new Random(1);
        var seen = 0;
        foreach (var line in EveryKindOfLine(random, 200))
        {
            seen++;
            Assert.True(line.Length is > 0 and <= SicboChatComposer.MaxLength, $"'{line}' is {line.Length} characters");
            Assert.True(line.IsNormalized(NormalizationForm.FormC), $"'{line}' is not written composed (NFC), as the client types it");
            // Taken back whole, as a player's line: nothing trimmed, an emotion the client has, one line that shows.
            Assert.Equal(line, SicboSession.ChatLine(Writer + SicboWire.ChatIdSeparator + line, Writer));
            Assert.DoesNotContain(SicboWire.ChatIdSeparator, line, StringComparison.Ordinal);
            // An underscore is the client's mark of an emotion (BTPlayerItem.ts:162-171): only in one.
            Assert.True(line.StartsWith(SicboWire.EmotionPrefix, StringComparison.Ordinal) || !line.Contains('_', StringComparison.Ordinal), $"'{line}'");
        }

        Assert.True(seen > 10_000, $"only {seen} lines were looked at");
    }

    [Fact]
    public void A_call_names_its_own_gate_and_no_other()
    {
        var random = new Random(2);
        foreach (var gate in Gates.All)
        {
            for (var i = 0; i < 300; i++)
            {
                var line = SicboChatComposer.Call(gate.Id, slang: i % 2 == 0, random);
                var lower = line.ToLowerInvariant();
                Assert.True(Markers(gate).Any(marker => lower.Contains(marker, StringComparison.Ordinal)), $"gate {gate.Id} ({gate.Kind}): '{line}'");
                foreach (var (kind, words) in KindWords)
                {
                    foreach (var word in words.Where(word => !KindWords[gate.Kind].Contains(word)))
                    {
                        Assert.False(lower.Contains(word, StringComparison.Ordinal), $"gate {gate.Id} ({gate.Kind}) reads as {kind}: '{line}'");
                    }
                }

                // The numbers of the gate and no others; the client's own "Cho em xin Bão 1 ván." asks for a triple in one round.
                var numbers = Regex.Matches(line, "[0-9]+").Select(match => match.Value).ToList();
                if (!SicboChatComposer.AnyTripleSuggested.Contains(line))
                {
                    Assert.Equal(Numbers(gate), numbers);
                }
            }
        }
    }

    [Fact]
    public void The_won_lost_and_idle_words_name_no_gate_and_never_read_as_one_another()
    {
        string[] won = [.. SicboChatComposer.WonWords, .. SicboChatComposer.WonSlang, .. SicboChatComposer.WonSuggested];
        string[] lost = [.. SicboChatComposer.LostWords, .. SicboChatComposer.LostSlang, .. SicboChatComposer.LostSuggested];
        string[] idle = [.. SicboChatComposer.IdleWords, .. SicboChatComposer.IdleSlang, .. SicboChatComposer.IdleSuggested];

        // No gate word anywhere in them: a bot never seems to call a gate it did not take.
        foreach (var piece in won.Concat(lost).Concat(idle).Concat(SicboChatComposer.WonTails).Concat(SicboChatComposer.LostTails).Concat(SicboChatComposer.IdleTails))
        {
            foreach (var word in KindWords.Values.SelectMany(words => words))
            {
                Assert.False(piece.ToLowerInvariant().Contains(word, StringComparison.Ordinal), $"'{piece}' names a gate ({word})");
            }
        }

        // A won line holds no lost word, a lost line no won word, an idle line neither — tails included: what a line holds
        // tells which it is (SicboBotChatterTests read them so).
        Assert.Empty(Holding(won.Concat(SicboChatComposer.WonTails), lost));
        Assert.Empty(Holding(lost.Concat(SicboChatComposer.LostTails), won));
        Assert.Empty(Holding(idle.Concat(SicboChatComposer.IdleTails), won.Concat(lost)));
        for (var i = 0; i < 2_000; i++)
        {
            var random = new Random(i);
            Assert.Equal(Mood.Won, MoodOf(SicboChatComposer.Won(slang: i % 2 == 0, random)));
            Assert.Equal(Mood.Lost, MoodOf(SicboChatComposer.Lost(slang: i % 2 == 0, random)));
            Assert.Equal(Mood.Idle, MoodOf(SicboChatComposer.Idle(slang: i % 2 == 0, random)));
        }
    }

    [Fact]
    public void A_smiley_is_one_of_its_moods_and_no_two_moods_share_one()
    {
        IReadOnlyList<int>[] moods = [SicboChatComposer.WinEmotions, SicboChatComposer.LossEmotions, SicboChatComposer.ThinkingEmotions, SicboChatComposer.IdleEmotions];
        var all = moods.SelectMany(mood => mood).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.All(all, emotion => Assert.InRange(emotion, 1, SicboWire.TotalEmotions));

        var random = new Random(4);
        foreach (var mood in moods)
        {
            var drawn = Enumerable.Range(0, 500).Select(_ => SicboChatComposer.Emotion(mood, random)).ToHashSet();
            Assert.Equal(mood.Select(emotion => SicboWire.EmotionPrefix + emotion.ToString(CultureInfo.InvariantCulture)).Order(), drawn.Order());
        }
    }

    [Fact]
    public void The_frequent_lines_rarely_repeat()
    {
        var random = new Random(5);
        (string Kind, Func<string> Line, int AtLeast)[] frequent =
        [
            ("idle", () => SicboChatComposer.Idle(slang: false, random), 600),
            ("a call of Tài", () => SicboChatComposer.Call(3, slang: false, random), 250),
            ("a call of Tổng 11", () => SicboChatComposer.Call(46, slang: false, random), 250),
            ("won", () => SicboChatComposer.Won(slang: false, random), 250),
            ("lost", () => SicboChatComposer.Lost(slang: false, random), 250),
        ];
        foreach (var (kind, line, atLeast) in frequent)
        {
            var distinct = Enumerable.Range(0, 3_000).Select(_ => line()).ToHashSet(StringComparer.Ordinal).Count;
            Assert.True(distinct >= atLeast, $"{kind}: only {distinct} distinct lines in 3,000");
        }
    }

    /// <summary>A line of the won, lost or idle words: which, by the words it holds (a won word first, then a lost one).</summary>
    internal static Mood MoodOf(string line)
    {
        var lower = line.ToLowerInvariant();
        bool Holds(IEnumerable<string> words) => words.Any(word => lower.Contains(word.ToLowerInvariant(), StringComparison.Ordinal));
        return Holds([.. SicboChatComposer.WonWords, .. SicboChatComposer.WonSlang, .. SicboChatComposer.WonSuggested]) ? Mood.Won
            : Holds([.. SicboChatComposer.LostWords, .. SicboChatComposer.LostSlang, .. SicboChatComposer.LostSuggested]) ? Mood.Lost
            : Holds([.. SicboChatComposer.IdleWords, .. SicboChatComposer.IdleSlang, .. SicboChatComposer.IdleSuggested]) ? Mood.Idle
            : Mood.None;
    }

    /// <summary>What a gate's call must hold, lower case: its name as players say it.</summary>
    internal static string[] Markers(Gate gate) => gate.Kind switch
    {
        GateKind.Tai => ["tài"],
        GateKind.Xiu => ["xỉu"],
        GateKind.Even => ["chẵn"],
        GateKind.Odd => ["lẻ"],
        GateKind.SpecificDouble => [$"đôi {gate.Face}"],
        GateKind.AnyTriple => ["bão"],
        GateKind.SpecificTriple => [$"bão {gate.Face}", $"bộ ba {gate.Face}"],
        GateKind.TwoDiceCombination => [$"cặp {gate.Face}-{gate.OtherFace}", $"cặp {gate.Face} {gate.OtherFace}"],
        GateKind.SingleFace => [$"mặt {gate.Face}", $"con {gate.Face}"],
        GateKind.Total => [$"tổng {gate.Total}", $"{gate.Total} điểm"],
        _ => throw new ArgumentOutOfRangeException(nameof(gate)),
    };

    private static List<string> Numbers(Gate gate) => gate.Kind switch
    {
        GateKind.SpecificDouble or GateKind.SpecificTriple or GateKind.SingleFace => [gate.Face.ToString(CultureInfo.InvariantCulture)],
        GateKind.TwoDiceCombination => [gate.Face.ToString(CultureInfo.InvariantCulture), gate.OtherFace.ToString(CultureInfo.InvariantCulture)],
        GateKind.Total => [gate.Total.ToString(CultureInfo.InvariantCulture)],
        _ => [],
    };

    /// <summary>The pieces of <paramref name="pieces"/> that hold one of <paramref name="words"/>, each with the word.</summary>
    private static List<string> Holding(IEnumerable<string> pieces, IEnumerable<string> words) =>
        [.. from piece in pieces
            from word in words
            where piece.ToLowerInvariant().Contains(word.ToLowerInvariant(), StringComparison.Ordinal)
            select $"'{piece}' holds '{word}'"];

    private static IEnumerable<string> EveryKindOfLine(Random random, int each)
    {
        for (var i = 0; i < each; i++)
        {
            var slang = i % 2 == 0;
            foreach (var gate in Gates.All)
            {
                yield return SicboChatComposer.Call(gate.Id, slang, random);
            }

            yield return SicboChatComposer.Won(slang, random);
            yield return SicboChatComposer.Lost(slang, random);
            yield return SicboChatComposer.Idle(slang, random);
            yield return SicboChatComposer.Emotion(SicboChatComposer.WinEmotions, random);
            yield return SicboChatComposer.Emotion(SicboChatComposer.LossEmotions, random);
            yield return SicboChatComposer.Emotion(SicboChatComposer.ThinkingEmotions, random);
            yield return SicboChatComposer.Emotion(SicboChatComposer.IdleEmotions, random);
        }
    }

    internal enum Mood
    {
        None,
        Won,
        Lost,
        Idle,
    }
}
