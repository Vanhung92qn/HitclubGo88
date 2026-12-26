using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Games.BauCua;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Games.BauCua;
using Platform.GameHost.Games.BauCua.Bonus;
using Platform.GameHost.Games.BauCua.FourReels;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Crowd;
using Platform.Protocol.BauCua;

namespace Platform.GameHost.Tests;

/// <summary>
/// The guests' chat at a Bầu Cua virtual table (<see cref="BauCuaBotChatter"/>) and what they say (<see cref="BauCuaChatComposer"/>,
/// <see cref="BauCuaGuestLines"/>), driven as a narrator drives it — a tick every 250 ms, a telling of the bets every 400 ms or so of
/// the betting (2012's 1401), the payment once the round is paid (1407), a round every 32 s — on a fake clock, with a seeded random
/// source. What the table was told is what the ticks returned.
/// </summary>
public sealed class BauCuaBotChatterTests
{
    private const short Game = BauCuaFourReelsOptions.GameId;

    /// <summary>22:00 in Vietnam.</summary>
    private static readonly DateTimeOffset Evening = new(2026, 10, 15, 15, 0, 0, TimeSpan.Zero);

    /// <summary>What names each animal in a line, without marks, lower case: three letters at most, so no slip of the finger touches one.</summary>
    private static readonly IReadOnlyDictionary<Animal, string> Markers = new Dictionary<Animal, string>
    {
        [Animal.Deer] = "nai",
        [Animal.Gourd] = "bau",
        [Animal.Rooster] = "ga",
        [Animal.Fish] = "ca",
        [Animal.Crab] = "cua",
        [Animal.Shrimp] = "tom",
    };

    private static readonly BauCuaRoad Road = new((4, 5), (2, 9), (3, 2));

    // ---- What they say ----

    [Fact]
    public void Every_line_is_one_the_client_takes_and_shows_and_none_is_one_of_its_quick_lines()
    {
        var voice = BauCuaFourReelsOptions.ChatVoice;
        Assert.Equal(18, voice.ClientLines.Count);
        var lines = new BauCuaGuestLines(voice, new Random(1));
        var seen = 0;
        for (var guest = 1L; guest <= 3_000; guest++)
        {
            var gate = (int)(guest % Gates.Count);
            foreach (var line in new[]
                     {
                         lines.Call(guest, gate, Road), lines.Won(guest, gate, (int)(guest % 3) + 1), lines.Won(guest, null, 0), lines.Lost(guest, gate),
                         lines.Lost(guest, null), lines.Idle(guest, Road, jackpotShown: true), lines.Idle(guest, default, jackpotShown: false), lines.Popped(guest, gate),
                     })
            {
                Assert.NotNull(line);
                seen++;
                Assert.InRange(line.Length, 1, BauCuaGuestLines.MostLength);
                // Taken as a player's line is (BauCuaFourReelsChatCommand): one line that shows, and nothing of it changed.
                Assert.Equal(line, TaiXiuChatCommand.Line(line.Trim()));
                Assert.True(line.IsNormalized(NormalizationForm.FormC), $"'{line}' is not written composed (NFC), as the client types it");
                Assert.False(voice.IsClientLine(line), $"'{line}' is a quick line of the client's");
                // Words never play an emotion: the client looks one up by the whole line (":1").
                Assert.DoesNotMatch("^:[0-9]+$", line);
            }
        }

        Assert.Equal(24_000, seen);
    }

    [Fact]
    public void A_quick_line_is_known_whatever_its_marks_and_case_and_a_guest_whose_words_are_all_quick_lines_says_nothing()
    {
        var voice = BauCuaFourReelsOptions.ChatVoice;
        Assert.True(voice.IsClientLine("hom nay den qua"));
        Assert.True(voice.IsClientLine("HÔM NAY ĐEN QUÁ!"));
        Assert.False(voice.IsClientLine("hôm nay đen quá trời"));

        // Idle words that are the client's own, and only those: every draw is thrown away (but the family's slang and prefixes).
        var parrot = new BauCuaGuestLines(new BauCuaChatVoice(150, ["Hôm nay đen quá!"]) { ClientLines = voice.ClientLines }, new Random(3));
        var plain = Enumerable.Range(1, 400).Select(i => (long)i).First(id => ChatHand.Of(id) is { NoMarks: false, Shortens: false, Slips: false, Slang: false });
        for (var i = 0; i < 300; i++)
        {
            var said = parrot.Idle(plain, default, jackpotShown: false);
            Assert.False(said is not null && voice.IsClientLine(said), said);
        }
    }

    [Fact]
    public void An_emotion_is_one_of_the_clients_twelve_and_a_winners_is_never_a_losers()
    {
        IReadOnlyList<int>[] moods =
            [BauCuaChatComposer.WinEmotions, BauCuaChatComposer.LossEmotions, BauCuaChatComposer.ThinkingEmotions, BauCuaChatComposer.IdleEmotions];
        Assert.Empty(BauCuaChatComposer.WinEmotions.Intersect(BauCuaChatComposer.LossEmotions));
        var random = new Random(4);
        foreach (var mood in moods)
        {
            Assert.All(mood, emotion => Assert.InRange(emotion, 1, 12));
            var drawn = Enumerable.Range(0, 500).Select(_ => BauCuaChatComposer.Emotion(mood, random)).ToHashSet();
            Assert.Equal(mood.Select(emotion => $":{emotion}").Order(), drawn.Order());
        }
    }

    [Fact]
    public void A_line_about_an_animal_names_that_one_alone_and_a_call_never_an_amount()
    {
        var lines = new BauCuaGuestLines(BauCuaFourReelsOptions.ChatVoice, new Random(2));
        foreach (var animal in Gates.All)
        {
            var gate = (int)animal;
            for (var guest = 1L; guest <= 500; guest++)
            {
                var call = lines.Call(guest, gate, default)!;
                Assert.DoesNotMatch("[0-9]", call);
                Assert.Equal([animal], Named(call));
                // On a soi cầu that shows the animal running, or gone: still that one.
                Assert.Equal([animal], Named(lines.Call(guest, gate, new BauCuaRoad((gate, 4), null, null))!));
                Assert.Equal([animal], Named(lines.Call(guest, gate, new BauCuaRoad(null, (gate, 11), null))!));
                Assert.All(Named(lines.Won(guest, gate, 2)!).Concat(Named(lines.Lost(guest, gate)!)), named => Assert.Equal(animal, named));
                Assert.All(Named(lines.Popped(guest, gate)!), named => Assert.Equal(animal, named));
            }
        }

        // No gate known, nothing on the soi cầu: no animal named at all.
        for (var guest = 1L; guest <= 2_000; guest++)
        {
            Assert.Empty(Named(lines.Won(guest, null, 0)!));
            Assert.Empty(Named(lines.Lost(guest, null)!));
            Assert.Empty(Named(lines.Idle(guest, default, jackpotShown: true)!));
        }
    }

    [Fact]
    public void Nothing_is_said_of_a_jackpot_where_the_room_shows_none()
    {
        var lines = new BauCuaGuestLines(BauCuaFourReelsOptions.ChatVoice, new Random(5));
        bool Speaks(bool shown) => Enumerable.Range(1, 3_000).Any(guest => ChatHand.KeyOf(lines.Idle(guest, Road, shown)!).Contains("hu", StringComparison.Ordinal)
            && lines.Idle(guest, default, shown) is not null && Bare(lines.Idle(guest, default, shown)!).Split(' ').Contains("hu"));
        Assert.True(Speaks(shown: true));
        for (var guest = 1L; guest <= 3_000; guest++)
        {
            Assert.DoesNotContain("hu", Bare(lines.Idle(guest, Road, jackpotShown: false)!).Split(' '));
        }
    }

    [Fact]
    public void The_soi_cau_read_is_what_the_last_results_show()
    {
        Assert.Equal(default, BauCuaRoad.Of([]));
        // Crab in each of the last three, the rooster gone since the first of eight, the last one with two fish.
        BauCuaDice[] results = [new(2, 0, 1), new(1, 5, 0), new(5, 3, 1), new(0, 1, 5), new(3, 5, 0), new(4, 1, 0), new(5, 4, 1), new(3, 3, 4)];
        Assert.Equal(new BauCuaRoad((4, 3), (2, 7), (3, 2)), BauCuaRoad.Of(results));
        Assert.Equal(default, BauCuaRoad.Of([new(0, 1, 2), new(3, 4, 5)]));
    }

    [Fact]
    public void Each_versions_voice_takes_its_own_chat_box_and_never_names_loc_thu()
    {
        // Each its own box (2012's 150, 3012's 50) and the family's idle words, in order, but the two that name Lộc Thú.
        Assert.Equal(BauCuaFourReelsChatCommand.MaxLength, BauCuaFourReelsOptions.ChatVoice.MaxLength);
        Assert.Equal(BauCuaBonusChatCommand.MaxLength, BauCuaBonusOptions.ChatVoice.MaxLength);
        foreach (var voice in new[] { BauCuaFourReelsOptions.ChatVoice, BauCuaBonusOptions.ChatVoice })
        {
            Assert.Equal(BauCuaChatComposer.IdleWords.Where(word => !word.Contains("Lộc Thú", StringComparison.Ordinal)), voice.IdleWords);
            Assert.Equal(BauCuaChatComposer.IdleWords.Length - 2, voice.IdleWords.Count);
        }

        // A smaller box: nothing longer than it.
        var boxed = new BauCuaGuestLines(new BauCuaChatVoice(12, BauCuaChatComposer.IdleWords), new Random(6));
        Assert.All(Enumerable.Range(1, 1_000).Select(guest => boxed.Idle(guest, Road, jackpotShown: true)).OfType<string>(), line => Assert.InRange(line.Length, 1, 12));
    }

    [Fact]
    public void A_guest_always_types_in_the_same_hand_and_guests_in_different_ones()
    {
        Assert.All(Enumerable.Range(1, 200), id => Assert.Equal(ChatHand.Of(id), ChatHand.Of(id)));
        var hands = Enumerable.Range(1, 1_000).Select(id => ChatHand.Of(id)).ToList();
        Assert.True(hands.Distinct().Count() >= 24, $"{hands.Distinct().Count()} hands");
        Assert.InRange(hands.Count(hand => hand.NoMarks), 300, 500);
        var bare = new ChatHand(NoMarks: true, Shortens: false, Slips: false, Slang: false, Capital: false);
        Assert.Equal("dat con nai di", Enumerable.Range(0, 50).Select(seed => bare.Write("đặt con nai đi", new Random(seed))).GroupBy(line => line).MaxBy(group => group.Count())!.Key);
    }

    // ---- How much, and when ----

    [Fact]
    public void A_table_says_about_its_lines_an_hour_at_a_persons_pace_and_never_repeats_itself()
    {
        // 2012's settings: 300 lines an hour, a hundred guests of whom 57 bet a round. Two hours.
        var table = new Table(guests: 100, Knobs());
        var bettors = table.Guests.Take(57).ToList();
        var rounds = (int)(TimeSpan.FromHours(2) / Table.RoundLength);
        for (var gn = 1; gn <= rounds; gn++)
        {
            table.Round(gn, Bets(bettors, id => (int)((id + gn) % Gates.Count)), Results(bettors, id => (id + gn) % 3 == 0 ? 1_000 : -1_000));
        }

        var told = table.Told;
        Assert.InRange(told.Count, 2 * 220, 2 * 300 + BauCuaBotChatter.MaxBurst);
        // The ceiling, whichever hour is looked at.
        for (var i = 0; i < told.Count; i += 10)
        {
            Assert.True(told.Skip(i).TakeWhile(line => line.At < told[i].At.AddHours(1)).Count() <= 300 + BauCuaBotChatter.MaxBurst);
        }

        // Never the same words within the last fifty, however typed.
        var words = told.Where(line => !line.IsEmotion).Select(line => ChatHand.KeyOf(line.Text)).ToList();
        for (var i = 0; i < words.Count; i++)
        {
            Assert.DoesNotContain(words[i], words.Skip(Math.Max(0, i - BauCuaBotChatter.Remembered)).Take(Math.Min(i, BauCuaBotChatter.Remembered)));
        }

        // Many guests speak, some emotions (20 ‰, twice it for a reaction), at uneven gaps: as many within 3 s as past 20 s, about.
        Assert.True(told.Select(line => line.PlayerId).Distinct().Count() > 70);
        Assert.InRange(told.Count(line => line.IsEmotion), 1, told.Count / 10);
        var gaps = told.Zip(told.Skip(1), (one, next) => next.At - one.At).ToList();
        Assert.Contains(gaps, gap => gap < TimeSpan.FromSeconds(3));
        Assert.Contains(gaps, gap => gap > TimeSpan.FromSeconds(25));
        Assert.True(told.GroupBy(line => line.At).Max(group => group.Count()) <= BauCuaBotChatter.MaxBurst);
    }

    [Fact]
    public void However_many_guests_want_to_speak_the_table_hears_no_more_than_its_lines_an_hour()
    {
        // Three thousand guests, no settings: the option's 15 lines an hour.
        var table = new Table(guests: 3_000);
        Assert.Equal(BauCuaBotOptions.DefaultChatPerHour, table.Options.ChatPerHour);
        var bets = Bets(table.Guests, id => (int)(id % Gates.Count));
        var results = Results(table.Guests, _ => 1_000);
        var rounds = (int)(TimeSpan.FromHours(3) / Table.RoundLength);
        for (var gn = 1; gn <= rounds; gn++)
        {
            table.Round(gn, bets, results, betsEvery: Table.RoundLength);
        }

        Assert.InRange(table.Told.Count, 3 * 10, 3 * 15 + BauCuaBotChatter.MaxBurst);
    }

    [Fact]
    public void A_table_nobody_watches_here_hears_nothing_and_what_waited_is_dropped()
    {
        var watched = new Table(guests: 300, Knobs(perHour: 3_600));
        var bets = Bets(watched.Guests, id => (int)(id % Gates.Count));
        var results = Results(watched.Guests, id => id % 2 == 0 ? 1_000 : -1_000);
        watched.Round(1, bets, results);
        var leftAt = Table.PaidAt + Table.TickEvery;
        Assert.Contains(watched.Told, line => line.InRound > leftAt);

        // Its player gone as the round is paid, for half an hour, then back: nothing in between, nothing of what waited.
        var table = new Table(guests: 300, Knobs(perHour: 3_600));
        table.Round(1, bets, results, beforeTick: at => table.AnyViewer = at < leftAt);
        for (var gn = 2; gn <= 56; gn++)
        {
            table.Round(gn, bets, results);
        }

        Assert.All(table.Told, line => Assert.True(line.Gn == 1 && line.InRound < leftAt, $"'{line.Text}' at {line.InRound} of round {line.Gn}"));
        table.AnyViewer = true;
        var before = table.Told.Count;
        table.Round(57, bets, results);
        Assert.True(table.Told.Count > before, "the table watched again heard nothing");
        Assert.All(table.Told.Skip(before), line => Assert.True(line.InRound > Table.BetsFrom, $"'{line.Text}' at {line.InRound}"));
    }

    [Fact]
    public void Only_the_guests_still_at_the_table_speak()
    {
        // The first half leaves each round as it is paid, before its reactions come, and is back for the next round's bets.
        var table = new Table(guests: 200, Knobs(perHour: 3_600));
        IReadOnlyList<BauCuaBot> second = [.. table.Guests.Where(guest => guest.PlayerId > 100)];
        for (var gn = 1; gn <= 20; gn++)
        {
            table.Round(
                gn, Bets(table.Guests, id => (int)(id % Gates.Count)), Results(table.Guests, _ => 1_000), beforeTick: at => table.Present = at < Table.PaidAt ? table.Guests : second);
        }

        Assert.Contains(table.Told, line => line.InRound < Table.PaidAt && line.PlayerId <= 100);
        Assert.Contains(table.Told, line => line.InRound > Table.PaidAt && line.PlayerId > 100);
        Assert.All(table.Told, line => Assert.True(line.WasPresent, $"guest {line.PlayerId} said '{line.Text}' away from the table"));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void The_guests_say_nothing_unless_the_table_and_its_chat_are_both_on(bool tableOn, bool chatOn)
    {
        foreach (var knobs in new[] { null, Knobs(perHour: 3_600) with { ChatOn = chatOn } })
        {
            var table = new Table(guests: 300, knobs, enabled: tableOn, chat: chatOn);
            Assert.False(table.Chatter.Enabled);
            for (var gn = 1; gn <= 20; gn++)
            {
                table.Round(gn, Bets(table.Guests, id => (int)(id % Gates.Count)), Results(table.Guests, _ => 1_000));
            }

            Assert.Empty(table.Told);
        }
    }

    [Fact]
    public void A_call_comes_of_a_guests_first_chips_a_moment_later_and_only_while_its_round_is_the_one_narrated()
    {
        // 9,000 on an animal of its own and 1,000 on the next, told again at every 1401; nothing paid.
        var table = new Table(guests: 300, Knobs(perHour: 3_600, icons: 0), jackpot: false);
        static int MostOf(long id) => (int)(id % Gates.Count);
        var bets = Bets(table.Guests, MostOf);
        for (var gn = 1; gn <= 30; gn++)
        {
            table.Round(gn, bets, results: null);
        }

        var calls = table.Told.Where(line => Named(line.Text).Count > 0).ToList();
        Assert.True(calls.Count >= 60, $"only {calls.Count} calls");
        Assert.All(calls, line => Assert.Equal([(Animal)MostOf(line.PlayerId)], Named(line.Text)));
        Assert.All(calls, line => Assert.InRange(line.InRound, Table.BetsFrom + TimeSpan.FromSeconds(1), Table.BetsFrom + TimeSpan.FromSeconds(4.5)));
        Assert.All(calls.GroupBy(line => (line.Gn, line.PlayerId)), group => Assert.Single(group));

        // The chips told as the round ends: the next one narrated by then, nobody calls an animal of a round already over.
        var late = new Table(guests: 300, Knobs(perHour: 3_600, icons: 0), jackpot: false);
        late.Round(1, bets: null, results: null);
        late.Chatter.Betting(1, bets);
        late.Round(2, bets: null, results: null);
        Assert.DoesNotContain(late.Told, line => Named(line.Text).Count > 0);
    }

    [Fact]
    public void A_reaction_is_true_to_the_guests_net_comes_once_a_round_and_one_that_broke_even_has_none()
    {
        // Paid twice, as a narrator telling its 1407 again would; every reaction an emotion (500 ‰, doubled), which says its mood.
        static long NetOf(long id) => id <= 100 ? 5_000 : id <= 200 ? -5_000 : 0;
        var faces = new Table(guests: 300, Knobs(perHour: 3_600, icons: 500));
        for (var gn = 1; gn <= 30; gn++)
        {
            faces.Round(gn, bets: null, Results(faces.Guests, NetOf), paidAt: [Table.PaidAt, Table.PaidAt + TimeSpan.FromSeconds(3)]);
        }

        var shown = faces.Told.Where(line => line.IsEmotion && !BauCuaChatComposer.IdleEmotions.Contains(line.Emotion)).ToList();
        Assert.Contains(shown, line => NetOf(line.PlayerId) > 0);
        Assert.Contains(shown, line => NetOf(line.PlayerId) < 0);
        Assert.All(shown, line => Assert.True(
            BauCuaChatComposer.WinEmotions.Contains(line.Emotion) ? NetOf(line.PlayerId) > 0 : BauCuaChatComposer.LossEmotions.Contains(line.Emotion) && NetOf(line.PlayerId) < 0,
            $"guest {line.PlayerId} showed '{line.Text}' with a net of {NetOf(line.PlayerId)}"));

        // In words, the animal it names is the one that paid it (the rooster) or took its money (the crab), in the same round.
        var worded = new Table(guests: 300, Knobs(perHour: 3_600, icons: 0));
        for (var gn = 1; gn <= 30; gn++)
        {
            worded.Round(gn, bets: null, [.. worded.Guests.Select(guest => new BauCuaGuestResult(guest.PlayerId, NetOf(guest.PlayerId), NetOf(guest.PlayerId) > 0 ? 2 : 4, 1))]);
        }

        var named = worded.Told.Where(line => Named(line.Text).Count > 0).ToList();
        Assert.True(named.Count >= 20, $"only {named.Count} reactions named an animal");
        Assert.All(named, line => Assert.Equal([NetOf(line.PlayerId) > 0 ? Animal.Rooster : Animal.Crab], Named(line.Text)));
        Assert.All(named, line => Assert.NotEqual(0, NetOf(line.PlayerId)));
        // Its delay is 3 to 10 s after the payment: past the round's end, in the first seconds of the next.
        Assert.All(named, line => Assert.True(line.InRound >= Table.PaidAt + TimeSpan.FromSeconds(3) || line.InRound <= TimeSpan.FromSeconds(3.5), $"at {line.InRound}"));
    }

    [Fact]
    public void A_pop_has_three_to_five_guests_cry_out_once_its_show_has_begun()
    {
        var table = new Table(guests: 100, Knobs(perHour: 3_600));
        table.Round(1, bets: null, results: null);
        var before = table.Told.Count;
        table.Round(2, bets: null, results: null, beforeTick: at =>
        {
            if (at == TimeSpan.FromSeconds(10))
            {
                table.Chatter.Popped([.. table.Guests.Select(guest => guest.PlayerId)], (int)Animal.Crab);
            }
        });

        var cries = table.Told.Skip(before).Where(line => line.InRound >= TimeSpan.FromSeconds(16) && line.InRound <= TimeSpan.FromSeconds(24.5)).ToList();
        Assert.InRange(cries.Count, 3, 5 + 6);
        Assert.True(cries.Count(line => Bare(line.Text).Split(' ', '!').Any(word => word is "no" or "hu" or "4")) >= 2, string.Join(" | ", cries.Select(line => line.Text)));
    }

    // ---- Helpers ----

    /// <summary>The animals a line names ("cả đôi" and "cả 3" name no fish).</summary>
    private static List<Animal> Named(string line)
    {
        var words = System.Text.RegularExpressions.Regex.Replace(Bare(line), "ca (doi|3)", string.Empty).Split(' ').Select(word => new string([.. word.Where(char.IsLetter)])).ToList();
        // A vowel held at the line's end ("gaaa") is the word still.
        return [.. Markers.Where(marker => words.Any(word => word == marker.Value || (word.StartsWith(marker.Value, StringComparison.Ordinal) && word[marker.Value.Length..].All(letter => letter == marker.Value[^1])))).Select(marker => marker.Key)];
    }

    /// <summary>A line without its marks, lower case.</summary>
    private static string Bare(string line) =>
        string.Concat(line.Normalize(NormalizationForm.FormD).Where(letter => CharUnicodeInfo.GetUnicodeCategory(letter) != UnicodeCategory.NonSpacingMark))
            .Replace('đ', 'd').Replace('Đ', 'D').ToLowerInvariant();

    /// <summary>2012's row as V981 made it, its lines an hour and its icons as given.</summary>
    private static BotGameSettings Knobs(int perHour = 300, short icons = 20) =>
        new(Game, true, new CrowdPlace(14, 14), new CrowdPlace(120, 10), CrowdDay.Shared, 20, null, 57, 100, true, perHour, icons, false);

    /// <summary>Each guest's new chips: 9,000 on the gate <paramref name="most"/> names, 1,000 on the next one.</summary>
    private static List<BauCuaGuestBets> Bets(IEnumerable<BauCuaBot> guests, Func<long, int> most) =>
    [
        .. guests.Select(guest => new BauCuaGuestBets(guest.PlayerId, new Dictionary<int, long>
        {
            [most(guest.PlayerId)] = 9_000,
            [(most(guest.PlayerId) + 1) % Gates.Count] = 1_000,
        })),
    ];

    private static List<BauCuaGuestResult> Results(IEnumerable<BauCuaBot> guests, Func<long, long> net) =>
        [.. guests.Select(guest => new BauCuaGuestResult(guest.PlayerId, net(guest.PlayerId)))];

    /// <summary>A line the table was told: its round, when in it and on the clock, its writer, its text, whether its writer was at the table.</summary>
    private sealed record Said(long Gn, TimeSpan InRound, DateTimeOffset At, long PlayerId, string Text, bool WasPresent)
    {
        public bool IsEmotion => Text.StartsWith(BauCuaChatComposer.EmotionPrefix, StringComparison.Ordinal) && Text.Length > 1 && char.IsDigit(Text[1]);

        public int Emotion => IsEmotion ? int.Parse(Text[1..], CultureInfo.InvariantCulture) : 0;
    }

    /// <summary>One host's 2012 table: its guests, who is at it, whether a player watches, the chatter.</summary>
    private sealed class Table
    {
        public static readonly TimeSpan TickEvery = TimeSpan.FromMilliseconds(250);
        public static readonly TimeSpan RoundLength = TimeSpan.FromSeconds(32);
        public static readonly TimeSpan BetsFrom = TimeSpan.FromSeconds(4);
        public static readonly TimeSpan BetsUntil = TimeSpan.FromSeconds(22);
        public static readonly TimeSpan BetsEvery = TimeSpan.FromMilliseconds(500);
        public static readonly TimeSpan PaidAt = TimeSpan.FromSeconds(25);

        private static readonly ImmutableArray<TimeSpan> PaidOnce = [PaidAt];
        private readonly bool _jackpot;

        public Table(int guests, BotGameSettings? knobs = null, bool enabled = true, bool chat = true, bool jackpot = true)
        {
            Options = BauCuaBotOptions.FromConfiguration(
                new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                {
                    [BauCuaFourReelsOptions.BotsSection + ":Enabled"] = enabled ? "true" : "false",
                    [BauCuaFourReelsOptions.BotsSection + ":ChatEnabled"] = chat ? "true" : "false",
                }).Build(),
                BauCuaFourReelsOptions.BotsSection);
            _jackpot = jackpot;
            Clock = new FakeTimeProvider(Evening);
            Guests = [.. Enumerable.Range(1, guests).Select(id => new BauCuaBot(id, $"guest{id}"))];
            Present = Guests;
            Chatter = new BauCuaBotChatter(
                Options, BauCuaFourReelsOptions.ChatVoice, RoundLength, Clock, NullLogger.Instance, new Random(7), knobs is null ? null : new TestKnobs(knobs), Game);
        }

        public BauCuaBotOptions Options { get; }

        public FakeTimeProvider Clock { get; }

        public IReadOnlyList<BauCuaBot> Guests { get; }

        public BauCuaBotChatter Chatter { get; }

        /// <summary>The guests at the table now: all of them unless set.</summary>
        public IReadOnlyList<BauCuaBot> Present { get; set; }

        /// <summary>Whether a player watches the table here.</summary>
        public bool AnyViewer { get; set; } = true;

        /// <summary>Every line the table was told, oldest first.</summary>
        public List<Said> Told { get; } = [];

        /// <summary>
        /// One round as the narrator tells it, a tick every 250 ms: a 1401 every <paramref name="betsEvery"/> from 4 s to 22 s, telling
        /// <paramref name="bets"/>; the 1407 at each of <paramref name="paidAt"/> (25 s unless set), telling <paramref name="results"/>.
        /// </summary>
        public void Round(
            long gn,
            IReadOnlyList<BauCuaGuestBets>? bets,
            IReadOnlyList<BauCuaGuestResult>? results,
            TimeSpan? betsEvery = null,
            ImmutableArray<TimeSpan>? paidAt = null,
            Action<TimeSpan>? beforeTick = null)
        {
            var lastBets = TimeSpan.MinValue;
            for (var at = TimeSpan.Zero; at < RoundLength; at += TickEvery)
            {
                beforeTick?.Invoke(at);
                if (bets is not null && at >= BetsFrom && at <= BetsUntil && (lastBets == TimeSpan.MinValue || at - lastBets >= (betsEvery ?? BetsEvery)))
                {
                    Chatter.Betting(gn, bets);
                    lastBets = at;
                }

                if (results is not null && (paidAt ?? PaidOnce).Contains(at))
                {
                    Chatter.Paid(gn, results);
                }

                foreach (var line in Chatter.Tick(gn, Present, AnyViewer, default, _jackpot))
                {
                    Told.Add(new Said(gn, at, Clock.GetUtcNow(), line.PlayerId, line.Text, Present.Any(guest => guest.PlayerId == line.PlayerId)));
                }

                Clock.Advance(TickEvery);
            }
        }
    }
}
