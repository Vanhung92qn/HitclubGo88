using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json.Nodes;
using Games.Chan;
using Platform.GameHost.Games.Chan;
using Platform.Infrastructure.Games.Chan;

namespace Platform.GameHost.Tests.Chan;

/// <summary>
/// What a socket at a Chắn table is told, frame by frame, over thousands of random rounds (2–4 seats, every rule, random legal moves, clocks
/// run out now and then): 🔴 no frame shows a viewer a card it may not see — another seat's hand, the stock — before the call phase opens
/// them; the phases follow the client's path (GameState7992.ts:82-155); every action's answer is followed by <c>ptu</c>
/// (GameState7992.ts:561-572); a command's id is named only to the seat that sent it.
/// </summary>
public sealed class ChanNarrationTests
{
    private const long Start = 1_800_000_000_000;

    private static readonly int[][] Next =
    [
        [1], [1, 2], [3], [4], [5], [6], [6, 7, 10], [8], [9], [10, 11], [11], [12], [13], [0],
    ];

    private static readonly HashSet<string> TurnAnswers = ["ppc", "pdc", "pec", "pst", "ptc", "px", "pc", "pcs", "peu", "pku"];

    [Fact]
    public void Thousands_of_rounds_tell_each_seat_only_what_it_may_see_on_the_clients_path()
    {
        var random = new Random(408_7);
        var counts = new Dictionary<string, int>();
        for (var game = 0; game < 1_500; game++)
        {
            var seats = 2 + (game % 3);
            var rule = (WinRule)(1 + (game % 4));
            Play(random, seats, rule, counts);
        }

        // The scan saw what it guards: hands, the deal's counts, the others' spots, the call phase's open cards, every answer.
        Assert.True(counts.GetValueOrDefault("hc") > 100_000, $"hc {counts.GetValueOrDefault("hc")}");
        Assert.True(counts.GetValueOrDefault("nc") > 500, $"nc {counts.GetValueOrDefault("nc")}");
        Assert.True(counts.GetValueOrDefault("pc") > 1_000, $"pc {counts.GetValueOrDefault("pc")}");
        Assert.True(counts.GetValueOrDefault("cc") > 100, $"cc {counts.GetValueOrDefault("cc")}");
        Assert.True(counts.GetValueOrDefault("apc") > 100, $"apc {counts.GetValueOrDefault("apc")}");
        Assert.True(counts.GetValueOrDefault("ic") > 50, $"ic {counts.GetValueOrDefault("ic")}");
        Assert.True(counts.GetValueOrDefault("phase:9") > 500, $"phase 9 {counts.GetValueOrDefault("phase:9")}");
        Assert.True(counts.GetValueOrDefault("phase:0") > 1_000, $"phase 0 {counts.GetValueOrDefault("phase:0")}");
        Assert.True(counts.GetValueOrDefault("cId") > 10_000, $"cId {counts.GetValueOrDefault("cId")}");
    }

    /// <summary>One round from its start to the table waiting again, every seat told after every call.</summary>
    private static void Play(Random random, int seats, WinRule rule, Dictionary<string, int> counts)
    {
        var players = Enumerable.Range(0, seats).Select(place => 7_000L + place).ToImmutableArray();
        var setup = new RoundSetup(seats, [.. Card.Deck.OrderBy(_ => random.Next())], random.Next(seats), [.. Enumerable.Range(0, seats).Select(_ => random.Next(4) == 0)], rule);
        var moves = new List<ChanMoveRow>();
        var now = Start;
        var round = Round.Start(setup, now).Round;
        var viewers = players.Select(player => new ChanViewer(player, "p" + player)).ToArray();
        var told = new ChanTold[seats];
        var frames = Enumerable.Range(0, seats).Select(_ => new List<ChanFrame>()).ToArray();
        var wallets = players.ToDictionary(player => player, _ => 10_000_000L);

        // Before the round: the table waits, everyone seated and ready, each told as it would be at its join.
        var waiting = Read(setup, players, null, now - 5_000);
        for (var place = 0; place < seats; place++)
        {
            told[place] = ChanNarration.ToldAt(ChanNarration.Now(waiting, now - 5_000, wallets, viewers[place]), viewers[place]);
        }

        for (var guard = 0; ; guard++)
        {
            Assert.True(guard < 5_000, "the round never ends");
            var before = round;
            if (round.Stage == Stage.Ended)
            {
                break;
            }

            if (round.Awaited.IsEmpty || random.Next(8) == 0)
            {
                now = Math.Max(now, round.NextDeadline!.Value);
                var ticked = Round.Elapse(round, now);
                if (!ticked.Events.IsEmpty)
                {
                    moves.Add(new ChanMoveRow(moves.Count + 1, ChanMoveRow.ByClock, null, null, null, null, now));
                    round = ticked.Round;
                }
            }
            else
            {
                var awaited = round.Awaited[random.Next(round.Awaited.Length)];
                now = Math.Min(now + random.Next(0, 2_000), awaited.Deadline);
                var move = Choose(random, round, awaited);
                var step = Round.Apply(round, awaited.Seat, move, now);
                Assert.True(step.Accepted, $"{move} refused: {step.Refused}");
                moves.Add(new ChanMoveRow(moves.Count + 1, ChanMoveRow.ByPlayer, (short)awaited.Seat, players[awaited.Seat], $"c{moves.Count + 1}", MoveText.Format(move), now));
                round = step.Round;
            }

            var read = Read(setup, players, moves, now);
            Tell(read, now, wallets, viewers, told, frames, before, round, counts);
        }

        // Not settled yet: nothing told so far carries money, and the results wait in the checking phase (10) however late — no money told
        // before the settlement commits (CLAUDE.md rule 19).
        var unsettled = Read(setup, players, moves, now + 5_000);
        Assert.Equal(ChanTimeline.Verify, ChanTimeline.Now(unsettled.Round!, now + 5_000).Phase);
        for (var place = 0; place < seats; place++)
        {
            Assert.DoesNotContain(frames[place], frame => frame.Data.ContainsKey("wam") || frame.Data.ContainsKey("pwa"));
            var (late, _) = ChanNarration.Between(unsettled, now + 5_000, wallets, viewers[place], told[place]);
            Assert.DoesNotContain(late, frame => frame.Data.ContainsKey("wam") || frame.Data.ContainsKey("pwa"));
        }

        // The results run out by the clock to the waiting table.
        foreach (var later in new[] { 500L, 2_000, 6_000, 12_000, 13_000 })
        {
            var read = Read(setup, players, moves, now + later, settled: true);
            Tell(read, now + later, wallets, viewers, told, frames, round, round, counts);
        }

        for (var place = 0; place < seats; place++)
        {
            AssertPath(frames[place], players[place]);
            Assert.Equal(0, told[place].Phase);
            Assert.Contains(frames[place], frame => frame.Data.ContainsKey("wam"));
        }
    }

    /// <summary>Every seat told what the read shows; each frame scanned against the cards that seat may not see over this call.</summary>
    private static void Tell(
        ChanTableRead read, long now, Dictionary<long, long> wallets, ChanViewer[] viewers, ChanTold[] told, List<ChanFrame>[] frames,
        Round before, Round after, Dictionary<string, int> counts)
    {
        for (var place = 0; place < viewers.Length; place++)
        {
            var (told1, toldNow) = ChanNarration.Between(read, now, wallets, viewers[place], told[place]);
            told[place] = toldNow;
            var hidden = Hidden(before, after, place);
            foreach (var frame in told1)
            {
                frames[place].Add(frame);
                ScanFrame(frame, hidden, before, after, place, counts);
            }
        }
    }

    /// <summary>
    /// The cards a seat may not see over a call: the other seats' hands — those held before and after it (a card that left a hand in the call
    /// may show where it went) — and the stock, its cards still there after; before the deal, every card. The card turned over to find the
    /// dealer never is.
    /// </summary>
    private static HashSet<int> Hidden(Round before, Round after, int place)
    {
        if (after.Dealer < 0)
        {
            return [.. Card.Deck.Select(card => card.Id).Where(id => id != after.Flipped?.Id)];
        }

        var hidden = new HashSet<int>(after.Stock.Select(card => card.Id));
        for (var seat = 0; seat < after.SeatCount; seat++)
        {
            if (seat == place)
            {
                continue;
            }

            var still = before.Dealer < 0 ? after.Seats[seat].Hand : [.. before.Seats[seat].Hand.Intersect(after.Seats[seat].Hand)];
            hidden.UnionWith(still.Select(card => card.Id));
        }

        // The card turned over to find the dealer was shown to the table; it stays in the dealer's hand.
        if (after.Flipped is { } flipped)
        {
            hidden.Remove(flipped.Id);
        }

        return hidden;
    }

    /// <summary>🔴 Every card a frame names, field by field as the client reads them (GameWriter7992.ts), checked against what is hidden.</summary>
    private static void ScanFrame(ChanFrame frame, HashSet<int> hidden, Round before, Round after, int place, Dictionary<string, int> counts)
    {
        var data = frame.Data;
        var phase = data["cs"] is { } cs ? int.Parse(cs.GetValue<string>().Split(':')[0], CultureInfo.InvariantCulture) : -1;
        counts[$"phase:{phase}"] = counts.GetValueOrDefault($"phase:{phase}") + 1;
        foreach (var (key, value) in data)
        {
            if (value is null)
            {
                continue;
            }

            counts[key] = counts.GetValueOrDefault(key) + 1;
            var text = value.ToString();
            if (key is "xc" or "ch" or "nc" or "psc")
            {
                // The winner's cards, the stock, the other hands: from the call phase on only.
                Assert.True(phase >= 9, $"seat {place} told {key} at phase {phase}");
                continue;
            }

            // Player ids (7000 and up) and clocks never pass for a card: only fields that may be flags or counts are cut out.
            IEnumerable<int> cards = key switch
            {
                "hc" => Ids(text.Replace('|', ';').Replace(':', ';')),
                "ohc" when text.Contains('|', StringComparison.Ordinal) => text.Split(',').SelectMany(entry => entry.Split('|').Skip(2)).SelectMany(part => Ids(part.Replace(':', ';'))),
                "dc" or "pc" or "ec" or "cc" or "tc" => Ids(text.Replace(':', ';')),
                "ct" => Ids(text.Split(':')[0]),
                "lc" or "epc" or "ncs" => Ids(text.Replace(',', ';')),
                "oncs" => text.Split(',').SelectMany(entry => entry.Split('|').Skip(1)).SelectMany(Ids),
                "ups" => text.Split(',').Where(entry => entry.Length > 0).Select(entry => int.Parse(entry.Split(':')[1], CultureInfo.InvariantCulture)),
                "bc" => [int.Parse(text.Split(':')[2], CultureInfo.InvariantCulture)],
                "pspe" => Ids(text.Split('|')[2].Replace(':', ';')),
                _ => [],
            };
            var leaked = cards.Where(hidden.Contains).ToList();
            Assert.True(leaked.Count == 0, $"seat {place} told {key} = {text} in {frame.Event} at phase {phase}: hidden {string.Join(',', leaked)}");
        }

        if (data["hc"] is { } hc)
        {
            // The own hand part holds only the seat's own cards, as they were over the call.
            var own = before.Seats[place].Hand.Concat(after.Seats[place].Hand).Select(card => card.Id).ToHashSet();
            Assert.Subset(own, Ids(hc.GetValue<string>().Split('|')[0]).ToHashSet());
        }

        if (data["cId"] is { } command)
        {
            Assert.True(TurnAnswers.Contains(frame.Event) || frame.Event is "pbc" or "pu", $"cId on {frame.Event}");
            Assert.StartsWith("c", command.GetValue<string>(), StringComparison.Ordinal);
        }
    }

    /// <summary>The phases the frames walk follow the client's path, and every action's answer is followed by <c>ptu</c>.</summary>
    private static void AssertPath(List<ChanFrame> frames, long playerId)
    {
        var phase = 0;
        for (var index = 0; index < frames.Count; index++)
        {
            var frame = frames[index];
            if (frame.Data["cs"] is { } cs)
            {
                var next = int.Parse(cs.GetValue<string>().Split(':')[0], CultureInfo.InvariantCulture);
                Assert.True(next == phase || Next[phase].Contains(next), $"player {playerId}: phase {phase} → {next} ({frame.Event}, frame {index})");
                phase = next;
            }

            if (TurnAnswers.Contains(frame.Event))
            {
                Assert.True(index + 1 < frames.Count && frames[index + 1].Event == "ptu", $"player {playerId}: {frame.Event} not followed by ptu (frame {index})");
            }
        }
    }

    private static IEnumerable<int> Ids(string text) =>
        text.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(id => int.Parse(id, CultureInfo.InvariantCulture));

    /// <summary>The table as the store would read it: the round's setup and moves replayed, the clock at <paramref name="nowMs"/>.</summary>
    private static ChanTableRead Read(RoundSetup setup, ImmutableArray<long> players, List<ChanMoveRow>? moves, long nowMs, bool settled = false)
    {
        var table = new ChanTableRow(1, ChanTableRow.Public, 1, null, 1, 1, setup.Rule, 1, 1_000, 4, 20, 0, 10, 20, moves?.Count ?? 0, null);
        var joined = DateTimeOffset.FromUnixTimeMilliseconds(Start - 60_000);
        var seats = players.Select((player, place) => new ChanSeatRow(place + 1, player, (short)(place + 1), joined.AddSeconds(place), joined, true, joined, 0, "p" + player)).ToList();
        if (moves is null)
        {
            return new ChanTableRead(table, seats, null, DateTimeOffset.FromUnixTimeMilliseconds(nowMs));
        }

        var (opening, changes) = ChanRoundStore.Replay(1, setup, Start, moves);
        var round = changes.Count == 0 ? opening : changes[^1].Round;
        var terms = table.Terms(ChanRoundStore.RakeBasisPoints);
        var holds = players.Select(_ => 20_000L * (players.Length - 1)).ToImmutableArray();
        var ended = round.Stage == Stage.Ended;
        var result = ended ? Settlement.Settle(round, terms, 20_000, holds) : null;
        var read = new ChanRoundRead(
            1, 1, 42, settled && ended ? ChanRoundRead.Settled : ChanRoundRead.Playing, terms, 20_000, players,
            [.. players.Select((_, place) => (short)(place + 1))], holds, DateTimeOffset.FromUnixTimeMilliseconds(Start), Start,
            ended ? DateTimeOffset.FromUnixTimeMilliseconds(moves[^1].AtMs) : null,
            settled && result is not null ? result.Net : [], settled && result is not null ? result.Rake : [], [.. moves], round)
        {
            Opening = opening,
            Changes = changes,
        };
        return new ChanTableRead(table, seats, read, DateTimeOffset.FromUnixTimeMilliseconds(nowMs));
    }

    private static Move Choose(Random random, Round round, Awaited awaited)
    {
        var seat = round.Seats[awaited.Seat];
        var options = awaited.Options;
        if (options.HasFlag(SeatOptions.ChooseDealer))
        {
            return round.StockGroup is null
                ? new Move.ChooseStock(random.Next(1, 6))
                : new Move.ChooseFlip(Enumerable.Range(1, 5).Where(group => group != round.StockGroup).OrderBy(_ => random.Next()).First());
        }

        if (options.HasFlag(SeatOptions.Call))
        {
            var readings = WinPatterns.Readings(round.Win!);
            return random.Next(10) < 7 ? new Move.CallOut(readings[random.Next(readings.Count)]) : new Move.CallOut(PatternTally.Of((Pattern.Plain, 1)));
        }

        if (options.HasFlag(SeatOptions.DeclareWin))
        {
            return random.Next(10) < 8 ? new Move.DeclareWin() : new Move.SkipWin();
        }

        if (options.HasFlag(SeatOptions.ClaimWin))
        {
            return random.Next(10) < 8 ? new Move.ClaimWin() : new Move.SkipClaimWin();
        }

        if (options.HasFlag(SeatOptions.Claim))
        {
            return random.Next(10) < 7 ? new Move.Claim() : new Move.SkipClaim();
        }

        if (options.HasFlag(SeatOptions.Discard) || options.HasFlag(SeatOptions.ReturnCard))
        {
            var loose = seat.Hand.Where(card => seat.Count(card.Face) == 1 && !seat.Hand.Any(other => other.Face.MakesRankPairWith(card.Face))).ToList();
            var card = loose.Count > 0 && random.Next(10) < 8 ? loose[random.Next(loose.Count)] : seat.Hand[random.Next(seat.Hand.Length)];
            return options.HasFlag(SeatOptions.Discard) ? new Move.Discard(card) : new Move.ReturnCard(card);
        }

        var target = round.Stage == Stage.Turn ? round.Offered!.Value : round.Exposure!.Card;
        if (options.HasFlag(SeatOptions.Eat))
        {
            var mates = seat.Hand.Where(card => card.Face.PairsWith(target.Face)).ToList();
            if (random.Next(10) < 6)
            {
                return new Move.Eat(mates[random.Next(mates.Count)]);
            }
        }

        return options.HasFlag(SeatOptions.Draw) ? new Move.Draw() : new Move.Pass();
    }
}
