using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Text.Json;
using System.Threading.Channels;
using Platform.Core.Time;
using Platform.Infrastructure.Tables;

namespace Platform.GameHost.Tables;

/// <summary>
/// The admin's levers over the card deals as this HOST keeps them (docs/THIET-KE-CAN-THIEP-GAME-BAI.md §6–7): read from
/// the database every <see cref="Period"/>, off every table's loop, and the deals they steered written down in the
/// background. A table asks <see cref="SteerFor"/> and is told at once; it never waits for any of this.
/// </summary>
/// <remarks>
/// <para><b>The lab gate.</b> Nothing is steered while public sign-up is open (<c>IdentityOptions.RegistrationClosed</c>,
/// as every other intervention): the levers are not even read then.</para>
/// <para><b>Trouble is "no lever".</b> A read that fails leaves the deals to the cryptographic shuffle until a read
/// succeeds — the auto-lose's rule: a lever that cannot be read forces nothing.</para>
/// <para><b>A set hand is spent once.</b> The deal that applies it marks it spent HERE at once — no later deal of this
/// host is offered it — and the writer stamps its row applied (status 1 → 2, under that condition). Until a read no
/// longer finds it pending, the mark stands.</para>
/// <para><b>Ranks.</b> A player's rank is what its game's bias gives its effective label (<c>coalesce(label, kind)</c>,
/// V034; the ranks V097, docs/THIET-KE-BOT-GAME-BAI.md §7.2), read for the players this host's tables seat — by default
/// TEST 3, BOT 2, everybody else — a VIP (a user, owner 2026-10-28), the admin, a player with no label — 0
/// (<see cref="CardLabelRanks.TestFirst"/>). A player seated less than a period ago may not be read yet: it ranks as
/// everybody else until it is.</para>
/// <para><b>A bot's recovery</b> (docs/THIET-KE-BOT-GAME-BAI.md §12). For a game whose bots are on with a loss cap and a
/// recovery mode, every read also reads the nets of the seated bots' card rounds settled since the business day began
/// (<see cref="BotRecovery"/>): a recovering bot's deals at that game are steered before the bias, after a set hand. The
/// figures are the ledger's at each read, never a count kept here; a read of them that fails recovers nobody until one
/// succeeds, and leaves the other levers as they are.</para>
/// <para><b>A round given away</b> (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F). For a game whose bots are on with a share above
/// 0, a deal that seats people beside bots may be drawn as one the bots give to them, after a set hand and a recovery. A share
/// that follows the day reads the seated people's nets at every read; a read of them that fails gives nothing away until one
/// succeeds (closed: the bots play to win), and leaves the other levers as they are.</para>
/// </remarks>
/// <param name="players">The players this host's tables seat or keep a place for, now.</param>
/// <param name="labClosed">Whether public sign-up is closed: the lab gate, asked at every read.</param>
/// <param name="botSettings">Every card game's bot settings as the bots' director last read them — none while it cannot: what tells a game's recovery. Null: no recovery.</param>
/// <param name="calendar">The business day a recovery counts a bot's rounds in. Null: no recovery.</param>
internal sealed class DealLevers(
    ICardDealLevers store, Func<IEnumerable<long>> players, Func<bool> labClosed, TimeProvider time, ILogger logger,
    Func<IEnumerable<CardBotSettingsRow>>? botSettings = null, BusinessCalendar? calendar = null) : IDealLevers
{
    /// <summary>How often the levers are read: a change reaches the next deals within it.</summary>
    public static readonly TimeSpan Period = TimeSpan.FromSeconds(2);

    /// <summary>The pause before a journal line that got no answer is written again, doubled each time.</summary>
    public static readonly TimeSpan WriteRetryFirst = TimeSpan.FromMilliseconds(200);

    /// <summary>Attempts at one journal line before it is given up (logged).</summary>
    public const int WriteAttempts = 6;

    private const int TestLabel = 6;
    private const int BotLabel = 2;
    private const int VipLabel = 7;

    private readonly ConcurrentDictionary<long, byte> _spent = new();
    private readonly Channel<DealSteered> _toWrite = Channel.CreateUnbounded<DealSteered>(new UnboundedChannelOptions { SingleReader = true });
    private volatile Levers _now = Levers.None;

    // The read loop's own: reads that failed in a row, and reads of the bots' nets and of the people's that failed in a row.
    private int _failures;
    private int _recoveryFailures;
    private int _giveFailures;

    /// <summary>The rank <paramref name="ranks"/> give an effective label: TEST, BOT and VIP their own, any other label the rest's.</summary>
    public static int RankOf(int effectiveLabel, CardLabelRanks ranks) => effectiveLabel switch
    {
        TestLabel => ranks.Test,
        BotLabel => ranks.Bot,
        VipLabel => ranks.Vip,
        _ => ranks.Other,
    };

    public DealSteer? SteerFor(int gameId, ImmutableArray<DealtSeat> seats)
    {
        var now = _now;
        if (!now.Read)
        {
            return null;
        }

        SetHand? setHand = null;
        foreach (var waiting in now.SetHands)
        {
            if (waiting.GameId == gameId && !_spent.ContainsKey(waiting.Hand.Id) && seats.Any(dealt => dealt.PlayerId == waiting.Hand.PlayerId))
            {
                setHand = waiting.Hand;
                break;
            }
        }

        var recovery = setHand is null ? RecoveryOf(now, gameId, seats) : null;
        var give = setHand is null && recovery is null ? GiveOf(now, gameId, seats) : null;
        var game = now.Bias.GetValueOrDefault(gameId);
        var bias = game?.Percent ?? 0;
        if (setHand is null && recovery is null && give is null && bias <= 0)
        {
            return null;
        }

        var ranks = game?.Ranks ?? CardLabelRanks.TestFirst;
        return new DealSteer(bias, [.. seats.Select(dealt => RankOf(now.Labels.GetValueOrDefault(dealt.PlayerId), ranks))], setHand, recovery, give);
    }

    public void Steered(DealSteered steered)
    {
        if (steered.SetHand is { } setHand)
        {
            _spent.TryAdd(setHand.Id, 0);
        }

        // Unbounded: a write is refused only once the channel is completed, and nothing completes it.
        _toWrite.Writer.TryWrite(steered);
    }

    public Task RunAsync(CancellationToken stop) => Task.WhenAll(ReadEveryPeriodAsync(stop), WriteAsync(stop));

    /// <summary>ONE read of the levers. The read loop's body; tests take it by hand.</summary>
    internal async Task ReadAsync(CancellationToken stop)
    {
        try
        {
            if (!labClosed())
            {
                _now = Levers.None;
                _failures = 0;
                return;
            }

            var rows = await store.ReadAsync(stop);
            var setHands = ImmutableArray.CreateBuilder<WaitingHand>(rows.SetHands.Count);
            foreach (var row in rows.SetHands.OrderBy(row => row.Id))
            {
                if (Parse(row) is { } hand)
                {
                    setHands.Add(new WaitingHand(row.GameId, hand));
                }
            }

            var bias = rows.Bias.Where(row => row.Percent > 0).ToFrozenDictionary(row => (int)row.GameId);
            var rules = RecoveryRules();
            var gives = GiveRules();
            FrozenDictionary<long, int> labels = FrozenDictionary<long, int>.Empty;
            if (bias.Count > 0 || setHands.Count > 0 || rules.Length > 0 || gives.Length > 0)
            {
                var seated = players().Distinct().ToArray();
                if (seated.Length > 0)
                {
                    labels = (await store.LabelsAsync(seated, stop)).ToFrozenDictionary(label => label.Key, label => (int)label.Value);
                }
            }

            var recovering = rules.Length > 0 ? await RecoveringAsync(rules, labels, stop) : FrozenDictionary<int, GameRecovery>.Empty;
            var giving = gives.Length > 0 ? await GivingAsync(gives, labels, stop) : Giving.None;

            // A set hand no longer pending in the database was stamped applied (or cancelled): its mark here is done.
            var pending = rows.SetHands.Select(row => row.Id).ToHashSet();
            foreach (var id in _spent.Keys.Where(id => !pending.Contains(id)))
            {
                _spent.TryRemove(id, out _);
            }

            _now = new Levers(Read: true, bias, setHands.ToImmutable(), labels, recovering, giving);
            _failures = 0;
        }
        catch (Exception fault) when (fault is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            _now = Levers.None;
            var failures = ++_failures;
            if (int.IsPow2(failures))
            {
                TableLog.LeversNotRead(logger, failures, TableLog.Describe(fault));
            }
        }
    }

    /// <summary>
    /// The deal's recovering bots at <paramref name="gameId"/>, the deepest loss first: none at a deal of bots alone while
    /// the game recovers only where a person sits, and none when every seat of the deal recovers — nobody to take from.
    /// </summary>
    private static DealRecovery? RecoveryOf(Levers now, int gameId, ImmutableArray<DealtSeat> seats)
    {
        if (!now.Recovering.TryGetValue(gameId, out var game))
        {
            return null;
        }

        // A person: a seat whose label was read and is not BOT. A player not read yet is nobody yet — the closed side.
        if (game.PeopleOnly && !seats.Any(dealt => now.Labels.TryGetValue(dealt.PlayerId, out var label) && label != BotLabel))
        {
            return null;
        }

        var recovering = new List<(int At, long Net)>();
        for (var at = 0; at < seats.Length; at++)
        {
            if (game.Nets.TryGetValue(seats[at].PlayerId, out var net))
            {
                recovering.Add((at, net));
            }
        }

        return recovering.Count == 0 || recovering.Count == seats.Length
            ? null
            : new DealRecovery(game.Mode, [.. recovering.OrderBy(seat => seat.Net).Select(seat => seat.At)]);
    }

    /// <summary>
    /// What a deal of <paramref name="gameId"/> may give away: a game that gives, and a deal of people — a seat whose label was
    /// read and is not BOT; a player not read yet is nobody yet — beside bots.
    /// </summary>
    private static DealGive? GiveOf(Levers now, int gameId, ImmutableArray<DealtSeat> seats)
    {
        if (!now.Giving.ByGame.TryGetValue(gameId, out var game))
        {
            return null;
        }

        var people = ImmutableArray.CreateBuilder<int>();
        var bots = 0;
        long net = 0;
        var lost = 0;
        for (var at = 0; at < seats.Length; at++)
        {
            if (!now.Labels.TryGetValue(seats[at].PlayerId, out var label))
            {
                continue;
            }

            if (label == BotLabel)
            {
                bots++;
                continue;
            }

            people.Add(at);
            if (now.Giving.Nets.TryGetValue(seats[at].PlayerId, out var nets))
            {
                net += nets.Sum();
                lost = Math.Max(lost, GiveShare.LostInARow(nets));
            }
        }

        return people.Count == 0 || bots == 0 ? null : new DealGive(game.Percent, game.Auto, net, lost, people.ToImmutable(), game.WinDeals);
    }

    /// <summary>The games whose bots give rounds away or are dealt to win them: on, with either set. None without the director's settings.</summary>
    private CardBotSettingsRow[] GiveRules() =>
        botSettings is null ? [] : [.. botSettings().Where(row => row.Enabled && (row.GivePercent > 0 || row.WinDeals))];

    /// <summary>
    /// What the games give away, and the seated people's nets for the day where a share follows them — from the ledger, at this
    /// read. A read of the nets that fails gives nothing away (closed: never "the person is surely behind" on figures not
    /// read), and is logged.
    /// </summary>
    private async Task<Giving> GivingAsync(CardBotSettingsRow[] rules, FrozenDictionary<long, int> labels, CancellationToken stop)
    {
        var games = rules.ToFrozenDictionary(rule => (int)rule.GameId, rule => new GameGive(rule.GivePercent, rule.GiveAuto, rule.WinDeals));
        var people = labels.Where(label => label.Value != BotLabel).Select(label => label.Key).ToArray();
        if (calendar is null || people.Length == 0 || !rules.Any(rule => rule.GiveAuto && rule.GivePercent > 0))
        {
            return new Giving(games, FrozenDictionary<long, IReadOnlyList<long>>.Empty);
        }

        try
        {
            var day = calendar.BusinessDayOf(time.GetUtcNow());
            var nets = await store.NetsSinceAsync(people, calendar.StartOf(day), stop);
            _giveFailures = 0;
            return new Giving(games, nets.ToFrozenDictionary());
        }
        catch (Exception fault) when (fault is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            var failures = ++_giveFailures;
            if (int.IsPow2(failures))
            {
                TableLog.GiveNotRead(logger, failures, TableLog.Describe(fault));
            }

            return Giving.None;
        }
    }

    /// <summary>The games whose bots recover: on, with a loss cap above 0 and a mode the dealer knows. None without the director's settings or a calendar.</summary>
    private CardBotSettingsRow[] RecoveryRules() =>
        botSettings is null || calendar is null
            ? []
            : [.. botSettings().Where(row => row.Enabled && row.LossCap > 0 && row.RecoveryMode is (short)RecoveryMode.Light or (short)RecoveryMode.Strong)];

    /// <summary>
    /// The seated bots that are recovering, by game, with their nets for the day — from the ledger, at this read. A read of
    /// the nets that fails recovers nobody (closed: never "it surely lost" on figures not read), and is logged.
    /// </summary>
    private async Task<FrozenDictionary<int, GameRecovery>> RecoveringAsync(CardBotSettingsRow[] rules, FrozenDictionary<long, int> labels, CancellationToken stop)
    {
        var bots = labels.Where(label => label.Value == BotLabel).Select(label => label.Key).ToArray();
        if (bots.Length == 0)
        {
            return FrozenDictionary<int, GameRecovery>.Empty;
        }

        IReadOnlyDictionary<long, IReadOnlyList<long>> nets;
        try
        {
            var day = calendar!.BusinessDayOf(time.GetUtcNow());
            nets = await store.NetsSinceAsync(bots, calendar.StartOf(day), stop);
            _recoveryFailures = 0;
        }
        catch (Exception fault) when (fault is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            var failures = ++_recoveryFailures;
            if (int.IsPow2(failures))
            {
                TableLog.RecoveryNotRead(logger, failures, TableLog.Describe(fault));
            }

            return FrozenDictionary<int, GameRecovery>.Empty;
        }

        IReadOnlyList<long> NetsOf(long bot) => nets.TryGetValue(bot, out var own) ? own : [];
        return rules.ToFrozenDictionary(
            rule => (int)rule.GameId,
            rule => new GameRecovery(
                (RecoveryMode)rule.RecoveryMode,
                rule.RecoverWithPeopleOnly,
                bots.Where(bot => BotRecovery.IsRecovering(NetsOf(bot), rule.LossCap, rule.RecoveryExit)).ToFrozenDictionary(bot => bot, bot => NetsOf(bot).Sum())));
    }

    /// <summary>A set hand's kind as its row says it (<c>strongest</c>, <c>weakest</c>, <c>named:&lt;hand&gt;</c>); null for a kind this host does not know.</summary>
    internal static SetHand? Parse(CardSetHandRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        const string named = "named:";
        return row.Kind switch
        {
            "strongest" => new SetHand(row.Id, row.PlayerId, SetHandKind.Strongest, null),
            "weakest" => new SetHand(row.Id, row.PlayerId, SetHandKind.Weakest, null),
            var kind when kind.Length > named.Length && kind.StartsWith(named, StringComparison.Ordinal) =>
                new SetHand(row.Id, row.PlayerId, SetHandKind.Named, kind[named.Length..]),
            _ => null,
        };
    }

    /// <summary>The line a steered deal is written down as.</summary>
    internal static CardDealSteeredRow RowOf(DealSteered steered)
    {
        ArgumentNullException.ThrowIfNull(steered);
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartArray();
            foreach (var seat in steered.Seats)
            {
                json.WriteStartObject();
                json.WriteNumber("seat", seat.Seat);
                json.WriteNumber("player", seat.PlayerId);
                json.WriteNumber("rank", seat.Rank);
                json.WriteNumber("strength", seat.Strength);
                json.WriteEndObject();
            }

            json.WriteEndArray();
        }

        return new CardDealSteeredRow(
            steered.RoundId, (short)steered.GameId, (short)steered.Lever, steered.SetHand?.Id, steered.Goal, steered.Candidates, steered.Reached,
            System.Text.Encoding.UTF8.GetString(buffer.ToArray()));
    }

    private async Task ReadEveryPeriodAsync(CancellationToken stop)
    {
        try
        {
            while (true)
            {
                await ReadAsync(stop);
                await Task.Delay(Period, time, stop);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The host ended.
        }
    }

    /// <summary>Every steered deal, in turn: written, or given up after <see cref="WriteAttempts"/> (logged). Lines still waiting when the host ends are lost.</summary>
    private async Task WriteAsync(CancellationToken stop)
    {
        try
        {
            await foreach (var steered in _toWrite.Reader.ReadAllAsync(stop))
            {
                var row = RowOf(steered);
                var pause = WriteRetryFirst;
                for (var attempt = 1; ; attempt++)
                {
                    try
                    {
                        await store.WriteSteeredAsync(row, stop);
                        break;
                    }
                    catch (Exception fault) when (fault is not OperationCanceledException || !stop.IsCancellationRequested)
                    {
                        if (attempt >= WriteAttempts)
                        {
                            TableLog.SteeredNotWritten(logger, steered.RoundId, attempt, TableLog.Describe(fault));
                            break;
                        }
                    }

                    await Task.Delay(pause, time, stop);
                    pause *= 2;
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The host ended.
        }
    }

    /// <summary>A set hand waiting, and its game.</summary>
    private sealed record WaitingHand(int GameId, SetHand Hand);

    /// <summary>One game's recovery as a read found it.</summary>
    /// <param name="Nets">Each recovering bot seated now, and its net for the business day.</param>
    private sealed record GameRecovery(RecoveryMode Mode, bool PeopleOnly, FrozenDictionary<long, long> Nets);

    /// <summary>One game's share of rounds given away, as a read found it.</summary>
    private sealed record GameGive(int Percent, bool Auto, bool WinDeals);

    /// <summary>What the games give away as one read found it; <see cref="None"/> when nothing is.</summary>
    /// <param name="Nets">Each seated person's nets for the business day, oldest first, where a share follows them.</param>
    private sealed record Giving(FrozenDictionary<int, GameGive> ByGame, FrozenDictionary<long, IReadOnlyList<long>> Nets)
    {
        public static Giving None { get; } = new(FrozenDictionary<int, GameGive>.Empty, FrozenDictionary<long, IReadOnlyList<long>>.Empty);
    }

    /// <summary>The levers as one read found them; <see cref="None"/> before the first read, after a failed one, and while the lab gate is open.</summary>
    /// <param name="Labels">The effective label of each seated player that was read.</param>
    private sealed record Levers(
        bool Read, FrozenDictionary<int, CardDealBiasRow> Bias, ImmutableArray<WaitingHand> SetHands, FrozenDictionary<long, int> Labels, FrozenDictionary<int, GameRecovery> Recovering, Giving Giving)
    {
        public static Levers None { get; } = new(false, FrozenDictionary<int, CardDealBiasRow>.Empty, [], FrozenDictionary<long, int>.Empty, FrozenDictionary<int, GameRecovery>.Empty, Giving.None);
    }
}
