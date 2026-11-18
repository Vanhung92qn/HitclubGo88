using Games.XocDia.Live;
using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.XocDia.Live;

namespace Platform.GameHost.Games.XocDia.Live;

/// <summary>
/// Xóc Đĩa Live's bot switches (<c>XocDia:Live:Bots</c>): its virtual table — guests shown betting at the table, display only —, their
/// chat in the game's room and the virtual top of its "BET" ranking (docs/THIET-KE-XOC-DIA-LIVE.md §9.2, §9.4, §9.5). Off unless set; the
/// chat and the top only with the table.
/// </summary>
internal sealed class XocDiaLiveBotOptions
{
    public const string Section = "XocDia:Live:Bots";

    public const string EnabledKey = Section + ":Enabled";

    public const string ChatEnabledKey = Section + ":ChatEnabled";

    public const string ChatPerMinuteKey = Section + ":ChatPerMinute";

    public const string TipEverySecondsKey = Section + ":TipEverySeconds";

    public const string VirtualTopEnabledKey = Section + ":VirtualTopEnabled";

    /// <summary>The guests' lines a minute at most, on each host (Sun Rồng's).</summary>
    public const int DefaultChatPerMinute = 20;

    /// <summary>The typical gap between a guest tipping the dealer (the owner, 2026-11-16, round 3: 12–18 s); a tip is not a chat line and does not eat <see cref="ChatPerMinute"/>.</summary>
    public const int DefaultTipEverySeconds = 15;

    /// <summary>Whether the virtual table shows its guests.</summary>
    public bool Enabled { get; init; }

    /// <summary>Whether its guests talk in the game's chat room: never without the table.</summary>
    public bool ChatEnabled { get; init; }

    public int ChatPerMinute { get; init; } = DefaultChatPerMinute;

    /// <summary>The typical seconds between tips of the dealer (bursts aside): a small number tips often. A tip moves no money and is not a chat line.</summary>
    public int TipEverySeconds { get; init; } = DefaultTipEverySeconds;

    /// <summary>Whether the "BET" ranking shows the day's racers beside the real winners (<see cref="XocDiaLiveVirtualTop"/>): never without the table.</summary>
    public bool VirtualTopEnabled { get; init; }

    public static XocDiaLiveBotOptions From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var enabled = configuration.GetValue<bool>(EnabledKey);
        var text = configuration[ChatPerMinuteKey];
        var perMinute = DefaultChatPerMinute;
        if (!string.IsNullOrWhiteSpace(text)
            && (!int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out perMinute) || perMinute > 600))
        {
            throw new InvalidOperationException($"{ChatPerMinuteKey} must be a whole number between 0 and 600; got '{text}'.");
        }

        var tipText = configuration[TipEverySecondsKey];
        var tipEvery = DefaultTipEverySeconds;
        if (!string.IsNullOrWhiteSpace(tipText)
            && (!int.TryParse(tipText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out tipEvery) || tipEvery is < 1 or > 3_600))
        {
            throw new InvalidOperationException($"{TipEverySecondsKey} must be a whole number between 1 and 3600; got '{tipText}'.");
        }

        return new XocDiaLiveBotOptions
        {
            Enabled = enabled,
            ChatEnabled = enabled && configuration.GetValue<bool>(ChatEnabledKey),
            ChatPerMinute = perMinute,
            TipEverySeconds = tipEvery,
            VirtualTopEnabled = enabled && configuration.GetValue<bool>(VirtualTopEnabledKey),
        };
    }
}

/// <summary>A guest of the virtual table: a crowd name (kind 3), its id and the name players see. No wallet.</summary>
internal sealed record XocDiaLiveGuest(long PlayerId, string DisplayName);

/// <summary>
/// The crowd's names that stand at Xóc Đĩa Live's table now — the bot layer's "Guests" of game 306 (CrowdNames, <c>Crowd:Uses:306</c>), as many
/// as the hour's fullness calls for (BotAudience), each in one place at a time. Names only: no money, no row. Any thread.
/// </summary>
internal sealed class XocDiaLiveCrowd(XocDiaLiveBotOptions options, CrowdTimeline uses, BusinessCalendar calendar)
{
    /// <summary>How often the crowd's names are read again.</summary>
    public static readonly TimeSpan RosterEvery = TimeSpan.FromMinutes(5);

    private Known _known = Known.None;

    public bool Enabled => options.Enabled;

    /// <summary>On with no <c>Crowd:Uses:306</c> line: the table shows nobody — the startup says so.</summary>
    public bool Nameless => Enabled && uses.Of(XocDiaLiveRules.LiveGameId) is null;

    /// <summary>The crowd's names as read now.</summary>
    public void Know(IReadOnlyList<XocDiaLiveCrowdName> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        Volatile.Write(ref _known, new Known([.. names.Select(name => name.Identity)], names.ToDictionary(name => name.Id, name => name.DisplayName)));
    }

    /// <summary>The guests at the table at <paramref name="at"/>; none while off.</summary>
    public IReadOnlyList<XocDiaLiveGuest> GuestsAt(DateTimeOffset at)
    {
        if (!Enabled)
        {
            return [];
        }

        var known = Volatile.Read(ref _known);
        return [.. CrowdNames.InUse(known.Identities, XocDiaLiveRules.LiveGameId, CrowdUseKind.Guests, at, uses, calendar)
            .Select(identity => new XocDiaLiveGuest(identity.Id, known.Names[identity.Id]))];
    }

    private sealed record Known(IReadOnlyList<CrowdIdentity> Identities, IReadOnlyDictionary<long, string> Names)
    {
        public static Known None { get; } = new([], new Dictionary<long, string>());
    }
}

/// <summary>Reads the crowd's names for Xóc Đĩa Live's table every <see cref="XocDiaLiveCrowd.RosterEvery"/>, while its virtual table is on.</summary>
internal sealed partial class XocDiaLiveCrowdRoster(XocDiaLiveCrowd crowd, NpgsqlDataSource dataSource, TimeProvider time, ILogger<XocDiaLiveCrowdRoster> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!crowd.Enabled)
        {
            return;
        }

        if (crowd.Nameless)
        {
            Nameless(logger);
        }

        var store = new XocDiaLiveCrowdStore(dataSource);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                crowd.Know(await store.ReadCrowdNamesAsync(stoppingToken).ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                ReadFailed(logger, ex);
            }

            try
            {
                await Task.Delay(XocDiaLiveCrowd.RosterEvery, time, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Xóc Đĩa Live's virtual table is on but Crowd:Uses names no guests for game 306: it shows nobody")]
    private static partial void Nameless(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Xóc Đĩa Live: the crowd's names could not be read; the last ones stand")]
    private static partial void ReadFailed(ILogger logger, Exception exception);
}

/// <summary>One chip a guest is shown putting down: a gate, an amount, when after betting opened — never a bet, a row or a ledger entry.</summary>
internal readonly record struct XocDiaLiveGuestBet(long PlayerId, string DisplayName, XocDiaLiveGate Gate, long Amount, TimeSpan At);

/// <summary>A round of the virtual table: its guests' chips over its betting <paramref name="Window"/>.</summary>
internal sealed record XocDiaLiveVirtualRound(long SessionId, TimeSpan Window, IReadOnlyList<XocDiaLiveGuestBet> Bets)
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
                totals[(short)bet.Gate] = totals.GetValueOrDefault((short)bet.Gate) + bet.Amount;
                players.Add(bet.PlayerId);
            }
        }

        return (totals, players.Count);
    }
}

/// <summary>
/// Draws a round of Xóc Đĩa Live's virtual table (docs/THIET-KE-XOC-DIA-LIVE.md §9.2; the owner's word of 2026-11-13: our players and our own
/// guests, never the upstream's numbers). Pure: the same Dealer round and guests give the same round on every host — its draws are seeded by the
/// round's number (<see cref="Random"/>: no money depends on them; it takes no result). A betting guest plays ONE side of Chẵn and Lẻ, as the
/// game's own rule (Q3), sometimes with one long-odds gate, or a long-odds gate alone; every chip is one of the page's (XocDiaLiveStreamController.ts:251)
/// and is down by <see cref="LastShare"/> of the betting time: none is ever shown after our close. The numbers follow Sunwin's own 306 (the old capture,
/// 13 rounds: Chẵn and Lẻ hold about 85 % of the money, a bettor about 175 thousand) at a busier table (the lead's (A) of 2026-11-13).
/// </summary>
internal static class XocDiaLiveVirtualPlan
{
    /// <summary>How many of the table's guests bet in a round: 9 in 10, the table's count (<c>uC</c>) being its bettors, as Sunwin's.</summary>
    public const double BetChance = 0.9;

    /// <summary>The share of the betting time every chip is down by.</summary>
    public const double LastShare = 0.9;

    /// <summary>
    /// The page's chips a guest puts down and how often: the small ones most, the big ones rarely — a chip of about 119 thousand on average, so a
    /// bettor (1.10 gates, 1.55 clicks a gate) stakes about 200 thousand, Sunwin 306's 26 million a round over its 150 bettors.
    /// </summary>
    public static readonly IReadOnlyList<(long Amount, int Weight)> Chips =
        [(1_000, 14), (5_000, 22), (10_000, 26), (50_000, 20), (100_000, 10), (500_000, 5), (1_000_000, 2), (5_000_000, 1)];

    // What a betting guest plays: a side of Chẵn/Lẻ alone, with one long-odds gate, or a long-odds gate alone (Sunwin's money: ~85 % on Chẵn/Lẻ).
    private static readonly (int Kind, int Weight)[] Plays = [(0, 79), (1, 10), (2, 11)];

    // The long-odds gates, the 1:4 pair more than the 1:16 pair.
    private static readonly (XocDiaLiveGate Gate, int Weight)[] LongOdds =
        [(XocDiaLiveGate.RedX3, 30), (XocDiaLiveGate.WhiteX3, 30), (XocDiaLiveGate.RedX4, 20), (XocDiaLiveGate.WhiteX4, 20)];

    // How many times a chip is clicked on a gate.
    private static readonly (int Clicks, int Weight)[] Clicks = [(1, 60), (2, 25), (3, 15)];

    private const ulong BetSalt = 0x0D1A_0306_0000_0001UL;

    /// <param name="betChance">How often a guest bets: the bot settings' share when given (docs/THIET-KE-QUAN-LY-BOT.md §3.3), else <see cref="BetChance"/>.</param>
    public static XocDiaLiveVirtualRound ForRound(long sessionId, TimeSpan window, IReadOnlyList<XocDiaLiveGuest> guests, double betChance = BetChance)
    {
        ArgumentNullException.ThrowIfNull(guests);
        var bets = new List<XocDiaLiveGuestBet>();
        if (window <= TimeSpan.Zero)
        {
            return new XocDiaLiveVirtualRound(sessionId, window, bets);
        }

        foreach (var guest in guests)
        {
            var random = new Random(Seed(sessionId, guest.PlayerId));
            if (random.NextDouble() >= betChance)
            {
                continue;
            }

            var play = Pick(Plays, random);
            var gates = new List<XocDiaLiveGate>(2);
            if (play is 0 or 1)
            {
                gates.Add(random.Next(2) == 0 ? XocDiaLiveGate.Even : XocDiaLiveGate.Odd);
            }

            if (play is 1 or 2)
            {
                gates.Add(Pick(LongOdds, random));
            }

            foreach (var gate in gates)
            {
                var chip = Pick(Chips, random);
                var clicks = Pick(Clicks, random);
                for (var click = 0; click < clicks; click++)
                {
                    // Later rather than earlier, as people do.
                    var at = TimeSpan.FromTicks((long)(window.Ticks * LastShare * Math.Pow(random.NextDouble(), 0.6)));
                    bets.Add(new XocDiaLiveGuestBet(guest.PlayerId, guest.DisplayName, gate, chip, at));
                }
            }
        }

        return new XocDiaLiveVirtualRound(sessionId, window, [.. bets.OrderBy(bet => bet.At).ThenBy(bet => bet.PlayerId).ThenBy(bet => bet.Gate)]);
    }

    private static int Seed(long sessionId, long playerId)
    {
        var x = unchecked(((ulong)sessionId * 0x9E37_79B9_7F4A_7C15UL) ^ ((ulong)playerId * 0xC2B2_AE3D_27D4_EB4FUL) ^ BetSalt);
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
}

/// <summary>
/// Xóc Đĩa Live's virtual table on this host: the plan of each of our rounds, drawn once and shared by every page (§9.2). Off, or no round of
/// ours, ⇒ nothing. What the page sees is our players' money and people with the guests' added. It is also what the core asks, as a round
/// closes, of the guests it showed (<see cref="ILiveShownStakes"/>): a Sunwin pop on the round is shared with them (§9.1).
/// </summary>
internal sealed class XocDiaLiveVirtualTable(XocDiaLiveCrowd crowd, IBotKnobs? knobs = null) : ILiveShownStakes
{
    /// <summary>How many rounds' plans the table remembers: the one taking bets, the one closing, one telling its result.</summary>
    public const int PlansKept = 4;

    private readonly Lock _lock = new();
    private readonly Dictionary<long, XocDiaLiveVirtualRound> _plans = [];
    private readonly Queue<long> _planned = new();

    public bool Enabled => crowd.Enabled;

    public short GameId => XocDiaLiveRules.LiveGameId;

    /// <summary>
    /// The core, inside its close's transaction: the guests' stakes this table showed on the Dealer's round <paramref name="sessionId"/> — all
    /// its chips, every one down before our close (<see cref="XocDiaLiveVirtualPlan.LastShare"/>) — one line a guest and gate. None when the
    /// table is off (it never shows a guest); null when this host drew no plan for the round (it restarted, its narrator never saw the round
    /// open): a pop of the round then pays nothing rather than on a guess. Memory only, under a short lock.
    /// </summary>
    public IReadOnlyList<LiveShownStake>? AtClose(long sessionId)
    {
        if (!crowd.Enabled)
        {
            return [];
        }

        lock (_lock)
        {
            return _plans.Values.FirstOrDefault(plan => plan.SessionId == sessionId) is { } shown ? StakesOf(shown) : null;
        }
    }

    /// <summary>A plan's chips, one line a guest and gate (pure).</summary>
    internal static IReadOnlyList<LiveShownStake> StakesOf(XocDiaLiveVirtualRound plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return [.. plan.Bets.GroupBy(bet => (bet.PlayerId, bet.Gate))
            .Select(chips => new LiveShownStake(chips.Key.PlayerId, chips.First().DisplayName, (short)chips.Key.Gate, chips.Sum(bet => bet.Amount)))];
    }

    /// <summary>The guests at the table at <paramref name="at"/>: who may talk; none while off.</summary>
    public IReadOnlyList<XocDiaLiveGuest> GuestsAt(DateTimeOffset at) => crowd.GuestsAt(at);

    /// <summary>The plan of <paramref name="round"/> (drawn once on this host); null while off.</summary>
    public XocDiaLiveVirtualRound? RoundOf(LiveBetRoundRecord round)
    {
        ArgumentNullException.ThrowIfNull(round);
        if (!crowd.Enabled)
        {
            return null;
        }

        lock (_lock)
        {
            if (!_plans.TryGetValue(round.Id, out var plan))
            {
                // The bot settings as the round is drawn (docs/THIET-KE-QUAN-LY-BOT.md §3.3): a round drawn while they hide the game's bots has
                // no guest — still a plan, so the close knows the table showed none (AtClose) — and its guests bet as often as they say.
                var settings = knobs?.Now(GameId);
                plan = XocDiaLiveVirtualPlan.ForRound(
                    round.SessionId,
                    round.ClosesAt - round.OpensAt,
                    LiveBotKnobs.Shown(settings) ? crowd.GuestsAt(round.OpensAt) : [],
                    LiveBotKnobs.BetChance(settings, XocDiaLiveVirtualPlan.BetChance));
                _plans[round.Id] = plan;
                _planned.Enqueue(round.Id);
                while (_planned.Count > PlansKept)
                {
                    _plans.Remove(_planned.Dequeue());
                }
            }

            return plan;
        }
    }

    /// <summary>
    /// <paramref name="view"/> as the page sees it at <paramref name="now"/>: on our round of the newest Dealer round (not refunded), the guests' chips
    /// down so far — all of them once betting closed — added to the totals, and those who put any down to the players. Otherwise the view as it is.
    /// </summary>
    public LiveTableView WithGuests(LiveTableView view, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (view.Table.Round is not { Status: not LiveBetRoundStatus.Voided } round
            || (view.Table.Dealer is { } dealer && dealer.SessionId != round.SessionId)
            || RoundOf(round) is not { } plan)
        {
            return view;
        }

        return Merged(view, plan.ShownAt(round.Status == LiveBetRoundStatus.Open ? now - round.OpensAt : plan.Window));
    }

    /// <summary>The view with the guests' totals and people added (pure).</summary>
    internal static LiveTableView Merged(LiveTableView view, (IReadOnlyDictionary<short, long> Totals, int Players) guests)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (guests.Players == 0)
        {
            return view;
        }

        var totals = view.Table.Totals.ToDictionary(total => total.Key, total => total.Value);
        foreach (var (gate, amount) in guests.Totals)
        {
            totals[gate] = totals.GetValueOrDefault(gate) + amount;
        }

        return view with { Table = view.Table with { Totals = totals, Players = view.Table.Players + guests.Players } };
    }
}
