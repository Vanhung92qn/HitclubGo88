using System.Globalization;
using System.Text.Json.Nodes;
using Games.Baccarat;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Baccarat;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.Baccarat;
using Platform.Protocol.Baccarat.Classic;
using Platform.Protocol.Cc30;

namespace Platform.GameHost.Games.Baccarat.Classic;

/// <summary>
/// Tells Baccarat Classic's table what happens to it (docs/cong/go88/HOP-DONG-BACCARAT-3997.md §3, §7, §8). It reads the
/// round and the database's clock exactly as <see cref="BaccaratNarrator"/> does — the same store, the same
/// <see cref="BaccaratNarration"/>, the same virtual table, the same guests' chat, the same switch cache — and differs ONLY
/// in what it writes, because the 3997 bundle spells a table its own way:
/// <list type="bullet">
/// <item>Kim Tài has five messages (<c>tsu</c>, <c>tbr</c>, <c>psu</c>, and the per-player <c>pse</c>/<c>pfe</c>); Classic
///   has ONE, <c>state-updated</c> on the table's channel, carrying the whole table under a version strictly above the last.
///   A new round, a new phase, fresh bets and a change of seats are all that one message here.</item>
/// <item>🔴 The coup and the money are the PLAYER's frame, not the table's (contract §8): at phase 3 every socket gets its
///   own <c>state-updated</c> carrying <c>cif</c> and <c>gwrs</c>, and at phase 4 of a settled round one carrying the
///   returns as well. The table frame of those phases goes too — the client needs the seats and the totals — but it holds
///   no card.</item>
/// <item>Its gate numbers are the bundle's, not the family's (<see cref="BaccaratClassicGates"/>): every amount, limit,
///   rate and winning gate is translated on the way out, in one place.</item>
/// </list>
/// Nothing is told before the database holds it: no card leaves before phase 3, no win before the settlement has committed.
/// A read that fails is tried at the next tick; the client asks for the state itself a second after a phase's declared end.
/// Its loop ending while the host runs fails the host (<see cref="BackgroundLoops"/>).
/// </summary>
internal sealed partial class BaccaratClassicNarrator(
    IBaccaratRoundStore store,
    IGameSwitches switches,
    DatabaseWork database,
    BaccaratRoom room,
    BaccaratCrowd crowd,
    BaccaratVirtualTable shown,
    BaccaratBotChatter chatter,
    BaccaratHistoryStore history,
    Cc30Sockets sockets,
    Cc30Clock clock,
    BaccaratOptions options,
    TimeProvider time,
    ILogger<BaccaratClassicNarrator> logger) : BackgroundService, IAsyncDisposable
{
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(250);

    /// <summary>How often the table is pushed while bets are taken, as Kim Tài's <c>tbr</c> goes.</summary>
    public static readonly TimeSpan BettingEvery = TimeSpan.FromMilliseconds(400);

    /// <summary>What a betting push really covers: the first tick at least <see cref="BettingEvery"/> after the last.</summary>
    public static readonly TimeSpan BettingFrame = Tick * Math.Ceiling(BettingEvery / Tick);

    /// <summary>The seats and the count are pushed no more often than this when nothing else moves.</summary>
    public static readonly TimeSpan SeatsEvery = TimeSpan.FromSeconds(1);

    /// <summary>While no round plays, the table is read this often instead of four times a second.</summary>
    public static readonly TimeSpan IdleEvery = TimeSpan.FromSeconds(2);

    /// <summary>Players whose balances one read after a settlement asks for.</summary>
    private const int BalancesARead = 1_000;

    /// <summary>Whose the crowd's chips are on the wire: no player's id, so the client flies them from the standing crowd.</summary>
    private const long CrowdBettor = 0;

    /// <summary>
    /// The chips this bundle lays out (CFGB:13 <c>CHIPS.rob</c>) — 🔴 NOT Kim Tài's: it has no 2,000,000 chip. The tray is
    /// drawn from the client's own copy (ChipManager_v23997.js:465-470); what the server sends decides the least bet the
    /// client will let through (GW:525-526), so the two must agree.
    /// </summary>
    public static readonly IReadOnlyList<long> Chips =
        [1_000, 5_000, 10_000, 50_000, 100_000, 500_000, 1_000_000, 5_000_000, 10_000_000, 50_000_000];

    private readonly LogThrottle _failures = new(time, TimeSpan.FromSeconds(10));
    private readonly CancellationTokenSource _stop = new();
    private BaccaratView? _view;
    private BaccaratTableFacts? _facts;
    private long _factsRoundId;
    private BaccaratPhase _factsPhase;
    private long _lastBettingAt;
    private long _lastBetId;
    private bool _betsPrimed;
    private long? _rosterReadAt;
    private string? _seatsText;
    private long _lastSeatsAt;
    private Task? _loop;
    private Task? _switching;
    private Task? _supervised;
    private int _disposed;
    private long _idleUntil;
    private long _closedToldFor;
    private int _closed;

    // The game's switch as this host last read it, refreshed every couple of seconds OFF the narrator loop (as Dragon's).
    private readonly Platform.GameHost.Tables.GameSwitchCache _switch = new(switches, [options.GameId], time, logger);

    /// <summary>The table as it is told now; null before the first round was read. Any thread.</summary>
    public BaccaratView? Current => Volatile.Read(ref _view);

    /// <summary>The game is closed from the operator switch and its last round is over: a join is answered 0099. Any thread.</summary>
    public bool Closed => Volatile.Read(ref _closed) == 1;

    /// <summary>
    /// The rules panel this version pushes: its per-gate ceilings and its listed returns BY WIRE GATE, and its chips. One
    /// place, so the join, the catch-up and every table frame tell the same panel.
    /// </summary>
    public static BaccaratClassicFacts FactsOf(BaccaratOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new BaccaratClassicFacts(
            BaccaratClassicGates.ToWireOrder([.. Gates.All.Select(gate => options.Limits.Of((int)gate))]),
            BaccaratClassicGates.ToWireOrder([.. Gates.All.Select(options.Paytable.ListedReturn)]),
            Chips);
    }

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        if (crowd.Nameless)
        {
            Log.VirtualTableNameless(logger, options.GameId);
        }

        _loop = NarrateAsync(_stop.Token);
        _switching = _switch.RunAsync(_stop.Token);
        _supervised = BackgroundLoops.SuperviseAsync("Baccarat Classic's narrator", _stop.Token, _loop, _switching);
        return base.StartAsync(cancellationToken);
    }

    /// <summary>Tells the table until the host is disposed: the sockets still open through the drain still play.</summary>
    public override Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Once: the container disposes the narrator under both its registrations (the service and the hosted service).</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        await _stop.CancelAsync();
        if (_loop is { } loop && _switching is { } switching)
        {
            await Task.WhenAll(loop, switching).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        _stop.Dispose();
        Dispose();
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => _supervised ?? Task.CompletedTask;

    /// <summary>The table frame of a view: its seats and its count as the room holds them now, under <paramref name="version"/>.</summary>
    public BaccaratClassicTable TableState(BaccaratView view, long version, BaccaratClassicChanges? changes = null)
    {
        ArgumentNullException.ThrowIfNull(view);
        return new BaccaratClassicTable
        {
            TableId = room.TableId,
            Version = version,
            GameNumber = view.Round.Gn,
            Phase = (int)view.Phase,
            PhaseStartsMilliseconds = view.StartsMilliseconds,
            PhaseEndMilliseconds = view.EndMilliseconds,
            Seated = room.Seats(),
            PlayerCount = PlayerCount(),
            GateTotals = BaccaratClassicGates.ToWire(view.GateTotals),
            Facts = FactsOf(options),
            // 🔴 Only once a round has ended: an empty rh paints an empty strip over the table (KTEK-CHUNG.md).
            Road = view.Facts.Road.Count > 0 ? [.. view.Facts.Road.Select(RoadGate)] : null,
            LastResult = view.Facts.Road.Count > 0 ? LastResultOf(view.Facts.Road[0]) : null,
            Changes = changes,
        };
    }

    /// <summary>
    /// A player's own frame of a view. Once the coup may be shown it carries it, and at phase 4 of a settled round the
    /// money as well, because this bundle draws both from the player's frame. Before that it is the player's stakes, its
    /// wallet and the clock.
    /// </summary>
    /// <param name="familyStakes">What the player holds in the round, keyed by the FAMILY's gates: translated here.</param>
    public static BaccaratClassicPlayer PlayerState(
        BaccaratView view,
        string tableId,
        long version,
        long playerId,
        string displayName,
        string avatar,
        long gold,
        IReadOnlyDictionary<int, long> familyStakes,
        string? commandId)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(familyStakes);
        var player = new BaccaratClassicPlayer
        {
            PlayerId = playerId,
            Version = version,
            GameNumber = view.Round.Gn,
            TableId = tableId,
            Phase = (int)view.Phase,
            PhaseStartsMilliseconds = view.StartsMilliseconds,
            PhaseEndMilliseconds = view.EndMilliseconds,
            Me = new Cc30TableSeat(playerId, displayName, avatar, gold),
            Stakes = BaccaratClassicGates.ToWire(familyStakes),
            Staked = familyStakes.Values.Sum(),
            SqueezeGate = SqueezeOf(familyStakes),
            CommandId = commandId,
        };
        if (!view.ResultShown)
        {
            return player;
        }

        player = player with { Reveal = RevealOf(view.Round.Coup) };
        return view.Phase == BaccaratPhase.Finish && view.Wins is { } wins
            ? player with { Wins = WinsOf(wins) }
            : player;
    }

    /// <summary>
    /// The coup as this bundle reads it, with the gates it wins in ITS numbering. 🔴 On a tie only gate 3 goes out: the
    /// client appends 2 and 4 itself when it sees a 3 (FIN:78-80), and sending them as well pays the boxes twice on screen.
    /// </summary>
    public static BaccaratClassicReveal RevealOf(Coup coup)
    {
        ArgumentNullException.ThrowIfNull(coup);
        return new BaccaratClassicReveal(
            new BaccaratClassicHand([.. coup.Player.Select(card => card.Code)], coup.PlayerTwoCardPoints, coup.PlayerPoints, coup.PlayerPair),
            new BaccaratClassicHand([.. coup.Banker.Select(card => card.Code)], coup.BankerTwoCardPoints, coup.BankerPoints, coup.BankerPair),
            [.. Gates.Winning(OutcomeClass.Of(coup)).Select(BaccaratClassicGates.WireOf).Order()]);
    }

    /// <summary>
    /// What a settled round paid, by wire gate and by player, from what the ledger moved
    /// (<see cref="BaccaratNarration.Wins"/>). The virtual crowd's share is left out: it has no row of its own here, for the
    /// client would draw an unknown id onto the table.
    /// </summary>
    public static BaccaratClassicWins WinsOf(BaccaratRoundWins wins)
    {
        ArgumentNullException.ThrowIfNull(wins);
        var gates = new Dictionary<int, long>();
        var players = new Dictionary<long, BaccaratClassicWin>();
        foreach (var (playerId, played) in wins.Players)
        {
            var returned = new List<BaccaratClassicGateWin>(played.Gates.Count);
            long won = 0;
            long refunded = 0;
            foreach (var gate in played.Gates.Where(gate => gate.Returned > 0))
            {
                var wire = BaccaratClassicGates.WireOf(gate.Gate);
                gates[wire] = gates.GetValueOrDefault(wire) + gate.Returned;
                returned.Add(new BaccaratClassicGateWin(wire, gate.Returned));

                // A tie gives a Player or Banker stake back and no more: the client counts that apart ("hoàn", tam).
                if (gate.Net == 0)
                {
                    refunded += gate.Returned;
                }
                else
                {
                    won += gate.Returned;
                }
            }

            if (returned.Count > 0 && playerId != BaccaratNarration.CrowdBettor)
            {
                players[playerId] = new BaccaratClassicWin(won, refunded, returned);
            }
        }

        return new BaccaratClassicWins(gates, players);
    }

    /// <summary>
    /// Which hand a player may squeeze: the one it has more money on (2 the Player's, 4 the Banker's, in wire numbering —
    /// ShowNANResultStateBacarat.js:71-79). None when it backed neither or both the same; the client then plays the
    /// ordinary reveal, and only a player who turned the setting on sees any squeeze at all (GameDirector3997.js:71).
    /// </summary>
    public static int? SqueezeOf(IReadOnlyDictionary<int, long> familyStakes)
    {
        ArgumentNullException.ThrowIfNull(familyStakes);
        var player = familyStakes.GetValueOrDefault((int)Gate.Player);
        var banker = familyStakes.GetValueOrDefault((int)Gate.Banker);
        return player == banker
            ? null
            : BaccaratClassicGates.WireOf(player > banker ? (int)Gate.Player : (int)Gate.Banker);
    }

    /// <summary>What one player holds in a round, by the family's gates, out of the round's bets.</summary>
    public static IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>> StakesOf(IReadOnlyList<PlacedBet> bets)
    {
        ArgumentNullException.ThrowIfNull(bets);
        var byPlayer = new Dictionary<long, IReadOnlyDictionary<int, long>>();
        foreach (var bet in bets)
        {
            if (!byPlayer.TryGetValue(bet.PlayerId, out var gates))
            {
                byPlayer[bet.PlayerId] = gates = new Dictionary<int, long>();
            }

            var mutable = (Dictionary<int, long>)gates;
            mutable[bet.GateId] = mutable.GetValueOrDefault(bet.GateId) + bet.Amount;
        }

        return byPlayer;
    }

    /// <summary>The gate a finished round's strip draws: the winner alone, in wire numbering (contract §7.1).</summary>
    private static int RoadGate(BaccaratRoadResult result) => BaccaratClassicGates.WireOf(result.Winner);

    private static BaccaratClassicLastResult LastResultOf(BaccaratRoadResult result) => new(
        BaccaratClassicGates.WireOf(result.Winner), result.PlayerPair, result.BankerPair, result.PlayerPoints, result.BankerPoints);

    private async Task NarrateAsync(CancellationToken stop)
    {
        using var ticks = new PeriodicTimer(Tick, time);
        try
        {
            // The chat's last lines from before this host started, back in the room before the guests say their first.
            await room.RestoreChatAsync(stop);
            do
            {
                if (time.GetTimestamp() < Volatile.Read(ref _idleUntil))
                {
                    continue;
                }

                try
                {
                    if (!await StepAsync(stop))
                    {
                        Volatile.Write(ref _idleUntil, time.GetTimestamp() + (long)(IdleEvery.TotalSeconds * time.TimestampFrequency));
                    }
                }
                catch (Exception ex) when (!stop.IsCancellationRequested)
                {
                    if (_failures.TryWrite(out var heldBack))
                    {
                        Log.StepFailed(logger, ex, heldBack);
                    }
                }
            }
            while (await ticks.WaitForNextTickAsync(stop));
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The host is disposed.
        }
    }

    /// <summary>One read of the table and what it tells; false when no round plays (<see cref="IdleEvery"/>).</summary>
    private async Task<bool> StepAsync(CancellationToken stop)
    {
        var seen = await database.BackgroundAsync(store.ReadLatestRoundSeenAsync, stop);
        clock.Observe(seen.Clock);
        if (seen.Round is not { } round)
        {
            return false;
        }

        var playing = round.IsLive || seen.Clock <= round.Times.Ends + BaccaratClassicSession.StoppedAfter;
        var (phase, starts, end) = BaccaratNarration.Shown(round, seen.Clock);
        var previous = _view;
        var newRound = previous is null || previous.Round.Id != round.Id;
        if (!newRound && previous!.Phase == phase)
        {
            return await SamePhaseAsync(round, phase, starts, end, previous, playing, stop);
        }

        await RefreshFactsAsync(round, phase, newRound, stop);
        if (newRound)
        {
            // A round opened: the game is open again (the switch gates the round-opening statement).
            Volatile.Write(ref _closed, 0);
            await SeatAsync(round, stop);
            // Bets made before this host first saw the round (it started in the middle of one) are not told as new.
            _lastBetId = 0;
            _betsPrimed = phase == BaccaratPhase.Start;
        }

        if (phase >= BaccaratPhase.EndBetting)
        {
            shown.Close(round.Id);
        }

        var gateTotals = phase == BaccaratPhase.Start
            ? (IReadOnlyDictionary<int, long>)new Dictionary<int, long>()
            : shown.Totals(await database.BackgroundAsync(token => store.ReadGateTotalsAsync(round.Id, token), stop));

        // The coup may be told: the players' frames need what each of them holds, so the round's bets are read once here
        // and used both for the stakes and — at a settled phase 4 — for what the settlement paid.
        var tellPlayers = phase >= BaccaratPhase.ShowResult && round.Status is BaccaratRoundStatus.Closed or BaccaratRoundStatus.Settled;
        IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>> stakes = new Dictionary<long, IReadOnlyDictionary<int, long>>();
        BaccaratRoundWins? wins = null;
        if (tellPlayers)
        {
            var bets = await database.BackgroundAsync(token => store.ReadRoundBetsAsync(round.Id, token), stop);
            stakes = StakesOf(bets);
            if (phase == BaccaratPhase.Finish && round.Status == BaccaratRoundStatus.Settled)
            {
                wins = BaccaratNarration.Wins(round, bets, [.. room.Seats().Select(seat => seat.PlayerId)], options.Paytable, shown.Bets(round.Id));

                // 🔴 Before the frames below, not after: the finish frame carries the wallet the client then believes, and
                // a read that fails here leaves the whole finish to the next tick instead of telling it with stale money.
                await RereadBalancesAsync(stop);
            }
        }

        var next = new BaccaratView(round, phase, starts, end, gateTotals, _facts!, wins);
        var state = TableState(next, clock.NextVersion());
        next = next with { TableVersion = state.Version };
        Volatile.Write(ref _view, next);
        if (phase == BaccaratPhase.Betting)
        {
            _lastBettingAt = time.GetTimestamp();
        }

        Broadcast(BaccaratClassicFrames.Table(state));
        if (tellPlayers)
        {
            TellPlayers(next, stakes);
        }

        if (wins is not null)
        {
            chatter.Finished(round.Id, wins);
            shown.Paid(round);
        }
        else if (round.Status is BaccaratRoundStatus.Voiding or BaccaratRoundStatus.Voided)
        {
            shown.Refunded(round.Id);
        }

        _seatsText = SeatsText(state);
        _lastSeatsAt = time.GetTimestamp();
        if (playing)
        {
            chatter.Tick(round.Id);
        }

        MaybeClose(round, phase);
        return playing;
    }

    /// <summary>The same phase as the last tick: the money, the new bets and the seats, each only when it moved.</summary>
    private async Task<bool> SamePhaseAsync(
        BaccaratRoundRecord round,
        BaccaratPhase phase,
        DateTimeOffset starts,
        DateTimeOffset end,
        BaccaratView previous,
        bool playing,
        CancellationToken stop)
    {
        var view = previous with { Round = round, Starts = starts, End = end };
        if (phase == BaccaratPhase.Betting && time.GetElapsedTime(_lastBettingAt) >= BettingEvery)
        {
            _lastBettingAt = time.GetTimestamp();

            // The new bets first: the totals read after them hold every one of them. With them, the virtual table's frames
            // over by now — its guests' money down by their bets before the seats' money is read.
            var fresh = await database.BackgroundAsync(token => store.ReadBetsAfterAsync(round.Id, _lastBetId, token), stop);
            var players = await database.BackgroundAsync(token => store.ReadGateTotalsAsync(round.Id, token), stop);
            var virtualBets = shown.Take(round, clock.Now);
            var totals = shown.Totals(players);
            var seats = room.Seats();
            var newBets = BaccaratNarration.NewBets(
                [.. _betsPrimed ? fresh : [], .. virtualBets.Guests], [.. seats.Select(seat => seat.PlayerId)], virtualBets.Crowd);
            _betsPrimed = true;
            if (fresh.Count > 0)
            {
                _lastBetId = fresh[^1].BetId;
            }

            if (!SameTotals(totals, previous.GateTotals) || !newBets.IsEmpty)
            {
                view = view with { GateTotals = totals };
                var state = TableState(view, clock.NextVersion(), ChangesOf(newBets));
                view = view with { TableVersion = state.Version };
                Volatile.Write(ref _view, view);
                Broadcast(BaccaratClassicFrames.Table(state));
                _seatsText = SeatsText(state);
                _lastSeatsAt = time.GetTimestamp();
            }

            chatter.Betting(round.Id, newBets);
        }

        if (round.Status is BaccaratRoundStatus.Voiding or BaccaratRoundStatus.Voided)
        {
            // Refunded while it is held locked (BaccaratNarration.Shown): the guests get their stakes back too.
            shown.Refunded(round.Id);
        }

        Volatile.Write(ref _view, view);
        TellSeats(view);
        if (playing)
        {
            chatter.Tick(round.Id);
        }

        MaybeClose(round, phase);
        return playing;
    }

    /// <summary><c>le</c>: the bets told since the last push, each under its bettor; the crowd's under no id the client knows.</summary>
    private BaccaratClassicChanges? ChangesOf(BaccaratNewBets bets)
    {
        if (bets.IsEmpty)
        {
            return null;
        }

        var list = new List<BaccaratClassicBets>(bets.Seated.Count + 1);
        list.AddRange(bets.Seated.Select(bettor => new BaccaratClassicBets(bettor.PlayerId, BaccaratClassicGates.ToWire(bettor.Gates))));
        if (bets.Others.Count > 0)
        {
            list.Add(new BaccaratClassicBets(CrowdBettor, BaccaratClassicGates.ToWire(bets.Others)));
        }

        return new BaccaratClassicChanges(list, [], [], PlayerCount());
    }

    /// <summary>Phase 3 and a settled phase 4: each socket its own frame, for this bundle draws both from it.</summary>
    private void TellPlayers(BaccaratView view, IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>> stakes)
    {
        foreach (var session in room.Sessions())
        {
            if (session is not BaccaratClassicSession seat)
            {
                continue;
            }

            var mine = stakes.GetValueOrDefault(seat.PlayerId) ?? new Dictionary<int, long>();
            var gold = room.GoldOf(seat.PlayerId) ?? 0;
            seat.SendPlayerVersioned(version =>
                PlayerState(view, room.TableId, version, seat.PlayerId, seat.DisplayName, seat.Avatar, gold, mine, null));
        }
    }

    /// <summary>The seats or the count changed: the table again, at most every <see cref="SeatsEvery"/>.</summary>
    private void TellSeats(BaccaratView view)
    {
        if (time.GetElapsedTime(_lastSeatsAt) < SeatsEvery)
        {
            return;
        }

        _lastSeatsAt = time.GetTimestamp();
        var state = TableState(view, clock.NextVersion());
        if (SeatsText(state) == _seatsText)
        {
            return;
        }

        _seatsText = SeatsText(state);
        Volatile.Write(ref _view, view with { TableVersion = state.Version });
        Broadcast(BaccaratClassicFrames.Table(state));
    }

    /// <summary>
    /// <c>cps</c>: the players with a socket here, the virtual table's guests and the audience
    /// (<see cref="BaccaratCrowd"/>) — Kim Tài's count. This bundle has no player list to page over it: the number is drawn
    /// and nothing else (_makeScriptUpdateTotalPlayer, GW:773-787). Any thread.
    /// </summary>
    private int PlayerCount() => room.PlayerCount + room.GuestCount + crowd.Audience(time.GetUtcNow());

    /// <summary>The facts are read again when a round begins and when its coup is shown: the road then has one more round.</summary>
    private async Task RefreshFactsAsync(BaccaratRoundRecord round, BaccaratPhase phase, bool newRound, CancellationToken stop)
    {
        if (_facts is not null && !newRound
            && !(phase >= BaccaratPhase.ShowResult && _factsPhase < BaccaratPhase.ShowResult && _factsRoundId == round.Id))
        {
            return;
        }

        var past = await database.BackgroundAsync(token => store.ReadShownRoundsAsync(BaccaratNarration.RoadLength, token), stop);
        _facts = BaccaratNarration.Facts(options, past);
        _factsRoundId = round.Id;
        _factsPhase = phase;
    }

    /// <summary>A new round's guests, and the crowd's names read again every <see cref="BaccaratCrowd.RosterEvery"/>.</summary>
    private async Task SeatAsync(BaccaratRoundRecord round, CancellationToken stop)
    {
        if (crowd.Enabled && (_rosterReadAt is not { } readAt || time.GetElapsedTime(readAt) >= BaccaratCrowd.RosterEvery))
        {
            crowd.Know(await database.BackgroundAsync(history.ReadCrowdNamesAsync, stop));
            _rosterReadAt = time.GetTimestamp();
        }

        shown.Begin(round, clock.Now);
    }

    /// <summary>After a settlement every balance at the table moved or may have: read again, newer ones told.</summary>
    private async Task RereadBalancesAsync(CancellationToken stop)
    {
        foreach (var chunk in room.Players().Chunk(BalancesARead))
        {
            foreach (var balances in await database.BackgroundBalancesAsync(chunk, stop))
            {
                room.Offer(balances);
                sockets.Tell(balances);
            }
        }
    }

    /// <summary>
    /// The game closed from the operator switch, its last round out: the seated sockets are pushed <c>error-pushed</c>
    /// 0099, which this bundle reads as maintenance. Told once a round, and only while a real player is seated.
    /// </summary>
    private void MaybeClose(BaccaratRoundRecord round, BaccaratPhase phase)
    {
        var over = (phase == BaccaratPhase.Finish && round.Status == BaccaratRoundStatus.Settled)
            || round.Status == BaccaratRoundStatus.Voided;
        if (!over || _closedToldFor == round.Id || room.PlayerCount == 0 || !_switch.ReadClosed(options.GameId))
        {
            return;
        }

        _closedToldFor = round.Id;
        Volatile.Write(ref _closed, 1);
        foreach (var session in room.Sessions())
        {
            session.SendPrivate(BaccaratClassicWire.Error, KtekTableFrames.Error(BaccaratClassicWire.ServerMaintain, null), room.ServiceId);
        }
    }

    /// <summary>
    /// One table frame to the table's channel: <c>state-updated</c>, NESTED under the table's id, encoded once and queued
    /// to every socket at the table that opened the channel.
    /// </summary>
    private void Broadcast(JsonObject table)
    {
        var json = Cc30Envelope.ServerMessageJson(new Cc30ServerMessage(
            Cc30Session.NewId(),
            BaccaratClassicWire.StateUpdated,
            BaccaratClassicWire.Presence,
            clock.NowMilliseconds,
            room.ServiceId,
            Cc30Session.NewId(),
            KtekTableFrames.Pushed(room.TableId, table),
            Cc30Session.MessageVersion));
        Cc30WireMessage[] group = [.. Cc30Envelope.EncodePlusOne(room.TableNamespace, json)];
        foreach (var session in room.Sessions())
        {
            session.SendTable(group);
        }
    }

    /// <summary>What a push of the seats would say: the rows and the count, so an unchanged table is not pushed again.</summary>
    private static string SeatsText(BaccaratClassicTable table) =>
        BaccaratClassicFrames.Seats(table.Seated) + "|" + table.PlayerCount.ToString(CultureInfo.InvariantCulture);

    private static bool SameTotals(IReadOnlyDictionary<int, long> a, IReadOnlyDictionary<int, long> b) =>
        a.Count == b.Count && a.All(pair => b.TryGetValue(pair.Key, out var other) && other == pair.Value);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Baccarat Classic's narrator could not read the table; it tries again at the next tick ({HeldBack} more failures since the last line)")]
        public static partial void StepFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Baccarat Classic's virtual table is on and the crowd gives game {GameId} no name (Crowd:Uses:{GameId} is not set): the table shows nobody")]
        public static partial void VirtualTableNameless(ILogger logger, short gameId);
    }
}
