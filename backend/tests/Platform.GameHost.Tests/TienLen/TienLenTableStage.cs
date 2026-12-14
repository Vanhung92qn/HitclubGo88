using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.TienLen;
using MessagePack;
using Platform.GameHost.Games.TienLen;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.TienLen;

/// <summary>One thing done to a table from outside, as a test can do it again: who, on which of its sockets, what.</summary>
/// <param name="Socket">The player's socket by the order it was opened in, from 0; −1 for "a new one".</param>
internal sealed record StageInput(string What, long Player = 0, int Socket = -1, long Command = 0, string? Body = null, TimeSpan By = default, Deal? Deal = null);

/// <summary>
/// A real table of the real Tiến Lên game, driven from outside and from nothing else: players sit, their sockets say
/// things, come and go, and time passes. Everything done is written down (<see cref="Script"/>), so the same table can
/// be played a second time, input for input — with other cards dealt (<see cref="ReplayAsync"/>).
/// </summary>
internal sealed class TienLenTableStage : IAsyncDisposable
{
    private readonly DealingSource _dealing;
    private readonly Dictionary<long, List<TestSeat>> _sockets = [];

    private TienLenTableStage(TableWorld world, long stake, int places, DealingSource dealing)
    {
        World = world;
        Stake = stake;
        Places = places;
        _dealing = dealing;
    }

    public TableWorld World { get; }

    public long Stake { get; }

    public int Places { get; }

    /// <summary>Everything done to the table so far, in order.</summary>
    public List<StageInput> Script { get; } = [];

    /// <summary>Every socket the player ever had at the table, in the order they were opened.</summary>
    public IReadOnlyList<TestSeat> SocketsOf(long player) => _sockets.TryGetValue(player, out var sockets) ? sockets : [];

    public IEnumerable<long> Players => _sockets.Keys;

    /// <summary>The numbers the game has not drawn of the deals planned.</summary>
    public int UndrawnNumbers => _dealing.Left;

    /// <summary>A table of <paramref name="places"/> places whose deals are the ones planned (<see cref="Plan"/>), and no other.</summary>
    public static async Task<TienLenTableStage> OpenAsync(long stake, int places)
    {
        var dealing = new DealingSource();
        return new TienLenTableStage(await TableWorld.CreateAsync(new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), stake, places, random: dealing), stake, places, dealing);
    }

    /// <summary>The next deal the game will make.</summary>
    public void Plan(Deal deal)
    {
        Script.Add(new StageInput("plan", Deal: deal));
        _dealing.Plan(deal);
    }

    /// <summary>The player sits down on a new socket. Null when the table had no place.</summary>
    public async Task<TestSeat?> SitAsync(long player)
    {
        Script.Add(new StageInput("sit", player));
        var seat = await World.TrySitAsync(player, balance: Stake * 100 * 50);
        if (seat is not null)
        {
            Opened(player, seat);
        }

        return seat;
    }

    /// <summary>The player comes back on a new socket.</summary>
    public async Task<TestSeat> RejoinAsync(long player)
    {
        Script.Add(new StageInput("rejoin", player));
        var seat = await World.RejoinAsync(_sockets[player][^1]);
        Opened(player, seat);
        return seat;
    }

    /// <summary>The socket ended.</summary>
    public async Task DetachAsync(long player, int socket)
    {
        Script.Add(new StageInput("detach", player, socket));
        await World.DetachAsync(_sockets[player][socket]);
    }

    /// <summary>A room command from one of the player's sockets, as its JSON text.</summary>
    public async Task SayAsync(long player, int socket, long command, string body)
    {
        Script.Add(new StageInput("say", player, socket, command, body));
        await World.SayAsync(_sockets[player][socket], command, (JsonObject)JsonNode.Parse(body)!);
    }

    public async Task AdvanceAsync(TimeSpan by)
    {
        Script.Add(new StageInput("advance", By: by));
        await World.AdvanceAsync(by);
    }

    /// <summary>
    /// The same table played again from its first input to its <paramref name="inputs"/>-th, each deal as
    /// <paramref name="dealt"/> makes of it (the deal planned - the table's first is number 1 - or another one for it):
    /// every other input exactly as it was.
    /// </summary>
    public static async Task<TienLenTableStage> ReplayAsync(TienLenTableStage first, int inputs, Func<int, Deal, Deal> dealt)
    {
        var stage = await OpenAsync(first.Stake, first.Places);
        var deals = 0;
        foreach (var input in first.Script.Take(inputs))
        {
            switch (input.What)
            {
                case "plan":
                    stage.Plan(dealt(++deals, input.Deal!));
                    break;
                case "sit":
                    await stage.SitAsync(input.Player);
                    break;
                case "rejoin":
                    await stage.RejoinAsync(input.Player);
                    break;
                case "detach":
                    await stage.DetachAsync(input.Player, input.Socket);
                    break;
                case "say":
                    await stage.SayAsync(input.Player, input.Socket, input.Command, input.Body!);
                    break;
                case "advance":
                    await stage.AdvanceAsync(input.By);
                    break;
                default:
                    throw new Xunit.Sdk.XunitException($"Unknown input '{input.What}'.");
            }
        }

        return stage;
    }

    public ValueTask DisposeAsync() => World.DisposeAsync();

    private void Opened(long player, TestSeat seat)
    {
        if (!_sockets.TryGetValue(player, out var sockets))
        {
            _sockets[player] = sockets = [];
        }

        sockets.Add(seat);
    }
}

/// <summary>
/// The hidden-card scan of the bytes a socket was sent (docs/THIET-KE-P6.md V1, scanner a). It reads no frame's type and
/// no C# type at all: each recorded frame is decoded from its own bytes — the MessagePack ones by the MessagePack
/// library, the JSON ones by System.Text.Json, neither by the platform's codec — and every whole number from 0 to 51
/// that stands in ANY array inside it is taken for a card. (Player ids in a test are above 1,000, and a frame carries
/// them as text.)
/// </summary>
internal static class CardScan
{
    /// <summary>The frame of a round's result: once it is told the round is over and every card of it is public.</summary>
    private const long Result = 252;

    /// <summary>
    /// The cards the frame shows, read from both of its encodings (they must show the same). Null for the frame of a
    /// result (cmd 252), which may show every card.
    /// </summary>
    public static CardSet? CardsShown(byte[] messagePack, byte[] json, string where)
    {
        using var fromMessagePack = JsonDocument.Parse(MessagePackSerializer.ConvertToJson(messagePack));
        using var fromJson = JsonDocument.Parse(json);
        var first = CardsShown(fromMessagePack.RootElement, where);
        var second = CardsShown(fromJson.RootElement, where);
        Assert.True(first == second, $"{where}: the two encodings of a frame show different cards");
        return first;
    }

    private static CardSet? CardsShown(JsonElement frame, string where)
    {
        Assert.True(frame.ValueKind == JsonValueKind.Array && frame.GetArrayLength() >= 2, $"{where}: a frame is an array");
        var cards = CardSet.Empty;
        if (frame[0].GetInt64() != TableWire.ExtensionResponse)
        {
            // The answers to JoinRoom and LeaveRoom: plain values, nothing that could hold a card.
            Assert.All(frame.EnumerateArray(), item => Assert.True(item.ValueKind is not (JsonValueKind.Array or JsonValueKind.Object), $"{where}: a join or leave answer holds a list"));
            return cards;
        }

        var payload = frame[1];
        if (payload.TryGetProperty("cmd", out var cmd) && cmd.ValueKind == JsonValueKind.Number && cmd.GetInt64() == Result)
        {
            return null;
        }

        Collect(payload, insideArray: false, ref cards, where);
        return cards;
    }

    private static void Collect(JsonElement element, bool insideArray, ref CardSet cards, string where)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    Collect(property.Value, insideArray: false, ref cards, where);
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    Collect(item, insideArray: true, ref cards, where);
                }

                break;
            case JsonValueKind.Number when insideArray:
                var number = element.GetDouble();
                if (number == Math.Floor(number) && number is >= 0 and < Card.DeckSize)
                {
                    var card = CardSet.Of(new Card((int)number));
                    Assert.False(cards.Overlaps(card), $"{where}: a frame shows a card twice");
                    cards = cards.Union(card);
                }

                break;
            default:
                break;
        }
    }
}

/// <summary>
/// The client's page at a table, as far as the server's frames decide it (docs/HOP-DONG-TIEN-LEN.md §4.3, §6.3, §7): who
/// it knows at the table, how many card backs it draws at each other seat, and the pass counter by which it — and
/// nothing the server sends — decides that a trick is over (TienLenFullScreenGameView.ts:1013-1038, 805-883): every
/// pass adds one; when the count reaches the other seats that still show a card, the page clears its table and starts
/// counting again. A copy of that code, fed the frames a socket was told, in order.
/// </summary>
internal sealed class ClientPage(string me)
{
    private readonly Dictionary<string, int> _backs = [];
    private readonly HashSet<string> _known = [];
    private int _passes;

    // The page only watches the round: its own row came with an empty hand (client patch #20 keeps it "viewing").
    private bool _watching;

    /// <summary>The page is in a round: it was dealt in, or came back to its round.</summary>
    public bool Playing { get; private set; }

    /// <summary>How many times the page cleared its table.</summary>
    public int Cleared { get; private set; }

    /// <summary>Reads one frame. Says whether the page cleared its table on it.</summary>
    public bool Read(JsonNode frame, string where)
    {
        if ((long)frame[0]! != TableWire.ExtensionResponse)
        {
            return false;
        }

        var body = frame[1]!.AsObject();
        var before = Cleared;
        switch ((long)body["cmd"]!)
        {
            case TableWire.Snapshot:
                // setGameConfig forgets everybody, prepareNewGame sets the counter back; then the rows.
                _known.Clear();
                _backs.Clear();
                _passes = 0;
                Playing = false;
                _watching = false;
                var rows = body["ps"]!.AsArray();
                foreach (var row in rows)
                {
                    _known.Add((string)row!["uid"]!);
                }

                Assert.True(_known.Contains(me), $"{where}: a snapshot without the row of the page it is for");
                if (body["re"] is { } resume && (long)resume == 1 && (long)body["gS"]! is 3 or 4)
                {
                    // reconnectLastGame: card backs from rmC, then a pass for each row that says so - its own first. A page
                    // whose own row holds no card watches: it counts a trick's passes without itself (patch #20).
                    Playing = true;
                    _watching = rows.Single(row => (string)row!["uid"]! == me)!["cs"] is JsonArray { Count: 0 };
                    foreach (var row in rows.Where(row => (string)row!["uid"]! != me))
                    {
                        _backs[(string)row!["uid"]!] = (int)(long)row["rmC"]!;
                    }

                    foreach (var row in rows.OrderBy(row => (string)row!["uid"]! == me ? 0 : 1).Where(row => (long)row!["pS"]! == 2))
                    {
                        Pass();
                    }

                    Assert.True(Cleared == before, $"{where}: a page that came back to its round cleared its table on the snapshot alone");
                }

                break;
            case TableWire.SeatChange:
                var seat = (string)body["p"]!["uid"]!;
                if ((long)body["t"]! == 1)
                {
                    _known.Add(seat);
                }
                else
                {
                    Assert.False(Playing && _backs.ContainsKey(seat), $"{where}: a seat that holds cards was said to be empty");
                    _known.Remove(seat);
                }

                break;
            case 250:
                // Every player dealt in was shown to this page before: by its snapshot, or by a "sat down".
                var dealt = body["lpi"]!.AsArray().Select(uid => (string)uid!).ToList();
                Assert.True(dealt.All(_known.Contains) && _known.Contains((string)body["tP"]!["uid"]!), $"{where}: a deal names a player the page was never shown");
                Assert.True(dealt.Contains(me), $"{where}: a deal for a page that is not in it");
                Playing = true;
                _watching = false;
                _backs.Clear();
                foreach (var uid in dealt.Where(uid => uid != me))
                {
                    _backs[uid] = Deal.HandSize;
                }

                break;
            case 251:
                var from = body["fP"]!;
                if ((long)from["pS"]! == 1)
                {
                    var player = (string)from["uid"]!;
                    if (_backs.TryGetValue(player, out var backs))
                    {
                        _backs[player] = backs - from["dCs"]!.AsArray().Count;
                    }
                }
                else
                {
                    Pass();
                }

                break;
            case 252:
                var named = body["ps"]!.AsArray().Select(row => (string)row!["uid"]!).ToList();
                if (body["fP"] is { } last)
                {
                    named.Add((string)last["uid"]!);
                }

                Assert.True(named.All(_known.Contains), $"{where}: a result names a player the page was never shown");
                Playing = false;
                _backs.Clear();
                _passes = 0;
                break;
            default:
                break;
        }

        return Cleared > before;
    }

    // addBoLuotPlayer, and doNewTurn when the count is reached — the opponents holding cards, one fewer for a page that
    // only watches (patch #20: every seat of the round is an opponent there, and the one that played last never passes).
    private void Pass()
    {
        _passes++;
        if (_passes >= _backs.Values.Count(backs => backs > 0) - (_watching ? 1 : 0))
        {
            _passes = 0;
            Cleared++;
        }
    }
}

/// <summary>How a test deals and plays: deals that make the rare things happen often, and a player that takes them.</summary>
internal static class TablePlay
{
    /// <summary>
    /// A deal for these seats: most of the time any deal; often one loaded with what a chop needs — twos at one seat, a
    /// bomb at another, a stronger bomb at a third; sometimes a hand that wins at the deal.
    /// </summary>
    public static Deal DealFor(int[] seats, bool opening, Random random)
    {
        var hands = seats.ToDictionary(seat => seat, _ => CardSet.Empty);
        var free = CardSet.FullDeck;
        void Give(int seat, CardSet cards)
        {
            if (free.ContainsAll(cards) && hands[seat].Count + cards.Count <= Deal.HandSize)
            {
                hands[seat] = hands[seat].Union(cards);
                free = free.Except(cards);
            }
        }

        var roll = random.Next(100);
        var order = seats.OrderBy(_ => random.Next()).ToArray();
        if (roll < 12)
        {
            Give(order[0], InstantWinHand(opening, random));
        }
        else if (roll < 50)
        {
            // Twos to lead, bombs to chop them with, and a bomb to chop a bomb.
            foreach (var two in CardSet.AllOfRank(Card.TwoRank).OrderBy(_ => random.Next()).Take(1 + random.Next(3)))
            {
                Give(order[0], CardSet.Of(two));
            }

            Give(order[1], Bomb(random));
            Give(order[^1], Bomb(random));
            if (random.Next(2) == 0)
            {
                Give(order[random.Next(order.Length)], Bomb(random));
            }
        }

        foreach (var seat in seats)
        {
            while (hands[seat].Count < Deal.HandSize)
            {
                var card = free.ElementAt(random.Next(free.Count));
                hands[seat] = hands[seat].Union(CardSet.Of(card));
                free = free.Except(CardSet.Of(card));
            }
        }

        return new Deal(seats.Select(seat => new SeatHand(seat, hands[seat])), seats[random.Next(seats.Length)]);
    }

    /// <summary>
    /// A move for the seat to act: a chop whenever it can make one (most of the time), a two led as bait now and then,
    /// otherwise a pass or one of the plays the rules take from a short list of what its hand makes.
    /// </summary>
    public static Move Choose(RoundState state, Random random)
    {
        var seat = state.TurnSeat ?? throw new InvalidOperationException("The round is over.");
        var plays = Plays(state.HandOf(seat)).Where(cards => Round.Check(state, seat, Move.Play(cards)) is null).ToList();
        if (state.OnTable is { } onTable)
        {
            var chops = plays.Where(cards => Combination.Classify(cards)!.IsChopOf(onTable)).ToList();
            if (chops.Count > 0 && random.Next(100) < 85)
            {
                return Move.Play(chops[random.Next(chops.Count)]);
            }

            return plays.Count == 0 || random.Next(100) < 30 ? Move.Pass : Move.Play(plays[random.Next(plays.Count)]);
        }

        var twos = plays.Where(cards => cards.Count <= 2 && cards.All(card => card.IsTwo)).ToList();
        if (twos.Count > 0 && random.Next(100) < 35)
        {
            return Move.Play(twos[random.Next(twos.Count)]);
        }

        // Now and then the longest thing the hand makes: rounds end sooner, and on other plays than a single card.
        return Move.Play(random.Next(100) < 30 ? plays.MaxBy(cards => cards.Count) : plays[random.Next(plays.Count)]);
    }

    /// <summary>What a hand makes, of every shape — not every choice of suits: enough for a player that only has to play.</summary>
    public static List<CardSet> Plays(CardSet hand)
    {
        var plays = new List<CardSet>();
        var byRank = Enumerable.Range(Card.LowestRank, Card.RankCount).ToDictionary(rank => rank, rank => hand.Where(card => card.Rank == rank).ToArray());
        foreach (var cards in byRank.Values)
        {
            plays.AddRange(cards.Select(card => CardSet.Of(card)));
            for (var size = 2; size <= cards.Length; size++)
            {
                plays.Add(CardSet.Of(cards.AsSpan(0, size)));
                plays.Add(CardSet.Of(cards.AsSpan(cards.Length - size, size)));
            }
        }

        // Runs of single cards and of pairs, from every rank, of every length the hand makes (never through the twos).
        for (var low = Card.LowestRank; low <= Card.AceRank; low++)
        {
            var run = CardSet.Empty;
            var pairs = CardSet.Empty;
            var pairsBroken = false;
            for (var rank = low; rank <= Card.AceRank && byRank[rank].Length > 0; rank++)
            {
                run = run.Union(CardSet.Of(byRank[rank][^1]));
                if (rank - low + 1 >= Combination.ShortestStraight)
                {
                    plays.Add(run);
                }

                pairsBroken |= byRank[rank].Length < 2;
                if (!pairsBroken)
                {
                    pairs = pairs.Union(CardSet.Of(byRank[rank].AsSpan(0, 2)));
                    if (rank - low + 1 is 3 or 4)
                    {
                        plays.Add(pairs);
                    }
                }
            }
        }

        return [.. plays.Distinct()];
    }

    private static CardSet Bomb(Random random)
    {
        switch (random.Next(4))
        {
            case 0 or 1:
                return CardSet.AllOfRank(random.Next(Card.LowestRank, Card.TwoRank + 1));
            case 2:
                return PairRun(random.Next(Card.LowestRank, Card.AceRank - 1), 3, random);
            default:
                return PairRun(random.Next(Card.LowestRank, Card.AceRank - 2), 4, random);
        }
    }

    private static CardSet PairRun(int lowest, int pairs, Random random) =>
        Enumerable.Range(lowest, pairs).Aggregate(CardSet.Empty, (cards, rank) =>
            cards.Union(CardSet.Of([.. CardSet.AllOfRank(rank).OrderBy(_ => random.Next()).Take(2)])));

    private static CardSet InstantWinHand(bool opening, Random random)
    {
        if (opening)
        {
            return random.Next(2) == 0
                ? CardSet.AllOfRank(Card.LowestRank)
                : CardSet.Of(Card.ThreeOfSpades, Card.Of(3, Suit.Hearts)).Union(PairRun(4, 2, random));
        }

        switch (random.Next(6))
        {
            case 0:
                return CardSet.AllOfRank(Card.TwoRank);
            case 1:
                return PairRun(random.Next(Card.LowestRank, Card.AceRank - 4), 6, random);
            case 2:
                return PairRun(random.Next(Card.LowestRank, Card.AceRank - 3), 5, random);
            case 3:
                return Enumerable.Range(Card.LowestRank, Card.RankCount).OrderBy(_ => random.Next()).Take(6).Aggregate(CardSet.Empty, (cards, rank) =>
                    cards.Union(CardSet.Of([.. CardSet.AllOfRank(rank).OrderBy(_ => random.Next()).Take(2)])));
            case 4:
                return Enumerable.Range(Card.LowestRank, Card.AceRank - Card.LowestRank + 1).Aggregate(CardSet.Empty, (cards, rank) =>
                    cards.Union(CardSet.Of(Card.Of(rank, (Suit)random.Next(Card.SuitCount)))));
            default:
                var red = random.Next(2) == 0;
                return CardSet.Of([.. CardSet.FullDeck.Where(card => card.IsRed == red).OrderBy(_ => random.Next()).Take(Deal.HandSize)]);
        }
    }

    /// <summary>A number as a frame's text has it.</summary>
    public static string Text(long number) => number.ToString(CultureInfo.InvariantCulture);
}
