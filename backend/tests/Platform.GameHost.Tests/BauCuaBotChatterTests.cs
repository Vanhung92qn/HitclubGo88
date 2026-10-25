using System.Globalization;
using System.Text;
using Games.BauCua;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Games.BauCua;
using Platform.GameHost.Games.BauCua.Classic;
using Platform.GameHost.Games.BauCua.LocThu;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.BauCua;

namespace Platform.GameHost.Tests;

/// <summary>
/// The guests' chat at a Bầu Cua virtual table (<see cref="BauCuaBotChatter"/>) and what they say
/// (<see cref="BauCuaChatComposer"/>), in each version's voice (<see cref="BauCuaChatVoice"/>), driven as a narrator drives it — a
/// tick every 250 ms, a telling of the bets every 400 ms or so of the betting (Lộc Thú's 901, the classic 1103), the payment once
/// the round is paid (908, 1104), a round every 32 s (docs/THIET-KE-BAU-CUA.md §11) — on a fake clock, with a seeded
/// random source. What the table was told is what the ticks returned. A guest's chance of a call or a reaction is a few per
/// mille, so a table here holds thousands of guests wherever a test needs lines to look at.
/// </summary>
public sealed class BauCuaBotChatterTests
{
    /// <summary>The client's "Nuôi cá hay gà anh em?": a call that asks between the fish and the rooster.</summary>
    private const string FishOrRooster = "Nuôi cá hay gà anh em? 🤔";

    /// <summary>22:00 in Vietnam.</summary>
    private static readonly DateTimeOffset Evening = new(2026, 10, 15, 15, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// The emotions of the clients' chat popups, each sent as its node's name (BauCuaUserChatTextItem.ts:63-69,
    /// BetGameUserChatTextItem.ts:57-59): the children of each prefab_baucua's emotion_node — the same sixteen in both.
    /// </summary>
    private static readonly string[] PrefabEmotions =
    [
        "emo_1", "emo_2", "emo_3", "emo_4", "emo_5", "emo_6", "emo_7", "emo_8", "emo_9", "emo_10", "emo_11", "emo_12", "emo_13",
        "emo_14", "emo_15", "emo_16",
    ];

    /// <summary>The clients' quick lines, in order: each prefab_baucua's chat popup <c>text</c> — the same twelve in both.</summary>
    private static readonly string[] PrefabQuickLines =
    [
        "Dễ ăn vl 😀", "Lên nóc nhà là bắt con gà 😆", "Trúng không trượt phát nào 😎", "Nuôi cá hay gà anh em? 🤔",
        "Thịt nai ăn ngon phết 🤑", "Nhắm mắt đưa tay ăn ngay cái hũ 🤑", "Tổ tôm sao bằng nổ Tôm! 😆",
        "Hủ tiếu Nai không bao giờ sai 🤑", "Anh em cứ theo tôi 😉", "Còn thở là còn gỡ 😤", "Câu cá anh em ơi 😆",
        "Đặt 1 phát nổ hũ luôn 🤑",
    ];

    /// <summary>What names each animal in a line, lower case.</summary>
    private static readonly IReadOnlyDictionary<Animal, string> Markers = new Dictionary<Animal, string>
    {
        [Animal.Deer] = "nai",
        [Animal.Gourd] = "bầu",
        [Animal.Rooster] = "gà",
        [Animal.Fish] = "cá",
        [Animal.Crab] = "cua",
        [Animal.Shrimp] = "tôm",
    };

    [Fact]
    public void Every_line_is_one_the_client_takes_and_shows_as_a_players()
    {
        var random = new Random(1);
        var seen = 0;
        foreach (var line in EveryKindOfLine(random, 1_000).Concat(EveryPiece()))
        {
            seen++;
            // The family's lines serve both versions: no longer than the smaller chat box, the classic's.
            Assert.True(line.Length is > 0 and <= BauCuaClassicChatCommand.MaxLength, $"'{line}' is {line.Length} characters");
            // Taken as a player's line is (BauCuaLocThuChatCommand): trimmed, then one line that shows — and nothing changed.
            Assert.Equal(line, line.Trim());
            Assert.Equal(line, TaiXiuChatCommand.Line(line));
            Assert.True(line.IsNormalized(NormalizationForm.FormC), $"'{line}' is not written composed (NFC), as the client types it");
            // No word the client refuses to send or shows as "Không được chat quá dài!" (BauCuaUserChatPopup.ts:80-88,
            // BubbleChat.ts:94-99): a word is what lies between spaces, counted in UTF-16 units as JavaScript counts.
            Assert.All(line.Split(' '), word => Assert.True(word.Length <= BauCuaChatComposer.MaxWordLength, $"'{word}' in '{line}'"));
            // No jackpot: Bầu Cua has none (owner Q3).
            Assert.DoesNotContain("hũ", line.ToLowerInvariant(), StringComparison.Ordinal);
            // An emotion is one the client has; words hold no underscore: one with "e_" would show as an emotion (BauCuaController.ts:1069).
            if (line.StartsWith(BauCuaChatComposer.EmotionPrefix, StringComparison.Ordinal))
            {
                Assert.Contains(line, PrefabEmotions);
            }
            else
            {
                Assert.DoesNotContain("_", line, StringComparison.Ordinal);
            }
        }

        Assert.True(seen > 10_000, $"only {seen} lines were looked at");
    }

    [Fact]
    public void Every_emotion_is_one_of_the_clients_and_no_two_moods_share_one()
    {
        IReadOnlyList<int>[] moods =
            [BauCuaChatComposer.WinEmotions, BauCuaChatComposer.LossEmotions, BauCuaChatComposer.ThinkingEmotions, BauCuaChatComposer.IdleEmotions];
        var all = moods.SelectMany(mood => mood).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.All(all, emotion => Assert.Contains(Emotion(emotion), PrefabEmotions));

        var random = new Random(4);
        foreach (var mood in moods)
        {
            var drawn = Enumerable.Range(0, 500).Select(_ => BauCuaChatComposer.Emotion(mood, random)).ToHashSet();
            Assert.Equal(mood.Select(Emotion).Order(), drawn.Order());
        }
    }

    [Fact]
    public void The_clients_quick_lines_are_said_word_for_word_and_none_of_the_jackpot()
    {
        string[] said =
        [
            .. BauCuaChatComposer.DeerSuggested, .. BauCuaChatComposer.RoosterSuggested, .. BauCuaChatComposer.FishSuggested,
            .. BauCuaChatComposer.ShrimpSuggested, .. BauCuaChatComposer.AnyAnimalSuggested, .. BauCuaChatComposer.WonSuggested,
            .. BauCuaChatComposer.LostSuggested,
        ];
        Assert.All(said, line => Assert.Contains(line, PrefabQuickLines));
        Assert.DoesNotContain(said, line => line.Contains("hũ", StringComparison.Ordinal));
        // Nine of the twelve: the jackpot's two and "Trúng không trượt phát nào", which a net cannot vouch for, are left out.
        Assert.Equal(9, said.Distinct().Count());
    }

    [Fact]
    public void A_call_names_its_own_animal_and_never_an_amount()
    {
        var random = new Random(2);
        foreach (var animal in Gates.All)
        {
            var calls = Enumerable.Range(0, 400).Select(i => BauCuaChatComposer.Call((int)animal, slang: i % 2 == 0, random)).ToList();
            foreach (var line in calls.Where(line => !BauCuaChatComposer.AnyAnimalSuggested.Contains(line)))
            {
                var lower = line.ToLowerInvariant();
                Assert.Contains(Markers[animal], lower, StringComparison.Ordinal);
                // No other animal — but in the client's "Nuôi cá hay gà anh em?", said by a guest on the fish or the rooster.
                var others = Markers.Where(other => other.Key != animal && lower.Contains(other.Value, StringComparison.Ordinal)).Select(other => other.Key).ToList();
                Assert.True(others.Count == 0 || (line == FishOrRooster && others.All(other => other is Animal.Fish or Animal.Rooster)), $"{animal}: '{line}'");
                Assert.DoesNotMatch("[0-9]", line);
            }

            // Some in the client's own words, most in the guests'.
            Assert.Contains(calls, line => PrefabQuickLines.Contains(line));
            Assert.True(calls.Count(line => !PrefabQuickLines.Contains(line)) > 300, $"{animal}: too few calls in the guests' own words");
        }
    }

    [Fact]
    public void The_won_lost_and_idle_words_name_no_animal_and_never_read_as_one_another()
    {
        string[] won = [.. BauCuaChatComposer.WonWords, .. BauCuaChatComposer.WonSlang, .. BauCuaChatComposer.WonSuggested];
        string[] lost = [.. BauCuaChatComposer.LostWords, .. BauCuaChatComposer.LostSlang, .. BauCuaChatComposer.LostSuggested];
        string[] idle = [.. BauCuaChatComposer.IdleWords, .. BauCuaChatComposer.IdleSlang];

        // No animal anywhere in them: a guest never seems to call an animal it did not take.
        string[][] pieces =
            [won, lost, idle, BauCuaChatComposer.WonTails, BauCuaChatComposer.LostTails, BauCuaChatComposer.IdleTails, BauCuaChatComposer.IdlePrefixes];
        foreach (var piece in pieces.SelectMany(pool => pool))
        {
            foreach (var marker in Markers.Values)
            {
                Assert.DoesNotContain(marker, piece.ToLowerInvariant(), StringComparison.Ordinal);
            }
        }

        // A won line holds no lost word, a lost line no won word, an idle line neither — tails included: what a line holds
        // tells which it is (the chatter's tests read them so).
        Assert.Empty(Holding(won.Concat(BauCuaChatComposer.WonTails), lost));
        Assert.Empty(Holding(lost.Concat(BauCuaChatComposer.LostTails), won));
        Assert.Empty(Holding(idle.Concat(BauCuaChatComposer.IdleTails).Concat(BauCuaChatComposer.IdlePrefixes), won.Concat(lost)));
        for (var i = 0; i < 2_000; i++)
        {
            var random = new Random(i);
            Assert.Equal(Mood.Won, MoodOf(BauCuaChatComposer.Won(slang: i % 2 == 0, random)));
            Assert.Equal(Mood.Lost, MoodOf(BauCuaChatComposer.Lost(slang: i % 2 == 0, random)));
            Assert.Equal(Mood.Idle, MoodOf(BauCuaChatComposer.Idle(BauCuaChatComposer.IdleWords, slang: i % 2 == 0, random)));
        }
    }

    [Fact]
    public void Each_versions_voice_takes_its_own_chat_box_and_the_classic_one_never_names_loc_thu()
    {
        // Lộc Thú's: its box (200) and every idle word of the family, the very list — nothing of its talk changed.
        Assert.Equal(BauCuaLocThuChatCommand.MaxLength, BauCuaLocThuOptions.ChatVoice.MaxLength);
        Assert.Same(BauCuaChatComposer.IdleWords, BauCuaLocThuOptions.ChatVoice.IdleWords);

        // The classic's: its box (150) and the family's idle words, in order, but the two that name Lộc Thú.
        Assert.Equal(BauCuaClassicChatCommand.MaxLength, BauCuaClassicOptions.ChatVoice.MaxLength);
        Assert.Equal(
            BauCuaChatComposer.IdleWords.Where(word => !word.Contains("Lộc Thú", StringComparison.Ordinal)),
            BauCuaClassicOptions.ChatVoice.IdleWords);
        Assert.Equal(BauCuaChatComposer.IdleWords.Length - 2, BauCuaClassicOptions.ChatVoice.IdleWords.Count);

        // Its guests, idle for a day at a table watched: they talk, and never of Lộc Thú.
        var table = new Table(guests: 100, perHour: 3_600, voice: BauCuaClassicOptions.ChatVoice);
        var rounds = (int)(TimeSpan.FromHours(24) / Table.RoundLength);
        for (var gn = 1; gn <= rounds; gn++)
        {
            table.Round(gn, bets: null, results: null);
        }

        Assert.True(table.Told.Count > 100, $"only {table.Told.Count} idle lines in a day");
        Assert.DoesNotContain(table.Told, line => line.Text.Contains("lộc thú", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void A_line_longer_than_the_versions_chat_box_is_never_told()
    {
        // A box of four characters: an emotion ("emo_N") and every word line are longer — the guests say nothing.
        var boxed = new Table(guests: 3_000, perHour: 3_600, voice: new BauCuaChatVoice(4, BauCuaChatComposer.IdleWords));
        var bets = Bets(boxed.Guests, id => (Animal)(id % Gates.Count));
        var results = Results(boxed.Guests, id => id % 2 == 0 ? 1_000 : -1_000);
        for (var gn = 1; gn <= 120; gn++)
        {
            boxed.Round(gn, bets, results);
        }

        Assert.All(boxed.Told, line => Assert.True(line.Text.Length <= 4, $"'{line.Text}' was told"));

        // The same table in Lộc Thú's voice talks.
        var talking = new Table(guests: 3_000, perHour: 3_600);
        for (var gn = 1; gn <= 120; gn++)
        {
            talking.Round(gn, bets, results);
        }

        Assert.NotEmpty(talking.Told);
    }

    [Fact]
    public void However_many_guests_want_to_speak_the_table_hears_no_more_than_its_lines_an_hour()
    {
        // Three thousand guests betting and winning every round ask for hundreds of lines an hour; the table's default is 15.
        var table = new Table(guests: 3_000);
        Assert.Equal(BauCuaBotOptions.DefaultChatPerHour, table.Options.ChatPerHour);
        var bets = Bets(table.Guests, id => (Animal)(id % Gates.Count));
        var results = Results(table.Guests, _ => 1_000);
        var rounds = (int)(TimeSpan.FromHours(3) / Table.RoundLength);
        for (var gn = 1; gn <= rounds; gn++)
        {
            // A guest's first chips are what may bring a call: one 901 a round will do.
            table.Round(gn, bets, results, betsEvery: Table.RoundLength);
        }

        var perHour = table.Options.ChatPerHour;
        var told = table.Told;
        // Whichever hour is looked at: no more than its lines and the burst.
        foreach (var line in told)
        {
            var inTheHour = told.Count(other => other.At >= line.At && other.At < line.At.AddHours(1));
            Assert.True(inTheHour <= perHour + BauCuaBotChatter.MaxBurst, $"{inTheHour} lines in the hour from {line.At:HH:mm:ss}");
        }

        // And all of the budget was said: far more was asked for.
        var hours = rounds * Table.RoundLength / TimeSpan.FromHours(1);
        Assert.InRange(told.Count, (int)(hours * perHour), (int)(hours * perHour) + BauCuaBotChatter.MaxBurst);
    }

    [Fact]
    public void A_full_table_left_without_a_ceiling_still_says_only_about_fifteen_lines_an_hour()
    {
        // A hundred guests, forty-four of them betting each round and winning or losing (docs/THIET-KE-BAU-CUA.md §4.11), for
        // an hour, the ceiling lifted to a line a second: the chances alone keep the table sparse (owner, 2026-10-15).
        var table = new Table(guests: 100, perHour: 3_600);
        var bettors = table.Guests.Take(44).ToList();
        var bets = Bets(bettors, id => (Animal)(id % Gates.Count));
        var results = Results(bettors, id => id % 2 == 0 ? 1_000 : -1_000);
        var rounds = (int)(TimeSpan.FromHours(1) / Table.RoundLength);
        for (var gn = 1; gn <= rounds; gn++)
        {
            table.Round(gn, bets, results);
        }

        Assert.InRange(table.Told.Count, 4, 30);
    }

    [Fact]
    public void A_table_nobody_watches_here_hears_nothing_and_what_waited_is_dropped()
    {
        // Twenty thousand guests paid in round 1 (25 s) bring reactions a moment later — bound to no round: watched all along,
        // the table hears some after 25.25 s.
        var leftAt = Table.PaidAt + Table.TickEvery;
        var watched = new Table(guests: 20_000, perHour: 3_600);
        var bets = Bets(watched.Guests, id => (Animal)(id % Gates.Count));
        var results = Results(watched.Guests, id => id % 2 == 0 ? 1_000 : -1_000);
        watched.Round(1, bets, results);
        Assert.Contains(watched.Told, line => line.InRound > leftAt);

        // The same table, its player gone at 25.25 s and for half an hour — longer than any idle wait — then back: it heard
        // nothing in between, and nothing of what waited when the player went.
        var table = new Table(guests: 20_000, perHour: 3_600);
        table.Round(1, bets, results, beforeTick: at => table.AnyViewer = at < leftAt);
        var rounds = (int)(TimeSpan.FromMinutes(30) / Table.RoundLength);
        for (var gn = 2; gn <= rounds; gn++)
        {
            table.Round(gn, bets, results);
        }

        Assert.All(table.Told, line => Assert.True(line.Gn == 1 && line.InRound < leftAt, $"'{line.Text}' at {line.InRound} of round {line.Gn}"));

        // Watched again: nothing before the round's own first chips and the moment after them.
        table.AnyViewer = true;
        var before = table.Told.Count;
        table.Round(rounds + 1, bets, results);
        Assert.True(table.Told.Count > before, "the table watched again heard nothing");
        Assert.All(table.Told.Skip(before), line => Assert.True(line.InRound >= Table.BetsFrom + TimeSpan.FromMilliseconds(500), $"'{line.Text}' at {line.InRound}"));
        Assert.All(table.Told, line => Assert.True(line.Watched));
    }

    [Fact]
    public void Only_the_guests_still_at_the_table_speak()
    {
        // Two groups of three thousand guests bet and win, five rounds running. Nobody leaving, the table hears the first
        // group's reactions after the payment (25 s).
        const int Rounds = 5;
        var stayed = new Table(guests: 6_000, perHour: 3_600);
        var bets = Bets(stayed.Guests, id => (Animal)(id % Gates.Count));
        var results = Results(stayed.Guests, _ => 1_000);
        for (var gn = 1; gn <= Rounds; gn++)
        {
            stayed.Round(gn, bets, results);
        }

        Assert.Contains(stayed.Told, line => line.InRound > Table.PaidAt && line.PlayerId <= 3_000);

        // The first group leaving each round as it is paid, before its reactions come (and back for the next round's bets):
        // the table hears none of them after the payment — the same guests drew the same lines — and the second group's.
        var table = new Table(guests: 6_000, perHour: 3_600);
        IReadOnlyList<BauCuaBot> second = [.. table.Guests.Where(guest => guest.PlayerId > 3_000)];
        for (var gn = 1; gn <= Rounds; gn++)
        {
            table.Round(gn, bets, results, beforeTick: at => table.Present = at < Table.PaidAt ? table.Guests : second);
        }

        Assert.DoesNotContain(table.Told, line => line.InRound > Table.PaidAt && line.PlayerId <= 3_000);
        Assert.Contains(table.Told, line => line.InRound > Table.PaidAt && line.PlayerId > 3_000);

        // Half an hour of idle words after it, the second group alone at the table: by its guests too.
        var rounds = Rounds + (int)(TimeSpan.FromMinutes(30) / Table.RoundLength);
        for (var gn = Rounds + 1; gn <= rounds; gn++)
        {
            table.Round(gn, bets: null, results: null);
        }

        Assert.Contains(table.Told, line => line.Gn > Rounds);
        Assert.All(table.Told.Where(line => line.Gn > Rounds), line => Assert.True(line.PlayerId > 3_000 && IsIdle(line), $"guest {line.PlayerId}: '{line.Text}'"));
        Assert.All(table.Told, line => Assert.True(line.WasPresent, $"guest {line.PlayerId} said '{line.Text}' away from the table"));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void The_guests_say_nothing_unless_the_table_and_its_chat_are_both_on(bool tableOn, bool chatOn)
    {
        var table = new Table(guests: 5_000, enabled: tableOn, chat: chatOn, perHour: 3_600);
        Assert.False(table.Options.ChatEnabled);
        var bets = Bets(table.Guests, id => (Animal)(id % Gates.Count));
        var results = Results(table.Guests, id => id % 2 == 0 ? 1_000 : -1_000);

        // Twenty minutes: longer than any idle wait.
        var rounds = (int)(TimeSpan.FromMinutes(20) / Table.RoundLength);
        for (var gn = 1; gn <= rounds; gn++)
        {
            table.Round(gn, bets, results, betsEvery: Table.RoundLength);
        }

        Assert.Empty(table.Told);
    }

    [Fact]
    public void A_call_comes_only_of_a_guests_first_chips_and_names_the_animal_it_put_the_most_on()
    {
        // Five thousand guests, each with 9,000 on an animal of its own and 1,000 on the next, told again at every 901 of
        // twelve rounds — six minutes: no idle line yet, and nothing paid.
        var table = new Table(guests: 5_000, perHour: 3_600);
        static Animal MostOf(long id) => (Animal)(id % Gates.Count);
        var bets = Bets(table.Guests, MostOf);
        for (var gn = 1; gn <= 12; gn++)
        {
            table.Round(gn, bets, results: null);
        }

        var calls = table.Told;
        Assert.True(calls.Count >= 12, $"only {calls.Count} calls");
        Assert.All(calls, line => Assert.True(IsCall(line), line.Text));
        Assert.Contains(calls, line => !line.IsEmotion);

        // A moment after the first chips (4 s), never after a later 901 — one chance a round, so one call a round at most.
        Assert.All(calls, line => Assert.InRange(line.InRound, Table.BetsFrom + TimeSpan.FromMilliseconds(500), Table.BetsFrom + TimeSpan.FromSeconds(2)));
        Assert.All(calls.GroupBy(line => (line.Gn, line.PlayerId)), group => Assert.Single(group));
        foreach (var call in calls.Where(line => !line.IsEmotion && !BauCuaChatComposer.AnyAnimalSuggested.Contains(line.Text)))
        {
            Assert.Contains(Markers[MostOf(call.PlayerId)], call.Text.ToLowerInvariant(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_call_is_said_only_while_its_round_is_the_one_narrated()
    {
        // Twenty thousand guests' first chips told as round 1 ends (a narrator's last 901): their calls come 0.5 s to 2 s later.
        // Round 1 narrated on, the table hears them.
        var lingering = new Table(guests: 20_000, perHour: 3_600);
        var bets = Bets(lingering.Guests, id => (Animal)(id % Gates.Count));
        lingering.Round(1, bets: null, results: null);
        lingering.Chatter.Betting(1, bets);
        lingering.Round(1, bets: null, results: null);
        Assert.Contains(lingering.Told, IsCall);

        // Round 2 narrated by then: nobody calls an animal of a round already over.
        var table = new Table(guests: 20_000, perHour: 3_600);
        table.Round(1, bets: null, results: null);
        table.Chatter.Betting(1, bets);
        table.Round(2, bets: null, results: null);
        Assert.Empty(table.Told);
    }

    [Fact]
    public void A_reaction_is_true_to_the_guests_net_and_one_that_broke_even_says_none()
    {
        // Six thousand guests, each round paid twice — as a narrator telling its 908 again would: the first two thousand won,
        // the next two thousand lost, the last two thousand broke even. Twelve rounds: no bet, no idle line yet.
        var table = new Table(guests: 6_000, perHour: 3_600);
        static long NetOf(long id) => id <= 2_000 ? 5_000 : id <= 4_000 ? -5_000 : 0;
        var results = Results(table.Guests, NetOf);
        TimeSpan[] paid = [Table.PaidAt, Table.PaidAt + TimeSpan.FromSeconds(3)];
        for (var gn = 1; gn <= 12; gn++)
        {
            table.Round(gn, bets: null, results, paidAt: paid);
        }

        var reactions = table.Told;
        Assert.True(reactions.Count >= 12, $"only {reactions.Count} reactions");
        foreach (var reaction in reactions)
        {
            Assert.True(IsReaction(reaction), reaction.Text);
            var won = reaction.IsEmotion ? BauCuaChatComposer.WinEmotions.Contains(reaction.Emotion) : MoodOf(reaction.Text) == Mood.Won;
            Assert.True(won ? NetOf(reaction.PlayerId) > 0 : NetOf(reaction.PlayerId) < 0, $"guest {reaction.PlayerId} said '{reaction.Text}' with a net of {NetOf(reaction.PlayerId)}");
        }

        Assert.Contains(reactions, line => NetOf(line.PlayerId) > 0);
        Assert.Contains(reactions, line => NetOf(line.PlayerId) < 0);
        Assert.Contains(reactions, line => !line.IsEmotion);

        // A moment after the first 908 only: one chance a round.
        Assert.All(reactions, line => Assert.InRange(line.InRound, Table.PaidAt + TimeSpan.FromSeconds(1), Table.PaidAt + TimeSpan.FromSeconds(4)));
    }

    private static string Emotion(int number) => BauCuaChatComposer.EmotionPrefix + number.ToString(CultureInfo.InvariantCulture);

    /// <summary>A call: a thinking face, or words that name an animal — or the client's "Anh em cứ theo tôi".</summary>
    private static bool IsCall(Said line) =>
        line.IsEmotion
            ? BauCuaChatComposer.ThinkingEmotions.Contains(line.Emotion)
            : BauCuaChatComposer.AnyAnimalSuggested.Contains(line.Text)
                || Markers.Values.Any(marker => line.Text.ToLowerInvariant().Contains(marker, StringComparison.Ordinal));

    private static bool IsReaction(Said line) =>
        line.IsEmotion
            ? BauCuaChatComposer.WinEmotions.Contains(line.Emotion) || BauCuaChatComposer.LossEmotions.Contains(line.Emotion)
            : !IsCall(line) && MoodOf(line.Text) is Mood.Won or Mood.Lost;

    private static bool IsIdle(Said line) =>
        line.IsEmotion ? BauCuaChatComposer.IdleEmotions.Contains(line.Emotion) : !IsCall(line) && MoodOf(line.Text) == Mood.Idle;

    /// <summary>A line of the won, lost or idle words: which, by the words it holds (a won word first, then a lost one).</summary>
    private static Mood MoodOf(string line)
    {
        var lower = line.ToLowerInvariant();
        bool Holds(IEnumerable<string> words) => words.Any(word => lower.Contains(word.ToLowerInvariant(), StringComparison.Ordinal));
        return Holds([.. BauCuaChatComposer.WonWords, .. BauCuaChatComposer.WonSlang, .. BauCuaChatComposer.WonSuggested]) ? Mood.Won
            : Holds([.. BauCuaChatComposer.LostWords, .. BauCuaChatComposer.LostSlang, .. BauCuaChatComposer.LostSuggested]) ? Mood.Lost
            : Holds([.. BauCuaChatComposer.IdleWords, .. BauCuaChatComposer.IdleSlang]) ? Mood.Idle
            : Mood.None;
    }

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
            foreach (var animal in Gates.All)
            {
                yield return BauCuaChatComposer.Call((int)animal, slang, random);
            }

            yield return BauCuaChatComposer.Won(slang, random);
            yield return BauCuaChatComposer.Lost(slang, random);
            yield return BauCuaChatComposer.Idle(BauCuaChatComposer.IdleWords, slang, random);
            yield return BauCuaChatComposer.Emotion(BauCuaChatComposer.WinEmotions, random);
            yield return BauCuaChatComposer.Emotion(BauCuaChatComposer.LossEmotions, random);
            yield return BauCuaChatComposer.Emotion(BauCuaChatComposer.ThinkingEmotions, random);
            yield return BauCuaChatComposer.Emotion(BauCuaChatComposer.IdleEmotions, random);
        }
    }

    /// <summary>Every piece said alone: the client's quick lines, and every word and slang without a tail.</summary>
    private static string[] EveryPiece() =>
    [
        .. BauCuaChatComposer.DeerSuggested, .. BauCuaChatComposer.RoosterSuggested, .. BauCuaChatComposer.FishSuggested,
        .. BauCuaChatComposer.ShrimpSuggested, .. BauCuaChatComposer.AnyAnimalSuggested, .. BauCuaChatComposer.WonSuggested,
        .. BauCuaChatComposer.LostSuggested, .. BauCuaChatComposer.WonWords, .. BauCuaChatComposer.WonSlang,
        .. BauCuaChatComposer.LostWords, .. BauCuaChatComposer.LostSlang, .. BauCuaChatComposer.IdleWords, .. BauCuaChatComposer.IdleSlang,
    ];

    /// <summary>Each guest's new chips: 9,000 on the animal <paramref name="most"/> names, 1,000 on the next one.</summary>
    private static List<BauCuaGuestBets> Bets(IEnumerable<BauCuaBot> guests, Func<long, Animal> most) =>
    [
        .. guests.Select(guest => new BauCuaGuestBets(guest.PlayerId, new Dictionary<int, long>
        {
            [(int)most(guest.PlayerId)] = 9_000,
            [((int)most(guest.PlayerId) + 1) % Gates.Count] = 1_000,
        })),
    ];

    private static List<BauCuaGuestResult> Results(IEnumerable<BauCuaBot> guests, Func<long, long> net) =>
        [.. guests.Select(guest => new BauCuaGuestResult(guest.PlayerId, net(guest.PlayerId)))];

    private static IConfiguration Configuration(params (string Key, string? Value)[] settings) =>
        new ConfigurationBuilder().AddInMemoryCollection(settings.Select(setting => new KeyValuePair<string, string?>(setting.Key, setting.Value))).Build();

    private enum Mood
    {
        None,
        Won,
        Lost,
        Idle,
    }

    /// <summary>
    /// A line the table was told: its round, when in it and on the clock, its writer, its text — and whether a player watched,
    /// and its writer was at the table, at that tick.
    /// </summary>
    private sealed record Said(long Gn, TimeSpan InRound, DateTimeOffset At, long PlayerId, string Text, bool Watched, bool WasPresent)
    {
        public bool IsEmotion => Text.StartsWith(BauCuaChatComposer.EmotionPrefix, StringComparison.Ordinal);

        /// <summary>The emotion's number; 0 for words.</summary>
        public int Emotion => IsEmotion ? int.Parse(Text[BauCuaChatComposer.EmotionPrefix.Length..], CultureInfo.InvariantCulture) : 0;
    }

    /// <summary>One host's Bầu Cua table: its guests (guest N is "guestN"), who sits at it, whether a player watches, the chatter.</summary>
    private sealed class Table
    {
        public static readonly TimeSpan TickEvery = TimeSpan.FromMilliseconds(250);
        public static readonly TimeSpan RoundLength = TimeSpan.FromSeconds(32);
        public static readonly TimeSpan BetsFrom = TimeSpan.FromSeconds(4);
        public static readonly TimeSpan BetsUntil = TimeSpan.FromSeconds(22);
        public static readonly TimeSpan BetsEvery = TimeSpan.FromMilliseconds(400);
        public static readonly TimeSpan PaidAt = TimeSpan.FromSeconds(25);

        private static readonly TimeSpan[] PaidOnce = [PaidAt];

        /// <param name="voice">The version's voice: Lộc Thú's unless set.</param>
        public Table(int guests, bool enabled = true, bool chat = true, int? perHour = null, BauCuaChatVoice? voice = null)
        {
            Options = BauCuaBotOptions.FromConfiguration(Configuration(
                (BauCuaBotOptions.EnabledKey, enabled ? "true" : "false"),
                (BauCuaBotOptions.ChatEnabledKey, chat ? "true" : "false"),
                (BauCuaBotOptions.ChatPerHourKey, perHour?.ToString(CultureInfo.InvariantCulture))));
            Clock = new FakeTimeProvider(Evening);
            Guests = [.. Enumerable.Range(1, guests).Select(id => new BauCuaBot(id, $"guest{id}"))];
            Present = Guests;
            Chatter = new BauCuaBotChatter(Options, voice ?? BauCuaLocThuOptions.ChatVoice, Clock, NullLogger.Instance, new Random(7));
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
        /// One round as the narrator tells it, a tick every 250 ms: a 901 every <paramref name="betsEvery"/> (400 ms unless set)
        /// from 4 s to 22 s, telling <paramref name="bets"/>; the 908 at each of <paramref name="paidAt"/> (25 s unless set),
        /// telling <paramref name="results"/>. <paramref name="beforeTick"/> sees each tick first, with its time in the round.
        /// </summary>
        public void Round(
            long gn,
            IReadOnlyList<BauCuaGuestBets>? bets,
            IReadOnlyList<BauCuaGuestResult>? results,
            TimeSpan? betsEvery = null,
            TimeSpan[]? paidAt = null,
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

                foreach (var line in Chatter.Tick(gn, Present, AnyViewer))
                {
                    Told.Add(new Said(gn, at, Clock.GetUtcNow(), line.PlayerId, line.Text, AnyViewer, Present.Any(guest => guest.PlayerId == line.PlayerId)));
                }

                Clock.Advance(TickEvery);
            }
        }
    }
}
