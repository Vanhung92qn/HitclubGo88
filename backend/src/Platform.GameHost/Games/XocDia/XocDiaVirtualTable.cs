using Games.XocDia;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.XocDia;

namespace Platform.GameHost.Games.XocDia;

/// <summary>What the virtual table showed bet in a room, at once or over a round: the guests' clicks under their ids, the crowd's money by gate.</summary>
internal sealed record XocDiaShownBets(IReadOnlyList<PlacedBet> Guests, IReadOnlyDictionary<int, long> Crowd)
{
    public static readonly XocDiaShownBets None = new([], new Dictionary<int, long>());
}

/// <summary>A guest in a room as players see it: the bot, and its money now.</summary>
internal readonly record struct XocDiaGuestMoney(XocDiaGuest Guest, long Money);

/// <summary>
/// A version's virtual table (Tứ Linh's first: owner, 2026-10-15, "bàn ảo như Sicbo", docs/THIET-KE-XOC-DIA.md §4.12): Sicbo's
/// (<see cref="Sicbo.SicboVirtualTable"/>) in each room of the version — its rooms by index, its game's crowd names, its numbers,
/// its salts: a version's, never another's (owner, 2026-10-17: the two versions are independent). A house game — no player's
/// payout depends on anybody else's money — so what the others bet is something a player can only see, never check: the table
/// shows it without writing it. No bet, no row, no ledger entry, no money. Each round, drawn when this host first sees it: crowd
/// names the version's game holds as the room's guests (<see cref="GuestsAt"/>: a name in one place at a time; the room's seat
/// names among them), the room's richest seated — a player or a guest alike — the guests among them clicking under their ids,
/// and a crowd's money on every gate the room shows (<see cref="Plan"/>). Their bets are told merged with the players' in the
/// frames the narrator tells, settled with the round's own coins through the game's rules and told with the players' wins.
/// <para>
/// A guest's money is this host's alone, in memory from round to round while it stays in the room: drawn from its id and the
/// room when it comes (<see cref="SeatNameMoneyOf"/>, <see cref="StandingMoneyOf"/>), then down by its clicks and up by its wins,
/// within the room's bounds. It reaches the frames and nothing else: no balance, history, ranking or wallet of anybody holds it.
/// </para>
/// The version's narrator's loop is its one caller.
/// </summary>
internal abstract class XocDiaVirtualTable
{
    /// <summary>The least fullness a round's crowd is drawn with: the audience's day never goes this low (~28 % of its peak).</summary>
    public const double LeastFullness = 0.05;

    /// <summary>The draws of a guest's money before the last is cut to the band: sixteen misses in a row are rarer than one in a billion.</summary>
    private const ulong Draws = 16;

    private readonly long _gameId;
    private readonly int _seats;
    private readonly CrowdTimeline _uses;
    private readonly bool _enabled;
    private readonly BusinessCalendar _calendar;
    private readonly IBotKnobs? _knobs;
    private readonly Room[] _rooms;
    private IReadOnlyList<CrowdIdentity> _identities = [];
    private Dictionary<long, string> _names = [];
    private (DateTimeOffset At, IReadOnlyList<XocDiaRoomGuests> Guests)? _drawn;

    /// <param name="gameId">The version's game: its crowd names (<c>Crowd:Uses:{gameId}</c>) and its audience.</param>
    /// <param name="rooms">The version's rooms, by index 0 to <paramref name="rooms"/> − 1.</param>
    /// <param name="seats">The seats a room shows beside its player's own: the richest sit.</param>
    /// <param name="enabled">
    /// Whether the rooms have guests and a crowd: off — or no crowd name set aside for the game (<see cref="CrowdUses"/>) —
    /// every room is only its players.
    /// </param>
    /// <param name="uses">What each game takes of the crowd's names (<see cref="CrowdNames"/>): the game's are its guests.</param>
    /// <param name="calendar">The business calendar: the audience's day, and the names' business day.</param>
    /// <param name="knobs">
    /// The game's bot settings in force (docs/THIET-KE-QUAN-LY-BOT.md §3.2–3.3): the audience's peak and day, the share of seated guests that
    /// click; where they say nothing, the code's.
    /// </param>
    protected XocDiaVirtualTable(long gameId, int rooms, int seats, bool enabled, CrowdTimeline uses, BusinessCalendar calendar, IBotKnobs? knobs = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(rooms, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(seats);
        ArgumentNullException.ThrowIfNull(uses);
        ArgumentNullException.ThrowIfNull(calendar);
        _gameId = gameId;
        _seats = seats;
        _uses = uses;
        _calendar = calendar;
        _rooms = [.. Enumerable.Range(0, rooms).Select(_ => new Room())];
        _enabled = enabled;
        _knobs = knobs;
    }

    // The switch, and whether the newest bot settings give the table names: read at each use, as the settings change live.
    public bool Enabled => _enabled && _uses.Of(_gameId) is { } use && (use.Seats.Size > 0 || use.Guests.Size > 0);

    /// <summary>The crowd's names — players of kind 3 that are no game's pool — as the narrator last read them.</summary>
    public void Roster(IReadOnlyList<XocDiaCrowdName> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        _identities = [.. names.Select(name => new CrowdIdentity(name.Id, name.CreatedAt))];
        _names = names.ToDictionary(name => name.Id, name => name.DisplayName);
        _drawn = null;
    }

    /// <summary>The game's audience at <paramref name="at"/>, a count only (<see cref="BotAudience"/>): 0 while off.</summary>
    public int Audience(DateTimeOffset at) => Enabled ? BotAudience.Count(_gameId, at, _calendar.TimeZone, Knobs()) : 0;

    /// <summary>
    /// A new round of <paramref name="room"/>: drawn, its guests — the crowd's names the game holds at the opening, in the room
    /// for their stay (<see cref="GuestsAt"/>) — and what its frames bet by <paramref name="now"/> counted without being told: a
    /// host that first sees a round in its middle tells only what comes after, as of the players' bets. Off, the room has no
    /// guest. Begun again — the narrator's step failed after it began the round — the round stands as drawn and counted.
    /// <para>
    /// A guest keeps its money while it stays in the room as what it was — a seat name or a standing guest — and comes with
    /// its own (<see cref="SeatNameMoneyOf"/>, <see cref="StandingMoneyOf"/>) when it was not. The seats' richest of the room
    /// sit, a player of <paramref name="players"/> (this host's, with their money now) or a guest alike: the guests among them
    /// click, never below the richest player or guest left standing, nor below the room's seats.
    /// </para>
    /// </summary>
    public void Begin(int room, XocDiaRoundRecord round, DateTimeOffset now, IReadOnlyCollection<XocDiaPerson> players)
    {
        ArgumentNullException.ThrowIfNull(round);
        ArgumentNullException.ThrowIfNull(players);
        var state = _rooms[room];
        if (state.Plan?.RoundId != round.Id)
        {
            state.Plan = null;
            state.Seated = 0;
            state.Counted = 0;
            state.Crowd.Clear();
            state.Clicks.Clear();
            var stayed = new Dictionary<long, long>(state.Money);
            var wereCandidates = new HashSet<long>(state.Candidates);
            state.Money.Clear();
            state.Candidates.Clear();
            if (!Enabled)
            {
                return;
            }

            var opens = round.Times.Opens;
            var knobs = Knobs();
            var fullness = Math.Max(LeastFullness, BotAudience.Fullness(_gameId, opens, _calendar.TimeZone, knobs));
            var drawn = DrawnAt(opens)[room];
            var guests = new List<XocDiaGuest>(drawn.Candidates.Count + drawn.Standing.Count);
            foreach (var id in drawn.Candidates)
            {
                state.Money[id] = wereCandidates.Contains(id) && stayed.TryGetValue(id, out var money) ? money : SeatNameMoneyOf(room, id);
                state.Candidates.Add(id);
                guests.Add(new XocDiaGuest(id, _names[id]));
            }

            foreach (var id in drawn.Standing)
            {
                state.Money[id] = !wereCandidates.Contains(id) && stayed.TryGetValue(id, out var money) ? money : StandingMoneyOf(room, id);
                guests.Add(new XocDiaGuest(id, _names[id]));
            }

            // The room's richest sit, a player or a guest alike: the guests among them click, the players outside them stand.
            List<XocDiaPerson> seated =
            [
                .. players.Concat(guests.Select(guest => new XocDiaPerson(guest.PlayerId, guest.DisplayName, state.Money[guest.PlayerId])))
                    .Order(XocDiaPerson.Richest)
                    .Take(_seats),
            ];
            var standing = players.Where(player => !seated.Any(person => person.PlayerId == player.PlayerId)).Select(player => player.Money).DefaultIfEmpty(0).Max();
            state.Seated = Math.Min(seated.Count(person => state.Money.ContainsKey(person.PlayerId)), guests.Count);
            state.Plan = Plan(
                room,
                round.Id,
                round.Times.Closes - round.Times.BettingStarts,
                guests,
                fullness,
                state.Seated,
                standing,
                guestId => state.Money[guestId],
                knobs?.BetPercent ?? XocDiaVirtualRhythm.SeatBetChance);
        }

        Count(state, DueBy(state, round, now));
    }

    /// <summary>The guests in <paramref name="room"/> now, the richest first (ties: the lower id): who sits, who stands.</summary>
    public IReadOnlyList<XocDiaGuestMoney> Guests(int room)
    {
        var state = _rooms[room];
        return state.Plan is not { } plan
            ? []
            : [.. plan.Guests.Select(guest => new XocDiaGuestMoney(guest, state.Money[guest.PlayerId]))
                .OrderByDescending(guest => guest.Money).ThenBy(guest => guest.Guest.PlayerId)];
    }

    /// <summary>The frames of round <paramref name="round"/> over by <paramref name="now"/> and not told yet: told now.</summary>
    public XocDiaShownBets Take(int room, XocDiaRoundRecord round, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(round);
        var state = _rooms[room];
        return state.Plan?.RoundId == round.Id ? Count(state, DueBy(state, round, now)) : XocDiaShownBets.None;
    }

    /// <summary>Betting is over: every frame of the round counted, told or not.</summary>
    public XocDiaShownBets Close(int room, long roundId)
    {
        var state = _rooms[room];
        return state.Plan is { } plan && plan.RoundId == roundId ? Count(state, plan.Frames.Count) : XocDiaShownBets.None;
    }

    /// <summary>The room's money by gate: the players' (<paramref name="players"/>, read) and what the virtual table counted.</summary>
    public IReadOnlyDictionary<int, long> Totals(int room, IReadOnlyDictionary<int, long> players)
    {
        ArgumentNullException.ThrowIfNull(players);
        var state = _rooms[room];
        if (state.Crowd.Count == 0 && state.Clicks.Count == 0)
        {
            return players;
        }

        var totals = new Dictionary<int, long>(players);
        foreach (var (gate, amount) in state.Crowd)
        {
            totals[gate] = totals.GetValueOrDefault(gate) + amount;
        }

        foreach (var click in state.Clicks)
        {
            totals[click.GateId] = totals.GetValueOrDefault(click.GateId) + click.Amount;
        }

        return totals;
    }

    /// <summary>The guests' clicks of round <paramref name="roundId"/> counted so far, by guest and gate: what a snapshot shows of the seats.</summary>
    public IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>> Stakes(int room, long roundId)
    {
        var state = _rooms[room];
        return state.Plan?.RoundId != roundId
            ? new Dictionary<long, IReadOnlyDictionary<int, long>>()
            : state.Clicks.GroupBy(click => click.PlayerId).ToDictionary(
                guest => guest.Key,
                guest => (IReadOnlyDictionary<int, long>)guest.GroupBy(click => click.GateId).ToDictionary(gate => gate.Key, gate => gate.Sum(click => click.Amount)));
    }

    /// <summary>
    /// Round <paramref name="round"/> is paid: each guest that clicked gets back what its clicks won on the round's own coins
    /// (<see cref="RoundRules.Settle"/>, the settlement's rules), up to the room's top. Once a round: the guests' outcomes, for
    /// the payout's frame — none the second time.
    /// </summary>
    public IReadOnlyList<PlayerOutcome> Paid(int room, XocDiaRoundRecord round)
    {
        ArgumentNullException.ThrowIfNull(round);
        var state = _rooms[room];
        if (state.Plan?.RoundId != round.Id || state.Returned == round.Id)
        {
            return [];
        }

        state.Returned = round.Id;
        if (state.Clicks.Count == 0)
        {
            return [];
        }

        var outcome = RoundRules.Settle(state.Clicks, round.Draw.Coins);
        foreach (var guest in outcome.Players)
        {
            Move(room, state, guest.PlayerId, guest.Returned);
        }

        return outcome.Players;
    }

    /// <summary>Round <paramref name="roundId"/> was refunded: each guest gets its stakes back. Once a round.</summary>
    public void Refunded(int room, long roundId)
    {
        var state = _rooms[room];
        if (state.Plan?.RoundId != roundId || state.Returned == roundId)
        {
            return;
        }

        state.Returned = roundId;
        foreach (var guest in state.Clicks.GroupBy(click => click.PlayerId))
        {
            Move(room, state, guest.Key, guest.Sum(click => click.Amount));
        }
    }

    /// <summary>
    /// Everything round <paramref name="roundId"/>'s plan bets in <paramref name="room"/>, told or not — its guests' clicks
    /// and its crowd's money by gate — with the guests who stand (they sit at no seat: the crowd is theirs to be named by) and
    /// every guest's name: what a jackpot is shared to the names of (<see cref="SevenGates.XocDiaSevenGatesJackpotNames"/>). Nothing when the
    /// room has no plan of that round. (Sunwin's Tứ Linh's, copied.)
    /// </summary>
    public XocDiaPlannedBets Planned(int room, long roundId)
    {
        var state = _rooms[room];
        if (state.Plan is not { } plan || plan.RoundId != roundId)
        {
            return XocDiaPlannedBets.None;
        }

        var crowd = new Dictionary<int, long>();
        var clicks = new List<PlacedBet>();
        foreach (var frame in plan.Frames)
        {
            foreach (var (gate, amount) in frame.Crowd)
            {
                crowd[gate] = crowd.GetValueOrDefault(gate) + amount;
            }

            clicks.AddRange(frame.Guests);
        }

        return new XocDiaPlannedBets(clicks, crowd, [.. plan.Guests.Skip(state.Seated)], plan.Guests.ToDictionary(guest => guest.PlayerId, guest => guest.DisplayName));
    }

    /// <summary>
    /// A jackpot's share to a guest of round <paramref name="roundId"/> in <paramref name="room"/>: added to its money, up to the room's
    /// top, as its wins are — shown, never paid. Nothing when the room has moved past the round or the guest is gone.
    /// </summary>
    public void Credit(int room, long roundId, long guestId, long amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        var state = _rooms[room];
        if (state.Plan?.RoundId == roundId)
        {
            Move(room, state, guestId, amount);
        }
    }

    /// <summary>A guest's money in <paramref name="room"/> now; null when it is not there.</summary>
    public long? MoneyOf(int room, long guestId) => _rooms[room].Money.TryGetValue(guestId, out var money) ? money : null;

    /// <summary>The numbers of <paramref name="room"/>: its top (<see cref="XocDiaRoomShape.MostMoney"/>) bounds a guest's wins.</summary>
    protected abstract XocDiaRoomShape ShapeOf(int room);

    /// <summary>The money one of <paramref name="room"/>'s seat names comes with, drawn from its id.</summary>
    protected abstract long SeatNameMoneyOf(int room, long nameId);

    /// <summary>The money a standing guest comes to <paramref name="room"/> with, drawn from its id.</summary>
    protected abstract long StandingMoneyOf(int room, long nameId);

    /// <summary>The guests of every room, by index, in the round that opens at <paramref name="opens"/> — the version's own placement.</summary>
    protected abstract IReadOnlyList<XocDiaRoomGuests> GuestsAt(DateTimeOffset opens, IReadOnlyList<CrowdIdentity> identities, CrowdTimeline uses, BusinessCalendar calendar);

    /// <summary>
    /// Round <paramref name="roundId"/> of <paramref name="room"/> as the version draws it (<see cref="XocDiaVirtualPlan.ForRound"/>
    /// with the version's shape, gates, chips, salts and frame), over a betting time of <paramref name="window"/>.
    /// </summary>
    protected abstract XocDiaVirtualRound Plan(
        int room,
        long roundId,
        TimeSpan window,
        IReadOnlyList<XocDiaGuest> guests,
        double fullness,
        int seats,
        long standingPlayersMoney,
        Func<long, long> moneyOf,
        int seatBetChance);

    private Platform.Infrastructure.Bots.BotGameSettings? Knobs() => _knobs?.Now((short)_gameId);

    /// <summary>
    /// Log-normal around <paramref name="median"/> from two uniforms of the name's hashes (a standard normal by Box–Muller), in
    /// whole <paramref name="unit"/>s, within [<paramref name="least"/>, <paramref name="most"/>]: a draw outside is drawn again —
    /// another pair of hashes — not cut to the edge, so that no sum heaps on a bound (docs/THIET-KE-BOT-CHUNG.md §3.1, check 7:
    /// the seats spread as on a live table). After so many draws, cut.
    /// </summary>
    protected static long Drawn(long nameId, ulong salt, ulong angleSalt, long median, double spread, long least, long most, long unit)
    {
        double drawn = median;
        for (var draw = 0UL; draw < Draws; draw++)
        {
            var radius = Math.Sqrt(-2 * Math.Log(1 - Uniform(((ulong)nameId ^ salt) + (draw * 0x9E3779B97F4A7C15UL))));
            var normal = radius * Math.Cos(2 * Math.PI * Uniform(((ulong)nameId ^ angleSalt) + (draw * 0x9E3779B97F4A7C15UL)));
            drawn = Math.Round(median * Math.Exp(spread * normal) / unit) * unit;
            if (drawn >= least && drawn <= most)
            {
                break;
            }
        }

        return (long)Math.Clamp(drawn, least, most);
    }

    // A uniform draw in [0, 1) from a hash of `value`: its top 53 bits.
    private static double Uniform(ulong value) => (BotPresence.Mix(BotPresence.Mix(value)) >> 11) * (1.0 / (1UL << 53));

    // Money back to a guest, the room's top at the most.
    private void Move(int room, Room state, long guestId, long amount)
    {
        if (state.Money.TryGetValue(guestId, out var money))
        {
            state.Money[guestId] = Math.Min(ShapeOf(room).MostMoney, money + amount);
        }
    }

    // The frames over by `now`: frame k is over k + 1 frames after betting opened.
    private static int DueBy(Room state, XocDiaRoundRecord round, DateTimeOffset now) =>
        state.Plan is not { } plan ? 0 : (int)Math.Clamp(Math.Floor((now - round.Times.BettingStarts) / plan.Frame), 0, plan.Frames.Count);

    // Counts the frames up to `upTo`: their money into the totals and the clicks, the guests' clicks out of their money.
    private static XocDiaShownBets Count(Room state, int upTo)
    {
        if (state.Plan is not { } plan || upTo <= state.Counted)
        {
            return XocDiaShownBets.None;
        }

        var crowdNow = new Dictionary<int, long>();
        var clicksNow = new List<PlacedBet>();
        for (; state.Counted < upTo; state.Counted++)
        {
            var frame = plan.Frames[state.Counted];
            foreach (var (gate, amount) in frame.Crowd)
            {
                crowdNow[gate] = crowdNow.GetValueOrDefault(gate) + amount;
                state.Crowd[gate] = state.Crowd.GetValueOrDefault(gate) + amount;
            }

            clicksNow.AddRange(frame.Guests);
        }

        state.Clicks.AddRange(clicksNow);
        foreach (var guest in clicksNow.GroupBy(click => click.PlayerId))
        {
            state.Money[guest.Key] -= guest.Sum(click => click.Amount);
        }

        return new XocDiaShownBets(clicksNow, crowdNow);
    }

    // Every room's guests at an opening, worked out once: the rooms open their rounds together.
    private IReadOnlyList<XocDiaRoomGuests> DrawnAt(DateTimeOffset opens)
    {
        if (_drawn is not { } drawn || drawn.At != opens)
        {
            drawn = (opens, GuestsAt(opens, _identities, _uses, _calendar));
            _drawn = drawn;
        }

        return drawn.Guests;
    }

    /// <summary>A room's virtual table: its guests' money — which of them are its seat names — its round as drawn, and what of it is counted.</summary>
    private sealed class Room
    {
        public Dictionary<long, long> Money { get; } = [];

        public HashSet<long> Candidates { get; } = [];

        public Dictionary<int, long> Crowd { get; } = [];

        public List<PlacedBet> Clicks { get; } = [];

        public XocDiaVirtualRound? Plan { get; set; }

        /// <summary>How many of the plan's guests sit — its richest: those who click; the others stand.</summary>
        public int Seated { get; set; }

        public int Counted { get; set; }

        public long Returned { get; set; }
    }
}
