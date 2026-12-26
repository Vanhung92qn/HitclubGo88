using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Protocol.Live;

namespace Platform.GameHost.Games.Live.GenerationB;

/// <summary>
/// How the guests of one gen-B Live game's virtual table play and talk: the gates they bet and how often each, how many gates one bets in a
/// round, the gates it never holds together, and its words (<see cref="ILiveGenerationBVoice"/>).
/// </summary>
/// <param name="BotsSection">The game's bot switch, <c>&lt;section&gt;:Enabled</c>: the compose master of docs/THIET-KE-QUAN-LY-BOT.md §16.2.</param>
/// <param name="Gates">The rules' gates and their weights: a proposal, never measured on the dealer's own table.</param>
/// <param name="MostGates">The most gates a guest bets in a round.</param>
/// <param name="Opposites">Two gates a guest never bets in the same round.</param>
/// <param name="Voice">What the guests say.</param>
internal sealed record LiveGenerationBGuestHabits(
    string BotsSection,
    IReadOnlyList<(short Gate, int Weight)> Gates,
    int MostGates,
    (short One, short Other) Opposites,
    ILiveGenerationBVoice Voice);

/// <summary>One chip a guest is shown putting down: a gate, an amount, when after our betting opened — never a bet, a row or a ledger entry.</summary>
internal readonly record struct LiveGenerationBGuestBet(long PlayerId, short Gate, long Amount, TimeSpan At);

/// <summary>A round of the virtual table: the guests it was drawn for and their chips, in the order they go down.</summary>
internal sealed record LiveGenerationBGuestRound(long SessionId, IReadOnlyList<LiveGenerationBPlayer> Guests, IReadOnlyList<LiveGenerationBGuestBet> Bets);

/// <summary>
/// Draws a round of a gen-B Live virtual table. Pure: the same Dealer round and guests give the same round on every host — its draws are seeded
/// by the round's number and the guest (<see cref="Random"/>: no money depends on them) — and it takes neither the result nor anyone's bet. Most
/// guests bet once, later rather than earlier; every chip is down by <see cref="LastShare"/> of our betting time, none after our close.
/// </summary>
internal static class LiveGenerationBGuestPlan
{
    /// <summary>How many of the guests at the table bet in a round, per cent, without bot settings (their <c>bet_percent</c> otherwise).</summary>
    public const int BetPercent = 90;

    /// <summary>The share of the betting time every chip is down by.</summary>
    public const double LastShare = 0.9;

    private const ulong BetSalt = 0x2305_2306_0000_0001UL;

    private static readonly (long Value, int Weight)[] Chips =
        [(10_000, 600), (50_000, 220), (100_000, 120), (500_000, 40), (1_000_000, 15), (5_000_000, 5)];

    private static readonly (int Value, int Weight)[] Entries = [(1, 55), (2, 30), (3, 15)];

    /// <summary>The chips of Dealer round <paramref name="sessionId"/> over our betting <paramref name="window"/>.</summary>
    public static LiveGenerationBGuestRound ForRound(
        LiveGenerationBGuestHabits habits, long sessionId, TimeSpan window, IReadOnlyList<LiveGenerationBPlayer> guests, int betPercent = BetPercent)
    {
        ArgumentNullException.ThrowIfNull(habits);
        ArgumentNullException.ThrowIfNull(guests);
        var bets = new List<LiveGenerationBGuestBet>();
        foreach (var guest in window > TimeSpan.Zero ? guests : [])
        {
            var random = new Random(Seed(sessionId, guest.PlayerId));
            if (random.Next(100) >= betPercent)
            {
                continue;
            }

            var held = new List<short>();
            var entries = Pick(Entries, random);
            for (var i = 0; i < entries; i++)
            {
                var gate = Pick(habits.Gates, random);
                if (!held.Contains(gate))
                {
                    if (held.Count >= habits.MostGates || held.Any(other => (gate, other) == habits.Opposites || (other, gate) == habits.Opposites))
                    {
                        gate = held[0];
                    }
                    else
                    {
                        held.Add(gate);
                    }
                }

                var at = TimeSpan.FromTicks((long)(window.Ticks * LastShare * Math.Pow(random.NextDouble(), 0.75)));
                bets.Add(new LiveGenerationBGuestBet(guest.PlayerId, gate, Pick(Chips, random), at));
            }
        }

        return new LiveGenerationBGuestRound(sessionId, guests, [.. bets.OrderBy(bet => bet.At).ThenBy(bet => bet.PlayerId)]);
    }

    private static T Pick<T>(IReadOnlyList<(T Value, int Weight)> weighted, Random random)
    {
        var roll = random.Next(weighted.Sum(entry => entry.Weight));
        foreach (var (value, weight) in weighted)
        {
            if (roll < weight)
            {
                return value;
            }

            roll -= weight;
        }

        return weighted[^1].Value;
    }

    private static int Seed(long sessionId, long playerId) =>
        (int)(BotPresence.Mix(BotPresence.Mix((ulong)sessionId ^ BetSalt) ^ (ulong)playerId) & int.MaxValue);
}

/// <summary>
/// The crowd's names as this host last read them, for every gen-B Live game with its virtual table on (one read for all of them): now and every
/// <see cref="Every"/>. A read that fails, or finds none, leaves the last ones standing.
/// </summary>
internal sealed partial class LiveGenerationBCrowd(
    IEnumerable<ILiveGenerationBGuestTable> tables, NpgsqlDataSource dataSource, TimeProvider time, ILogger<LiveGenerationBCrowd> logger) : BackgroundService
{
    /// <summary>How often the crowd's names are read again.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var shown = tables.Where(table => table.Enabled).ToList();
        if (shown.Count == 0)
        {
            return;
        }

        var store = new LiveCrowdStore(dataSource);
        using var timer = new PeriodicTimer(Every, time);
        do
        {
            try
            {
                var names = await store.ReadAsync(stoppingToken).ConfigureAwait(false);
                shown.ForEach(table => table.Know(names));
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                ReadFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The live tables' crowd names could not be read; the last ones stand")]
    private static partial void ReadFailed(ILogger logger, Exception exception);
}

/// <summary>A virtual table the crowd's names are read for (<see cref="LiveGenerationBCrowd"/>).</summary>
internal interface ILiveGenerationBGuestTable
{
    bool Enabled { get; }

    void Know(IReadOnlyList<LiveCrowdName> names);
}

/// <summary>
/// The virtual table of one gen-B Live game on this host, as the C5 pages' and Tài Xỉu MD5's: the crowd's names the bot layer gives the game
/// (CrowdNames, "Guests"), as many as the hour's fullness calls for, shown at the table and betting — display only: no bet, no row, no ledger
/// entry, no wallet. <see cref="Shown"/> lays their chips on a table read, so every frame of the narrator and the commands tells one table;
/// <see cref="Now"/> is who stands there, for the room's count, its player list and its chat. Off (<c>&lt;section&gt;:Enabled</c>), hidden by
/// the bot settings, or before this host has read names and settings: nobody, and every frame as it was. Any thread.
/// </summary>
internal sealed class LiveGenerationBGuests<TGame>(
    TGame game, IConfiguration configuration, CrowdTimeline uses, BusinessCalendar calendar, TimeProvider time, IBotKnobs knobs) : ILiveGenerationBGuestTable
    where TGame : class, ILiveGenerationBGame
{
    /// <summary>How many rounds' chips the table keeps: the one taking bets, the one closing, one telling its result.</summary>
    public const int RoundsKept = 4;

    /// <summary>How long a reckoning of who stands at the table is used: the names are many, and they come and go by the minute.</summary>
    public static readonly TimeSpan StandingFor = TimeSpan.FromSeconds(5);

    private readonly Lock _lock = new();
    private readonly Dictionary<long, LiveGenerationBGuestRound> _rounds = [];
    private readonly Queue<long> _drawn = new();
    private Names? _names;
    private Standing? _standing;

    public bool Enabled { get; } = configuration.GetValue<bool>(game.Guests.BotsSection + ":Enabled");

    /// <summary>The game's bot settings now; null without them (a test's configuration).</summary>
    public BotGameSettings? Knobs => knobs.Now(game.GameId);

    /// <summary>The crowd's names as read now; none read says nothing, and the last names stand.</summary>
    public void Know(IReadOnlyList<LiveCrowdName> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (names.Count > 0)
        {
            Volatile.Write(ref _names, new Names([.. names.Select(name => name.Identity)], names.ToDictionary(name => name.Identity.Id, name => name.DisplayName)));
        }
    }

    /// <summary>The guests at the table now.</summary>
    public IReadOnlyList<LiveGenerationBPlayer> Now()
    {
        var now = time.GetUtcNow();
        if (Volatile.Read(ref _standing) is { } standing && now - standing.At < StandingFor && now >= standing.At)
        {
            return standing.Guests;
        }

        if (At(now) is not { } guests)
        {
            return [];
        }

        Volatile.Write(ref _standing, new Standing(now, guests));
        return guests;
    }

    /// <summary>
    /// <paramref name="table"/> with the guests' chips down by now on its totals and its bettors — the same instance when there are none. Of our
    /// round alone: with none, no chip is anywhere.
    /// </summary>
    public LiveTableRead Shown(LiveTableRead table)
    {
        ArgumentNullException.ThrowIfNull(table);
        if (table.Round is not { } round || RoundOf(round) is not { Bets.Count: > 0 } drawn)
        {
            return table;
        }

        var elapsed = round.Status == LiveBetRoundStatus.Open ? time.GetUtcNow() - round.OpensAt : TimeSpan.MaxValue;
        var totals = new Dictionary<short, long>(table.Totals);
        var bettors = new HashSet<(short Gate, long PlayerId)>();
        foreach (var bet in drawn.Bets.TakeWhile(bet => bet.At <= elapsed))
        {
            totals[bet.Gate] = checked(totals.GetValueOrDefault(bet.Gate) + bet.Amount);
            bettors.Add((bet.Gate, bet.PlayerId));
        }

        if (bettors.Count == 0)
        {
            return table;
        }

        var byGate = new Dictionary<short, int>(table.PlayersByGate);
        foreach (var gate in bettors.GroupBy(bettor => bettor.Gate))
        {
            byGate[gate.Key] = byGate.GetValueOrDefault(gate.Key) + gate.Count();
        }

        return table with { Totals = totals, PlayersByGate = byGate, Players = table.Players + bettors.Select(bettor => bettor.PlayerId).Distinct().Count() };
    }

    /// <summary>
    /// The guests' chips of our <paramref name="round"/>, drawn once on this host — for the guests that stood there as it opened — and kept for
    /// <see cref="RoundsKept"/> rounds; null while the table shows nobody. Not drawn, not kept, before this host can tell the guests.
    /// </summary>
    public LiveGenerationBGuestRound? RoundOf(LiveBetRoundRecord round)
    {
        ArgumentNullException.ThrowIfNull(round);
        if (!Enabled || !LiveBotKnobs.Shown(Knobs))
        {
            return null;
        }

        lock (_lock)
        {
            if (_rounds.TryGetValue(round.Id, out var kept))
            {
                return kept;
            }
        }

        if (At(round.OpensAt) is not { } guests)
        {
            return null;
        }

        var drawn = LiveGenerationBGuestPlan.ForRound(
            game.Guests, round.SessionId, round.ClosesAt - round.OpensAt, guests, LiveBotKnobs.BetPercent(Knobs, LiveGenerationBGuestPlan.BetPercent));
        lock (_lock)
        {
            if (_rounds.TryAdd(round.Id, drawn))
            {
                _drawn.Enqueue(round.Id);
                while (_drawn.Count > RoundsKept)
                {
                    _rounds.Remove(_drawn.Dequeue());
                }
            }

            return _rounds[round.Id];
        }
    }

    /// <summary>The guests at <paramref name="at"/>; null while off or hidden, or before this host has read the names and the bot settings.</summary>
    private IReadOnlyList<LiveGenerationBPlayer>? At(DateTimeOffset at) =>
        Enabled && LiveBotKnobs.Shown(Knobs) && uses.IsKnown && Volatile.Read(ref _names) is { } names
            ? [.. CrowdNames.InUse(names.Identities, game.GameId, CrowdUseKind.Guests, at, uses, calendar)
                .Select(identity => new LiveGenerationBPlayer(identity.Id, names.ById[identity.Id]))]
            : null;

    private sealed record Names(IReadOnlyList<CrowdIdentity> Identities, IReadOnlyDictionary<long, string> ById);

    private sealed record Standing(DateTimeOffset At, IReadOnlyList<LiveGenerationBPlayer> Guests);
}
