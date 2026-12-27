using System.Globalization;
using Games.Sicbo;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Sicbo;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Protocol.Sicbo;
using static Platform.GameHost.Tests.SicboChatComposerTests;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// The Sicbo bots' chat (<see cref="SicboBotChatter"/>), driven as the narrator drives it — a tick every 250 ms, the bets of
/// each <c>tbr</c>, the wins of each <c>pfe</c> — on a fake clock, with a seeded random source. What the table was told is
/// read back from its history (<see cref="SicboRoom.ChatHistory"/>), which keeps the last <see cref="SicboRoom.ChatKept"/>
/// lines: each test stays under it. That a line reaches a socket: SicboGatewayTests.
/// </summary>
public sealed class SicboBotChatterTests
{
    private const long PlayerId = 9_000_001;

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    /// <summary>22:00 in Vietnam.</summary>
    private static readonly DateTimeOffset Evening = new(2026, 10, 12, 15, 0, 0, TimeSpan.Zero);

    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(250);

    [Fact]
    public void A_table_with_no_player_here_hears_nothing_and_one_with_a_player_hears_the_bots()
    {
        var table = new Table(bots: 20);
        var seated = table.Seat();
        var bets = Bets(seated.ToDictionary(id => id, _ => 3));
        var wins = Wins(seated, seated.ToDictionary(id => id, _ => (Stake: 1_000L, Returned: 2_000L)));

        // Every bot of the table bets and wins, round after round — and no player is at this host's table.
        for (var round = 1; round <= 3; round++)
        {
            table.Round(round, bets, wins);
        }

        Assert.Empty(table.Lines());

        table.PlayerJoins();
        table.Round(4, bets, wins);
        Assert.NotEmpty(table.Lines());
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void The_bots_say_nothing_unless_the_bots_and_their_chat_are_both_on(bool bots, bool chat)
    {
        var table = new Table(bots: 20, enabled: bots, chat: chat);
        var seated = table.Seat();
        table.PlayerJoins();

        for (var round = 1; round <= 3; round++)
        {
            table.Round(round, Bets(seated.ToDictionary(id => id, _ => 3)), Wins(seated, seated.ToDictionary(id => id, _ => (1_000L, 2_000L))));
        }

        Assert.Empty(table.Lines());
    }

    [Fact]
    public void However_many_bots_want_to_speak_the_table_hears_no_more_than_its_lines_a_minute()
    {
        // Six a minute: five minutes of it stay within the 40 lines the table keeps — the burst of five and thirty more.
        var table = new Table(bots: 300, perMinute: 6);
        var seated = table.Seat();
        table.PlayerJoins();
        var bets = Bets(seated.ToDictionary(id => id, _ => 4));
        var wins = Wins(seated, seated.ToDictionary(id => id, _ => (1_000L, 0L)));

        for (var round = 1; round <= 5; round++)
        {
            table.Round(round, bets, wins, TimeSpan.FromMinutes(1));
        }

        // Asked for far more — an idle line every 3 to 6 s alone is twice the budget —, given the budget, all of it.
        Assert.InRange(table.Lines().Count, 30, 5 + (6 * 5));
    }

    [Fact]
    public void Only_the_guests_at_the_table_now_speak()
    {
        // The virtual table's guests change from round to round: seven the first rounds, five others after.
        var table = new Table(bots: 12, perMinute: 600);
        long[] first = [1, 2, 3, 4, 5, 6, 7];
        long[] then = [8, 9, 10, 11, 12];
        table.Seat(first);
        table.PlayerJoins();

        // The bets and wins of the first seven, told again after they left — a reaction comes a moment after its pfe.
        var bets = Bets(first.ToDictionary(id => id, _ => 3));
        var wins = Wins(first, first.ToDictionary(id => id, _ => (1_000L, 2_000L)));
        var told = 0;
        for (var round = 1; round <= 6; round++)
        {
            if (round == 4)
            {
                table.Seat(then);
            }

            table.Round(round, bets, wins, TimeSpan.FromSeconds(6), afterTick: () =>
            {
                // Whoever spoke at this tick is a guest at this tick.
                var lines = table.Lines();
                var guests = table.Room.Guests().Select(guest => guest.PlayerId).ToHashSet();
                Assert.All(lines.Skip(told), line => Assert.Contains(line.BotId, guests));
                told = lines.Count;
            });
        }

        Assert.InRange(told, 10, SicboRoom.ChatKept - 1);
        Assert.Contains(table.Lines(), line => then.Contains(line.BotId));
    }

    [Fact]
    public void A_call_is_a_seated_bots_under_its_own_id_and_names_the_gate_it_put_the_most_on()
    {
        // Twelve guests at the table: the first seven sit, each putting the most on a gate of its own and a little on Chẵn.
        var table = new Table(bots: 12, perMinute: 600);
        var seated = table.Seat();
        int[] gates = [3, 4, 17, 52, 18, 38, 5];
        var most = seated.Select((id, seat) => (id, gates[seat])).ToDictionary(pair => pair.id, pair => pair.Item2);
        table.PlayerJoins();
        var bets = new SicboNewBets(
            [.. seated.Select(id => new SicboPlayerBets(id, new Dictionary<int, long> { [1] = 1_000, [most[id]] = 9_000 }))],
            new Dictionary<int, long> { [2] = 50_000 });

        for (var round = 1; round <= 12; round++)
        {
            table.Round(round, bets, wins: null, TimeSpan.FromSeconds(2));
        }

        var lines = table.Lines();
        Assert.True(lines.Count < SicboRoom.ChatKept, "the table kept every line");
        var calls = lines.Where(IsCall).ToList();
        Assert.True(calls.Count >= 10, $"only {calls.Count} calls");
        Assert.Contains(calls, line => !line.IsEmotion);
        foreach (var call in calls)
        {
            Assert.Contains(call.BotId, seated);
            Assert.Equal(($"bot{call.BotId}name", SicboRoom.AvatarOf(call.BotId)), (call.Name, call.Avatar));
            if (!call.IsEmotion)
            {
                var lower = call.Text.ToLowerInvariant();
                Assert.True(Markers(Gates.Of(most[call.BotId])).Any(marker => lower.Contains(marker, StringComparison.Ordinal)), $"bot {call.BotId} put the most on {most[call.BotId]}: '{call.Text}'");
                Assert.DoesNotContain("chẵn", lower, StringComparison.Ordinal);
            }
        }

        // The rest are idle: any guest at the table, seated or not — and some were not.
        Assert.All(lines.Where(line => !IsCall(line)), line => Assert.True(line.IsEmotion ? SicboChatComposer.IdleEmotions.Contains(line.Emotion) : MoodOf(line.Text) == Mood.Idle, line.Text));
    }

    [Fact]
    public void A_bots_reaction_is_true_to_what_it_won_or_lost_and_one_that_broke_even_or_did_not_bet_says_none()
    {
        var table = new Table(bots: 12, perMinute: 600);
        var seated = table.Seat();
        table.PlayerJoins();

        // Of the seven seated: two won (one with a losing gate too), two lost (one with a winning gate too), one broke even,
        // two did not bet. Bot 1 won too, but sits nowhere.
        long[] won = [seated[0], seated[1]];
        long[] lost = [seated[2], seated[3]];
        var players = new Dictionary<long, SicboPlayerWins>
        {
            [seated[0]] = Played(seated[0], (3, 1_000, 2_000)),
            [seated[1]] = Played(seated[1], (3, 1_000, 2_000), (4, 500, 0)),
            [seated[2]] = Played(seated[2], (4, 1_000, 0)),
            [seated[3]] = Played(seated[3], (4, 3_000, 0), (46, 100, 700)),
            [seated[4]] = Played(seated[4], (3, 1_000, 2_000), (4, 1_000, 0)),
            [1] = Played(1, (3, 1_000, 2_000)),
        };
        var wins = new SicboRoundWins([3, 46], new Dictionary<int, long> { [3] = 4_000, [46] = 600 }, seated, players);

        for (var round = 1; round <= 15; round++)
        {
            table.Round(round, bets: null, wins, TimeSpan.FromSeconds(2));
        }

        var lines = table.Lines();
        Assert.True(lines.Count < SicboRoom.ChatKept, "the table kept every line");
        var reactions = lines.Where(line => line.IsEmotion
            ? SicboChatComposer.WinEmotions.Contains(line.Emotion) || SicboChatComposer.LossEmotions.Contains(line.Emotion)
            : MoodOf(line.Text) is Mood.Won or Mood.Lost).ToList();
        foreach (var reaction in reactions)
        {
            var winning = reaction.IsEmotion ? SicboChatComposer.WinEmotions.Contains(reaction.Emotion) : MoodOf(reaction.Text) == Mood.Won;
            Assert.Contains(reaction.BotId, winning ? won : lost);
        }

        Assert.Contains(reactions, line => won.Contains(line.BotId));
        Assert.Contains(reactions, line => lost.Contains(line.BotId));
        Assert.Contains(reactions, line => !line.IsEmotion);
    }

    [Fact]
    public void A_bot_says_at_most_one_line_of_each_kind_a_round()
    {
        // One bot, alone at the table: it bets at every tbr and wins every round, and each round is paid ten times over.
        var table = new Table(bots: 1, perMinute: 600);
        var seated = table.Seat();
        table.PlayerJoins();
        var bets = Bets(new Dictionary<long, int> { [seated[0]] = 3 });
        var wins = Wins(seated, new Dictionary<long, (long, long)> { [seated[0]] = (1_000, 2_000) });

        const int Rounds = 12;
        for (var round = 1; round <= Rounds; round++)
        {
            table.Round(round, bets, wins, TimeSpan.FromSeconds(10), paidTimes: 10);
        }

        var lines = table.Lines();
        var calls = lines.Count(IsCall);
        // A call takes precedence: a call line can hold an idle word in its tail, so the kinds are counted apart to partition the lines.
        var reactions = lines.Count(line => !IsCall(line) && (line.IsEmotion ? SicboChatComposer.WinEmotions.Contains(line.Emotion) : MoodOf(line.Text) == Mood.Won));
        var idle = lines.Count(line => !IsCall(line) && (line.IsEmotion ? SicboChatComposer.IdleEmotions.Contains(line.Emotion) : MoodOf(line.Text) == Mood.Idle));
        Assert.Equal(lines.Count, calls + reactions + idle);
        Assert.InRange(calls, 1, Rounds);
        Assert.InRange(reactions, 1, Rounds);
        Assert.InRange(idle, 1, Rounds);
    }

    /// <summary>
    /// The virtual table's seated guests talk of their own play (owner, 2026-10-13: every Sicbo bot is display-only): the
    /// narrator hands the chatter each <c>tbr</c>'s bets and the <c>pfe</c>'s wins with the virtual table's merged in
    /// (<see cref="SicboVirtualTable"/>) — so a guest calls a gate it bet in the round and reacts to the net of its own bets,
    /// on the round's own dice. A round each, driven as the narrator drives it: a tick every 250 ms, a tbr every 500 ms of
    /// betting, the pfe once the round settles.
    /// </summary>
    [Fact]
    public void The_virtual_tables_seated_guests_call_their_own_gates_and_react_to_their_own_net()
    {
        var calls = 0;
        var reactions = 0;
        for (var id = 1; id <= 12; id++)
        {
            var table = new Table(bots: 12, perMinute: 600);
            var shown = new SicboVirtualTable(table.Crowd, table.Room);
            var dice = new Dice(1 + (id % 6), 1 + (id * 5 % 6), 1 + (id * 7 % 6));
            var round = new SicboRoundRecord(
                id, id, SicboRoundStatus.Settled, 1_000, RoundSchedule.Measured.TimesFrom(table.Clock.GetUtcNow(), false), null, null, null,
                new RoundDraw(dice, null, new string('b', Commitment.KeyRLength), new string('a', Commitment.KeyLength)), Md5: string.Empty, Steered: false);
            shown.Begin(round, round.Times.Opens);
            table.PlayerJoins();
            var seats = table.Room.Seats().Select(seat => seat.PlayerId).ToList();
            var gatesBet = new Dictionary<long, HashSet<int>>();
            SicboRoundWins? wins = null;
            var lastTbr = DateTimeOffset.MinValue;
            while (table.Clock.GetUtcNow() < round.Times.Ends)
            {
                var now = table.Clock.GetUtcNow();
                if (now >= round.Times.Betting && now < round.Times.Closes && now - lastTbr >= SicboNarrator.BettingFrame)
                {
                    lastTbr = now;
                    var told = shown.Take(round, now);
                    var newBets = SicboNarration.NewBets(told.Guests, seats, told.Crowd);
                    foreach (var bettor in newBets.Seated)
                    {
                        gatesBet.TryAdd(bettor.PlayerId, []);
                        gatesBet[bettor.PlayerId].UnionWith(bettor.Gates.Keys);
                    }

                    table.Chatter.Betting(round.Id, newBets);
                }

                if (wins is null && now >= round.Times.Settles)
                {
                    shown.Close(round.Id);
                    wins = SicboNarration.Wins(round, [], seats, shown.Bets(round.Id));
                    table.Chatter.Finished(round.Id, wins);
                    shown.Paid(round);
                }

                table.Chatter.Tick(round.Id);
                table.Clock.Advance(Tick);
            }

            var lines = table.Lines();
            Assert.True(lines.Count < SicboRoom.ChatKept, "the table kept every line");
            Assert.All(lines, line => Assert.Contains(line.BotId, table.Room.Guests().Select(guest => guest.PlayerId)));
            foreach (var line in lines.Where(line => !line.IsEmotion && IsCall(line)))
            {
                calls++;
                var lower = line.Text.ToLowerInvariant();
                Assert.True(
                    gatesBet.TryGetValue(line.BotId, out var gates) && gates.Any(gate => Markers(Gates.Of(gate)).Any(marker => lower.Contains(marker, StringComparison.Ordinal))),
                    $"guest {line.BotId} called '{line.Text}', having bet {string.Join(',', gatesBet.GetValueOrDefault(line.BotId) ?? [])}");
            }

            foreach (var line in lines.Where(line => line.IsEmotion ? !SicboChatComposer.IdleEmotions.Contains(line.Emotion) && !SicboChatComposer.ThinkingEmotions.Contains(line.Emotion) : MoodOf(line.Text) is Mood.Won or Mood.Lost))
            {
                reactions++;
                var net = wins!.Players[line.BotId].Gates.Sum(gate => gate.Net);
                var won = line.IsEmotion ? SicboChatComposer.WinEmotions.Contains(line.Emotion) : MoodOf(line.Text) == Mood.Won;
                Assert.True(won ? net > 0 : net < 0, $"guest {line.BotId} said '{line.Text}' with a net of {net}");
                Assert.Contains(line.BotId, seats);
            }
        }

        Assert.True(calls >= 3, $"{calls} calls");
        Assert.True(reactions >= 3, $"{reactions} reactions");
    }

    [Fact]
    public void Chat_is_off_by_default_at_tai_xius_lines_a_minute_and_a_wrong_setting_stops_the_host()
    {
        var options = SicboBotOptions.FromConfiguration(Configuration());
        Assert.False(options.ChatEnabled);
        Assert.Equal(TaiXiuBotOptions.DefaultChatPerMinute, options.ChatPerMinute);
        Assert.Equal(20, options.ChatPerMinute);
        Assert.True(SicboBotOptions.FromConfiguration(Configuration((SicboBotOptions.ChatEnabledKey, "true"), (SicboBotOptions.ChatPerMinuteKey, "12"))) is { ChatEnabled: true, ChatPerMinute: 12 });

        foreach (var (key, wrong) in new[] { (SicboBotOptions.ChatEnabledKey, "yes"), (SicboBotOptions.ChatPerMinuteKey, "-1"), (SicboBotOptions.ChatPerMinuteKey, "601"), (SicboBotOptions.ChatPerMinuteKey, "fast") })
        {
            Assert.Throws<InvalidOperationException>(() => SicboBotOptions.FromConfiguration(Configuration((key, wrong))));
        }
    }

    private static bool IsCall(Said line)
    {
        if (line.IsEmotion)
        {
            return SicboChatComposer.ThinkingEmotions.Contains(line.Emotion);
        }

        // A call names its gate (SicboChatComposerTests.Markers): the kind words, plus a single face's "con N" (KindWords holds
        // only its "mặt"). A bare "con" is too common to catch, so it takes a face with it.
        var lower = line.Text.ToLowerInvariant();
        return KindWords.Values.SelectMany(words => words).Any(word => lower.Contains(word, StringComparison.Ordinal))
            || Enumerable.Range(1, 6).Any(face => lower.Contains($"con {face}", StringComparison.Ordinal));
    }

    /// <summary>Each bettor's new money, all on one gate.</summary>
    private static SicboNewBets Bets(Dictionary<long, int> gateOf) =>
        new([.. gateOf.Select(pair => new SicboPlayerBets(pair.Key, new Dictionary<int, long> { [pair.Value] = 1_000 }))], new Dictionary<int, long>());

    /// <summary>A round's wins: each player's stake and what came back, on gate 3.</summary>
    private static SicboRoundWins Wins(IReadOnlyList<long> seated, Dictionary<long, (long Stake, long Returned)> played) =>
        new([3], new Dictionary<int, long>(), seated, played.ToDictionary(pair => pair.Key, pair => Played(pair.Key, (3, pair.Value.Stake, pair.Value.Returned))));

    private static SicboPlayerWins Played(long playerId, params (int Gate, long Stake, long Returned)[] gates) =>
        new(playerId, [.. gates.Select(gate => new SicboGateWin(gate.Gate, gate.Stake, gate.Returned))]);

    private static IConfiguration Configuration(params (string Key, string? Value)[] settings) =>
        new ConfigurationBuilder().AddInMemoryCollection(settings.Select(setting => new KeyValuePair<string, string?>(setting.Key, setting.Value))).Build();

    /// <summary>A line of the table as its history keeps it: the writer's id before ":::", its name, its avatar, the text.</summary>
    private sealed record Said(long BotId, string Name, string Avatar, string Text)
    {
        public bool IsEmotion => Text.StartsWith(SicboWire.EmotionPrefix, StringComparison.Ordinal);

        public int Emotion => int.Parse(Text[SicboWire.EmotionPrefix.Length..], CultureInfo.InvariantCulture);
    }

    /// <summary>One host's Sicbo table: its room, the bots of the roster (bot N is named "botNname"), the chatter.</summary>
    private sealed class Table
    {
        public Table(int bots, bool enabled = true, bool chat = true, int? perMinute = null)
        {
            var configuration = Configuration(
                (SicboBotOptions.EnabledKey, enabled ? "true" : "false"),
                (SicboBotOptions.ChatEnabledKey, chat ? "true" : "false"),
                (SicboBotOptions.ChatPerMinuteKey, perMinute?.ToString(CultureInfo.InvariantCulture)));
            Options = SicboBotOptions.FromConfiguration(configuration);
            Clock = new FakeTimeProvider(Evening);
            Roster = [.. Enumerable.Range(1, bots).Select(id => new SicboBot(id, $"bot{id}name"))];
            Crowd = new SicboCrowd(SicboVariants.TaiPhuGameId, Options, Calendar, CrowdUses.None);
            Crowd.Know(Roster);
            Room = new SicboRoom(new Cc30Clock(Clock), SicboVariants.TaiPhuGameId);
            Chatter = new SicboBotChatter(Room, Options, Clock, NullLogger.Instance, new Random(7));
        }

        public SicboBotOptions Options { get; }

        public FakeTimeProvider Clock { get; }

        public IReadOnlyList<SicboBot> Roster { get; }

        public SicboCrowd Crowd { get; }

        public SicboRoom Room { get; }

        public SicboBotChatter Chatter { get; }

        /// <summary>
        /// A round's guests as the virtual table seats them, in this order: <paramref name="bots"/> — all, the highest id
        /// first, by default. The first seven sit.
        /// </summary>
        public long[] Seat(IEnumerable<long>? bots = null)
        {
            var guests = (bots ?? Roster.Select(bot => bot.PlayerId).OrderDescending())
                .Select(id => new SicboGuest(id, $"bot{id}name", 50_000_000 + id))
                .ToList();
            Room.Seat(guests);
            return [.. Room.Seats().Select(seat => seat.PlayerId)];
        }

        /// <summary>A player's socket joins this host's table: a socket nobody sends for — what the table tells it, its history keeps.</summary>
        public void PlayerJoins()
        {
            var clock = new Cc30Clock(Clock);
            var services = new SicboServices(null!, null!, null!, Room, null!, null!, clock, null!, Clock);
            var socket = new Cc30Session(
                new Cc30Connection(null!, "socket-1", Clock, NullLogger.Instance),
                new Session(PlayerId, 1, "player1", "playershow1"),
                "token-1",
                new Cc30Services(null!, null!, clock, Clock, null!),
                [new SicboGame(services, NullLoggerFactory.Instance)],
                NullLogger.Instance);
            var session = new SicboSession(socket, services, NullLogger.Instance);
            Room.Join(session, new PlayerBalances(PlayerId, 1_000_000, 1, 0, 1));
        }

        /// <summary>
        /// One round as the narrator tells it, a tick every 250 ms: a <c>tbr</c> every 400 ms of its first half with
        /// <paramref name="bets"/>, its <c>pfe</c> with <paramref name="wins"/> at four fifths (<paramref name="paidTimes"/>
        /// times over, a tick apart).
        /// </summary>
        public void Round(long roundId, SicboNewBets? bets, SicboRoundWins? wins, TimeSpan? length = null, int paidTimes = 1, Action? afterTick = null)
        {
            var lasting = length ?? TimeSpan.FromSeconds(30);
            var lastBetting = TimeSpan.MinValue;
            var paid = 0;
            for (var at = TimeSpan.Zero; at < lasting; at += Tick)
            {
                if (bets is not null && at < lasting / 2 && (lastBetting == TimeSpan.MinValue || at - lastBetting >= SicboNarrator.BettingEvery))
                {
                    Chatter.Betting(roundId, bets);
                    lastBetting = at;
                }

                if (wins is not null && at >= lasting * 0.8 && paid < paidTimes)
                {
                    Chatter.Finished(roundId, wins);
                    paid++;
                }

                Chatter.Tick(roundId);
                afterTick?.Invoke();
                Clock.Advance(Tick);
            }
        }

        /// <summary>The table's lines, oldest first.</summary>
        public List<Said> Lines() =>
        [
            .. Room.ChatHistory().Select(node =>
            {
                var line = node!.AsObject();
                var content = line["content"]!.GetValue<string>();
                var separator = content.IndexOf(SicboWire.ChatIdSeparator, StringComparison.Ordinal);
                return new Said(
                    long.Parse(content[..separator], CultureInfo.InvariantCulture),
                    line["senderName"]!.GetValue<string>(),
                    line["av"]!.GetValue<string>(),
                    content[(separator + SicboWire.ChatIdSeparator.Length)..]);
            }),
        ];
    }
}
