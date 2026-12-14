using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Games.Phom;
using Platform.GameHost.Games.Phom;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol;
using Platform.Protocol.Phom;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Phom;

/// <summary>
/// The real game at real tables: hundreds of rounds through the real <see cref="Tables.TableActor"/>, with the fake store
/// and a recording socket for every seat — two, three and four players, who draw, eat when the button shows, lay in
/// their laying turn, send, throw, declare a win, and leave turns to the machine. Each player reads ONLY its own socket,
/// as a page does, and plays from what it read. When a round is settled, everything every socket was told in it is read
/// against the round's own record (the deal, the stock, every move, as the table handed it to the store):
/// <list type="bullet">
/// <item><b>hidden cards</b> — the deal a socket reads is its seat's hand and no other; a drawn card reaches the drawer's
/// socket alone, and it is the card the stock gave; no frame to another socket has room for it; a seat's suggestions
/// (<c>ssc</c>, <c>sMs</c>, <c>sAMC</c>, <c>sAC</c>) reach that seat alone and hold only cards it has held; every frame is
/// the same frame in both codecs;</item>
/// <item><b>money</b> — what the table handed the store is the rules' settlement of the round the record plays again to,
/// seat by seat, with the rake's base; the store took it; every main balance moved by the seat's net.</item>
/// </list>
/// Both versions play so (<see cref="PhomVariants"/>): Sunwin's (8) and Hitclub's and Go88's (2008), each round played again and priced
/// under its own version's rules. A round of 2008 may also end on a lay or a send down to one card: a random page seldom gets there,
/// so those rounds are played to a script, through the same table and the same checks. Sunwin's rounds are a golden record too: the
/// SHA-256 of every frame every socket was told and of every settlement, pinned before the host took a second version of Phỏm
/// (Phỏm step 3), so that Sunwin's tables play on byte for byte.
/// </summary>
public sealed class PhomTableRunTests
{
    private const int Tables = 240;

    private const int RoundsATable = 3;

    private const long Stake = 1_000;

    /// <summary>The SHA-256 of Sunwin's run (gid 8), taken on the host before step 3; any change to what its sockets read shows here.</summary>
    private const string SunwinRunSha256 = "5098298a26a5a0eb2de401f93e0b4b7d399b94f433064dbc303eb137fa64e0c8";

    // What a frame may hold for one seat alone: the eat button and the suggestions; in a snapshot's row also the hand.
    private static readonly string[] SuggestionKeys = ["ssc", "sMs", "sAMC", "sAC"];

    private static readonly string[] OwnRowKeys = ["cs", "ssc", "puid", "sMs", "sAMC", "sAC"];

    [Theory]
    [InlineData(PhomVariants.FlatEatsGameId)]
    [InlineData(PhomVariants.RisingEatsGameId)]
    public async Task Rounds_at_real_tables_tell_each_socket_only_its_own_cards_and_pay_what_the_rules_say(int gameId)
    {
        var variant = PhomVariants.Of(gameId);
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (var table = 0; table < Tables; table++)
        {
            var random = new Random(20261027 + table);
            await using var world = await TableWorld.CreateAsync(new PhomGame(gameId), Stake, 4, random: new SeededRandom(random.Next()));
            var players = new List<Player>();
            for (var i = 0; i < 2 + (table % 3); i++)
            {
                players.Add(new Player(1001 + i, await world.SitAsync(1001 + i, balance: 10_000_000)));
            }

            await world.AdvanceAsync(TimeSpan.FromSeconds(1));
            for (var round = 0; round < RoundsATable && players.Count >= 2; round++)
            {
                await PlayRoundAsync(world, variant, players, random, seen, digest, $"table {table}, round {round}");
                await world.AdvanceAsync(PhomClock.WinResultPhase + TimeSpan.FromSeconds(1));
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
        string[] mustSee = ["round of 2", "round of 3", "round of 4", "ending Played", "ending Win", "eat", "final eat", "lay", "send", "draw",
            "declare", "machine turn", "came back", "snapshot checked", "drawn card checked", "suggestion checked", "eat button checked", "refused out of turn",
            "watcher sat down", "watcher's snapshot checked", "watcher saw a meld",
            $"refused eat: {PhomWords.BadEat}", $"refused discard: {PhomWords.BadDiscard}", $"refused discard: {PhomWords.LayFirst}"];
        Assert.All(mustSee, kind => Assert.True(seen.ContainsKey(kind), $"no round had \"{kind}\"; seen: {string.Join(", ", seen.Keys.Order(StringComparer.Ordinal))}"));
        var sha = Convert.ToHexStringLower(digest.GetHashAndReset());
        if (gameId == PhomVariants.FlatEatsGameId)
        {
            Assert.Equal(SunwinRunSha256, sha);
        }
    }

    /// <summary>
    /// Hitclub's and Go88's wins by one card left, at a real table and to a script: the three seats of
    /// <c>PhomGameTests.ThreeSeats</c> — B eats A's K♠ as its final card; C, in its laying turn, lays down to one card, lays and
    /// sends down to one, or leaves its turn to the machine, which declares the winning hand 10♥ makes or sends down to Q♦. The
    /// round goes through the checks of the random ones — every socket told only its own cards, the record played again under
    /// 2008's rules to the settlement the table handed the store — and B covers the table: A pays B its final card, 4,000; B pays
    /// C 5,000 for each other seat; C's 10,000 raked 2%.
    /// </summary>
    [Theory]
    [InlineData("10h", "lay", RoundEnding.LaidWin)]
    [InlineData("10h", "send", RoundEnding.SentWin)]
    [InlineData("10h", "machine", RoundEnding.Win)]
    [InlineData("Qd", "machine", RoundEnding.SentWin)]
    public async Task A_win_by_one_card_left_at_a_real_table_tells_each_socket_only_its_own_cards_and_pays_what_the_rules_say(string lastCard, string how, RoundEnding ending)
    {
        var variant = PhomVariants.Of(PhomVariants.RisingEatsGameId);
        var game = new ScriptedPhom(
            new PhomGame(variant.GameId),
            ["Ks 4c 7d 10s 2h 5c 8d Jh Ah 6s", "Kd Kh 3h 3d 8c 9d 4s Jc Ac", "2s 2c 2d 5h 6h 7h 8h 9h Kc"],
            $"As 3s 5s 8s 6c 7c 9c 4d Js {lastCard}");
        await using var world = await TableWorld.CreateAsync(game, Stake, 4);
        var players = new List<Player>();
        for (var i = 0; i < 3; i++)
        {
            players.Add(new Player(1001 + i, await world.SitAsync(1001 + i, balance: 10_000_000)));
        }

        await world.AdvanceAsync(TimeSpan.FromSeconds(1));
        foreach (var player in players)
        {
            player.StartRound();
        }

        foreach (var player in players.Skip(1))
        {
            await world.SayAsync(player.Seat, TableWire.Ready);
        }

        await world.SayAsync(players[0].Seat, TableWire.Ready);
        var hold = (HoldRequest)Assert.Single(world.Store.Calls, call => call.What == "hold").Request!;
        var (a, b, c) = (players[0].Seat, players[1].Seat, players[2].Seat);
        async Task Say(TestSeat seat, long command, string cards = "")
        {
            var codes = new JsonArray([.. PhomCards.S(cards).Select(card => (JsonNode?)JsonValue.Create((long)card.Code))]);
            await world.SayAsync(seat, command, command == PhomWire.Discard ? new JsonObject { ["cs"] = codes.Single()!.DeepClone() }
                : command is PhomWire.Lay or PhomWire.Send ? new JsonObject { ["cs"] = codes }
                : []);
            Assert.True(seat.Errors.Count == 0, $"{command} {cards}: {string.Join(" | ", seat.Errors)}");
        }

        await Say(a, PhomWire.Discard, "10s");
        var next = 1;
        foreach (var card in new[] { "As", "3s", "5s", "8s", "6c", "7c", "9c", "4d" })
        {
            await Say(players[next].Seat, PhomWire.Draw);
            await Say(players[next].Seat, PhomWire.Discard, card);
            next = (next + 1) % 3;
        }

        await Say(a, PhomWire.Draw);
        await Say(a, PhomWire.Discard, "Ks");
        await Say(b, PhomWire.Eat);
        await Say(b, PhomWire.Lay);
        await Say(b, PhomWire.Discard, "Ac");
        Assert.False(Settled(world, hold.RoundId));
        switch (how)
        {
            case "lay":
                await Say(c, PhomWire.Draw);
                await Say(c, PhomWire.Lay, "2s 2c 2d 5h 6h 7h 8h 9h 10h");
                break;
            case "send":
                await Say(c, PhomWire.Draw);
                await Say(c, PhomWire.Lay, "2s 2c 2d 5h 6h 7h 8h 9h");
                Assert.False(Settled(world, hold.RoundId));
                await Say(c, PhomWire.Send, "Kc");
                break;
            default:
                await world.AdvanceAsync(PhomClock.FirstTurn + TimeSpan.FromSeconds(1));
                break;
        }

        Assert.True(Settled(world, hold.RoundId), $"{how}: the round did not end");
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Check(world, variant, players, hold, seen, digest, $"{lastCard}, {how}");
        Assert.All(
            [$"ending {ending}", "final eat", "covered win", "drawn card checked"],
            kind => Assert.True(seen.ContainsKey(kind), $"the round had no \"{kind}\"; seen: {string.Join(", ", seen.Keys.Order(StringComparer.Ordinal))}"));

        // The money by hand, not by the rules' own settlement: B covers C's win for the whole table.
        var settle = (SettleRequest)world.Store.Calls.Last(call => call.What == "settle").Request!;
        var seatOf = hold.Seats.ToDictionary(dealt => dealt.PlayerId, dealt => dealt.Seat);
        Assert.Equal(
            [(seatOf[1001], -4_000L, 0L), (seatOf[1002], -6_000L, 0L), (seatOf[1003], 9_800L, 200L)],
            settle.Seats.OrderBy(paid => paid.Seat).Select(paid => (paid.Seat, paid.Net, paid.Rake)));
        Assert.Equal((10_000L, 200L), (settle.Collected, settle.Rake));
        Assert.Empty(world.Log.Errors);
    }

    private static async Task PlayRoundAsync(TableWorld world, PhomVariant variant, List<Player> players, Random random, Dictionary<string, int> seen, IncrementalHash digest, string where)
    {
        void Saw(string kind) => seen[kind] = seen.GetValueOrDefault(kind) + 1;

        var holds = world.Store.Calls.Count(call => call.What == "hold");
        foreach (var player in players)
        {
            player.StartRound();
        }

        // Everybody else says ready; the owner — the first seated — starts with the same command.
        foreach (var player in players.Skip(1))
        {
            await world.SayAsync(player.Seat, TableWire.Ready);
        }

        await world.SayAsync(players[0].Seat, TableWire.Ready);
        var hold = (HoldRequest)Assert.Single(world.Store.Calls.Where(call => call.What == "hold").Skip(holds)).Request!;
        Saw($"round of {hold.Seats.Length}");

        // Somebody who sits down while the round is on only watches it (the owner, 2026-11-02): read with the round, at its end.
        TestSeat? watcher = null;
        for (var steps = 0; !Settled(world, hold.RoundId); steps++)
        {
            Assert.True(steps < 1_000, $"{where}: the round does not end");
            foreach (var player in players)
            {
                player.Model.Read(player.Seat.Watch);
            }

            if (watcher is null && hold.Seats.Length < 4 && random.Next(12) == 0)
            {
                watcher = await world.SitAsync(Watcher, balance: 10_000_000);
                await world.PastQuietAsync();
                Saw("watcher sat down");
                continue;
            }

            if (random.Next(40) == 0)
            {
                // A page that lost its socket comes back on a new one and plays on from the snapshot alone.
                var back = players[random.Next(players.Count)];
                back.ComeBack(await world.RejoinAsync(back.Seat));
                await world.PastQuietAsync();
                Saw("came back");
                continue;
            }

            var turn = players[0].Model.Turn ?? throw new Xunit.Sdk.XunitException($"{where}: nobody is to act");
            var actor = players.Single(player => player.Model.Uid == turn);
            if (random.Next(20) == 0 && players.Find(player => player != actor && player.Model.AnyCard is not null) is { } early)
            {
                // A page that throws out of its turn is told so, and nothing moves.
                var errors = early.Seat.Errors.Count;
                await world.SayAsync(early.Seat, PhomWire.Discard, new JsonObject { ["cs"] = early.Model.AnyCard!.Value.Code });
                Assert.True(early.Seat.Errors.Count == errors + 1 && early.Seat.Errors[^1] == PhomWords.NotYourTurn, $"{where}: a discard out of turn");
                Saw("refused out of turn");
                continue;
            }

            var choice = actor.OwnMoves > 0 && random.Next(7) == 0 ? null : actor.Model.Choose(random);
            if (choice is not { } move)
            {
                // The turn is left to the machine: its clock runs out.
                Saw("machine turn");
                await world.AdvanceAsync(PhomClock.FirstTurn + TimeSpan.FromSeconds(1));
                continue;
            }

            var before = actor.Seat.Errors.Count;
            await world.SayAsync(actor.Seat, move.Command, move.Body);
            actor.OwnMoves++;
            var name = move.Command switch
            {
                PhomWire.Draw => "draw",
                PhomWire.Eat => "eat",
                PhomWire.Lay => "lay",
                PhomWire.Send => "send",
                PhomWire.Declare => "declare",
                _ => "discard",
            };

            // The page knew from what it read whether the move breaks a rule; the table says the same, in the same words.
            var refused = actor.Seat.Errors.Count > before ? actor.Seat.Errors[^1] : null;
            Assert.True(refused == move.Refusal, $"{where}: {name} {move.Body.ToJsonString()} — the page expected \"{move.Refusal}\", the table said \"{refused}\"");
            if (refused is not null)
            {
                Saw("refused");
                Saw($"refused {name}: {refused}");
                await world.AdvanceAsync(PhomClock.FirstTurn + TimeSpan.FromSeconds(1));
            }
            else
            {
                Saw(name);
            }
        }

        Check(world, variant, players, hold, seen, digest, where);
        if (watcher is not null)
        {
            CheckWatcher(world, variant.Rules, watcher, hold, seen, digest, where);
            Assert.True((await world.LeaveAsync(watcher)).Answer.Left, $"{where}: the watcher could not leave");
        }
    }

    private const long Watcher = 1_009;

    // Every card a frame may name: hands, discards, eaten cards, melds (as a list of objects), a card drawn or thrown.
    private static readonly string[] CardKeys = ["cs", "dCs", "sCs", "lCs", "sMs", "sAMC", "sAC"];

    /// <summary>
    /// What a seat that sat down mid-round read of it, until the result: its snapshot — the round as everybody sees it, every
    /// dealt row drawn (pi), its backs, no hand on any row and no "re" — and, in every frame, only cards the table has shown:
    /// a discard (an eaten card was one), a meld laid, a card sent.
    /// </summary>
    private static void CheckWatcher(TableWorld world, PhomRuleSet rules, TestSeat watcher, HoldRequest hold, Dictionary<string, int> seen, IncrementalHash digest, string where)
    {
        void Saw(string kind) => seen[kind] = seen.GetValueOrDefault(kind) + 1;

        var settle = (SettleRequest)world.Store.Calls.Last(call => call.What == "settle" && ((SettleRequest)call.Request!).RoundId == hold.RoundId).Request!;
        var record = RoundTranscript.Decode(settle.RecordFormat, settle.Record.Span);
        // What the table showed, as the round's own end holds it: every meld laid (sends in it), every discard still lying,
        // every card eaten — a card eaten was a discard. (A lay the record names with no card is the rules' own choice.)
        var end = record.Replay(rules);
        var shown = end.Table.Aggregate(CardSet.Empty, (all, meld) => all.Union(meld.Meld.Cards));
        foreach (var seat in end.Seats)
        {
            shown = seat.Discards.Aggregate(shown.Union(seat.Eaten), (all, card) => all.With(card));
        }

        var snapshots = 0;
        foreach (var bytes in watcher.Watch.JsonBytes)
        {
            digest.AppendData(bytes);
        }

        foreach (var frame in watcher.Watch.Frames)
        {
            if (frame[1] is not JsonObject body || !FrameValues.TryInteger(body["cmd"], out var cmd))
            {
                continue;
            }

            if (cmd == PhomWire.Finish)
            {
                // The result shows every hand to everybody.
                break;
            }

            var named = CardsIn(body);
            Assert.True(shown.ContainsAll(named), $"{where}: the watcher was told a card the table never showed: {body.ToJsonString()}");
            if (cmd == TableWire.Snapshot && body["cP"] is not null)
            {
                snapshots++;
                Assert.False(body.ContainsKey("re"), $"{where}: a watcher's snapshot says re");
                Assert.Equal(3, (long)body["gS"]!);
                Assert.True(FrameValues.TryInteger(body["ns"], out var stock) && stock is >= 0 and <= 52, $"{where}: ns");
                Assert.Contains(hold.Seats, seat => Text(body["cP"]) == seat.PlayerId.ToString(CultureInfo.InvariantCulture));
                foreach (var row in body["ps"]!.AsArray().Select(row => row!.AsObject()))
                {
                    var dealt = hold.Seats.Any(seat => Text(row["uid"]) == seat.PlayerId.ToString(CultureInfo.InvariantCulture));
                    Assert.Equal(dealt, (bool)row["pi"]!);
                    Assert.False(row.ContainsKey("cs"), $"{where}: a hand on the watcher's snapshot: {row.ToJsonString()}");
                    Assert.Equal(dealt, row.ContainsKey("rmC") && row.ContainsKey("dCs") && row.ContainsKey("sCs"));
                }

                if (body["mes"] is JsonArray { Count: > 0 })
                {
                    Saw("watcher saw a meld");
                }
            }
        }

        Assert.True(snapshots == 1, $"{where}: the watcher read {snapshots} snapshots of the round");
        Saw("watcher's snapshot checked");
    }

    // The cards a frame names, wherever it names them.
    private static CardSet CardsIn(JsonNode? node)
    {
        var cards = CardSet.Empty;
        switch (node)
        {
            case JsonObject body:
                foreach (var (key, value) in body)
                {
                    cards = cards.Union(CardKeys.Contains(key) && value is not JsonObject ? Codes(Flat(value)) : CardsIn(value));
                }

                break;
            case JsonArray list:
                foreach (var item in list)
                {
                    cards = cards.Union(CardsIn(item));
                }

                break;
        }

        return cards;
    }

    // A card, or a list of cards, as one list.
    private static JsonArray Flat(JsonNode? node) => node switch
    {
        JsonArray list => new JsonArray([.. list.Select(item => item?.DeepClone())]),
        null => [],
        _ => [node.DeepClone()],
    };

    // The round as the store took it, and everything every socket was told in it.
    private static void Check(TableWorld world, PhomVariant variant, List<Player> players, HoldRequest hold, Dictionary<string, int> seen, IncrementalHash digest, string where)
    {
        void Saw(string kind) => seen[kind] = seen.GetValueOrDefault(kind) + 1;

        // The money: the version's settlement of the round the record plays again to under its rules, seat by seat.
        var settle = (SettleRequest)world.Store.Calls.Last(call => call.What == "settle" && ((SettleRequest)call.Request!).RoundId == hold.RoundId).Request!;
        Assert.Equal(RoundTranscript.Format, settle.RecordFormat);
        var record = RoundTranscript.Decode(settle.RecordFormat, settle.Record.Span);
        var outcome = record.Replay(variant.Rules).Outcome ?? throw new Xunit.Sdk.XunitException($"{where}: the record does not end the round");
        Saw($"ending {outcome.Ending}");
        Saw(outcome.Eats.Any(eat => eat.IsFinal) ? "final eat" : "no final eat");
        if (outcome.CoveringSeat is not null)
        {
            Saw("covered win");
        }

        var paid = Settlement.Settle(outcome, Stake, variant.RakeBasisPoints);
        Assert.Equal(paid.Seats.Select(seat => (seat.Seat, seat.Net, seat.RakePaid)), settle.Seats.Select(seat => (seat.Seat, seat.Net, seat.Rake)));
        Assert.True((paid.Collected, paid.Rake) == (settle.Collected, settle.Rake), $"{where}: the rake's base and the rake");
        Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(hold.RoundId));
        Assert.Equal(0, paid.Seats.Sum(seat => seat.Net) + paid.Rake);
        Assert.Equal(variant.Rules.MaximumLoss(Stake, hold.Seats.Length), hold.Hold);
        digest.AppendData(Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture,
            $"round {hold.RoundId} hold {hold.Hold} collected {settle.Collected} rake {settle.Rake} {string.Join(' ', settle.Seats.Select(seat => $"{seat.Seat}:{seat.Net}:{seat.Rake}"))}\n")));

        // What each seat ever held: its deal, the cards the stock gave it, the cards it ate.
        var seatOf = hold.Seats.ToDictionary(seat => seat.PlayerId, seat => seat.Seat);
        var held = record.Deal.Hands.ToDictionary(hand => hand.Seat, hand => hand.Hand);
        var draws = new List<(int Seat, Card Card)>();
        var drawn = 0;
        foreach (var (seat, move, _) in record.Moves)
        {
            if (move.Kind == MoveKind.Draw)
            {
                draws.Add((seat, record.Deal.Stock[drawn++]));
                held[seat] = held[seat].With(draws[^1].Card);
            }
        }

        foreach (var eat in outcome.Eats)
        {
            held[eat.EaterSeat] = held[eat.EaterSeat].With(eat.Card);
        }

        foreach (var player in players)
        {
            var me = player.Model.Uid;
            var seat = seatOf[player.PlayerId];
            var draw = 0;
            var finishes = 0;
            foreach (var (watch, index) in player.Sockets.SelectMany(socket => Enumerable.Range(socket.From, socket.Watch.Frames.Count - socket.From).Select(index => (socket.Watch, index))))
            {
                // Each frame is one frame in both codecs.
                digest.AppendData(watch.JsonBytes[index]);
                Assert.Equal(
                    FrameAssert.Json(WireCodec.DecodeMessagePack(watch.Bytes[index], 4096)!),
                    FrameAssert.Json(WireCodec.DecodeJson(watch.JsonBytes[index], 4096)!));
                if (watch.Frames[index][1] is not JsonObject body || !FrameValues.TryInteger(body["cmd"], out var cmd))
                {
                    continue;
                }

                var own = cmd switch
                {
                    PhomWire.Deal => true,
                    PhomWire.Draw or PhomWire.Lay => Text(body["uid"]) == me,
                    PhomWire.Eat => Text(body["fP"]?["uid"]) == me,
                    PhomWire.Turn => Text(body["tP"]?["uid"]) == me,
                    _ => false,
                };
                foreach (var key in SuggestionKeys)
                {
                    if (body.ContainsKey(key))
                    {
                        Assert.True(own, $"{where}: {key} reached player {me} in a frame that is not its own: {body.ToJsonString()}");
                        Assert.True(held[seat].ContainsAll(Codes(body[key])), $"{where}: {key} shows player {me} a card it never held");
                        Saw(key == "ssc" ? "eat button checked" : "suggestion checked");
                    }
                }

                switch (cmd)
                {
                    case PhomWire.Deal:
                        Assert.Equal(record.Deal.Hands.Single(hand => hand.Seat == seat).Hand, Codes(body["cs"]));
                        break;
                    case PhomWire.Draw:
                        var (drawer, card) = draws[draw++];
                        Assert.Equal(seatOf[long.Parse(Text(body["uid"])!, CultureInfo.InvariantCulture)], drawer);
                        if (drawer == seat)
                        {
                            Assert.True(FrameValues.TryInteger(body["cs"], out var code) && code == card.Code, $"{where}: the drawer was told another card");
                            Saw("drawn card checked");
                        }
                        else
                        {
                            Assert.False(body.ContainsKey("cs"), $"{where}: player {me} was told a card another seat drew");
                        }

                        break;
                    case TableWire.Snapshot when body.ContainsKey("re"):
                        // The one row with a hand and suggestions is the player's own, and they are cards it held.
                        foreach (var row in body["ps"]!.AsArray().Select(row => row!.AsObject()))
                        {
                            var mine = Text(row["uid"]) == me;
                            Assert.True(!mine || row.ContainsKey("cs"), $"{where}: a snapshot without {me}'s own hand");
                            foreach (var key in OwnRowKeys.Where(row.ContainsKey))
                            {
                                Assert.True(mine, $"{where}: a snapshot shows {me} the {key} of player {Text(row["uid"])}");
                                Assert.True(held[seat].ContainsAll(Codes(row[key])), $"{where}: a snapshot shows {me} a card it never held ({key})");
                            }
                        }

                        Saw("snapshot checked");
                        break;
                    case PhomWire.Finish:
                        finishes++;
                        break;
                }
            }

            Assert.Equal(draws.Count, draw);
            Assert.True(finishes == 1, $"{where}: player {me} was told the end {finishes} times");
        }
    }

    private static bool Settled(TableWorld world, long roundId) =>
        world.Store.Calls.Any(call => call.What == "settle" && ((SettleRequest)call.Request!).RoundId == roundId);

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static CardSet Codes(JsonNode? node)
    {
        var cards = CardSet.Empty;
        if (node is JsonArray list)
        {
            foreach (var item in list)
            {
                if (FrameValues.TryInteger(item, out var code))
                {
                    cards = cards.With(new Card((int)code));
                }
            }
        }

        return cards;
    }

    private sealed class Player(long playerId, TestSeat seat)
    {
        public long PlayerId { get; } = playerId;

        public TestSeat Seat { get; private set; } = seat;

        public SeatModel Model { get; } = new(playerId);

        /// <summary>The sockets of this round, in order, each with where the round's frames start in it.</summary>
        public List<(RecordingWatch Watch, int From)> Sockets { get; } = [];

        public int OwnMoves { get; set; }

        public void StartRound()
        {
            Sockets.Clear();
            Sockets.Add((Seat.Watch, Seat.Watch.Frames.Count));
            Model.Reset(Seat.Watch.Frames.Count);
            OwnMoves = 0;
        }

        /// <summary>The player is back on a new socket: its page knows nothing but what that socket tells it.</summary>
        public void ComeBack(TestSeat seat)
        {
            Seat = seat;
            Sockets.Add((seat.Watch, 0));
            Model.Reset(0);
        }
    }

    /// <summary>
    /// A player's page, as far as a test needs one: what its own socket told it of its hand, its eaten cards, its discards
    /// on the table, the melds, whose turn it is and whether it may eat — and a random move it would make from that.
    /// </summary>
    private sealed class SeatModel(long playerId)
    {
        private readonly Dictionary<int, (string Owner, CardSet Cards)> _melds = [];
        private CardSet _hand;
        private CardSet _eaten;
        private int _discards;
        private bool _laid;
        private bool _toTake;
        private bool _mayEat;
        private int _read;

        public string Uid { get; } = playerId.ToString(CultureInfo.InvariantCulture);

        public string? Turn { get; private set; }

        public void Reset(int from)
        {
            _read = from;
            _melds.Clear();
            (_hand, _eaten, _discards, _laid, _toTake, _mayEat, Turn) = (CardSet.Empty, CardSet.Empty, 0, false, false, false, null);
        }

        public void Read(RecordingWatch watch)
        {
            for (; _read < watch.Frames.Count; _read++)
            {
                if (watch.Frames[_read][1] is not JsonObject body || !FrameValues.TryInteger(body["cmd"], out var cmd))
                {
                    continue;
                }

                switch (cmd)
                {
                    case TableWire.Snapshot when body.ContainsKey("re"):
                        var row = body["ps"]!.AsArray().Select(row => row!.AsObject()).Single(row => Text(row["uid"]) == Uid);
                        _melds.Clear();
                        foreach (var meld in body["mes"]!.AsArray())
                        {
                            _melds[(int)(long)meld!["meid"]!] = (Text(meld["uid"])!, Codes(meld["cs"]));
                        }

                        (_hand, _eaten, _discards) = (Codes(row["cs"]), Codes(row["sCs"]), row["dCs"]!.AsArray().Count);
                        _laid = _melds.Values.Any(meld => meld.Owner == Uid);
                        Turn = Text(body["cP"]);
                        _toTake = Turn == Uid && (long)row["pS"]! == (long)PhomSeatStatus.ToTake && _hand.Count <= Deal.HandSize;
                        _mayEat = row["ssc"] is JsonValue resumeEat && resumeEat.GetValue<bool>();
                        break;
                    case PhomWire.Deal:
                        _hand = Codes(body["cs"]);
                        Turn = Text(body["tP"]?["uid"]);
                        _toTake = Turn == Uid && _hand.Count == Deal.HandSize;
                        break;
                    case PhomWire.Turn:
                        if (Text(body["fP"]?["uid"]) == Uid && FrameValues.TryInteger(body["fP"]?["dCs"], out var thrown))
                        {
                            _hand = _hand.Without(new Card((int)thrown));
                            _discards++;
                        }

                        Turn = Text(body["tP"]?["uid"]);
                        _toTake = Turn == Uid;
                        _mayEat = body["ssc"] is JsonValue ssc && ssc.GetValue<bool>();
                        break;
                    case PhomWire.Draw:
                        if (FrameValues.TryInteger(body["cs"], out var card))
                        {
                            _hand = _hand.With(new Card((int)card));
                            _toTake = false;
                        }

                        break;
                    case PhomWire.Eat:
                        var eaten = new Card((int)(long)body["cs"]!);
                        if (Text(body["fP"]?["uid"]) == Uid)
                        {
                            (_hand, _eaten, _toTake) = (_hand.With(eaten), _eaten.With(eaten), false);
                        }

                        if (Text(body["fP"]?["puid"]) == Uid)
                        {
                            _discards--;
                        }

                        break;
                    case PhomWire.Lay:
                        foreach (var meld in body["mes"]!.AsArray())
                        {
                            _melds[(int)(long)meld!["meid"]!] = (Text(body["uid"])!, Codes(meld["cs"]));
                        }

                        if (Text(body["uid"]) == Uid)
                        {
                            (_hand, _eaten, _laid) = (_hand.Except(_melds.Values.Where(meld => meld.Owner == Uid).Aggregate(CardSet.Empty, (all, meld) => all.Union(meld.Cards))), CardSet.Empty, true);
                        }

                        break;
                    case PhomWire.Send:
                        foreach (var sent in body["aMs"]!.AsArray())
                        {
                            var id = (int)(long)sent!["meid"]!;
                            var code = new Card((int)(long)sent["cs"]!);
                            _melds[id] = (_melds[id].Owner, _melds[id].Cards.With(code));
                            if (Text(body["uid"]) == Uid)
                            {
                                _hand = _hand.Without(code);
                            }
                        }

                        break;
                    case PhomWire.Finish:
                        Turn = null;
                        break;
                }
            }
        }

        /// <summary>A card in this page's hand, or null before the deal.</summary>
        public Card? AnyCard => _hand.IsEmpty ? null : _hand.Lowest;

        /// <summary>
        /// A move this page would make now, with the words it expects the table to refuse it with (null when the move
        /// keeps the rules); null when it is not sure of its hand (the machine then plays).
        /// </summary>
        public PageMove? Choose(Random random)
        {
            if (Turn != Uid || !_hand.ContainsAll(_eaten))
            {
                return null;
            }

            if (_toTake)
            {
                // The eat button shows exactly when an eat keeps the rules; now and then a page eats without it.
                return _mayEat && random.Next(3) != 0 ? new(PhomWire.Eat, [], null)
                    : !_mayEat && random.Next(10) == 0 ? new(PhomWire.Eat, [], PhomWords.BadEat)
                    : new(PhomWire.Draw, [], null);
            }

            if (!_laid && Melds.Tightest(_hand, _eaten) is { } tightest && tightest.Deadwood.Count <= 1 && random.Next(4) != 0)
            {
                return new(PhomWire.Declare, [], null);
            }

            var layingTurn = !_laid && _discards == Deal.TurnsPerSeat - 1;
            var best = Melds.Best(_hand, _eaten);
            if (layingTurn && best is { Melds.IsEmpty: false } && random.Next(6) != 0)
            {
                // A lay that would leave nothing to throw is no lay: that hand is a win, to declare.
                return new(PhomWire.Lay, new JsonObject { ["cs"] = random.Next(2) == 0 ? new JsonArray() : List(best.Melded) },
                    best.Melded == _hand ? PhomWords.BadLay : null);
            }

            if (_laid && random.Next(2) == 0)
            {
                var targets = _melds.Where(meld => meld.Value.Owner != Uid).Select(meld => new LaidMeld(meld.Key, 0, Meld.Classify(meld.Value.Cards)!)).ToList();
                if (Melds.Sendable(targets, _hand) is { IsEmpty: false } sendable)
                {
                    return new(PhomWire.Send, new JsonObject { ["cs"] = List(sendable) },
                        sendable.Count >= _hand.Count || Melds.Place(targets, sendable) is null ? PhomWords.BadSend : null);
                }
            }

            var throwable = _hand.Except(_eaten).ToList();
            if (throwable.Count == 0)
            {
                return null;
            }

            // Laying comes before the last throw; a card an eaten card needs to stay in a meld stays in the hand.
            var card = throwable[random.Next(throwable.Count)];
            return new(PhomWire.Discard, new JsonObject { ["cs"] = card.Code },
                layingTurn && best is { Melds.IsEmpty: false } ? PhomWords.LayFirst
                : !Melds.CanLayEaten(_hand.Without(card), _eaten) ? PhomWords.BadDiscard
                : null);
        }

        private static JsonArray List(CardSet cards) => [.. cards.Select(card => (JsonNode?)JsonValue.Create((long)card.Code))];
    }

    private readonly record struct PageMove(long Command, JsonObject Body, string? Refusal);
}
