using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.XocDia.C5;

namespace Platform.GameHost.Games.XocDia.C5;

/// <summary>
/// A C5 Xóc Đĩa version's bot switches (<see cref="XocDiaC5Table.BotsSection"/>, e.g. <c>XocDia:C5Live:Bots</c>): its virtual table — guests
/// shown betting at the table, display only (docs/THIET-KE-XOC-DIA-C5.md §6) —, its guests' chat and tips, and the virtual top of its ranking.
/// Off unless set. The tips' defaults are Bầu Cua Live's, as the owner approved (XC6, 2026-11-17); the lines' ceiling is Tài Xỉu Live's and Xóc Đĩa
/// Live's since the owner's 7th note of 2026-11-17 ("chat ảo RẤT ít").
/// </summary>
internal sealed class XocDiaC5BotOptions<TVersion>
    where TVersion : IXocDiaC5Version
{
    /// <summary>The ceiling of chat lines a minute when nobody tunes it (305/306's).</summary>
    public const int DefaultChatPerMinute = 20;

    /// <summary>Between two of the guests' tip turns when nobody tunes it: this to half as much again (every 12–18 s).</summary>
    public const int DefaultTipEverySeconds = 12;

    /// <summary>The ceiling of the guests' tips a minute when nobody tunes it: a guard against a flood, above what the turns make.</summary>
    public const int DefaultTipsPerMinute = 24;

    public bool Enabled { get; init; }

    /// <summary>Whether the guests at the table talk in its chat room: only with the virtual table on — they are its guests.</summary>
    public bool ChatEnabled { get; init; }

    public bool ChatOn => Enabled && ChatEnabled;

    public int ChatPerMinute { get; init; } = DefaultChatPerMinute;

    public int TipEverySeconds { get; init; } = DefaultTipEverySeconds;

    public int TipsPerMinute { get; init; } = DefaultTipsPerMinute;

    /// <summary>Whether the day's racers stand in the page's ranking beside the real winners: only with the virtual table on.</summary>
    public bool VirtualTopEnabled { get; init; }

    public static XocDiaC5BotOptions<TVersion> From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var section = TVersion.Table.BotsSection;
        var enabled = configuration.GetValue<bool>(section + ":Enabled");
        return new XocDiaC5BotOptions<TVersion>
        {
            Enabled = enabled,
            ChatEnabled = configuration.GetValue<bool>(section + ":ChatEnabled"),
            VirtualTopEnabled = enabled && configuration.GetValue<bool>(section + ":VirtualTopEnabled"),
            ChatPerMinute = configuration.GetValue(section + ":ChatPerMinute", DefaultChatPerMinute),
            TipEverySeconds = configuration.GetValue(section + ":TipEverySeconds", DefaultTipEverySeconds),
            TipsPerMinute = configuration.GetValue(section + ":TipsPerMinute", DefaultTipsPerMinute),
        };
    }
}

/// <summary>A guest of the virtual table: a crowd name (kind 3), its id and the name players see. No wallet.</summary>
internal sealed record XocDiaC5Guest(long PlayerId, string DisplayName);

/// <summary>
/// The crowd's names that stand at a C5 Xóc Đĩa version's table now — the bot layer's "Guests" of its gid (CrowdNames, <c>Crowd:Uses:{gid}</c>),
/// as many as the hour's fullness calls for (BotAudience), each in one place at a time — and the day's racers of its top. Names only: no money,
/// no row. Any thread.
/// </summary>
internal sealed class XocDiaC5Crowd<TVersion>(XocDiaC5BotOptions<TVersion> options, CrowdTimeline uses, BusinessCalendar calendar)
    where TVersion : IXocDiaC5Version
{
    /// <summary>How often the crowd's names are read again.</summary>
    public static readonly TimeSpan RosterEvery = TimeSpan.FromMinutes(5);

    private Known _known = Known.None;

    public bool Enabled => options.Enabled;

    /// <summary>On with no <c>Crowd:Uses:{gid}</c> line: the table shows nobody — the startup says so.</summary>
    public bool Nameless => Enabled && uses.Of(TVersion.Table.GameId) is null;

    /// <summary>
    /// Whether this host can draw a round's guests: the crowd's names read at least once and the bot settings known. Before either, a round
    /// drawn here would stand nobody where every other host stands its guests — and a pop of it would be shared without them.
    /// </summary>
    public bool Ready => !ReferenceEquals(Volatile.Read(ref _known), Known.None) && uses.IsKnown;

    /// <summary>The crowd's names as read now.</summary>
    public void Know(IReadOnlyList<XocDiaC5CrowdName> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        Volatile.Write(ref _known, new Known([.. names.Select(name => name.Identity)], names.ToDictionary(name => name.Id, name => name.DisplayName)));
    }

    /// <summary>The guests at the table at <paramref name="at"/>; none while off.</summary>
    public IReadOnlyList<XocDiaC5Guest> GuestsAt(DateTimeOffset at) => Drawn(CrowdUseKind.Guests, at);

    /// <summary>The names racing in the virtual top on <paramref name="day"/> (<c>Crowd:Uses:{gid}:Racers</c>, drawn per business day); none while off.</summary>
    public IReadOnlyList<XocDiaC5Guest> RacersOn(DateOnly day) => Drawn(CrowdUseKind.Racers, calendar.StartOf(day));

    /// <summary>How many racers a day the bot layer gives this version (<c>Crowd:Uses:{gid}:Racers:Size</c>).</summary>
    public long RacersADayOn(DateOnly day) => uses.OfDay(TVersion.Table.GameId, day, calendar)?.Racers ?? 0;

    private IReadOnlyList<XocDiaC5Guest> Drawn(CrowdUseKind kind, DateTimeOffset at)
    {
        if (!Enabled)
        {
            return [];
        }

        var known = Volatile.Read(ref _known);
        return [.. CrowdNames.InUse(known.Identities, TVersion.Table.GameId, kind, at, uses, calendar)
            .Select(identity => new XocDiaC5Guest(identity.Id, known.Names[identity.Id]))];
    }

    private sealed record Known(IReadOnlyList<CrowdIdentity> Identities, IReadOnlyDictionary<long, string> Names)
    {
        public static Known None { get; } = new([], new Dictionary<long, string>());
    }
}

/// <summary>Reads the crowd's names for a C5 Xóc Đĩa version's table every <see cref="XocDiaC5Crowd{TVersion}.RosterEvery"/>, while its virtual table is on.</summary>
internal sealed class XocDiaC5CrowdRoster<TVersion>(
    XocDiaC5Crowd<TVersion> crowd,
    NpgsqlDataSource dataSource,
    TimeProvider time,
    ILogger<XocDiaC5CrowdRoster<TVersion>> logger) : BackgroundService
    where TVersion : IXocDiaC5Version
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!crowd.Enabled)
        {
            return;
        }

        if (crowd.Nameless)
        {
            XocDiaC5Log.Nameless(logger, TVersion.Table.Name, TVersion.Table.GameId);
        }

        var store = new XocDiaC5CrowdStore(dataSource);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                crowd.Know(await store.ReadCrowdNamesAsync(stoppingToken).ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                XocDiaC5Log.NamesUnread(logger, ex, TVersion.Table.Name);
            }

            try
            {
                await Task.Delay(XocDiaC5Crowd<TVersion>.RosterEvery, time, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }
}

/// <summary>One chip a guest is shown putting down: a gate (as stored, 1..7), an amount, when after betting opened — never a bet, a row or a ledger entry.</summary>
internal readonly record struct XocDiaC5GuestBet(long PlayerId, short Gate, long Amount, TimeSpan At);

/// <summary>A round of the virtual table: its guests' chips over its betting <paramref name="Window"/>.</summary>
internal sealed record XocDiaC5VirtualRound(long SessionId, TimeSpan Window, IReadOnlyList<XocDiaC5GuestBet> Bets)
{
    /// <summary>The guests' money on each gate and how many have put any down, <paramref name="elapsed"/> into the betting.</summary>
    public (IReadOnlyDictionary<short, long> Totals, int Players) ShownAt(TimeSpan elapsed)
    {
        var totals = new Dictionary<short, long>();
        var players = new HashSet<long>();
        foreach (var bet in Bets)
        {
            if (bet.At <= elapsed)
            {
                totals[bet.Gate] = totals.GetValueOrDefault(bet.Gate) + bet.Amount;
                players.Add(bet.PlayerId);
            }
        }

        return (totals, players.Count);
    }
}

/// <summary>
/// Draws a round of a C5 Xóc Đĩa virtual table (docs/THIET-KE-XOC-DIA-C5.md §6; the owner, 2026-11-13: our players and the lane's virtual bots,
/// never the upstream's numbers). Pure: the same Dealer round and guests give the same round on every host — its draws are seeded by the round's
/// number (<see cref="Random"/>: no money depends on them). The shape is a proposal, never measured on the live table: most money on Chẵn and
/// Lẻ, the face gates light; the amounts are the page's chips; every chip down by <see cref="LastShare"/> of the betting time, none after our close.
/// </summary>
internal static class XocDiaC5VirtualPlan
{
    /// <summary>The page's chips a guest puts down and how often (r000/C5XDLDataManager.ts:112 with a chip in the scene): a proposal.</summary>
    public static readonly IReadOnlyList<(long Amount, int Weight)> Chips =
        [(10_000, 600), (50_000, 220), (100_000, 120), (500_000, 40), (1_000_000, 15), (5_000_000, 5)];

    /// <summary>A guest's gates by their stored number (1 4 Đỏ · 2 3 Đỏ · 3 Chẵn · 4 3 Trắng · 5 4 Trắng · 6 Lẻ · 7 Sấp Đôi): most on Chẵn and Lẻ.</summary>
    public static readonly IReadOnlyList<int> GateWeights = [3, 7, 34, 7, 3, 34, 12];

    /// <summary>How many chips a guest that bets puts down in a round.</summary>
    public static readonly IReadOnlyList<(int Entries, int Weight)> EntriesARound = [(1, 55), (2, 30), (3, 15)];

    /// <summary>How often a guest at the table bets a round: 9 in 10, as Xóc Đĩa Live's and Sicbo Live's (the owner's 7th note of 2026-11-17:
    /// the page's count is of those who put chips down).</summary>
    public const double BetChance = 0.9;

    /// <summary>The share of the betting time every chip is down by.</summary>
    public const double LastShare = 0.9;

    private const ulong BetSalt = 0x0C5D_1A00_0000_0321UL;

    /// <param name="betChance">How often a guest bets: the bot settings' share when given (docs/THIET-KE-QUAN-LY-BOT.md §3.3), else <see cref="BetChance"/>.</param>
    public static XocDiaC5VirtualRound ForRound(long sessionId, TimeSpan window, IReadOnlyList<XocDiaC5Guest> guests, double betChance = BetChance)
    {
        ArgumentNullException.ThrowIfNull(guests);
        var bets = new List<XocDiaC5GuestBet>();
        if (window <= TimeSpan.Zero)
        {
            return new XocDiaC5VirtualRound(sessionId, window, bets);
        }

        foreach (var guest in guests)
        {
            var random = new Random(Seed(sessionId, guest.PlayerId));
            if (random.NextDouble() >= betChance)
            {
                continue;
            }

            var entries = Pick(EntriesARound, random);
            for (var i = 0; i < entries; i++)
            {
                // A little later rather than earlier, as a table fills towards its close.
                var at = TimeSpan.FromTicks((long)(window.Ticks * LastShare * Math.Pow(random.NextDouble(), 0.75)));
                var gate = (short)(PickIndex(GateWeights, random) + 1);
                bets.Add(new XocDiaC5GuestBet(guest.PlayerId, gate, Pick(Chips, random), at));
            }
        }

        return new XocDiaC5VirtualRound(sessionId, window, bets);
    }

    private static int Seed(long sessionId, long playerId)
    {
        var x = unchecked((ulong)sessionId * 0x9E37_79B9_7F4A_7C15UL ^ (ulong)playerId * 0xC2B2_AE3D_27D4_EB4FUL ^ BetSalt);
        x ^= x >> 33;
        x = unchecked(x * 0xFF51_AFD7_ED55_8CCDUL);
        x ^= x >> 33;
        return unchecked((int)x);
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

    private static int PickIndex(IReadOnlyList<int> weights, Random random)
    {
        var roll = random.Next(weights.Sum());
        for (var i = 0; i < weights.Count; i++)
        {
            if (roll < weights[i])
            {
                return i;
            }

            roll -= weights[i];
        }

        return weights.Count - 1;
    }
}

/// <summary>
/// A C5 Xóc Đĩa version's virtual table on this host: the plan of each of our rounds, drawn once and shared by every page and the guests' chat.
/// Off ⇒ nothing. For Xóc Đĩa Jackpot (329) it is also what the core asks, as a round closes, of the guests it showed (<see cref="ILiveShownStakes"/>):
/// the upstream's pop on the round is shared among our players and them, by stake, as 305's and 306's (the owner, 2026-11-18).
/// </summary>
internal sealed class XocDiaC5VirtualTable<TVersion>(XocDiaC5Crowd<TVersion> crowd, IBotKnobs? knobs = null) : ILiveShownStakes
    where TVersion : IXocDiaC5Version
{
    /// <summary>How many rounds' plans the table remembers: the one taking bets, the one closing, one telling its result (306's).</summary>
    public const int PlansKept = 4;

    private readonly Lock _lock = new();
    private readonly Dictionary<long, Drawn> _plans = [];
    private readonly Queue<long> _drawn = new();

    public short GameId => TVersion.Table.GameId;

    /// <summary>The guests' money on each gate of <paramref name="round"/> and their number as shown at <paramref name="now"/>; none while off.</summary>
    public (IReadOnlyDictionary<short, long> Totals, int Players) ShownAt(LiveBetRoundRecord round, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(round);
        if (PlanOf(round) is not { } plan)
        {
            return (new Dictionary<short, long>(), 0);
        }

        return plan.ShownAt(round.Status == LiveBetRoundStatus.Open ? now - round.OpensAt : plan.Window);
    }

    /// <summary>The plan of <paramref name="round"/>, the one every page is shown and the guests' chat speaks of; none while off.</summary>
    public XocDiaC5VirtualRound? PlanOf(LiveBetRoundRecord round)
    {
        ArgumentNullException.ThrowIfNull(round);
        // Nothing while the bot settings hide the game's bots (docs/THIET-KE-QUAN-LY-BOT.md §3.3).
        return Showing() ? Draw(round) : null;
    }

    /// <summary>
    /// Draws <paramref name="round"/>'s plan once on this host — its guests as they stood when it opened, betting as often as the bot settings
    /// said as it was drawn — and keeps it for <see cref="PlansKept"/> rounds: what every page is shown of it and what its close is told. None
    /// while off, or while this host cannot draw the guests yet (<see cref="XocDiaC5Crowd{TVersion}.Ready"/>): nothing is kept then, so no round
    /// is remembered without the guests other hosts show. The same round gives the same plan on every host (pure, seeded by its number).
    /// </summary>
    public XocDiaC5VirtualRound? Draw(LiveBetRoundRecord round)
    {
        ArgumentNullException.ThrowIfNull(round);
        if (!crowd.Enabled)
        {
            return null;
        }

        lock (_lock)
        {
            if (_plans.TryGetValue(round.Id, out var kept))
            {
                return kept.Plan;
            }
        }

        if (!crowd.Ready)
        {
            return null;
        }

        // Out of the lock: the close asks it inside a transaction, and must never wait on a draw.
        var guests = crowd.GuestsAt(round.OpensAt);
        var plan = XocDiaC5VirtualPlan.ForRound(
            round.SessionId,
            round.ClosesAt - round.OpensAt,
            guests,
            LiveBotKnobs.BetChance(knobs?.Now(GameId), XocDiaC5VirtualPlan.BetChance));
        lock (_lock)
        {
            if (_plans.TryGetValue(round.Id, out var drawnMeanwhile))
            {
                return drawnMeanwhile.Plan;
            }

            _plans[round.Id] = new Drawn(plan, guests);
            _drawn.Enqueue(round.Id);
            while (_drawn.Count > PlansKept)
            {
                _plans.Remove(_drawn.Dequeue());
            }

            return plan;
        }
    }

    /// <summary>
    /// The core, inside its close's transaction: the guests' stakes this table showed on the Dealer's round <paramref name="sessionId"/> — all
    /// its chips, every one down before our close (<see cref="XocDiaC5VirtualPlan.LastShare"/>) — one line a guest and gate. None when the table
    /// shows no guest now (off, or the bot settings hide them: the pages show none at the close); null when this host drew no plan for the round
    /// (it restarted, it could not draw the guests yet): a pop of the round then pays nothing rather than on a guess. Memory only, a short lock.
    /// </summary>
    public IReadOnlyList<LiveShownStake>? AtClose(long sessionId)
    {
        if (!Showing())
        {
            return [];
        }

        Drawn? shown;
        lock (_lock)
        {
            shown = _plans.Values.FirstOrDefault(drawn => drawn.Plan.SessionId == sessionId);
        }

        return shown is null ? null : StakesOf(shown.Plan, shown.Guests);
    }

    /// <summary>A plan's chips, one line a guest and gate, by the names of <paramref name="guests"/> it was drawn from (pure).</summary>
    internal static IReadOnlyList<LiveShownStake> StakesOf(XocDiaC5VirtualRound plan, IReadOnlyList<XocDiaC5Guest> guests)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(guests);
        var names = new Dictionary<long, string>();
        foreach (var guest in guests)
        {
            names.TryAdd(guest.PlayerId, guest.DisplayName);
        }

        return [.. plan.Bets.GroupBy(bet => (bet.PlayerId, bet.Gate))
            .Select(chips => new LiveShownStake(chips.Key.PlayerId, names[chips.Key.PlayerId], chips.Key.Gate, chips.Sum(bet => bet.Amount)))];
    }

    private bool Showing() => crowd.Enabled && LiveBotKnobs.Shown(knobs?.Now(GameId));

    /// <summary>A round's plan as drawn here, and the guests it was drawn from (their names, for the close).</summary>
    private sealed record Drawn(XocDiaC5VirtualRound Plan, IReadOnlyList<XocDiaC5Guest> Guests);
}

/// <summary>
/// Xóc Đĩa Jackpot's virtual table follows our rounds on EVERY host (the core's B2, 2026-11-18): once a second it draws the plan of our newest
/// round on the table this host reads — whether or not a page or the guests' chat asks —, so whichever host holds the game's lease can tell
/// the close what its table showed (<see cref="XocDiaC5VirtualTable{TVersion}.AtClose"/>). Memory only; off with the virtual table.
/// </summary>
internal sealed class XocDiaC5GuestFollower<TVersion>(
    XocDiaC5BotOptions<TVersion> options,
    XocDiaC5VirtualTable<TVersion> table,
    ILiveBetDesk desk,
    TimeProvider time,
    ILogger<XocDiaC5GuestFollower<TVersion>> logger) : BackgroundService
    where TVersion : IXocDiaC5Version
{
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Enabled)
        {
            return;
        }

        var failures = new LogThrottle(time, TimeSpan.FromMinutes(1));
        using var timer = new PeriodicTimer(Tick, time);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                Follow(table, desk.TableOf(TVersion.Table.GameId));
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                if (failures.TryWrite(out var heldBack))
                {
                    XocDiaC5Log.FollowFailed(logger, ex, TVersion.Table.Name, heldBack);
                }
            }
        }
    }

    /// <summary>One look: the plan of our newest round on <paramref name="view"/>, drawn if this host has not drawn it yet.</summary>
    internal static void Follow(XocDiaC5VirtualTable<TVersion> table, LiveTableView? view)
    {
        ArgumentNullException.ThrowIfNull(table);
        if (view?.Table.Round is { } round)
        {
            table.Draw(round);
        }
    }
}
