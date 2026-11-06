using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json.Nodes;
using Platform.Infrastructure.Games.Poker;
using Platform.Protocol.Poker.Aof;

namespace Platform.GameHost.Games.Poker.Aof;

/// <summary>What a frame tells: a command's answer names the frame of its own kind about its player (<see cref="PokerAofDelta"/>).</summary>
internal enum PokerAofTold
{
    Phase,
    Sat,
    Stood,
    SatOut,
    Returned,
    Moved,
    Turn,
    CashedOut,
    Commands,
}

/// <summary>One frame to send a socket: its event, what it is about, and its data for the version it is sent under.</summary>
internal sealed record PokerAofDelta(string Event, PokerAofTold Told, long? PlayerId, Func<long, JsonObject> Build);

/// <summary>
/// The frames of Poker AOF's table (docs/HOP-DONG-POKER-AOF.md §5): the whole state a join or a <c>glt</c> answers with, and what a
/// socket is told as the table moves — one frame per thing that happened, in order (§5.4): the client animates each phase's frame once
/// and each move's <c>pai</c>, and re-arms its watch on a <c>ptu</c>.
/// </summary>
internal static class PokerAofFrames
{
    /// <summary>The table's part of a whole state (GameWriter7985.ts:265-271): its size, id, blinds, phase and game number.</summary>
    public static JsonObject Table(PokerTableRow table, PokerAofSeen seen)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(seen);
        var frame = new JsonObject
        {
            ["ts"] = table.Capacity,
            ["tbId"] = PokerAofWire.TableId(table.Id),
            ["tableId"] = PokerAofWire.TableId(table.Id),
            ["ti"] = string.Create(CultureInfo.InvariantCulture, $"{table.Level.SmallBlind}:{table.Level.BigBlind}"),
            ["cs"] = seen.State,
        };
        if (seen.Gn is { } gn)
        {
            frame["gn"] = gn;
        }

        return frame;
    }

    /// <summary>The player's part of a whole state (GameWriter7985.ts:273-319): everything the viewer sees now.</summary>
    public static JsonObject Player(PokerTableRow table, PokerAofSeen seen, long version)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(seen);
        var frame = Base(seen, version, seen.Phase, withCommands: true);
        frame["tbId"] = PokerAofWire.TableId(table.Id);
        frame["ps"] = string.Join(',', seen.Players.Select(p => p.Line));
        frame["cps"] = seen.Playing;
        frame["mp"] = seen.Pot;
        if (seen.Me is { } me)
        {
            frame["pi"] = me.Own;
        }

        Put(frame, "si", seen.Slots);
        Put(frame, "cp", seen.Turn);
        Put(frame, "mhc", seen.MyCards);
        Put(frame, "ohc", seen.OtherCards);
        Put(frame, "sp", seen.Pots);
        Put(frame, "ra", seen.Returns);
        Put(frame, "cc", seen.Board);
        Put(frame, "crp", seen.AfterFlop);
        Put(frame, "crt", seen.AfterTurn);
        Put(frame, "crr", seen.AfterRiver);
        Put(frame, "mwa", seen.MyWin);
        Put(frame, "pwa", seen.OthersWin);
        Put(frame, "wpd", seen.PotWins);
        Put(frame, "cw", seen.CardWin);
        Put(frame, "cl", seen.Losers);
        return frame;
    }

    /// <summary>
    /// What happened between two views of the same socket, as frames in the order the client must see them (THIET-KE §7.5): the places
    /// taken and left (told in the phase the client is in), the moves of the hand, a new turn, the phases one by one, the stacks cashed out,
    /// what the viewer may do.
    /// </summary>
    public static ImmutableArray<PokerAofDelta> Between(PokerAofSeen last, PokerAofSeen now)
    {
        ArgumentNullException.ThrowIfNull(last);
        ArgumentNullException.ThrowIfNull(now);
        var deltas = ImmutableArray.CreateBuilder<PokerAofDelta>();
        var commandsTold = false;

        // The places, in the phase the client is in.
        var before = last.Players.ToDictionary(p => p.PlayerId);
        var after = now.Players.ToDictionary(p => p.PlayerId);
        foreach (var sat in now.Players.Where(p => !before.ContainsKey(p.PlayerId)))
        {
            deltas.Add(Update(last, PokerAofTold.Sat, sat.PlayerId, frame => frame["psi"] = sat.SatDown));
        }

        var gone = last.Players.Where(p => !after.ContainsKey(p.PlayerId)).ToArray();
        foreach (var stood in gone)
        {
            deltas.Add(Update(last, PokerAofTold.Stood, stood.PlayerId, frame => frame["sd"] = stood.Eid));
        }

        foreach (var player in now.Players.Where(p => before.TryGetValue(p.PlayerId, out var was) && was.SittingOut != p.SittingOut))
        {
            deltas.Add(player.SittingOut
                ? Update(last, PokerAofTold.SatOut, player.PlayerId, frame => frame["so"] = player.Eid)
                : Update(last, PokerAofTold.Returned, player.PlayerId, frame => frame["sr"] = player.Eid));
        }

        // The hand: the moves the client has not seen while it is at phase 4, then each phase it has not seen, a phase 4 told late with
        // its moves after it.
        if (now.HandId is { } hand)
        {
            var sameHand = last.HandId == hand;
            var toldMoves = sameHand ? last.Moves.Select(m => m.MoveNo).DefaultIfEmpty(0).Max() : 0;
            if (sameHand && last.Phase == PokerAofWire.PreFlop)
            {
                var moved = deltas.Count;
                AddMoves(deltas, now, toldMoves, ref commandsTold);
                if (deltas.Count == moved && now.Phase == PokerAofWire.PreFlop && now.Turn != last.Turn)
                {
                    deltas.Add(Update(now, PokerAofTold.Turn, null, frame =>
                    {
                        Put(frame, "cp", now.Turn);
                        frame["ac"] = Commands(now);
                        frame["acod"] = now.AutoCashOut;
                    }));
                    commandsTold = true;
                }

                toldMoves = int.MaxValue;
            }

            foreach (var phase in PhasesAfter(sameHand ? last.Phase : PokerAofWire.Waiting, now))
            {
                deltas.Add(PhaseFrame(now, phase));
                commandsTold |= phase == now.Phase;
                if (phase == PokerAofWire.PreFlop && toldMoves != int.MaxValue)
                {
                    AddMoves(deltas, now, toldMoves, ref commandsTold);
                }
            }
        }
        else if (last.Phase != PokerAofWire.Waiting || last.HandId is not null)
        {
            deltas.Add(PhaseFrame(now, PokerAofWire.Waiting));
            commandsTold = true;
        }

        // Stacks cashed out between hands (a manual cash-out, an auto one at phase 8): pcod, which also shows the cashing player its toast.
        foreach (var player in now.Players.Where(p => p.Status == PokerAofWire.StatusWaiting
                                                      && before.TryGetValue(p.PlayerId, out var was) && was.Status == PokerAofWire.StatusWaiting
                                                      && was.Stack > p.Stack))
        {
            var amount = before[player.PlayerId].Stack - player.Stack;
            deltas.Add(Update(now, PokerAofTold.CashedOut, player.PlayerId, frame =>
                frame["pcod"] = string.Create(CultureInfo.InvariantCulture, $"{player.Eid}:{amount}:{player.Stack}")));
        }

        if (!commandsTold && (!last.Commands.SequenceEqual(now.Commands) || last.AutoCashOut != now.AutoCashOut))
        {
            deltas.Add(Update(now, PokerAofTold.Commands, null, frame =>
            {
                frame["ac"] = Commands(now);
                frame["acod"] = now.AutoCashOut;
            }));
        }

        return deltas.ToImmutable();
    }

    /// <summary>A frame about a command that changed nothing to tell (sent again, or nothing moved): the state's base, naming the command.</summary>
    public static PokerAofDelta Plain(PokerAofSeen now) =>
        Update(now, PokerAofTold.Commands, null, frame =>
        {
            frame["ac"] = Commands(now);
            frame["acod"] = now.AutoCashOut;
        });

    // The phases to tell after the client's last, up to now's, in the client's order (GameState7985.ts:52-95): 6 only at a showdown.
    private static IEnumerable<int> PhasesAfter(int told, PokerAofSeen now)
    {
        if (now.Phase == told)
        {
            yield break;
        }

        int[] order = [PokerAofWire.Init, PokerAofWire.Dealing, PokerAofWire.PreFlop, PokerAofWire.ShowDown, PokerAofWire.ShowResult, PokerAofWire.Finish, PokerAofWire.Confirm];
        var at = told == PokerAofWire.Waiting ? -1 : Array.IndexOf(order, told);
        var to = now.Phase == PokerAofWire.Waiting ? order.Length : Array.IndexOf(order, now.Phase);
        for (var i = at + 1; i <= Math.Min(to, order.Length - 1); i++)
        {
            if (order[i] == PokerAofWire.ShowResult && !now.Showdown)
            {
                continue;
            }

            yield return order[i];
        }

        if (now.Phase == PokerAofWire.Waiting)
        {
            yield return PokerAofWire.Waiting;
        }
    }

    // The moves since the last told, each its own frame (one pai per frame, GameWriter7985.ts:915-963); the last carries the new turn.
    private static void AddMoves(ImmutableArray<PokerAofDelta>.Builder deltas, PokerAofSeen now, int toldMoves, ref bool commandsTold)
    {
        var fresh = now.Moves.Where(m => m.MoveNo > toldMoves).ToArray();
        for (var i = 0; i < fresh.Length; i++)
        {
            var move = fresh[i];
            var last = i == fresh.Length - 1;
            deltas.Add(new PokerAofDelta(PokerAofWire.Turn, PokerAofTold.Moved, move.PlayerId, version =>
            {
                var frame = Base(now, version, PokerAofWire.PreFlop, withCommands: last);
                frame["pai"] = move.Line;
                if (last)
                {
                    Put(frame, "cp", now.Turn);
                }

                return frame;
            }));
        }

        commandsTold |= fresh.Length > 0;
    }

    private static PokerAofDelta PhaseFrame(PokerAofSeen now, int phase) =>
        new(PokerAofWire.PhaseEvent(phase), PokerAofTold.Phase, null, version =>
        {
            var frame = Base(now, version, phase, withCommands: true);
            switch (phase)
            {
                case PokerAofWire.Init:
                    Put(frame, "pid", now.Blinds);
                    frame["pbb"] = "1";
                    frame["cps"] = now.Playing;
                    Put(frame, "si", now.Slots);
                    frame["mp"] = now.Pot;
                    break;
                case PokerAofWire.Dealing:
                    Put(frame, "mhc", now.MyCards);
                    Put(frame, "ohc", now.OtherCards);
                    Put(frame, "sat", now.FirstToAct);
                    Put(frame, "si", now.Slots);
                    break;
                case PokerAofWire.PreFlop:
                    Put(frame, "cp", now.Turn);
                    frame["mp"] = now.Pot;
                    break;
                case PokerAofWire.ShowDown:
                    Put(frame, "mhc", now.MyCards);
                    Put(frame, "ohc", now.OtherCards);
                    Put(frame, "sp", now.Pots);
                    Put(frame, "ra", now.Returns);
                    frame["mp"] = now.Pot;
                    break;
                case PokerAofWire.ShowResult:
                    Put(frame, "cc", now.Board);
                    Put(frame, "crp", now.AfterFlop);
                    Put(frame, "crt", now.AfterTurn);
                    Put(frame, "crr", now.AfterRiver);
                    break;
                case PokerAofWire.Finish:
                    Put(frame, "mwa", now.MyWin);
                    Put(frame, "pwa", now.OthersWin);
                    Put(frame, "wpd", now.PotWins);
                    Put(frame, "cw", now.CardWin);
                    Put(frame, "cl", now.Losers);
                    break;
            }

            return frame;
        });

    private static PokerAofDelta Update(PokerAofSeen seen, PokerAofTold told, long? playerId, Action<JsonObject> fill) =>
        new(PokerAofWire.Turn, told, playerId, version =>
        {
            var frame = Base(seen, version, seen.Phase, withCommands: false);
            fill(frame);
            return frame;
        });

    // version, cs and gn always; ac and acod when asked. A phase told after the one it is in (a catch-up) starts and ends at once.
    private static JsonObject Base(PokerAofSeen seen, long version, int phase, bool withCommands)
    {
        var frame = new JsonObject
        {
            ["version"] = version,
            ["cs"] = phase == seen.Phase
                ? seen.State
                : string.Create(CultureInfo.InvariantCulture, $"{phase}:{seen.Starts}:{seen.Starts}"),
        };
        if (seen.Gn is { } gn)
        {
            frame["gn"] = gn;
        }

        if (withCommands)
        {
            frame["ac"] = Commands(seen);
            frame["acod"] = seen.AutoCashOut;
        }

        return frame;
    }

    private static string Commands(PokerAofSeen seen) => string.Join(',', seen.Commands.Select(c => c.ToString(CultureInfo.InvariantCulture)));

    private static void Put(JsonObject frame, string key, string? value)
    {
        if (value is not null)
        {
            frame[key] = value;
        }
    }
}
