using System.Globalization;
using Games.XocDia;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Games.XocDia.TuLinh;
using Platform.Infrastructure.Games.XocDia;
using static Platform.GameHost.Tests.XocDiaTuLinhChatComposerTests;

namespace Platform.GameHost.Tests;

/// <summary>
/// The Xóc Đĩa virtual table's guests talk (<see cref="XocDiaTuLinhBotChatter"/>), driven as the narrator drives it — a tick every
/// 250 ms, the guests' clicks of each 901, their outcomes of the 908 — on a fake clock, with a seeded random source. That a
/// line reaches a socket: XocDiaTuLinhGatewayTests.
/// </summary>
public sealed class XocDiaTuLinhBotChatterTests
{
    private const XocDiaTuLinhRoom Long = XocDiaTuLinhRoom.HoangKimLong;
    private const XocDiaTuLinhRoom BachHo = XocDiaTuLinhRoom.PhongBachHo;

    /// <summary>22:00 in Vietnam.</summary>
    private static readonly DateTimeOffset Evening = new(2026, 10, 15, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_room_no_player_watches_here_hears_nothing_and_one_watched_hears_its_guests()
    {
        var chat = new Chat();
        var guests = Guests(1, 8);
        var play = new Play(Long, guests, Clicks(guests, Gate.Even), Outcome(guests, won: true));

        // Every guest clicks and is paid, round after round — and no player watches the room on this host.
        for (var round = 1; round <= 3; round++)
        {
            chat.Round(round, play with { Watched = false });
        }

        Assert.Empty(chat.Lines);

        chat.Round(4, play);
        Assert.NotEmpty(chat.Lines);
        Assert.All(chat.Lines, line => Assert.Equal(4, line.RoundId));
    }

    [Theory]
    [InlineData(false, 600)]
    [InlineData(true, 0)]
    public void The_guests_say_nothing_while_their_chat_is_off(bool enabled, int perMinute)
    {
        var chat = new Chat(enabled, perMinute);
        var guests = Guests(1, 8);
        Assert.False(chat.Chatter.Enabled);

        for (var round = 1; round <= 3; round++)
        {
            chat.Round(round, new Play(Long, guests, Clicks(guests, Gate.Even), Outcome(guests, won: true)));
        }

        Assert.Empty(chat.Lines);
    }

    [Fact]
    public void However_many_guests_want_to_speak_a_room_hears_no_more_than_its_lines_a_minute_and_each_room_has_its_own()
    {
        // Six a minute, for five minutes: the burst of five and thirty more, in each of two rooms at once.
        var chat = new Chat(perMinute: 6);
        var guests = Guests(1, 8);
        var play = new Play(Long, guests, Clicks(guests, Gate.Odd), Outcome(guests, won: false));
        for (var round = 1; round <= 5; round++)
        {
            chat.Round(round, [play, play with { Room = BachHo }], TimeSpan.FromMinutes(1));
        }

        // Asked for far more — an idle line every 3 to 6 s alone is twice the rate —, given the rate, all of it.
        Assert.InRange(chat.Lines.Count(line => line.Room == Long), 30, 5 + (6 * 5));
        Assert.InRange(chat.Lines.Count(line => line.Room == BachHo), 30, 5 + (6 * 5));
    }

    [Fact]
    public void Only_the_guests_the_rooms_lists_show_speak()
    {
        // Twelve guests click and are paid, round after round: the lists show seven the first rounds, five others after.
        var chat = new Chat();
        var all = Guests(1, 12);
        long[] first = [1, 2, 3, 4, 5, 6, 7];
        long[] then = [8, 9, 10, 11, 12];
        for (var round = 1; round <= 6; round++)
        {
            chat.Round(round, new Play(Long, round <= 3 ? first : then, Clicks(all, Gate.Even), Outcome(all, won: true)), TimeSpan.FromSeconds(10));
        }

        // Whoever spoke in a round was listed in it — a line of the round before, of a guest no longer listed, is not told.
        Assert.All(chat.Lines, line => Assert.Contains(line.GuestId, line.RoundId <= 3 ? first : then));
        Assert.Contains(chat.Lines, line => line.RoundId <= 3);
        Assert.Contains(chat.Lines, line => line.RoundId > 3);
    }

    [Fact]
    public void A_call_names_the_gate_the_guest_put_the_most_on()
    {
        // Seven guests: each clicks a little on Lẻ and the most on a gate of its own, at every 901.
        var chat = new Chat();
        Gate[] own = [Gate.FourRed, Gate.ThreeRed, Gate.Even, Gate.ThreeWhite, Gate.FourWhite, Gate.DoublePair, Gate.FourRed];
        var guests = Guests(1, 7);
        PlacedBet[] clicks =
        [
            .. guests.Select(guest => new PlacedBet(0, guest, (int)Gate.Odd, 1_000)),
            .. guests.Select((guest, seat) => new PlacedBet(0, guest, (int)own[seat], 5_000)),
            .. guests.Select((guest, seat) => new PlacedBet(0, guest, (int)own[seat], 5_000)),
        ];

        for (var round = 1; round <= 12; round++)
        {
            chat.Round(round, new Play(Long, guests, clicks, Paid: null), TimeSpan.FromSeconds(10));
        }

        // What is not idle is a call: of its own gate, in words or with a thinking face.
        var calls = chat.Lines.Where(line => !IsIdle(line)).ToList();
        Assert.True(calls.Count >= 10, $"only {calls.Count} calls");
        Assert.Contains(calls, line => !line.IsEmotion);
        foreach (var call in calls)
        {
            var gate = own[call.GuestId - 1];
            Assert.True(
                call.IsEmotion ? XocDiaTuLinhChatComposer.ThinkingEmotions.Contains(call.Emotion) : CallsOf[gate].Contains(call.Text),
                $"guest {call.GuestId} put the most on {gate}: '{call.Text}'");
        }
    }

    [Fact]
    public void A_guests_reaction_is_true_to_its_own_net_and_one_that_broke_even_says_none()
    {
        // Two white coins: Chẵn and Sấp Đôi win. Guest 1 took Chẵn, 2 Sấp Đôi — they won; 3 took Lẻ, 4 Bốn Đỏ, 5 Chẵn and Lẻ —
        // they lost; 6 took both too, and broke even.
        var chat = new Chat();
        var stakes = new Dictionary<long, IReadOnlyDictionary<int, long>>
        {
            [1] = Stakes((Gate.Even, 1_000)),
            [2] = Stakes((Gate.DoublePair, 1_000)),
            [3] = Stakes((Gate.Odd, 1_000)),
            [4] = Stakes((Gate.FourRed, 1_000)),
            [5] = Stakes((Gate.Even, 1_000), (Gate.Odd, 1_000)),
            [6] = Stakes((Gate.Even, 1_000), (Gate.Odd, 1_000)),
        };
        PlayerOutcome[] outcomes =
        [
            new(1, 1_000, 1_980), new(2, 1_000, 2_640), new(3, 1_000, 0), new(4, 1_000, 0), new(5, 2_000, 1_980), new(6, 2_000, 2_000),
        ];
        long[] won = [1, 2];
        long[] lost = [3, 4, 5];
        long[] lostOnOdd = [3, 5];
        var paid = new Paid(CoinsOf(white: 2), outcomes, stakes);

        for (var round = 1; round <= 15; round++)
        {
            chat.Round(round, new Play(Long, Guests(1, 6), Clicks: null, paid), TimeSpan.FromSeconds(10));
        }

        // What is not idle is a reaction: glad of the winners', sorry of the losers'.
        var reactions = chat.Lines.Where(line => !IsIdle(line)).ToList();
        Assert.All(reactions, reaction => Assert.True(IsWon(reaction) ? won.Contains(reaction.GuestId) : IsLost(reaction) && lost.Contains(reaction.GuestId), $"{reaction.GuestId}: '{reaction.Text}'"));

        // Chẵn's line from the one Chẵn paid; Lẻ's from those that lost on Lẻ.
        Assert.All(reactions.Where(line => line.Text == XocDiaTuLinhChatComposer.WonOnEven), line => Assert.Equal(1, line.GuestId));
        Assert.All(reactions.Where(line => line.Text == XocDiaTuLinhChatComposer.LostOnOdd), line => Assert.Contains(line.GuestId, lostOnOdd));
        Assert.Contains(reactions, line => won.Contains(line.GuestId));
        Assert.Contains(reactions, line => lost.Contains(line.GuestId));
        Assert.Contains(reactions, line => !line.IsEmotion);
    }

    [Fact]
    public void A_guest_says_at_most_one_line_of_each_kind_a_round()
    {
        // One guest: it clicks at every 901 and wins every round, and each round is paid ten times over.
        var chat = new Chat();
        var guest = Guests(1, 1);
        const int Rounds = 12;
        for (var round = 1; round <= Rounds; round++)
        {
            chat.Round(round, new Play(Long, guest, Clicks(guest, Gate.Odd), Outcome(guest, won: true)), TimeSpan.FromSeconds(10), paidTimes: 10);
        }

        var calls = chat.Lines.Count(line => line.IsEmotion ? XocDiaTuLinhChatComposer.ThinkingEmotions.Contains(line.Emotion) : CallsOf[Gate.Odd].Contains(line.Text));
        var reactions = chat.Lines.Count(IsWon);
        var idle = chat.Lines.Count(IsIdle);
        Assert.Equal(chat.Lines.Count, calls + reactions + idle);
        Assert.InRange(calls, 1, Rounds);
        Assert.InRange(reactions, 1, Rounds);
        Assert.InRange(idle, 1, Rounds);
    }

    [Fact]
    public void A_call_and_a_reaction_come_a_moment_after_what_they_answer()
    {
        // A 901 at the start of a round, then a 908 at the start of another, each after a while unwatched — which holds idle
        // lines back 3 s: a call comes 0.3 to 1.5 s after its 901, a reaction 0.8 to 3 s after its 908, on the next tick.
        var chat = new Chat();
        var guests = Guests(1, 8);
        for (var i = 1; i <= 8; i++)
        {
            chat.Round(i, new Play(Long, guests, Clicks(guests, Gate.Even), Paid: null), TimeSpan.FromSeconds(3), clicksOnce: true);
            chat.Round(300 + i, new Play(Long, guests, Clicks: null, Paid: null, Watched: false), TimeSpan.FromSeconds(1));
            chat.Round(100 + i, new Play(Long, guests, Clicks: null, Outcome(guests, won: false)), TimeSpan.FromSeconds(3.5), paidAt: 0);
            chat.Round(400 + i, new Play(Long, guests, Clicks: null, Paid: null, Watched: false), TimeSpan.FromSeconds(1));
        }

        var calls = chat.Lines.Where(line => line.RoundId < 100).ToList();
        var reactions = chat.Lines.Where(line => line.RoundId is > 100 and < 200 && !IsIdle(line)).ToList();
        Assert.NotEmpty(calls);
        Assert.NotEmpty(reactions);
        Assert.All(calls, line => Assert.True(line.IsEmotion ? XocDiaTuLinhChatComposer.ThinkingEmotions.Contains(line.Emotion) : CallsOf[Gate.Even].Contains(line.Text), line.Text));
        Assert.All(calls, line => Assert.InRange(line.Into, TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(1_750)));
        Assert.All(reactions, line => Assert.InRange(line.Into, TimeSpan.FromMilliseconds(800), TimeSpan.FromMilliseconds(3_250)));
        Assert.All(chat.Lines.Where(IsIdle), line => Assert.True(line.Into >= TimeSpan.FromSeconds(3), $"an idle line {line.Into} into its round"));
    }

    [Fact]
    public void Idle_lines_come_a_few_seconds_apart_the_first_as_long_after_a_player_came()
    {
        // A minute watched, two rounds, no guest playing.
        var chat = new Chat();
        var guests = Guests(1, 8);
        chat.Round(1, new Play(Long, guests, Clicks: null, Paid: null));
        chat.Round(2, new Play(Long, guests, Clicks: null, Paid: null));

        Assert.InRange(chat.Lines.Count, 10, 20);
        Assert.All(chat.Lines, line => Assert.True(IsIdle(line), line.Text));
        DateTimeOffset[] at = [Evening, .. chat.Lines.Select(line => line.At)];
        Assert.All(at.Zip(at.Skip(1), (last, next) => next - last), gap => Assert.InRange(gap, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(6.25)));

        // A guest idles once a round.
        Assert.All(chat.Lines.GroupBy(line => (line.RoundId, line.GuestId)), said => Assert.Single(said));
    }

    private static bool IsIdle(Said line) => line.IsEmotion ? XocDiaTuLinhChatComposer.IdleEmotions.Contains(line.Emotion) : XocDiaTuLinhChatComposer.IdleLines.Contains(line.Text);

    private static bool IsWon(Said line) =>
        line.IsEmotion ? XocDiaTuLinhChatComposer.WinEmotions.Contains(line.Emotion) : XocDiaTuLinhChatComposer.WonLines.Contains(line.Text) || line.Text == XocDiaTuLinhChatComposer.WonOnEven;

    private static bool IsLost(Said line) =>
        line.IsEmotion ? XocDiaTuLinhChatComposer.LossEmotions.Contains(line.Emotion) : XocDiaTuLinhChatComposer.LostLines.Contains(line.Text) || line.Text == XocDiaTuLinhChatComposer.LostOnOdd;

    /// <summary>The guests <paramref name="first"/> to <paramref name="last"/>, by id.</summary>
    private static long[] Guests(int first, int last) => [.. Enumerable.Range(first, last - first + 1).Select(id => (long)id)];

    /// <summary>A 901's clicks: a chip of each guest, on <paramref name="gate"/>.</summary>
    private static PlacedBet[] Clicks(long[] guests, Gate gate) => [.. guests.Select(guest => new PlacedBet(0, guest, (int)gate, 1_000))];

    /// <summary>A round where each guest staked 1,000 on Chẵn and won — two white coins — or lost it — one.</summary>
    private static Paid Outcome(long[] guests, bool won) => new(
        CoinsOf(won ? 2 : 1),
        [.. guests.Select(guest => new PlayerOutcome(guest, 1_000, won ? 1_980 : 0))],
        guests.ToDictionary(guest => guest, IReadOnlyDictionary<int, long> (_) => Stakes((Gate.Even, 1_000))));

    private static Dictionary<int, long> Stakes(params (Gate Gate, long Stake)[] stakes) => stakes.ToDictionary(stake => (int)stake.Gate, stake => stake.Stake);

    private static Coins CoinsOf(int white)
    {
        CoinFace Face(int coin) => coin < white ? CoinFace.White : CoinFace.Red;
        return new Coins(Face(0), Face(1), Face(2), Face(3));
    }

    /// <summary>What a round paid its guests: its coins, their outcomes, their stakes by gate.</summary>
    private sealed record Paid(Coins Coins, IReadOnlyList<PlayerOutcome> Outcomes, IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>> Stakes);

    /// <summary>A room in a round: its listed guests, the clicks of each 901, what its 908 paid, and whether a player watches it here.</summary>
    private sealed record Play(XocDiaTuLinhRoom Room, long[] Listed, IReadOnlyList<PlacedBet>? Clicks, Paid? Paid, bool Watched = true);

    /// <summary>A line told: its room and round, its guest, its words, when — and how far into its round.</summary>
    private sealed record Said(XocDiaTuLinhRoom Room, long RoundId, long GuestId, string Text, DateTimeOffset At, TimeSpan Into)
    {
        public bool IsEmotion => Text.StartsWith("emo_", StringComparison.Ordinal);

        public int Emotion => int.Parse(Text["emo_".Length..], CultureInfo.InvariantCulture);
    }

    /// <summary>One host's chatter on a fake clock, with a seeded random source, and the lines it told.</summary>
    private sealed class Chat
    {
        public Chat(bool enabled = true, int perMinute = 600)
        {
            Clock = new FakeTimeProvider(Evening);
            Chatter = new XocDiaTuLinhBotChatter(enabled, perMinute, Clock, NullLogger.Instance, new Random(7));
        }

        public FakeTimeProvider Clock { get; }

        public XocDiaTuLinhBotChatter Chatter { get; }

        public List<Said> Lines { get; } = [];

        public void Round(long roundId, Play play, TimeSpan? length = null, int paidTimes = 1, bool clicksOnce = false, double paidAt = 0.8) =>
            Round(roundId, [play], length, paidTimes, clicksOnce, paidAt);

        /// <summary>
        /// One round in each of <paramref name="plays"/>' rooms as the narrator tells it, a tick every 250 ms: the clicks at a
        /// 901 every 500 ms of its first half — once, at its start, with <paramref name="clicksOnce"/> — and the 908 at
        /// <paramref name="paidAt"/> of it, <paramref name="paidTimes"/> times over, a tick apart.
        /// </summary>
        public void Round(long roundId, IReadOnlyList<Play> plays, TimeSpan? length = null, int paidTimes = 1, bool clicksOnce = false, double paidAt = 0.8)
        {
            var lasting = length ?? TimeSpan.FromSeconds(30);
            TimeSpan? lastBetting = null;
            var paid = 0;
            for (var into = TimeSpan.Zero; into < lasting; into += XocDiaTuLinhNarrator.Tick)
            {
                var betting = into < lasting / 2 && (lastBetting is null || (!clicksOnce && into - lastBetting >= XocDiaTuLinhNarrator.BettingEvery));
                var paying = into >= lasting * paidAt && paid < paidTimes;
                foreach (var play in plays)
                {
                    if (betting && play.Clicks is { } clicks)
                    {
                        Chatter.Betting(play.Room, roundId, clicks);
                    }

                    if (paying && play.Paid is { } round)
                    {
                        Chatter.Finished(play.Room, roundId, round.Coins, round.Outcomes, round.Stakes);
                    }

                    foreach (var line in Chatter.Tick(play.Room, roundId, play.Listed, play.Watched))
                    {
                        Lines.Add(new Said(play.Room, roundId, line.GuestId, line.Text, Clock.GetUtcNow(), into));
                    }
                }

                lastBetting = betting ? into : lastBetting;
                paid += paying ? 1 : 0;
                Clock.Advance(XocDiaTuLinhNarrator.Tick);
            }
        }
    }
}
