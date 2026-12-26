using Games.TaiXiu;
using Games.TaiXiu.Md5;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu.Md5;

namespace Platform.GameHost.Games.TaiXiu.Md5;

/// <summary>One chip a guest is shown putting down: a side, an amount, when after betting opened — never a bet, a row or a ledger entry.</summary>
internal readonly record struct TaiXiuMd5GuestBet(long PlayerId, Side Side, long Amount, TimeSpan At);

/// <summary>A round of MD5's virtual table: its guests' chips over its betting <paramref name="Window"/>, in the order they go down.</summary>
internal sealed record TaiXiuMd5VirtualRound(long Sid, TimeSpan Window, IReadOnlyList<TaiXiuMd5GuestBet> Bets)
{
    /// <summary>The guests' money on each side and how many have put any down on each, <paramref name="elapsed"/> into the betting.</summary>
    public SideTotals ShownAt(TimeSpan elapsed)
    {
        long taiStake = 0, xiuStake = 0;
        var tai = new HashSet<long>();
        var xiu = new HashSet<long>();
        foreach (var bet in Bets)
        {
            if (bet.At > elapsed)
            {
                continue;
            }

            if (bet.Side == Side.Tai)
            {
                taiStake = checked(taiStake + bet.Amount);
                tai.Add(bet.PlayerId);
            }
            else
            {
                xiuStake = checked(xiuStake + bet.Amount);
                xiu.Add(bet.PlayerId);
            }
        }

        return new SideTotals(taiStake, tai.Count, xiuStake, xiu.Count);
    }

    /// <summary>Every chip of the round: what it shows once betting stopped (every chip is down by <see cref="TaiXiuMd5VirtualPlan.LastShare"/> of it).</summary>
    public SideTotals All => ShownAt(TimeSpan.MaxValue);
}

/// <summary>
/// Draws a round of Tài Xỉu MD5's virtual table (Phiếu B M2, 2026-12-17; docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §13), as Tài Xỉu Jackpot's
/// (TaiXiuC5JackpotVirtualPlan). Pure: the same session and guests give the same round on every host — its draws are seeded by the session's
/// number and the guest (<see cref="Random"/>: no money depends on them). It takes the session's number, its betting time and the names — never
/// the dice nor anyone's bet. A guest bets one side a round, as MD5 lets a player (§0), once mostly and up to three times, with the window's
/// own chips (TXM:118, <c>listDataBet</c> 1K…50M), later rather than earlier; every chip is down by <see cref="LastShare"/> of the betting time:
/// none is ever shown after the close.
/// </summary>
internal static class TaiXiuMd5VirtualPlan
{
    /// <summary>How many of the table's guests bet in a round, per cent, without bot settings (their <c>bet_percent</c> otherwise).</summary>
    public const int BetChance = 90;

    /// <summary>The share of the betting time every chip is down by.</summary>
    public const double LastShare = 0.9;

    private const ulong BetSalt = 0x2100_0D50_0000_0001UL;

    // The window's chips by how often a guest stakes them: a proposal (the lane's, 2026-12-17) — about 600 000 a chip on average, so a room of a
    // hundred guests shows some tens of millions a side, the 10M and 50M chips seldom.
    private static readonly (long Chip, int Weight)[] Chips =
        [(1_000, 150), (10_000, 320), (50_000, 230), (100_000, 160), (500_000, 85), (1_000_000, 40), (10_000_000, 12), (50_000_000, 3)];

    // How many times the chip is clicked for one entry.
    private static readonly (int Clicks, int Weight)[] Clicks = [(1, 60), (2, 25), (3, 15)];

    // How many entries a guest makes in a round, all on its side.
    private static readonly (int Entries, int Weight)[] Entries = [(1, 70), (2, 22), (3, 8)];

    /// <summary>The chips of session <paramref name="sid"/> over its betting <paramref name="window"/>, in the order they are put down.</summary>
    /// <param name="betChance">How often a guest bets, per cent: the bot settings' share when given, else <see cref="BetChance"/>.</param>
    public static TaiXiuMd5VirtualRound ForRound(long sid, TimeSpan window, IReadOnlyList<TaiXiuMd5Guest> guests, int betChance = BetChance)
    {
        ArgumentNullException.ThrowIfNull(guests);
        var bets = new List<TaiXiuMd5GuestBet>();
        if (window <= TimeSpan.Zero)
        {
            return new TaiXiuMd5VirtualRound(sid, window, bets);
        }

        foreach (var guest in guests)
        {
            var random = new Random(Seed(sid, guest.PlayerId));
            if (random.Next(100) >= betChance)
            {
                continue;
            }

            var side = random.Next(2) == 0 ? Side.Tai : Side.Xiu;
            var entries = Pick(Entries, random);
            for (var i = 0; i < entries; i++)
            {
                var at = TimeSpan.FromTicks((long)(window.Ticks * LastShare * Math.Pow(random.NextDouble(), 0.6)));
                bets.Add(new TaiXiuMd5GuestBet(guest.PlayerId, side, Pick(Chips, random) * Pick(Clicks, random), at));
            }
        }

        return new TaiXiuMd5VirtualRound(sid, window, [.. bets.OrderBy(bet => bet.At).ThenBy(bet => bet.PlayerId).ThenBy(bet => bet.Amount)]);
    }

    private static T Pick<T>((T Value, int Weight)[] table, Random random)
    {
        var roll = random.Next(table.Sum(entry => entry.Weight));
        foreach (var (value, weight) in table)
        {
            if (roll < weight)
            {
                return value;
            }

            roll -= weight;
        }

        throw new InvalidOperationException("A weight table adds up to more than its weights.");
    }

    private static int Seed(long sid, long playerId) =>
        (int)(BotPresence.Mix(BotPresence.Mix((ulong)sid ^ BetSalt) ^ (ulong)playerId) & int.MaxValue);
}

/// <summary>A round of the virtual table as this host drew it: its plan, and the names of the guests it was drawn for.</summary>
internal sealed record TaiXiuMd5DrawnRound(TaiXiuMd5VirtualRound Plan, IReadOnlyList<TaiXiuMd5Guest> Guests)
{
    private readonly Dictionary<long, string> _names = Guests.ToDictionary(guest => guest.PlayerId, guest => guest.DisplayName);

    /// <summary>The name a guest of the round is shown under.</summary>
    public string NameOf(long playerId) => _names[playerId];

    /// <summary>
    /// The guests whose side <paramref name="dice"/> win, each with its net as the game pays a bet: every chip returns
    /// <see cref="Md5Settlement.ReturnOf"/> of itself — the settlement's own function, 1.98 the stake included —, less what the guest put down. A
    /// guest bets one side a round (<see cref="TaiXiuMd5VirtualPlan"/>), so none of its chips lost; a guest of the losing side is not here.
    /// </summary>
    public IReadOnlyList<TaiXiuRoundWinner> WinnersOf(Dice dice) =>
        [.. Plan.Bets
            .Where(bet => bet.Side == dice.Winner)
            .GroupBy(bet => bet.PlayerId)
            .Select(chips => new TaiXiuRoundWinner(NameOf(chips.Key), chips.Sum(bet => checked(Md5Settlement.ReturnOf(bet.Amount) - bet.Amount))))];
}

/// <summary>
/// Tài Xỉu MD5's virtual table on this host (Phiếu B M2; the lead, 2026-12-17: "bàn ảo không tiền, không dòng DB", as Sicbo's "Ảo toàn bộ" and Tài
/// Xỉu Jackpot's): the crowd's names CrowdNames gives game 2100 shown betting — display only: no bet, no row, no ledger entry, no wallet. Each
/// session's plan is drawn once on this host — as the narrator first asks of it, or a 2009 of a session it no longer keeps — and the same on every
/// host (<see cref="TaiXiuMd5VirtualPlan"/>). Its chips are told with the round's own positions wherever the sides' totals are (the narrator:
/// 2000, 2007, 2006's <c>tUB</c>/<c>tUS</c>, the lobby's 2011 and 1015), and listed in the session's detail (2009) beside the real bets, so the
/// detail's sums — the client adds them up itself, TKP5:152-183 — are the totals the round showed. Off ⇒ nothing.
/// </summary>
internal sealed class TaiXiuMd5VirtualTable(TaiXiuMd5Crowd crowd) : ITaiXiuShownGuests
{
    /// <summary>How many sessions' plans the table keeps: the one taking bets and those a 2009 asks of most (the popup's arrows walk back).</summary>
    public const int PlansKept = 64;

    private readonly Lock _lock = new();
    private readonly Dictionary<long, TaiXiuMd5DrawnRound> _drawn = [];
    private readonly Queue<long> _order = new();

    public bool Enabled => crowd.Enabled;

    /// <inheritdoc/>
    public SideTotals Shown(RoundRecord round, SideTotals positions, TimeSpan sinceOpened)
    {
        ArgumentNullException.ThrowIfNull(round);
        if (DrawnOf(round.Sid, round.OpensAt, round.ClosesAt) is not { } drawn)
        {
            return positions;
        }

        var shown = round.Status == RoundStatus.Open ? drawn.Plan.ShownAt(sinceOpened) : drawn.Plan.All;
        return positions with
        {
            TaiStake = checked(positions.TaiStake + shown.TaiStake),
            TaiPlayers = checked(positions.TaiPlayers + shown.TaiPlayers),
            XiuStake = checked(positions.XiuStake + shown.XiuStake),
            XiuPlayers = checked(positions.XiuPlayers + shown.XiuPlayers),
        };
    }

    /// <inheritdoc/>
    public IReadOnlyList<TaiXiuRoundWinner> WinnersOf(RoundRecord settled)
    {
        ArgumentNullException.ThrowIfNull(settled);
        return settled.Dice is { } dice && DrawnOf(settled.Sid, settled.OpensAt, settled.ClosesAt) is { } drawn ? drawn.WinnersOf(dice) : [];
    }

    /// <summary>
    /// What the table shows of <paramref name="round"/> now, for the admin page (game.virtual_table_shown, V975): the round's guests, and by
    /// side (1 Tài, 2 Xỉu) the chips down and whose they are. Null while the table shows nobody. Any thread; no I/O.
    /// </summary>
    public VirtualTableShown? ForAdmin(RoundRecord round, TimeSpan sinceOpened)
    {
        ArgumentNullException.ThrowIfNull(round);
        if (DrawnOf(round.Sid, round.OpensAt, round.ClosesAt) is not { } drawn)
        {
            return null;
        }

        var shown = Shown(round, default, sinceOpened);
        VirtualGateShown[] gates = [new((int)Side.Tai, shown.TaiStake, shown.TaiPlayers), new((int)Side.Xiu, shown.XiuStake, shown.XiuPlayers)];
        return new VirtualTableShown(round.Id, drawn.Guests.Count, [.. gates.Where(gate => gate.Stake > 0)]);
    }

    /// <summary>
    /// <paramref name="session"/> as its detail shows it: its real bets and every chip the table showed in it, each under its guest's name and at
    /// the time it went down, in the order they went in. The session itself while off.
    /// </summary>
    public Md5Session WithGuests(Md5Session session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (DrawnOf(session.Sid, session.OpensAt, session.ClosesAt) is not { Plan.Bets.Count: > 0 } drawn)
        {
            return session;
        }

        var guests = drawn.Plan.Bets.Select(bet => new Md5SessionBet(bet.PlayerId, drawn.NameOf(bet.PlayerId), bet.Side, bet.Amount, session.OpensAt + bet.At));
        return session with { Bets = [.. session.Bets.Concat(guests).OrderBy(bet => bet.PlacedAt)] };
    }

    /// <summary>
    /// Session <paramref name="sid"/> as this host drew it, drawn now if it has not been: once a session — the first kept wins. Null while off, or
    /// while this host cannot say who stands at the table yet (<see cref="TaiXiuMd5Crowd.Knows"/>): nothing is kept then, and the session is drawn
    /// once it can. Drawn outside the lock (the crowd's names are many), kept under it.
    /// </summary>
    public TaiXiuMd5DrawnRound? DrawnOf(long sid, DateTimeOffset opensAt, DateTimeOffset closesAt)
    {
        if (!crowd.Enabled)
        {
            return null;
        }

        lock (_lock)
        {
            if (_drawn.TryGetValue(sid, out var kept))
            {
                return kept;
            }
        }

        if (!crowd.Knows)
        {
            return null;
        }

        var guests = crowd.GuestsAt(opensAt);
        var plan = TaiXiuMd5VirtualPlan.ForRound(sid, closesAt - opensAt, guests, LiveBotKnobs.BetPercent(crowd.Knobs, TaiXiuMd5VirtualPlan.BetChance));
        var drawn = new TaiXiuMd5DrawnRound(plan, guests);
        lock (_lock)
        {
            if (_drawn.TryGetValue(sid, out var kept))
            {
                return kept;
            }

            _drawn[sid] = drawn;
            _order.Enqueue(sid);
            while (_order.Count > PlansKept)
            {
                _drawn.Remove(_order.Dequeue());
            }

            return drawn;
        }
    }
}
