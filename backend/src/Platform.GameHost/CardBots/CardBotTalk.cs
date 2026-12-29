using Platform.GameHost.Games.Bots;
using Platform.GameHost.Tables;

namespace Platform.GameHost.CardBots;

/// <summary>What a bot's seat sees of its table as it looks whether it has something to say.</summary>
/// <param name="InRound">The bot is dealt into a round being played.</param>
/// <param name="MyTurn">The table waits for the bot itself.</param>
/// <param name="Quiet">How long the table has told nothing but chat.</param>
internal readonly record struct CardTableMoment(bool InRound, bool MyTurn, TimeSpan Quiet);

/// <summary>
/// What the bots of a host's card tables say, and when (docs/THIET-KE-BOT-GAME-BAI.md §13; the owner, 2026-12-29). A table talks once a
/// person was dealt in there — bots alone keep silent, and the client shows a table's chat to nobody before its first deal —, about as many
/// lines an hour as the game's bot settings say (<c>chat_per_hour</c>, ONE table's; <c>chat_on</c> or <c>visible</c> off: none). A bot speaks
/// of what everybody there was told: that it won or lost, how much, how many rounds running, once the pages have shown it; that somebody won
/// a great deal; that a turn takes long, or nobody starts; it greets, answers a line it understands, says goodbye. Of a hand, never — not
/// its own, not one it was shown (rule 17, §4.9). Neither a line nor its form is said again while the last <see cref="LinesKept"/> and
/// <see cref="FormsKept"/> stand, on the whole host.
/// </summary>
/// <remarks>
/// It has no loop: each bot's seat asks for its bot's line as it goes round its own (<see cref="CardBotSeat"/>), and sends it as a page sends
/// one. Every member may be called from any thread; what it holds is behind one lock, and nothing under it waits.
/// </remarks>
/// <param name="knobs">The games' bot settings; null on a host without them.</param>
/// <param name="withoutKnobs">The lines an hour of a table while the host has no bot settings (tests, a developer's machine): 0 for none.</param>
/// <param name="refusal">The admin's chat ban of a player in a game, or null: a bot that is banned is silent.</param>
/// <param name="hourOf">The hour of an instant in the business calendar's zone.</param>
internal sealed class CardBotTalk(IBotKnobs? knobs, int withoutKnobs, Func<long, int, string?> refusal, Func<DateTimeOffset, int> hourOf, Random? draws = null)
{
    /// <summary>The configuration's line for <c>withoutKnobs</c>.</summary>
    public const string PerHourKey = "CardBots:ChatPerHour";

    /// <summary>A table's lines an hour where the game's bot settings say only that its chat is on.</summary>
    public const int DefaultPerHour = 90;

    /// <summary>How many of the last lines are not said again.</summary>
    public const int LinesKept = 60;

    /// <summary>How many of the last lines' forms are not used again: fewer than the lines — some talks have ten forms only.</summary>
    public const int FormsKept = 24;

    // The lines a table may save up while nobody speaks.
    private const double MostSaved = 3;
    private const int Draws = 14;

    // A great win or loss, in stakes: about one in ten of the winners' and of the losers' rounds (measured on Hitclub, 26–29 December 2026).
    private static readonly Dictionary<int, (double Won, double Lost)> Great = new()
    {
        [6] = (10, 8), [603] = (18, 8), [604] = (2.9, 2), [2001] = (30, 24), [2002] = (35, 25), [2004] = (19, 13), [2005] = (3.9, 3), [2007] = (5.5, 3), [2008] = (5.8, 5), [3001] = (3.5, 3),
    };

    private static readonly TimeSpan Breath = TimeSpan.FromMilliseconds(1_300);
    private static readonly TimeSpan HurryEvery = TimeSpan.FromSeconds(110);
    private static readonly TimeSpan NobodyStarts = TimeSpan.FromSeconds(12);

    private readonly Lock _gate = new();
    private readonly Random _random = draws ?? new Random();
    private readonly Dictionary<long, Room> _rooms = [];
    private readonly Queue<string> _lines = new();
    private readonly Queue<string> _forms = new();

    /// <summary>A bot sits down at a table: its voice there, until <see cref="Rise"/>. Beside people who play, it says hello.</summary>
    public Voice Sit(long playerId, int gameId, long stake, long tableId, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (!_rooms.TryGetValue(tableId, out var room))
            {
                _rooms[tableId] = room = new Room(tableId, gameId, stake);
            }

            var voice = new Voice(playerId, room);
            room.Voices.Add(voice);
            if (room.Peopled && Chance(0.6))
            {
                voice.Plan(new CardTopic(CardTalk.Arrive), now + Seconds(2, 9), TimeSpan.FromSeconds(15));
            }

            return voice;
        }
    }

    /// <summary>The bot is at the table no more.</summary>
    public void Rise(Voice voice)
    {
        ArgumentNullException.ThrowIfNull(voice);
        lock (_gate)
        {
            voice.Room.Voices.Remove(voice);
            if (voice.Room.Voices.Count == 0)
            {
                _rooms.Remove(voice.Room.TableId);
            }
        }
    }

    /// <summary>
    /// A round was dealt, or its result is on show, at the voice's table: every bot there is told, the first counts for all. What the bots will
    /// say of a result waits until the pages have shown it: Mậu Binh's takes half a minute, and nobody there knows its end before.
    /// </summary>
    public void See(Voice voice, TableRoundSeen seen, Func<long, bool> isBot, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(voice);
        ArgumentNullException.ThrowIfNull(seen);
        ArgumentNullException.ThrowIfNull(isBot);
        lock (_gate)
        {
            var room = voice.Room;
            if (room.Seen == (seen.RoundId, seen.ShownFor is not null))
            {
                return;
            }

            room.Seen = (seen.RoundId, seen.ShownFor is not null);
            if (seen.ShownFor is { } shown)
            {
                Ended(room, seen, shown, isBot, now);
            }
            else
            {
                Dealt(room, seen, isBot, now);
            }
        }
    }

    /// <summary>
    /// Somebody at the voice's table said <paramref name="line"/>: one of the bots there listens for all. A person is answered now and then, a
    /// bot seldom, and a line nobody understands not at all.
    /// </summary>
    public void Hear(Voice voice, long writer, bool byBot, string line, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(voice);
        ArgumentNullException.ThrowIfNull(line);
        lock (_gate)
        {
            var room = voice.Room;
            if (!ReferenceEquals(room.Voices.FirstOrDefault(), voice))
            {
                return;
            }

            // Who can write sees what is written: the client shuts both until its player's first deal.
            room.Peopled |= !byBot;
            if (!room.Peopled || PerHour(room.GameId) <= 0 || now - room.AnsweredAt < TimeSpan.FromSeconds(byBot ? 40 : 7)
                || CardBotLines.AnswerTo(line) is not { } answer || !Chance(byBot ? 0.15 * Eager(room, now) : 0.85))
            {
                return;
            }

            var able = room.Voices.Where(other => other.PlayerId != writer && other.Planned is null && now - other.SaidAt >= TimeSpan.FromSeconds(6)).ToList();
            if (able.Count > 0)
            {
                room.AnsweredAt = now;
                able[_random.Next(able.Count)].Plan(new CardTopic(answer), now + Seconds(1.8, 5), TimeSpan.FromSeconds(8));
            }
        }
    }

    /// <summary>What the bot says now, or null: asked by its seat each time round, while a person sits at the table.</summary>
    public string? Next(Voice voice, CardTableMoment moment, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(voice);
        lock (_gate)
        {
            var room = voice.Room;
            if (!room.Peopled || PerHour(room.GameId) <= 0)
            {
                voice.Planned = null;
                return null;
            }

            if (now - room.SaidAt < Breath)
            {
                return null;
            }

            if (voice.Planned is { } plan)
            {
                if (now < plan.At)
                {
                    return null;
                }

                voice.Planned = null;
                return now > plan.Until ? null : Say(voice, plan.Topic, now);
            }

            if (now < voice.RestsUntil)
            {
                return null;
            }

            // Somebody takes long, or nobody starts: said of it once in a while, whatever the pace.
            var slow = moment.InRound && !moment.MyTurn && moment.Quiet >= CardBotLines.Of(room.GameId).Slow;
            var idle = !moment.InRound && moment.Quiet >= NobodyStarts && now >= room.ShownUntil + NobodyStarts;
            if ((slow || idle) && now - room.HurriedAt >= HurryEvery)
            {
                room.HurriedAt = now;
                if (Chance(0.55 * Eager(room, now)))
                {
                    return Say(voice, new CardTopic(slow ? CardTalk.Hurry : CardTalk.Begin), now);
                }
            }

            if (now < room.NextAt || Owed(room, now) < room.Waits)
            {
                return null;
            }

            if (!Chance(voice.Talkative))
            {
                // It leaves the word to another.
                room.NextAt = now + Seconds(0.4, 1.6);
                return null;
            }

            return Say(voice, new CardTopic(CardTalk.Idle), now);
        }
    }

    /// <summary>What the bot says as it leaves a table people play at, half the time; null for nothing.</summary>
    public string? Goodbye(Voice voice, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(voice);
        lock (_gate)
        {
            return voice.Room.Peopled && PerHour(voice.Room.GameId) > 0 && now - voice.SaidAt >= TimeSpan.FromSeconds(5) && Chance(0.5) ? Say(voice, new CardTopic(CardTalk.Leave), now) : null;
        }
    }

    private void Dealt(Room room, TableRoundSeen seen, Func<long, bool> isBot, DateTimeOffset now)
    {
        var people = seen.Seats.Where(seat => !isBot(seat.PlayerId)).Select(seat => seat.PlayerId).ToList();
        if (people.Count == 0)
        {
            // Bots alone, a round staged for whoever comes: nobody is there to be talked to, and who comes next is new.
            room.Peopled = false;
            room.Met.Clear();
            return;
        }

        if (!room.Peopled)
        {
            room.Peopled = true;
            room.NextAt = now + Seconds(8, 30);
        }

        if (people.Exists(person => room.Met.Add(person)) && PerHour(room.GameId) > 0)
        {
            var at = now + Seconds(3, 8);
            foreach (var voice in Shuffled(room.Voices).Take(1 + _random.Next(2)))
            {
                voice.Plan(new CardTopic(CardTalk.Welcome), at, TimeSpan.FromSeconds(20));
                at += Seconds(2, 8);
            }
        }
    }

    private void Ended(Room room, TableRoundSeen seen, TimeSpan shown, Func<long, bool> isBot, DateTimeOffset now)
    {
        room.ShownUntil = now + shown;
        var nets = seen.Seats.ToDictionary(seat => seat.PlayerId, seat => seat.Net);
        var great = Great.GetValueOrDefault(room.GameId, (Won: 10, Lost: 10));
        bool WonGreat(long net) => net >= great.Won * room.Stake;
        bool LostGreat(long net) => -net >= great.Lost * room.Stake;

        var said = new List<(Voice Voice, CardTopic Topic, double Chance)>();
        foreach (var voice in room.Voices)
        {
            if (!nets.TryGetValue(voice.PlayerId, out var net) || net == 0)
            {
                continue;
            }

            var before = voice.Run;
            voice.Run = net > 0 ? Math.Max(before, 0) + 1 : Math.Min(before, 0) - 1;
            var run = Math.Abs(voice.Run);
            said.Add(net > 0
                ? WonGreat(net) ? (voice, new CardTopic(CardTalk.WonBig, net), 0.95)
                    : run >= 3 ? (voice, new CardTopic(CardTalk.WonRun, net, run), 0.8)
                    : before <= -3 ? (voice, new CardTopic(CardTalk.WonAtLast, net), 0.85)
                    : (voice, new CardTopic(CardTalk.Won, net), 0.55)
                : LostGreat(net) ? (voice, new CardTopic(CardTalk.LostBig, -net), 0.8)
                    : run >= 3 ? (voice, new CardTopic(CardTalk.LostRun, -net, run), 0.7)
                    : (voice, new CardTopic(CardTalk.Lost, -net), 0.45));
        }

        if (!room.Peopled || PerHour(room.GameId) <= 0)
        {
            return;
        }

        // The pages have shown the end of it a little before the table stops showing it.
        var at = now + (shown > TimeSpan.FromSeconds(4) ? shown - TimeSpan.FromSeconds(2) : shown / 2);
        var left = room.Voices.Count >= 4 ? 3 : 2;
        var eager = Eager(room, now);
        foreach (var (voice, topic, chance) in Shuffled(said))
        {
            if (left > 0 && voice.Planned is null && now - voice.SaidAt >= TimeSpan.FromSeconds(8) && Chance(chance * (0.4 + (0.6 * voice.Talkative)) * eager))
            {
                at += Seconds(0.4, 4);
                voice.Plan(topic, at, TimeSpan.FromSeconds(10));
                left--;
            }
        }

        // Somebody's great round, said to them by a bot that has nothing of its own to say.
        if (seen.Seats.Where(seat => WonGreat(seat.Net)).Select(seat => (long?)seat.PlayerId).FirstOrDefault() is { } winner)
        {
            Remark(room, winner, CardTalk.Cheer, (isBot(winner) ? 0.35 : 0.7) * eager, at);
        }
        else if (seen.Seats.Where(seat => LostGreat(seat.Net) && !isBot(seat.PlayerId)).Select(seat => (long?)seat.PlayerId).FirstOrDefault() is { } loser)
        {
            Remark(room, loser, CardTalk.Comfort, 0.3 * eager, at);
        }
    }

    private void Remark(Room room, long to, CardTalk talk, double chance, DateTimeOffset at)
    {
        if (Chance(chance) && Shuffled(room.Voices).FirstOrDefault(voice => voice.PlayerId != to && voice.Planned is null) is { } voice)
        {
            voice.Plan(new CardTopic(talk), at + Seconds(1.5, 5), TimeSpan.FromSeconds(10));
        }
    }

    // Under _gate: the bot's words on the topic, none of them said lately; null when it is banned from the chat, or has nothing new to say.
    private string? Say(Voice voice, CardTopic topic, DateTimeOffset now)
    {
        var room = voice.Room;
        if (refusal(voice.PlayerId, room.GameId) is not null)
        {
            voice.RestsUntil = now + TimeSpan.FromMinutes(1);
            return null;
        }

        for (var draw = 0; draw < Draws; draw++)
        {
            if (CardBotLines.Compose(topic, room.GameId, voice.Hand, hourOf(now), _random) is not { } line || _forms.Contains(line.Form)
                || ChatHand.KeyOf(line.Text) is var key && _lines.Contains(key))
            {
                continue;
            }

            Keep(_lines, key, LinesKept);
            Keep(_forms, line.Form, FormsKept);
            room.SaidAt = voice.SaidAt = now;
            room.Owed = Owed(room, now) - 1;

            // As unevenly as people come to speak: the next word of nothing in particular waits for a line owed, or two, or hardly for one.
            room.Waits = Math.Clamp(-Math.Log(1 - _random.NextDouble()), 0.2, MostSaved - 0.5);
            room.NextAt = now + Seconds(5, 12);
            voice.RestsUntil = now + Seconds(20, 45);
            return line.Text;
        }

        room.NextAt = now + Seconds(5, 10);
        return null;
    }

    private int PerHour(int gameId) => knobs?.Now((short)gameId) is not { } set ? withoutKnobs : set is { Visible: true, ChatOn: true } ? set.ChatPerHour ?? DefaultPerHour : 0;

    /// <summary>
    /// The lines the table's pace owes it by now (below zero: how far it is ahead). They come in as the game's settings say, fewer where only
    /// one or two bots sit; every line said takes one; no more than <see cref="MostSaved"/> are saved up. So a table keeps its number whatever
    /// its game gives it to talk about: a round every twenty seconds, or every two minutes.
    /// </summary>
    private double Owed(Room room, DateTimeOffset now)
    {
        room.Owed = Math.Min(MostSaved, room.Owed + ((now - room.CountedAt).TotalHours * PerHour(room.GameId) * Math.Clamp(room.Voices.Count, 1, 3) / 3));
        room.CountedAt = now;
        return room.Owed;
    }

    /// <summary>How readily a bot speaks of what happens at its table: as written below while a line is owed, less the further the table is ahead of its pace.</summary>
    private double Eager(Room room, DateTimeOffset now) => Math.Clamp((Owed(room, now) + 1) / 2, 0, 1);

    private bool Chance(double chance) => _random.NextDouble() < chance;

    private TimeSpan Seconds(double least, double most) => TimeSpan.FromSeconds(least + ((most - least) * _random.NextDouble()));

    private List<T> Shuffled<T>(IEnumerable<T> items) => [.. items.OrderBy(_ => _random.Next())];

    private static void Keep(Queue<string> kept, string entry, int most)
    {
        kept.Enqueue(entry);
        while (kept.Count > most)
        {
            kept.Dequeue();
        }
    }

    /// <summary>One table's talk. Under <see cref="_gate"/>.</summary>
    internal sealed class Room(long tableId, int gameId, long stake)
    {
        public long TableId => tableId;

        public int GameId => gameId;

        public long Stake => stake;

        /// <summary>The bots that sit there now; the first listens for all.</summary>
        public List<Voice> Voices { get; } = [];

        /// <summary>A person was dealt in, or spoke, since bots last played there alone.</summary>
        public bool Peopled { get; set; }

        /// <summary>The people the bots have greeted.</summary>
        public HashSet<long> Met { get; } = [];

        /// <summary>The last round heard of, and whether its end was: told by every bot there, taken from the first.</summary>
        public (long Round, bool Ended) Seen { get; set; }

        /// <summary>Until when the pages show the last result.</summary>
        public DateTimeOffset ShownUntil { get; set; }

        /// <summary>The lines its pace owes it, as of <see cref="CountedAt"/> (<see cref="CardBotTalk.Owed"/>).</summary>
        public double Owed { get; set; }

        public DateTimeOffset CountedAt { get; set; }

        /// <summary>Somebody next speaks of nothing in particular once so many lines are owed, and not before <see cref="NextAt"/>.</summary>
        public double Waits { get; set; } = 1;

        public DateTimeOffset NextAt { get; set; }

        public DateTimeOffset SaidAt { get; set; }

        public DateTimeOffset HurriedAt { get; set; }

        public DateTimeOffset AnsweredAt { get; set; }
    }

    /// <summary>One bot's voice at its table, from its join to its leave. Under <see cref="_gate"/> but for <see cref="DueAt"/>.</summary>
    internal sealed class Voice
    {
        private long _dueAt = long.MaxValue;

        internal Voice(long playerId, Room room)
        {
            PlayerId = playerId;
            Room = room;
            Hand = ChatHand.Of(playerId);

            // From its id, as its hand: some hardly ever speak, some all the time.
            Talkative = 0.25 + (0.75 * (BotPresence.Mix((ulong)playerId ^ 0xCA2D_7A1CUL) % 1000 / 1000.0));
        }

        public long PlayerId { get; }

        internal Room Room { get; }

        internal ChatHand Hand { get; }

        internal double Talkative { get; }

        /// <summary>Its last rounds of one kind: won so many running (above zero), or lost (below).</summary>
        internal int Run { get; set; }

        internal DateTimeOffset SaidAt { get; set; }

        internal DateTimeOffset RestsUntil { get; set; }

        internal (CardTopic Topic, DateTimeOffset At, DateTimeOffset Until)? Planned
        {
            get;
            set
            {
                field = value;
                Volatile.Write(ref _dueAt, value?.At.UtcTicks ?? long.MaxValue);
            }
        }

        /// <summary>When the bot has something to say, for a seat that would sleep past it; null for nothing planned. Any thread.</summary>
        public DateTimeOffset? DueAt => Volatile.Read(ref _dueAt) is var due && due == long.MaxValue ? null : new DateTimeOffset(due, TimeSpan.Zero);

        internal void Plan(CardTopic topic, DateTimeOffset at, TimeSpan patience) => Planned = (topic, at, at + patience);
    }
}
