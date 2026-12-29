using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Platform.GameHost.CardBots;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests.CardBots;

/// <summary>
/// When the bots of a card table talk (<see cref="CardBotTalk"/>; docs/THIET-KE-BOT-GAME-BAI.md §13): a table driven as its seats drive it — every
/// bot asked for its line as it goes round its loop, every line heard by all —, on a clock the test counts, with a seeded random source.
/// </summary>
public sealed partial class CardBotTalkTests
{
    private const short Game = 2001;
    private const long Stake = 1_000;
    private const long Person = 1;

    /// <summary>19:00 in Vietnam.</summary>
    private static readonly DateTimeOffset Start = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);

    /// <summary>A round of the bots alone — one staged for whoever comes — is told to nobody; dealt in, a person hears them, from the first round on.</summary>
    [Fact]
    public void Bots_alone_say_nothing_and_talk_once_a_person_is_dealt_in()
    {
        var table = new Scene(Talk(perHour: 240), bots: 3);
        table.Play(rounds: 60, people: 0);
        Assert.Empty(table.Said);

        table.Play(rounds: 6, people: 1);
        Assert.NotEmpty(table.Said);
        var heard = table.Said.Count;

        // The person has gone, and the bots play on among themselves.
        table.Play(rounds: 60, people: 0);
        Assert.Equal(heard, table.Said.Count);
    }

    /// <summary>The game's switches on the page "Bot &amp; bàn ảo", and a host without settings: one line says so, all is silent.</summary>
    [Fact]
    public void A_game_whose_chat_or_bots_are_off_and_a_host_without_settings_are_silent()
    {
        foreach (var off in new[] { Row(240) with { ChatOn = false }, Row(240) with { ChatOn = null }, Row(240) with { Visible = false }, Row(0) })
        {
            var table = new Scene(Talk(new FixedKnobs(off)), bots: 3);
            table.Play(rounds: 40, people: 1);
            Assert.Empty(table.Said);
        }

        var without = new Scene(new CardBotTalk(knobs: null, withoutKnobs: 0, (_, _) => null, HourOf, new Random(1)), bots: 3);
        without.Play(rounds: 40, people: 1);
        Assert.Empty(without.Said);

        // On, with no number of its own: the host's usual one.
        var usual = new Scene(Talk(new FixedKnobs(Row(240) with { ChatPerHour = null })), bots: 3);
        usual.Play(rounds: 40, people: 1);
        Assert.NotEmpty(usual.Said);
    }

    /// <summary>The admin's chat ban is a bot's as it is a person's: it is asked before a line is drawn, and the others talk on.</summary>
    [Fact]
    public void A_bot_that_is_banned_from_the_chat_is_silent_and_the_others_are_not()
    {
        var banned = Scene.BotOf(1);
        var table = new Scene(new CardBotTalk(new FixedKnobs(Row(240)), 0, (player, game) => (player, game) == (banned, Game) ? "khoá chat" : null, HourOf, new Random(2)), bots: 3);
        table.Play(rounds: 60, people: 1);

        Assert.DoesNotContain(table.Said, said => said.Bot == banned);
        Assert.Equal([Scene.BotOf(0), Scene.BotOf(2)], table.Said.Select(said => said.Bot).Distinct().Order());
    }

    /// <summary>
    /// What a bot says of a round's money is its own net of that round, once the pages have shown the end: Mậu Binh's comparison takes half a
    /// minute, and a line before it would tell everybody who won.
    /// </summary>
    [Fact]
    public void A_result_is_spoken_of_once_the_pages_have_shown_it_and_the_amount_is_the_bots_own()
    {
        var shown = TimeSpan.FromSeconds(30);
        var named = 0;
        for (var seed = 0; seed < 60; seed++)
        {
            var table = new Scene(Talk(perHour: 180, seed), bots: 3);
            for (var round = 1; round <= 4; round++)
            {
                table.Deal(people: 1);
                table.Pass(TimeSpan.FromSeconds(40), playing: true);
                var over = table.Now;

                // No two of these amounts are alike, and none is a run's count.
                long[] nets = [(1_000 * seed) + 101_000 + round, -(1_000 * seed) - 301_000 - round, (1_000 * seed) + 501_000 + round];
                table.End(nets, person: -10_000, shown);
                table.Pass(shown + TimeSpan.FromSeconds(12), playing: false);
                foreach (var (at, bot, line) in table.Said.Where(said => said.At >= over && Amounts().IsMatch(said.Line)))
                {
                    named++;
                    Assert.True(at >= over + shown - TimeSpan.FromSeconds(2), $"'{line}' was said {at - over} after the round, and the pages show its end for {shown}");
                    Assert.Equal($"{Math.Abs(nets[bot - Scene.BotOf(0)]) / 1_000}k", Amounts().Match(line).Value, ignoreCase: true);
                }
            }
        }

        Assert.True(named > 40, $"{named} lines named an amount");
    }

    /// <summary>
    /// About as many lines an hour as the settings say, at a table that plays on — with a round every half a minute as with one every two —, and
    /// no line twice while the last sixty are remembered, whatever its marks and its case.
    /// </summary>
    [Theory]
    [InlineData(30, 45, 24, 36)]
    [InlineData(90, 15, 78, 102)]
    [InlineData(90, 45, 78, 102)]
    [InlineData(90, 100, 78, 102)]
    [InlineData(240, 45, 200, 255)]
    public void A_table_talks_about_as_often_as_its_settings_say_and_never_says_a_line_again(int perHour, int playedSeconds, int least, int most)
    {
        var table = new Scene(Talk(perHour, seed: 7), bots: 3);
        table.Play(rounds: 600, people: 1, TimeSpan.FromSeconds(playedSeconds));
        var hours = (table.Now - Start).TotalHours;

        Assert.InRange(table.Said.Count / hours, least, most);
        var keys = table.Said.Select(said => ChatHand.KeyOf(said.Line)).ToList();
        for (var i = 0; i < keys.Count; i++)
        {
            Assert.DoesNotContain(keys[i], keys.Skip(i + 1).Take(CardBotTalk.LinesKept - 1));
        }

        // Every bot has its say, and none two lines running faster than a person types them.
        Assert.Equal(3, table.Said.Select(said => said.Bot).Distinct().Count());
        foreach (var lines in table.Said.GroupBy(said => said.Bot))
        {
            Assert.All(lines.Zip(lines.Skip(1)), pair => Assert.True(pair.Second.At - pair.First.At >= TimeSpan.FromSeconds(4), $"'{pair.First.Line}' and '{pair.Second.Line}' {pair.Second.At - pair.First.At} apart"));
        }
    }

    /// <summary>A turn nobody plays for a while is hurried — by who does not hold it, once in two minutes at most —, and so is a table where nobody starts.</summary>
    [Fact]
    public void Somebody_slow_is_hurried_and_never_by_the_bot_whose_turn_it_is()
    {
        var hurried = 0;
        var begun = 0;
        for (var seed = 0; seed < 100; seed++)
        {
            // The table's own next word is an hour away: whatever is said is said of the wait.
            var slow = new Scene(Talk(perHour: 60, seed), bots: 3);
            slow.Deal(people: 1);
            slow.HoldTheWord();
            slow.Stand(new CardTableMoment(InRound: true, MyTurn: false, Quiet: TimeSpan.FromSeconds(6)), TimeSpan.FromSeconds(1));
            slow.Stand(new CardTableMoment(InRound: true, MyTurn: true, Quiet: TimeSpan.FromSeconds(20)), TimeSpan.FromSeconds(1));
            Assert.Empty(slow.Said);
            slow.Stand(new CardTableMoment(InRound: true, MyTurn: false, Quiet: TimeSpan.FromSeconds(12)), TimeSpan.FromSeconds(2));
            Assert.InRange(slow.Said.Count, 0, 1);
            hurried += slow.Said.Count;

            var idle = new Scene(Talk(perHour: 60, seed), bots: 3);
            idle.Deal(people: 1);
            idle.HoldTheWord();
            idle.Stand(new CardTableMoment(InRound: false, MyTurn: false, Quiet: TimeSpan.FromSeconds(13)), TimeSpan.FromSeconds(2));
            Assert.InRange(idle.Said.Count, 0, 1);
            begun += idle.Said.Count;
        }

        Assert.InRange(hurried, 35, 75);
        Assert.InRange(begun, 35, 75);
    }

    /// <summary>One bot answers a person who speaks, some seconds later, most times; nobody answers a line about bots, or one none understands.</summary>
    [Fact]
    public void A_person_who_speaks_is_answered_by_one_bot_and_a_question_about_bots_by_none()
    {
        var answered = 0;
        for (var seed = 0; seed < 100; seed++)
        {
            var table = new Scene(Talk(perHour: 60, seed), bots: 3);
            table.Deal(people: 1);
            table.HoldTheWord();
            table.Write("chào ae");
            table.Pass(TimeSpan.FromSeconds(1.5), playing: true);
            Assert.Empty(table.Said);
            table.Pass(TimeSpan.FromSeconds(5), playing: true);
            Assert.InRange(table.Said.Count, 0, 1);
            answered += table.Said.Count;

            var asked = new Scene(Talk(perHour: 60, seed), bots: 3);
            asked.Deal(people: 1);
            asked.HoldTheWord();
            asked.Write("toàn bot à, chào bot");
            asked.Write("mai trời mưa");
            asked.Pass(TimeSpan.FromSeconds(8), playing: true);
            Assert.Empty(asked.Said);
        }

        Assert.InRange(answered, 65, 100);
    }

    /// <summary>A bot that sits down where people play says hello, one that leaves says goodbye — some of the time, and to people alone.</summary>
    [Fact]
    public void A_bot_greets_the_people_it_joins_and_takes_leave_of_them_half_the_time()
    {
        var greeted = 0;
        var parted = 0;
        for (var seed = 0; seed < 100; seed++)
        {
            var talk = Talk(perHour: 60, seed);
            var table = new Scene(talk, bots: 2);
            table.Deal(people: 0);
            Assert.Null(talk.Goodbye(table.Voices[0], table.Now));
            table.Deal(people: 1);
            table.HoldTheWord();
            var late = table.Join();
            for (var second = 0; second < 12 && late.DueAt is not null; second++)
            {
                table.Pass(TimeSpan.FromSeconds(1), playing: true);
            }

            greeted += table.Said.Count(said => said.Bot == late.PlayerId);
            parted += talk.Goodbye(table.Voices[1], table.Now) is null ? 0 : 1;
        }

        Assert.InRange(greeted, 40, 80);
        Assert.InRange(parted, 30, 70);
    }

    private static int HourOf(DateTimeOffset instant) => instant.ToOffset(TimeSpan.FromHours(7)).Hour;

    private static CardBotTalk Talk(int perHour, int seed = 0) => Talk(new FixedKnobs(Row(perHour)), seed);

    private static CardBotTalk Talk(IBotKnobs knobs, int seed = 0) => new(knobs, withoutKnobs: 0, (_, _) => null, HourOf, new Random(seed));

    private static BotGameSettings Row(int perHour) => new(
        Game, Visible: true, new CrowdPlace(0, 20), new CrowdPlace(0, 20), CrowdDay.Shared, Racers: 20, ChatOn: true, ChatPerHour: perHour);

    [GeneratedRegex("[0-9]{3}k", RegexOptions.IgnoreCase)]
    private static partial Regex Amounts();

    /// <summary>One table with its bots, and a clock: what its seats would do, a quarter of a second at a time.</summary>
    private sealed class Scene
    {
        private const long Table = 77;
        private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(250);

        private readonly CardBotTalk _talk;
        private readonly Random _random = new(11);
        private long _round;

        public Scene(CardBotTalk talk, int bots)
        {
            _talk = talk;
            for (var i = 0; i < bots; i++)
            {
                Join();
            }
        }

        public DateTimeOffset Now { get; private set; } = Start;

        public List<CardBotTalk.Voice> Voices { get; } = [];

        public List<(DateTimeOffset At, long Bot, string Line)> Said { get; } = [];

        public static long BotOf(int place) => 9_001 + place;

        public CardBotTalk.Voice Join()
        {
            var voice = _talk.Sit(BotOf(Voices.Count), Game, Stake, Table, Now);
            Voices.Add(voice);
            return voice;
        }

        public void Deal(int people)
        {
            _round++;
            Tell(new TableRoundSeen(_round, ShownFor: null, [.. Voices.Select(voice => new TableSeatSeen(voice.PlayerId, 0)), .. Enumerable.Range(0, people).Select(i => new TableSeatSeen(Person + i, 0))]));
        }

        public void End(long[] nets, long person, TimeSpan shown) =>
            Tell(new TableRoundSeen(_round, shown, [.. Voices.Select((voice, i) => new TableSeatSeen(voice.PlayerId, nets[i])), new TableSeatSeen(Person, person)]));

        /// <summary>A person's line, told to every seat.</summary>
        public void Write(string line) => Voices.ForEach(voice => _talk.Hear(voice, Person, byBot: false, line, Now));

        /// <summary>The welcome of the first deal goes unsaid, and the table's own next word is an hour away: what is said is what the test looks for.</summary>
        public void HoldTheWord()
        {
            Voices.ForEach(voice => voice.Planned = null);
            Voices[0].Room.NextAt = Now + TimeSpan.FromHours(1);
        }

        /// <summary>The table as it plays, or shows a result, for <paramref name="span"/>: it tells something every few seconds.</summary>
        public void Pass(TimeSpan span, bool playing)
        {
            var moved = Now;
            var turn = _random.Next(4);
            for (var until = Now + span; Now < until;)
            {
                Now += Step;
                if (Now - moved > TimeSpan.FromSeconds(3) || _random.Next(12) == 0)
                {
                    moved = Now;
                    turn = _random.Next(4);
                }

                Ask(place => new CardTableMoment(playing, MyTurn: playing && turn == place, Now - moved));
            }
        }

        /// <summary>The table as it stands, for <paramref name="span"/>: every seat sees the same.</summary>
        public void Stand(CardTableMoment moment, TimeSpan span)
        {
            for (var until = Now + span; Now < until;)
            {
                Now += Step;
                Ask(_ => moment);
            }
        }

        /// <summary>Rounds of three quarters of a minute, or as long as told, eight seconds of result and seven of waiting, somebody winning now and then a great deal.</summary>
        public void Play(int rounds, int people, TimeSpan? played = null)
        {
            for (var round = 0; round < rounds; round++)
            {
                Deal(people);
                Pass(played ?? TimeSpan.FromSeconds(45), playing: true);
                var winner = _random.Next(Voices.Count + people);
                var lost = Voices.Select(_ => -Stake * _random.Next(1, 27)).ToArray();
                var won = Stake * _random.Next(3, 40);
                Tell(new TableRoundSeen(_round, TimeSpan.FromSeconds(8),
                [
                    .. Voices.Select((voice, i) => new TableSeatSeen(voice.PlayerId, i == winner ? won : lost[i])),
                    .. Enumerable.Range(0, people).Select(i => new TableSeatSeen(Person + i, Voices.Count + i == winner ? won : -Stake * 5)),
                ]));
                Pass(TimeSpan.FromSeconds(15), playing: false);
            }
        }

        private void Tell(TableRoundSeen seen) => Voices.ForEach(voice => _talk.See(voice, seen, player => player != Person, Now));

        private void Ask(Func<int, CardTableMoment> momentOf)
        {
            for (var place = 0; place < Voices.Count; place++)
            {
                if (_talk.Next(Voices[place], momentOf(place), Now) is { } line)
                {
                    Said.Add((Now, Voices[place].PlayerId, line));
                    Voices.ForEach(voice => _talk.Hear(voice, Voices[place].PlayerId, byBot: true, line, Now));
                }
            }
        }
    }
}
