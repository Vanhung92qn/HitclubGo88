using System.Collections.Immutable;
using System.Globalization;
using Games.Poker;
using Games.Poker.Aof;
using Platform.Infrastructure.Games.Poker;
using Platform.Protocol.Poker.Aof;

namespace Platform.GameHost.Games.Poker.Aof;

/// <summary>Who watches: a seated player, or one who only looks (no place yet).</summary>
internal sealed record PokerAofViewer(long PlayerId, string Eid);

/// <summary>A player as a socket sees it at a table: the client's <c>ps</c> line (GameWriter7985.ts:1249-1261).</summary>
internal sealed record PokerAofSeenPlayer(long PlayerId, string Eid, string Name, string Avatar, long Stack, int Seat, int Status, long TotalBet, bool SittingOut)
{
    /// <summary><c>ps</c>: id:name:avatar:stack:seat:status:totalBet:seatOut.</summary>
    public string Line => string.Join(':', Eid, Name, Avatar, N(Stack), N(Seat), N(Status), N(TotalBet), SittingOut ? "1" : "0");

    /// <summary><c>pi</c>: the same with the environment at index 4, which the client cuts out (GameState7985.ts:591-608).</summary>
    public string Own => string.Join(':', Eid, Name, Avatar, N(Stack), "1", N(Seat), N(Status), N(TotalBet), SittingOut ? "1" : "0");

    /// <summary><c>psi</c>: id:name:avatar:seat:stack:status — the seat BEFORE the stack (GameWriter7985.ts:1215-1227).</summary>
    public string SatDown => string.Join(':', Eid, Name, Avatar, N(Seat), N(Stack), N(Status));

    private static string N(long value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>A move of the hand as the client draws it: <c>pai</c> id:seat:status:stack:totalBet (GameWriter7985.ts:1460-1472).</summary>
internal sealed record PokerAofSeenMove(int MoveNo, long PlayerId, string Line);

/// <summary>
/// Everything one socket sees at a table at one moment (docs/HOP-DONG-POKER-AOF.md §5–6), as the wire's strings — built only from
/// what the viewer may know (§8): its own hole; another's only when it turns at a showdown; the board only from phase 6.
/// </summary>
internal sealed record PokerAofSeen(
    int Phase,
    long Starts,
    long Ends,
    string? Gn,
    long? HandId,
    ImmutableArray<PokerAofSeenPlayer> Players,
    PokerAofSeenPlayer? Me,
    string? Slots,
    string? Turn,
    ImmutableArray<int> Commands,
    long Pot,
    int Playing,
    string AutoCashOut,
    ImmutableArray<PokerAofSeenMove> Moves,
    bool Showdown,
    string? Blinds,
    string? FirstToAct,
    string? MyCards,
    string? OtherCards,
    string? Pots,
    string? Returns,
    string? Board,
    string? AfterFlop,
    string? AfterTurn,
    string? AfterRiver,
    string? MyWin,
    string? OthersWin,
    string? PotWins,
    string? CardWin,
    string? Losers)
{
    /// <summary><c>cs</c>: phase:st:nt.</summary>
    public string State => string.Create(CultureInfo.InvariantCulture, $"{Phase}:{Starts}:{Ends}");
}

/// <summary>Builds a socket's view of a table read (<see cref="PokerTableRead"/>) at the database's clock.</summary>
internal static class PokerAofView
{
    /// <summary>How long the client waits in phase 0 before it asks again: far, a new hand ends the wait.</summary>
    public static readonly TimeSpan WaitingFor = TimeSpan.FromHours(1);

    public static PokerAofSeen Build(PokerTableRead read, PokerAofViewer viewer)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(viewer);
        var clock = read.Clock;
        var hand = read.Hand;
        var (phase, starts, ends) = PhaseOf(hand, clock);
        var live = phase is >= PokerAofWire.Init and <= PokerAofWire.Confirm && hand is not null;
        var dealt = live ? hand! : null;
        var played = dealt?.Replay();
        var outcome = dealt is { Status: PokerHandStatus.Settled } || dealt is { Status: PokerHandStatus.Closed } ? PokerTableStore.OutcomeOf(dealt) : null;

        // The players: every open, bought-in sitting; a dealt seat shows what the hand left it.
        var players = ImmutableArray.CreateBuilder<PokerAofSeenPlayer>();
        foreach (var seat in read.Seats.Where(s => s.BoughtIn).OrderBy(s => s.SeatNo))
        {
            var mine = dealt?.SeatOfPlayer(seat.PlayerId);
            var (stack, status, bet) = mine is null || phase == PokerAofWire.Confirm
                ? (seat.Stack, PokerAofWire.StatusWaiting, 0L)
                : DealtSeat(mine, phase, outcome);
            players.Add(new PokerAofSeenPlayer(
                seat.PlayerId, Eid(seat.PlayerId), NameOf(read, seat.PlayerId), Avatar(seat.PlayerId), stack, seat.SeatNo, status, bet, seat.SittingOut));
        }

        var all = players.ToImmutable();
        var me = all.FirstOrDefault(p => p.PlayerId == viewer.PlayerId);
        var myHand = dealt?.SeatOfPlayer(viewer.PlayerId);
        var mySitting = read.Seats.FirstOrDefault(s => s.PlayerId == viewer.PlayerId);

        string? turn = null;
        if (phase == PokerAofWire.PreFlop && dealt is { TurnSeat: { } turnSeat, TurnEndsAt: { } turnEnds })
        {
            var who = dealt.SeatOf(turnSeat);
            turn = string.Create(CultureInfo.InvariantCulture, $"{Eid(who.PlayerId)}:{(turnEnds - AofClock.Turn).ToUnixTimeMilliseconds()}:{turnEnds.ToUnixTimeMilliseconds()}");
        }

        var moves = dealt is null
            ? []
            : MovesOf(dealt);
        var showdown = outcome?.Showdown ?? false;
        var shownSeats = showdown && played is not null ? played.Contenders.ToHashSet() : [];
        var leaders = Leaders(dealt, shownSeats);

        return new PokerAofSeen(
            phase,
            starts.ToUnixTimeMilliseconds(),
            ends.ToUnixTimeMilliseconds(),
            dealt is null ? null : GameNumber(dealt.Gn),
            dealt?.Id,
            all,
            me,
            dealt is null ? null : Slots(dealt),
            turn,
            Commands(read, viewer, phase, dealt, played, myHand, mySitting),
            Pot(dealt, phase, outcome),
            dealt?.Seats.Length ?? all.Length,
            mySitting?.AutoCashOut is { } amount ? string.Create(CultureInfo.InvariantCulture, $"1:{amount}") : "0:0",
            moves,
            showdown,
            dealt is null ? null : string.Join(',', dealt.Seats.Select(s => Join(Eid(s.PlayerId), N(Status(s, PokerAofWire.Init)), N(s.Chips - Blind(dealt, s)), N(Blind(dealt, s))))),
            myHand is null ? "0" : played!.Setup.Order[0] == myHand.SeatNo ? "1" : "2",
            myHand is null || phase < PokerAofWire.Dealing ? null : MyCards(myHand, phase, shownSeats, leaders),
            dealt is null || phase < PokerAofWire.Dealing ? null : OtherCards(dealt, viewer.PlayerId, phase, shownSeats, leaders),
            outcome is null || phase < PokerAofWire.ShowDown ? null : string.Join(',', outcome.ShownPots.Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Index}|{p.Amount}"))),
            outcome is null || !showdown || phase < PokerAofWire.ShowDown ? null : Returns(dealt!, outcome),
            showdown && phase >= PokerAofWire.ShowResult ? string.Join(':', dealt!.Board.Select(Wire)) : null,
            showdown && phase >= PokerAofWire.ShowResult ? Street(dealt!, played!, 3, s => s.OddsFlop) : null,
            showdown && phase >= PokerAofWire.ShowResult ? Street(dealt!, played!, 4, s => s.OddsTurn) : null,
            showdown && phase >= PokerAofWire.ShowResult ? Street(dealt!, played!, 5, s => s.OddsRiver) : null,
            dealt is { Status: PokerHandStatus.Settled } && phase >= PokerAofWire.Finish && myHand is not null ? WinLine(myHand, outcome!) : null,
            dealt is { Status: PokerHandStatus.Settled } && phase >= PokerAofWire.Finish ? string.Join(';', dealt.Seats.Where(s => s.PlayerId != viewer.PlayerId).Select(s => WinLine(s, outcome!))) : null,
            dealt is { Status: PokerHandStatus.Settled } && phase >= PokerAofWire.Finish ? PotWins(dealt, outcome!) : null,
            dealt is { Status: PokerHandStatus.Settled } && phase >= PokerAofWire.Finish ? CardWin(dealt, outcome!) : null,
            dealt is { Status: PokerHandStatus.Settled } && phase >= PokerAofWire.Finish ? Losers(dealt, outcome!) : null);
    }

    /// <summary>The phase the client is in at <paramref name="clock"/>, and its start and end (THIET-KE §7.1).</summary>
    public static (int Phase, DateTimeOffset Starts, DateTimeOffset Ends) PhaseOf(PokerHandRow? hand, DateTimeOffset clock)
    {
        if (hand is null)
        {
            return (PokerAofWire.Waiting, clock, clock + WaitingFor);
        }

        if (hand.Status == PokerHandStatus.Acting)
        {
            return clock < hand.DealtAt ? (PokerAofWire.Init, hand.OpenedAt, hand.DealtAt)
                : clock < hand.ActingFrom ? (PokerAofWire.Dealing, hand.DealtAt, hand.ActingFrom)
                : (PokerAofWire.PreFlop, hand.ActingFrom, hand.TurnEndsAt ?? clock + AofClock.Turn);
        }

        var closed = hand.ClosedAt!.Value;
        var revealEnds = hand.ResultAt ?? hand.FinishAt!.Value;
        if (clock < revealEnds || (hand.Status == PokerHandStatus.Closed && hand.ResultAt is null))
        {
            // A hand won alone waits at phase 5 for its settlement: phase 7 says what the money did (rule 19).
            return (PokerAofWire.ShowDown, closed, Later(revealEnds, clock));
        }

        if (hand.ResultAt is { } result && (clock < hand.FinishAt!.Value || hand.Status == PokerHandStatus.Closed))
        {
            return (PokerAofWire.ShowResult, result, Later(hand.FinishAt!.Value, clock));
        }

        return clock < hand.ConfirmAt!.Value ? (PokerAofWire.Finish, hand.FinishAt!.Value, hand.ConfirmAt.Value)
            : clock < hand.EndsAt!.Value ? (PokerAofWire.Confirm, hand.ConfirmAt.Value, hand.EndsAt.Value)
            : (PokerAofWire.Waiting, clock, clock + WaitingFor);
    }

    // A phase held past its end while its settlement is pending: the client is told a few seconds more each time, never an end gone by.
    private static DateTimeOffset Later(DateTimeOffset end, DateTimeOffset clock) => end > clock ? end : clock + TimeSpan.FromSeconds(3);

    /// <summary>The client's player id: the platform's player id (auth/token/login, <c>mdu.eui</c>).</summary>
    public static string Eid(long playerId) => playerId.ToString(CultureInfo.InvariantCulture);

    /// <summary>A name the client's ':'-and-','-joined lines can carry.</summary>
    public static string Clean(string name) =>
        string.Concat((name ?? string.Empty).Select(c => c is ':' or ',' or ';' or '|' ? ' ' : c)).Trim() is { Length: > 0 } clean ? clean : "?";

    public static string GameNumber(long gn) => "#" + gn.ToString(CultureInfo.InvariantCulture);

    public static string Avatar(long playerId) => Cc30.Cc30Rest.AvatarOf(playerId);

    private static string NameOf(PokerTableRead read, long playerId) => Clean(read.Names.TryGetValue(playerId, out var name) ? name : Eid(playerId));

    private static (long Stack, int Status, long Bet) DealtSeat(PokerHandSeatRow seat, int phase, AofOutcome? outcome)
    {
        if (phase >= PokerAofWire.Finish && outcome is not null && seat.ChipsAfter is { } after)
        {
            return (after, Status(seat, phase), 0);
        }

        var returned = phase >= PokerAofWire.ShowDown && outcome is { Showdown: true } ? outcome.Returned(seat.SeatNo) : 0;
        return (seat.Chips - seat.Committed + returned, Status(seat, phase), seat.Committed);
    }

    private static int Status(PokerHandSeatRow seat, int phase) => seat.Action switch
    {
        AofAction.AllIn => PokerAofWire.StatusAllIn,
        AofAction.Fold or AofAction.TimedOut => PokerAofWire.StatusFold,
        _ when phase >= PokerAofWire.Init && seat.Committed == seat.Chips => PokerAofWire.StatusAllIn,
        _ => PokerAofWire.StatusPlaying,
    };

    private static long Blind(PokerHandRow hand, PokerHandSeatRow seat) =>
        Math.Min(seat.Chips, seat.SeatNo == hand.BigBlindSeat ? hand.BigBlind : seat.SeatNo == hand.SmallBlindSeat ? hand.SmallBlind : 0);

    private static ImmutableArray<PokerAofSeenMove> MovesOf(PokerHandRow hand)
    {
        var moves = ImmutableArray.CreateBuilder<PokerAofSeenMove>();
        foreach (var seat in hand.Seats.Where(s => s.MoveNo is not null).OrderBy(s => s.MoveNo))
        {
            moves.Add(new PokerAofSeenMove(
                seat.MoveNo!.Value,
                seat.PlayerId,
                Join(Eid(seat.PlayerId), N(seat.SeatNo), N(Status(seat, PokerAofWire.PreFlop)), N(seat.Chips - seat.Committed), N(seat.Committed))));
        }

        return moves.ToImmutable();
    }

    private static string Slots(PokerHandRow hand) =>
        string.Join(':', [
            Join(',', N(hand.Button), N(PokerAofWire.SlotDealer)),
            Join(',', N(hand.SmallBlindSeat), N(PokerAofWire.SlotSmallBlind)),
            Join(',', N(hand.BigBlindSeat), N(PokerAofWire.SlotBigBlind)),
        ]);

    private static long Pot(PokerHandRow? hand, int phase, AofOutcome? outcome) =>
        hand is null || phase == PokerAofWire.Waiting ? 0
        : phase >= PokerAofWire.ShowDown && outcome is not null ? outcome.ShownPots.Sum(p => p.Amount)
        : hand.Seats.Sum(s => s.Committed);

    /// <summary>
    /// What the viewer may do now (<c>ac</c>, GD:97-108; THIET-KE §7.2): at its turn all in or fold; still to act later, the pre-selection;
    /// dealt into a hand not yet settled, nothing that leaves or cashes out; otherwise leave, stand up, cash out, auto cash-out, come back.
    /// </summary>
    private static ImmutableArray<int> Commands(
        PokerTableRead read, PokerAofViewer viewer, int phase, PokerHandRow? hand, AofHand? played, PokerHandSeatRow? myHand, PokerSeatRow? mySitting)
    {
        if (mySitting is not { BoughtIn: true })
        {
            return [PokerAofWire.LeaveTable, PokerAofWire.SitDownNow];
        }

        if (myHand is not null && hand is { Status: PokerHandStatus.Acting or PokerHandStatus.Closed })
        {
            if (hand.Status == PokerHandStatus.Acting && phase == PokerAofWire.PreFlop && hand.TurnSeat == myHand.SeatNo)
            {
                return [PokerAofWire.AllInNow, PokerAofWire.FoldNow];
            }

            return myHand.Action == AofAction.None && hand.Status == PokerHandStatus.Acting && played is { IsClosed: false }
                ? [PokerAofWire.OrderAllIn, PokerAofWire.OrderFold]
                : [];
        }

        ImmutableArray<int> free = [PokerAofWire.LeaveTable, PokerAofWire.StandUpNow, PokerAofWire.AutoCashOutNow, PokerAofWire.CashOutNow];
        return mySitting.SittingOut ? free.Add(PokerAofWire.ReturnSeatNow) : free;
    }

    // The seats turned at the showdown with the best chance then: shown "high" (typeRate 1).
    private static HashSet<int> Leaders(PokerHandRow? hand, HashSet<int> shownSeats)
    {
        if (hand is null || shownSeats.Count == 0)
        {
            return new HashSet<int>();
        }

        var shown = hand.Seats.Where(s => shownSeats.Contains(s.SeatNo)).ToArray();
        var best = shown.Max(s => s.OddsShow ?? 0);
        return shown.Where(s => (s.OddsShow ?? 0) == best).Select(s => (int)s.SeatNo).ToHashSet();
    }

    // mhc: id:c|c:strength:highlights:winRate:typeRate — the chance of the deal, then the showdown's once the holes turn.
    private static string MyCards(PokerHandSeatRow mine, int phase, HashSet<int> shownSeats, HashSet<int> leaders)
    {
        var cards = Wire(mine.Hole);
        var pair = mine.Hole.First.Face == mine.Hole.Second.Face;
        var strength = pair ? PokerAofWire.StrengthPair : PokerAofWire.StrengthHighCard;
        var shown = phase >= PokerAofWire.ShowDown && shownSeats.Contains(mine.SeatNo);
        var odds = shown ? mine.OddsShow ?? mine.OddsDeal : mine.OddsDeal;
        var rate = shown && leaders.Contains(mine.SeatNo) ? PokerAofWire.RateHigh : PokerAofWire.RateNormal;
        return Join(Eid(mine.PlayerId), cards, N(strength), pair ? cards : string.Empty, Percent(odds), N(rate));
    }

    // ohc: id:c|c:strength:winRate:typeRate for each other dealt seat; a hole not turned is two backs.
    private static string OtherCards(PokerHandRow hand, long viewer, int phase, HashSet<int> shownSeats, HashSet<int> leaders) =>
        string.Join(',', hand.Seats.Where(s => s.PlayerId != viewer).Select(s =>
        {
            if (phase >= PokerAofWire.ShowDown && shownSeats.Contains(s.SeatNo))
            {
                var pair = s.Hole.First.Face == s.Hole.Second.Face;
                var rate = leaders.Contains(s.SeatNo) ? PokerAofWire.RateHigh : PokerAofWire.RateNormal;
                return Join(Eid(s.PlayerId), Wire(s.Hole), N(pair ? PokerAofWire.StrengthPair : PokerAofWire.StrengthHighCard), Percent(s.OddsShow ?? 0), N(rate));
            }

            return Join(Eid(s.PlayerId), PokerAofWire.Back + "|" + PokerAofWire.Back, "0");
        }));

    // ra: id:returned:stack — the bets nobody could answer, back at phase 5.
    private static string? Returns(PokerHandRow hand, AofOutcome outcome)
    {
        var lines = hand.Seats
            .Select(s => (Seat: s, Back: outcome.Returned(s.SeatNo)))
            .Where(r => r.Back > 0)
            .Select(r => Join(Eid(r.Seat.PlayerId), N(r.Back), N(r.Seat.Chips - r.Seat.Committed + r.Back)))
            .ToArray();
        return lines.Length == 0 ? null : string.Join(',', lines);
    }

    // crp / crt / crr: id:strength:winRate:typeRate:lightFocus for each seat still in, then '|' and the leader's best five.
    private static string Street(PokerHandRow hand, AofHand played, int turned, Func<PokerHandSeatRow, short?> odds)
    {
        var board = hand.Board[..turned];
        var contenders = played.Contenders.Select(seat => hand.SeatOf((short)seat)).ToArray();
        var best = contenders.Max(s => odds(s) ?? 0);
        var lines = contenders.Select(s =>
        {
            var value = HandEvaluator.Evaluate([s.Hole.First, s.Hole.Second, .. board]);
            var leads = (odds(s) ?? 0) == best ? "1" : "0";
            return Join(Eid(s.PlayerId), N(PokerAofWire.Strength((int)value.Category)), Percent(odds(s) ?? 0), leads, leads);
        });
        var leader = contenders.OrderByDescending(s => HandEvaluator.Evaluate([s.Hole.First, s.Hole.Second, .. board])).First();
        var five = HandEvaluator.BestFive([leader.Hole.First, leader.Hole.Second, .. board]);
        return string.Join(',', lines) + "|" + string.Join(',', five.Select(Wire));
    }

    // mwa / pwa: id:lastStack:winAmount — the stack before the winnings (and after the bets nobody answered came back), and the winnings.
    private static string WinLine(PokerHandSeatRow seat, AofOutcome outcome)
    {
        var returned = outcome.Showdown ? outcome.Returned(seat.SeatNo) : 0;
        var won = outcome.Outcome.ResultOf(seat.SeatNo).Won - returned;
        return Join(Eid(seat.PlayerId), N(seat.Chips - seat.Committed + returned), N(won));
    }

    // wpd: pot|id:paid;id:paid,… — each pot the client drew, and what each winner got of it.
    private static string PotWins(PokerHandRow hand, AofOutcome outcome) =>
        string.Join(',', outcome.ShownPots.Select(p =>
            string.Create(CultureInfo.InvariantCulture, $"{p.Index}|") + string.Join(';', p.Shares.Select(share => Join(Eid(hand.SeatOf((short)share.Seat).PlayerId), N(share.Paid))))));

    // cw: winners|strength|highlights|normal — "-2" when no card is highlighted (a hand won alone).
    private static string CardWin(PokerHandRow hand, AofOutcome outcome)
    {
        var main = outcome.ShownPots.FirstOrDefault();
        var winners = main is null ? [] : main.Shares.Select(share => hand.SeatOf((short)share.Seat)).ToArray();
        var who = string.Join(':', winners.Select(s => Eid(s.PlayerId)));
        if (!outcome.Showdown || winners.Length == 0)
        {
            return who + "|" + N(PokerAofWire.StrengthNormal) + "|" + PokerAofWire.NoHighlight + "|";
        }

        var shown = outcome.Outcome.Shown.First(s => s.Seat == winners[0].SeatNo);
        var normal = hand.Board.Where(c => !shown.BestFive.Contains(c)).Select(Wire);
        return who + "|" + N(PokerAofWire.Strength((int)shown.Value.Category)) + "|" + string.Join(':', shown.BestFive.Select(Wire)) + "|" + string.Join(',', normal);
    }

    // cl: the hands shown that won nothing, with their strength.
    private static string? Losers(PokerHandRow hand, AofOutcome outcome)
    {
        var lines = outcome.Outcome.Shown
            .Where(s => outcome.Outcome.ResultOf(s.Seat).Won == outcome.Returned(s.Seat))
            .Select(s => Join(Eid(hand.SeatOf((short)s.Seat).PlayerId), N(PokerAofWire.Strength((int)s.Value.Category))))
            .ToArray();
        return lines.Length == 0 ? null : string.Join(',', lines);
    }

    private static string Wire(Hole hole) => Wire(hole.First) + "|" + Wire(hole.Second);

    private static string Wire(Card card) => N(PokerAofWire.WireCard(card.Code));

    private static string Percent(short thousandths) =>
        AofOdds.Percent(thousandths / 1000.0).ToString(CultureInfo.InvariantCulture);

    private static string N(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Join(params string[] parts) => string.Join(':', parts);

    private static string Join(char separator, params string[] parts) => string.Join(separator, parts);
}
