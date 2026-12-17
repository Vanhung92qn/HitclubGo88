using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.CaoRua;
using Platform.GameHost.Games.CaoRua;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol;
using Platform.Protocol.CaoRua;
using Platform.Protocol.Tables;
using SeededRandom = Platform.GameHost.Tests.Catte.SeededRandom;

namespace Platform.GameHost.Tests.CaoRua;

/// <summary>
/// The real game at real tables (docs/cong/go88/HOP-DONG-CAO-RUA.md §11, §16 R4): hundreds of rounds through the real
/// <see cref="Tables.TableActor"/> on the generation-B wire, with the fake store and a recording socket for every seat — two to nine
/// at a table, ready then counted down or started by the owner, a page that only watches, players who turn their cards over one,
/// two or three at a time, send cards they turned before, cards they do not hold, nothing at all (the clock ends the round), come
/// back on a new socket, and somebody who sits down mid-round. One deal in six gives J♥ Q♥ K♥ to a seat, so the house pays.
/// When a round is settled, everything every socket was told in it is read against the round's own record (the deal and every card
/// turned, as the table handed it to the store):
/// <list type="bullet">
/// <item><b>hidden cards</b> — the deal a socket reads is its seat's hand, or none for a page not dealt in; a 1504 tells a seat's
/// cards only, each one that seat turned and nothing told before; a resume snapshot carries a hand on its own row alone; any other
/// card before the result is one of the socket's own or one turned in public; the result shows every hand and every extra draw as
/// the rules played them; every frame is the same frame in both codecs;</item>
/// <item><b>clock</b> — the round ends 15 s after its deal, or 1 s after its last card is turned, and not before;</item>
/// <item><b>money</b> — what the table handed the store is the rules' settlement of the round its record plays again to, seat by
/// seat, with the rake's base and what the house paid; each row of the result says its seat's net and balance; no coin is made or
/// lost, the house's capital counted.</item>
/// </list>
/// A check that looked at nothing proves nothing: each socket's frames are counted, its own dealt cards must be among them, and every
/// kind of thing the checks guard must have happened somewhere in the run.
/// </summary>
public sealed class CaoRuaTableRunTests
{
    private const int Tables = 120;

    private const int RoundsATable = 3;

    private const long Stake = 1_000;

    private const int Places = 9;

    private const long Sitter = 1_099;

    private const long Funds = 10_000_000;

    [Fact]
    public async Task Rounds_at_real_tables_tell_each_socket_only_its_own_cards_and_the_cards_turned_and_pay_what_the_rules_say()
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var table = 0; table < Tables; table++)
        {
            var random = new Random(20261217 + table);
            await using var world = await TableWorld.CreateAsync(
                new CaoRuaWithBonus(random.Next()), Stake, Places, random: new SeededRandom(random.Next()), wire: TableWireKind.GenerationB);
            var players = new List<Player>();
            var count = 2 + (table % 8);
            for (var i = 0; i < count; i++)
            {
                players.Add(new Player(await world.SitAsync(1001 + i, balance: Funds)));
            }

            // The last of three or more may only watch: it never says "ready".
            if (count >= 3 && random.Next(3) == 0)
            {
                players[^1].Watches = true;
            }

            var owner = players[0].Seat.PlayerId;
            var coins = world.Store.Total;
            await world.AdvanceAsync(TimeSpan.FromSeconds(1));
            for (var round = 0; round < RoundsATable && players.Count(player => !player.Watches) >= 2; round++)
            {
                var sitter = await PlayRoundAsync(world, players, owner, Sitter + round, random, seen, $"table {table}, round {round}");

                // A seat that sat down brought its funds; nothing else came in or went out, the house's capital counted.
                coins += sitter is null ? 0 : Funds;
                Assert.True(coins == world.Store.Total, $"table {table}, round {round}: coins were made or lost ({coins} → {world.Store.Total})");
                if (sitter is not null && !players.Exists(player => player.Seat.PlayerId == sitter.PlayerId))
                {
                    players.Add(new Player(sitter));
                }

                foreach (var gone in players.Where(player => player.Seat.LeaveWords is not null))
                {
                    seen[$"left: {gone.Seat.LeaveWords}"] = seen.GetValueOrDefault($"left: {gone.Seat.LeaveWords}") + 1;
                }

                players.RemoveAll(player => player.Seat.LeaveWords is not null);
            }

            Assert.True(world.Log.Errors.Count == 0, $"table {table}: {string.Join(" | ", world.Log.Errors)}");
        }

        TestContext.Current.TestOutputHelper?.WriteLine(string.Join(Environment.NewLine, seen.OrderBy(kind => kind.Key, StringComparer.Ordinal).Select(kind => $"{kind.Key}: {kind.Value}")));

        // A check that never saw what it guards proves nothing.
        string[] mustSee =
        [
            "round of 2", "round of 3", "round of 4", "round of 5", "round of 6", "round of 7", "round of 8", "round of 9",
            "started by the owner", "started by the countdown", "deal checked", "undealt deal checked", "reveal 1", "reveal 2", "reveal 3",
            "silent reveal", $"refused: {CaoRuaWords.BadCards}", "1504 checked", "came back", "resume checked", "sitter sat down",
            "sitter checked", "early end", "ended by the clock", "result checked", "tie drawn again", "three faces", "jqk hearts paid",
        ];
        Assert.All(mustSee, kind => Assert.True(seen.ContainsKey(kind), $"no round had \"{kind}\"; seen: {string.Join(", ", seen.Keys.Order(StringComparer.Ordinal))}"));
    }

    /// <summary>One round from the ready marks to its settlement; returns the seat that sat down while it was on, if one did.</summary>
    private static async Task<TestSeat?> PlayRoundAsync(TableWorld world, List<Player> players, long owner, long sitterId, Random random, Dictionary<string, int> seen, string where)
    {
        void Saw(string kind) => seen[kind] = seen.GetValueOrDefault(kind) + 1;

        var holds = world.Store.Calls.Count(call => call.What == "hold");
        foreach (var player in players)
        {
            player.StartRound();
        }

        foreach (var player in players.Where(player => !player.Watches).OrderBy(_ => random.Next()))
        {
            await world.ReadyAsync(player.Seat);
        }

        if (random.Next(3) == 0 && players[0].Seat.PlayerId == owner && !players[0].Watches)
        {
            await world.SayAsync(players[0].Seat, TableWire.StartNow);
            Saw("started by the owner");
        }
        else
        {
            await world.AdvanceAsync(CaoRuaClock.Countdown);
            Saw("started by the countdown");
        }

        var hold = (HoldRequest)Assert.Single(world.Store.Calls.Where(call => call.What == "hold").Skip(holds)).Request!;
        Saw($"round of {hold.Seats.Length}");
        Assert.Equal(players.Where(player => !player.Watches).Select(player => player.Seat.PlayerId).Order(), hold.Seats.Select(seat => seat.PlayerId).Order());
        foreach (var player in players)
        {
            player.Dealt = hold.Seats.Any(seat => seat.PlayerId == player.Seat.PlayerId);
            var deal = player.Seat.Watch.Of(CaoRuaWire.Deal);
            Assert.True(deal.Count > 0, $"{where}: player {player.Seat.PlayerId} was told no deal");
            player.Hand = [.. Codes(deal[^1]["cs"])];
            Assert.Equal(player.Dealt ? Deal.HandSize : 0, player.Hand.Length);
            player.Idle = player.Dealt && random.Next(6) == 0;
        }

        // The reveal's clock runs from the deal: 15 s, or 1 s from the last card turned — that clock replaces it.
        var elapsed = TimeSpan.Zero;
        TimeSpan? allTurnedAt = null;
        async Task PassAsync(TimeSpan by)
        {
            await world.AdvanceAsync(by);
            elapsed += by;
        }

        var dealt = players.Where(player => player.Dealt).ToList();
        TestSeat? sitter = null;
        List<TestSeat> Everyone() => [.. players.Select(player => player.Seat).Concat(sitter is null ? [] : [sitter]).Where(seat => seat.LeaveWords is null)];
        for (var steps = 0; !Settled(world, hold.RoundId); steps++)
        {
            Assert.True(steps < 1_000, $"{where}: the round does not end");
            var deadline = allTurnedAt is { } at ? at + CaoRuaClock.AllRevealed : CaoRuaClock.Reveal;
            Assert.True(elapsed < deadline, $"{where}: {elapsed} after the deal, the round should have ended at {deadline}");

            var acting = dealt.Where(player => !player.Idle && player.Turned.Count < Deal.HandSize).ToList();
            var roll = random.Next(100);
            if (roll < 3)
            {
                // A page that lost its socket comes back on a new one: the snapshot tells it its own three cards.
                var back = dealt[random.Next(dealt.Count)];
                back.ComeBack(await world.RejoinAsync(back.Seat));
                await PassAsync(TablePolicy.Default.SnapshotQuiet);
                Saw("came back");
            }
            else if (roll < 6 && sitter is null && players.Count < Places)
            {
                // Somebody sits down while the round is on: it watches until the next one.
                sitter = await world.SitAsync(sitterId, balance: Funds);
                await PassAsync(TablePolicy.Default.SnapshotQuiet);
                Saw("sitter sat down");
            }
            else if (roll < 14 || acting.Count == 0)
            {
                await PassAsync(TimeSpan.FromMilliseconds(250 * (1 + random.Next(16))));
            }
            else if (roll < 19)
            {
                // A card the seat does not hold, alone or beside one of its own: refused, nothing turned.
                var actor = dealt[random.Next(dealt.Count)];
                var notHeld = Enumerable.Range(0, Card.DeckSize).Except(actor.Hand).ToList();
                int[] codes = random.Next(2) == 0 ? [notHeld[random.Next(notHeld.Count)]] : [actor.Hand[random.Next(Deal.HandSize)], notHeld[random.Next(notHeld.Count)]];
                await RevealAsync(world, Everyone(), actor, codes, Saw, where);
            }
            else if (roll < 24 && dealt.Where(player => player.Turned.Count > 0).ToList() is { Count: > 0 } turners)
            {
                // Cards turned before, sent again: silence.
                var again = turners[random.Next(turners.Count)];
                await RevealAsync(world, Everyone(), again, [.. again.Turned.OrderBy(_ => random.Next()).Take(1 + random.Next(again.Turned.Count))], Saw, where);
            }
            else
            {
                // One card, two, or the whole hand ("Lật tất cả": the three, those turned before among them).
                var actor = acting[random.Next(acting.Count)];
                var left = actor.Hand.Except(actor.Turned).OrderBy(_ => random.Next()).ToList();
                int[] codes = random.Next(4) == 0 ? [.. actor.Hand] : [.. left.Take(1 + random.Next(left.Count))];
                await RevealAsync(world, Everyone(), actor, codes, Saw, where);
            }

            if (allTurnedAt is null && dealt.All(player => player.Turned.Count == Deal.HandSize))
            {
                allTurnedAt = elapsed;
            }
        }

        var end = allTurnedAt is { } all ? all + CaoRuaClock.AllRevealed : CaoRuaClock.Reveal;
        Assert.True(elapsed >= end, $"{where}: the round ended {elapsed} after its deal, before {end}");
        Saw(allTurnedAt is null ? "ended by the clock" : "early end");

        Check(world, players, hold, Saw, where);
        if (sitter is not null)
        {
            CheckSitter(world, sitter, hold, Saw, where);
        }

        await world.AdvanceAsync(CaoRuaClock.ResultPhase(RoundOutcome.Of(Record(world, hold).Deal).ExtraRounds.Length) + TimeSpan.FromSeconds(1));
        return sitter;
    }

    /// <summary>
    /// A 1504 from <paramref name="actor"/>'s page, and what the table must answer it with: the cards it turns that were not turned,
    /// told once to the table — every socket alike —; silence when there are none; a refusal, and nothing turned, when a code is not
    /// a card of its hand.
    /// </summary>
    private static async Task RevealAsync(TableWorld world, List<TestSeat> everyone, Player actor, int[] codes, Action<string> saw, string where)
    {
        var sockets = everyone.Select(seat => (seat.Watch, From: seat.Watch.Frames.Count)).ToList();
        var errors = actor.Seat.Errors.Count;
        await world.SayAsync(actor.Seat, CaoRuaWire.Revealed, new JsonObject { ["uid"] = actor.Seat.Uid, ["cs"] = new JsonArray([.. codes.Select(code => JsonValue.Create((long)code))]) });

        var told = sockets.Select(socket => socket.Watch.Frames.Skip(socket.From).Select(frame => frame[1]).OfType<JsonObject>()
            .Where(body => FrameValues.TryInteger(body["cmd"], out var cmd) && cmd == CaoRuaWire.Revealed).ToList()).ToList();
        if (codes.Any(code => !actor.Hand.Contains(code)))
        {
            Assert.True(actor.Seat.Errors.Count == errors + 1 && actor.Seat.Errors[^1] == CaoRuaWords.BadCards, $"{where}: [{string.Join(',', codes)}] holds a card the seat was not dealt");
            Assert.All(told, frames => Assert.Empty(frames));
            saw($"refused: {CaoRuaWords.BadCards}");
            return;
        }

        Assert.Equal(errors, actor.Seat.Errors.Count);
        var turned = codes.Distinct().Except(actor.Turned).ToHashSet();
        if (turned.Count == 0)
        {
            Assert.All(told, frames => Assert.Empty(frames));
            saw("silent reveal");
            return;
        }

        foreach (var frames in told)
        {
            var frame = Assert.Single(frames);
            Assert.True(Text(frame["uid"]) == actor.Seat.Uid && Codes(frame["cs"]).ToHashSet().SetEquals(turned), $"{where}: [{string.Join(',', codes)}] turned [{string.Join(',', turned)}], the table said {frame.ToJsonString()}");
        }

        actor.Turned.UnionWith(turned);
        saw($"reveal {turned.Count}");
    }

    // The round as the store took it, and everything every socket of the round's players was told in it.
    private static void Check(TableWorld world, List<Player> players, HoldRequest hold, Action<string> saw, string where)
    {
        var settle = SettleOf(world, hold);
        var record = Record(world, hold);
        var state = record.Replay();
        var outcome = RoundOutcome.Of(record.Deal);

        // The money: the rules' settlement of the round the record plays again to, seat by seat.
        var paid = Settlement.Settle(outcome, Stake, Settlement.DefaultRakeBasisPoints);
        Assert.Equal(paid.Seats.Select(seat => (seat.Seat, seat.Net, seat.RakePaid)), settle.Seats.Select(seat => (seat.Seat, seat.Net, seat.Rake)));
        Assert.True((paid.Collected, paid.Rake, paid.HousePaid) == (settle.Collected, settle.Rake, settle.HousePaid), $"{where}: the rake's base, the rake and what the house paid");
        Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(hold.RoundId));
        Assert.Equal(Settlement.MaximumLoss(Stake), hold.Hold);
        if (outcome.JqkHeartsSeat is not null)
        {
            Assert.Equal(Settlement.JqkHeartsBonusStakes * Stake, settle.HousePaid);
            saw("jqk hearts paid");
        }

        if (outcome.Scores.Any(score => score.Score.IsThreeFaces))
        {
            saw("three faces");
        }

        // What each seat turned, as its own page saw it turn them, is what the record says it turned.
        var seatOf = hold.Seats.ToDictionary(seat => TableWire.Uid(seat.PlayerId), seat => seat.Seat);
        var uidOf = seatOf.ToDictionary(pair => pair.Value, pair => pair.Key);
        var revealed = record.Reveals.GroupBy(reveal => reveal.Seat).ToDictionary(group => group.Key, group => group.Select(reveal => reveal.Card.Code).ToHashSet());
        foreach (var player in players.Where(player => player.Dealt))
        {
            var seat = seatOf[player.Seat.Uid];
            Assert.True(revealed.GetValueOrDefault(seat, []).SetEquals(player.Turned), $"{where}: player {player.Seat.Uid} turned [{string.Join(',', player.Turned)}], the record says [{string.Join(',', revealed.GetValueOrDefault(seat, []))}]");
            Assert.True(state.RevealedOf(seat).Select(card => card.Code).ToHashSet().SetEquals(player.Turned), $"{where}: the replay of seat {seat}");
        }

        var netOf = paid.Seats.ToDictionary(seat => seat.Seat, seat => seat.Net);
        foreach (var player in players)
        {
            var me = player.Seat.Uid;
            var own = player.Dealt ? record.Deal.HandOf(seatOf[me]).Select(card => card.Code).ToList() : [];
            var scanned = 0;
            var ownCardsSeen = !player.Dealt;
            var finishes = 0;
            foreach (var (watch, from) in player.Sockets)
            {
                // Per socket: the cards it was told in public, seat by seat; after its result, the round is over.
                var told = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
                var over = false;
                for (var index = from; index < watch.Frames.Count; index++)
                {
                    Assert.Equal(
                        FrameAssert.Json(WireCodec.DecodeMessagePack(watch.Bytes[index], 4096)!),
                        FrameAssert.Json(WireCodec.DecodeJson(watch.JsonBytes[index], 4096)!));
                    if (over || watch.Frames[index][1] is not JsonObject body || !FrameValues.TryInteger(body["cmd"], out var cmd))
                    {
                        continue;
                    }

                    scanned++;
                    switch (cmd)
                    {
                        case CaoRuaWire.Deal:
                            Assert.True(Codes(body["cs"]).SequenceEqual(own), $"{where}: player {me} was dealt {body["cs"]!.ToJsonString()}, its seat holds [{string.Join(',', own)}]");
                            Assert.Equal(hold.Seats.Select(seat => TableWire.Uid(seat.PlayerId)), body["lpi"]!.AsArray().Select(Text));
                            ownCardsSeen = true;
                            saw(player.Dealt ? "deal checked" : "undealt deal checked");
                            break;
                        case CaoRuaWire.Revealed:
                            var uid = Text(body["uid"])!;
                            var whose = revealed.GetValueOrDefault(seatOf[uid], []);
                            if (!told.TryGetValue(uid, out var before))
                            {
                                before = [];
                                told[uid] = before;
                            }
                            foreach (var code in Codes(body["cs"]))
                            {
                                Assert.True(whose.Contains(code) && before.Add(code), $"{where}: player {me} was told {uid} turned {code}: {(whose.Contains(code) ? "told before" : "a card that seat never turned")}");
                            }

                            saw("1504 checked");
                            break;
                        case TableWire.Snapshot:
                            foreach (var row in body["ps"]!.AsArray().Select(row => row!.AsObject()))
                            {
                                var mine = Text(row["uid"]) == me;
                                Assert.True(!row.ContainsKey("cs") || (mine && body.ContainsKey("re")), $"{where}: a snapshot shows player {me} a hand on row {Text(row["uid"])}");
                                if (row.ContainsKey("cs"))
                                {
                                    Assert.True(Codes(row["cs"]).SequenceEqual(own), $"{where}: player {me} came back to [{row["cs"]!.ToJsonString()}], its seat holds [{string.Join(',', own)}]");
                                    ownCardsSeen = true;
                                    saw("resume checked");
                                }
                            }

                            Assert.False(body.ContainsKey("fi"), $"{where}: a snapshot of the round shows a result before it ended");
                            break;
                        case CaoRuaWire.Finish:
                            finishes++;
                            CheckResult(world, body, outcome, uidOf, netOf, saw, where);
                            over = true;
                            break;
                        default:
                            // No other frame of the round names a card that is not the socket's own or turned in public.
                            var shown = told.Values.SelectMany(cards => cards).ToHashSet();
                            Assert.All(CardsIn(body), code => Assert.True(own.Contains(code) || shown.Contains(code), $"{where}: player {me} was told card {code} in {body.ToJsonString()}"));
                            break;
                    }
                }

                if (player.Sockets.Count == 1)
                {
                    // A socket there from the deal to the result was told every card turned, once: no more, no less.
                    foreach (var (seat, cards) in revealed)
                    {
                        Assert.True(told.GetValueOrDefault(uidOf[seat], []).SetEquals(cards), $"{where}: player {me} was told of seat {seat} [{string.Join(',', told.GetValueOrDefault(uidOf[seat], []))}], it turned [{string.Join(',', cards)}]");
                    }
                }
            }

            Assert.True(scanned > 0 && ownCardsSeen, $"{where}: player {me} — {scanned} frames read, its own cards {(ownCardsSeen ? "seen" : "never seen")}");
            Assert.True(finishes >= 1 && finishes <= player.Sockets.Count, $"{where}: player {me} was told the end {finishes} times on {player.Sockets.Count} sockets");
        }
    }

    // 1502 against the round's outcome: a row for each seat dealt in, in deal order — its hand, its worth, its net, its balance —, and
    // every round of extra draws.
    private static void CheckResult(TableWorld world, JsonObject body, RoundOutcome outcome, Dictionary<int, string> uidOf, Dictionary<int, long> netOf, Action<string> saw, string where)
    {
        var rows = body["ps"]!.AsArray().Select(row => row!.AsObject()).ToList();
        Assert.Equal(outcome.Scores.Select(score => uidOf[score.Seat]), rows.Select(row => Text(row["uid"])));
        foreach (var (row, score) in rows.Zip(outcome.Scores))
        {
            var playerId = long.Parse(uidOf[score.Seat], System.Globalization.CultureInfo.InvariantCulture);
            Assert.True(
                (long)row["tp"]! == score.Score.WireValue && (long)row["mX"]! == netOf[score.Seat] && (long)row["m"]! == world.Store.MainOf(playerId),
                $"{where}: row {row.ToJsonString()} of seat {score.Seat}, worth {score.Score}, net {netOf[score.Seat]}");
        }

        var draws = body["acps"]!.AsArray();
        Assert.Equal(outcome.ExtraRounds.Length, draws.Count);
        foreach (var (round, drawn) in draws.Zip(outcome.ExtraRounds))
        {
            Assert.Equal(drawn.Select(draw => (uidOf[draw.Seat], (long)draw.Card.Code)), round!.AsArray().Select(row => (Text(row!["uid"])!, (long)row["cs"]!)));
        }

        if (outcome.ExtraRounds.Length > 0)
        {
            saw("tie drawn again");
        }

        saw("result checked");
    }

    /// <summary>
    /// What a seat that sat down mid-round read of it, until the result: the table's plain snapshot (<c>gS</c> 4, no <c>re</c>, no card
    /// on any row), no deal, and only cards turned in public.
    /// </summary>
    private static void CheckSitter(TableWorld world, TestSeat sitter, HoldRequest hold, Action<string> saw, string where)
    {
        var revealed = Record(world, hold).Reveals.Select(reveal => reveal.Card.Code).ToHashSet();
        var snapshots = 0;
        foreach (var body in sitter.Watch.Frames.Select(frame => frame[1]).OfType<JsonObject>())
        {
            if (!FrameValues.TryInteger(body["cmd"], out var cmd))
            {
                continue;
            }

            if (cmd == CaoRuaWire.Finish)
            {
                break;
            }

            Assert.True(cmd != CaoRuaWire.Deal, $"{where}: the sitter was told a deal");
            if (cmd == TableWire.Snapshot)
            {
                snapshots++;
                Assert.False(body.ContainsKey("re"), $"{where}: a sitter's snapshot says re");
                Assert.Equal((long)CaoRuaWire.TableRevealing, (long)body["gS"]!);
                Assert.All(body["ps"]!.AsArray(), row => Assert.False(row!.AsObject().ContainsKey("cs"), $"{where}: a card on the sitter's snapshot"));
            }
            else
            {
                Assert.All(CardsIn(body), code => Assert.True(revealed.Contains(code), $"{where}: the sitter was told card {code} nobody turned: {body.ToJsonString()}"));
            }
        }

        Assert.True(snapshots >= 1, $"{where}: the sitter read {snapshots} snapshots of the round");
        saw("sitter checked");
    }

    private static SettleRequest SettleOf(TableWorld world, HoldRequest hold) =>
        (SettleRequest)world.Store.Calls.Last(call => call.What == "settle" && ((SettleRequest)call.Request!).RoundId == hold.RoundId).Request!;

    private static RoundTranscript Record(TableWorld world, HoldRequest hold)
    {
        var settle = SettleOf(world, hold);
        Assert.Equal(RoundTranscript.Format, settle.RecordFormat);
        return RoundTranscript.Decode(settle.RecordFormat, settle.Record.Span);
    }

    private static bool Settled(TableWorld world, long roundId) =>
        world.Store.Calls.Any(call => call.What == "settle" && ((SettleRequest)call.Request!).RoundId == roundId);

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    // The codes of a list of cards, in order.
    private static List<int> Codes(JsonNode? node) =>
        node is JsonArray list ? [.. list.Select(item => FrameValues.TryInteger(item, out var code) ? (int)code : throw new Xunit.Sdk.XunitException($"no card code: {list.ToJsonString()}"))] : [];

    // Every card code under a "cs" anywhere in a body: a list of codes or one code.
    private static IEnumerable<int> CardsIn(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject body:
                foreach (var (key, value) in body)
                {
                    if (key == "cs")
                    {
                        if (value is JsonArray list)
                        {
                            foreach (var code in Codes(list))
                            {
                                yield return code;
                            }
                        }
                        else if (FrameValues.TryInteger(value, out var one))
                        {
                            yield return (int)one;
                        }
                    }
                    else
                    {
                        foreach (var code in CardsIn(value))
                        {
                            yield return code;
                        }
                    }
                }

                break;
            case JsonArray list:
                foreach (var item in list)
                {
                    foreach (var code in CardsIn(item))
                    {
                        yield return code;
                    }
                }

                break;
        }
    }

    private sealed class Player(TestSeat seat)
    {
        public TestSeat Seat { get; private set; } = seat;

        /// <summary>Sits and never says "ready": a page that only watches.</summary>
        public bool Watches { get; set; }

        /// <summary>Dealt into the round being played.</summary>
        public bool Dealt { get; set; }

        /// <summary>Its three cards' codes as its deal told them; none when it was not dealt in.</summary>
        public ImmutableArray<int> Hand { get; set; } = [];

        /// <summary>The cards it turned over this round, as the table told it.</summary>
        public HashSet<int> Turned { get; } = [];

        /// <summary>Turns nothing this round: the clock ends it.</summary>
        public bool Idle { get; set; }

        /// <summary>The sockets of this round, in order, each with where the round's frames start in it.</summary>
        public List<(RecordingWatch Watch, int From)> Sockets { get; } = [];

        public void StartRound()
        {
            Sockets.Clear();
            Sockets.Add((Seat.Watch, Seat.Watch.Frames.Count));
            Turned.Clear();
            (Dealt, Hand, Idle) = (false, [], false);
        }

        /// <summary>The player is back on a new socket.</summary>
        public void ComeBack(TestSeat seat)
        {
            Seat = seat;
            Sockets.Add((seat.Watch, 0));
        }
    }

    /// <summary>Cào Rùa as it deals, but for one deal in six that gives J♥ Q♥ K♥ to a seat — the house's bonus, otherwise 1 in 2,456 deals of nine.</summary>
    private sealed class CaoRuaWithBonus(int seed) : ITableGame
    {
        private const int HandSize = global::Games.CaoRua.Deal.HandSize;

        private readonly CaoRuaGame _game = new();
        private readonly Random _chance = new(seed);

        public int GameId => _game.GameId;

        public TableRules Rules => _game.Rules;

        public IReadOnlySet<long> RoomCommands => _game.RoomCommands;

        public long HoldFor(long stake, int dealt) => _game.HoldFor(stake, dealt);

        public string ParametersOf(DealRequest request) => _game.ParametersOf(request);

        public JsonArray Snapshot(TableSnapshot table) => _game.Snapshot(table);

        public ITableRound Deal(DealRequest request, IRandomSource random)
        {
            if (_chance.Next(6) != 0)
            {
                return _game.Deal(request, random);
            }

            var rest = Enumerable.Range(0, Card.DeckSize).Except(RoundOutcome.JqkHeartsCodes).OrderBy(_ => _chance.Next()).Select(code => new Card(code)).ToList();
            var lucky = _chance.Next(request.Seats.Length);
            var hands = new List<SeatHand>();
            var taken = 0;
            for (var i = 0; i < request.Seats.Length; i++)
            {
                hands.Add(new SeatHand(
                    request.Seats[i].Seat,
                    i == lucky ? [.. RoundOutcome.JqkHeartsCodes.Select(code => new Card(code))] : [.. rest.Skip(HandSize * taken++).Take(HandSize)]));
            }

            return _game.Round(request, new global::Games.CaoRua.Deal(hands, rest.Skip(HandSize * taken)));
        }
    }
}
