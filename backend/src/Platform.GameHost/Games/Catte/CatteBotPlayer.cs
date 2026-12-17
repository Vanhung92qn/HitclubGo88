using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.Catte;
using Platform.GameHost.CardBots;
using Platform.Protocol.Catte;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Games.Catte;

/// <summary>
/// ONE Catte bot at ONE table, made of the frames its seat is told and nothing else — the frames a client reads
/// (docs/cong/go88/HOP-DONG-CATTE.md): who sits, who owns the table and who said "ready" (202, 200, 203, 5); its own six cards and
/// everybody dealt in (1800); every card played — face up with its code, face down as <c>-1</c>, its own face-down card by
/// <c>iGC</c> —, who plays next and in which round, the seats shut out (1802); the round's result (1801); a refusal (1). From them it
/// keeps what its seat knows (<see cref="SeatMemory"/>): its cards left, the round being played and its cards so far, every seat's
/// cards left, tricks of rounds 1 to 4 and whether it was shut out. On its turn it asks for one card, face up (1803) or face down
/// (1804). Between two rounds it says "ready" — or, owning the table, starts once every other seat is ready (at once at a full table,
/// else after an owner's wait: <see cref="CardBotOwnerPatience"/>; the table's start policy, <c>StartPolicy.OwnerStarts</c>), never
/// inside the table's result phase.
/// <para>
/// Its cards come from the super-expert, on the whole truth its table shows it (<see cref="See"/>; docs/THIET-KE-BOT-GAME-BAI.md
/// §4.9): every hand, and whether the round is one to give away. Without a truth that fits what its frames say — one the seat's
/// queue dropped — it decides as a seat that sees its own hand (<paramref name="brain"/>).
/// </para>
/// </summary>
internal sealed class CatteBotPlayer(long playerId, ISeatBrain brain, IShuffleSource random, SuperExpertBrain? sees = null) : ICardBotPlayer
{
    // A "ready" or a start the table did not echo is said again after this.
    private static readonly TimeSpan SayAgain = TimeSpan.FromSeconds(3);

    // The rounds whose tricks count: 1 to 4 (contract §4.3).
    private const int TrickRounds = CatteWire.PlayedRounds - 1;

    private readonly string _me = TableWire.Uid(playerId);
    private readonly HashSet<string> _others = new(StringComparer.Ordinal);
    private readonly HashSet<string> _ready = new(StringComparer.Ordinal);

    private readonly CardBotOwnerPatience _patience = new(random.NextBelow);

    private string? _owner;
    private int _places;
    private bool _readyEchoed;
    private DateTimeOffset? _wordSentAt;
    private bool _playing;
    private bool _justFinished;
    private DateTimeOffset? _finishedAt;

    // How long the table shows the last result before an owner's start is taken (its result phase, not only the client's display:
    // a start inside it is refused "busy"), by how the round ended (CatteRound: CatteClock).
    private TimeSpan _resultShown = CatteClock.ResultDisplay;

    // The round, when the seat was dealt into it: everybody dealt in by seat — a seat's number is its place here —, its own cards
    // left, every seat's cards left, tricks and whether it was shut out, the round being played and its cards so far.
    private bool _dealt;
    private string[] _order = [];
    private int _seat = -1;
    private CardSet _hand;
    private int[] _cardsLeft = [];
    private int[] _tricks = [];
    private bool[] _shutOut = [];
    private int _round;
    private readonly List<TrickCard> _trick = [];
    private string? _turn;

    // The whole truth of the round, the last the table showed.
    private CardBotSight? _sight;

    // This turn's card: decided once, sent once.
    private CardBotIntent? _move;
    private bool _moveSent;
    private bool _answerAwaited;
    private string? _refusal;

    public bool InRound => _playing && _dealt;

    /// <summary>
    /// Round 5, "trưng", is being played: the last a seat plays a card in — round 6 is the machine's (docs/THIET-KE-BOT-GAME-BAI.md §4.8,
    /// part E). After a resume the seat knows it too: the cards each seat played say which round it is.
    /// </summary>
    public bool NearTheEnd => InRound && _round == CatteWire.PlayedRounds;

    public int RoundsPlayed { get; private set; }

    public void Read(JsonArray frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (frame.Count < 2 || !TryInteger(frame[0], out var type) || type != TableWire.ExtensionResponse
            || frame[1] is not JsonObject payload || !TryInteger(payload["cmd"], out var command))
        {
            return;
        }

        switch (command)
        {
            case TableWire.Snapshot:
                Snapshot(payload);
                break;
            case TableWire.SeatChange:
                SeatChanged(payload);
                break;
            case TableWire.OwnerChange:
                _owner = Text(payload["uid"]) ?? _owner;
                break;
            case TableWire.Ready:
                if (Text(payload["uid"]) is { } ready)
                {
                    if (ready == _me)
                    {
                        _readyEchoed = true;
                        _answerAwaited = false;
                    }
                    else
                    {
                        _ready.Add(ready);
                    }
                }

                break;
            case CatteWire.Deal:
                Dealt(payload);
                break;
            case CatteWire.Turn:
                Turned(payload);
                break;
            case CatteWire.Finish:
                _resultShown = ResultPhaseOf(payload);
                // An instant win ends the round at the deal, with no 1800: the seat's own row of the result says it was dealt in.
                EndRound(played: true, dealtIn: _dealt || Named(payload));
                break;
            case TableWire.Error:
                if (_answerAwaited)
                {
                    _refusal = Text(payload["mgs"]) ?? "";
                    _answerAwaited = false;
                }

                break;
        }
    }

    public void See(CardBotSight sight) => _sight = sight;

    public CardBotIntent? Want(DateTimeOffset now)
    {
        if (_justFinished)
        {
            _justFinished = false;
            _finishedAt = now;
        }

        if (InRound)
        {
            return _turn == _me && !_moveSent && _seat >= 0 ? _move ??= Decide() : null;
        }

        if (_playing
            || (_finishedAt is { } finished && now < finished + _resultShown)
            || (_wordSentAt is { } said && now - said < SayAgain))
        {
            return null;
        }

        if (_owner == _me)
        {
            var allReady = _others.Count > 0 && _others.IsSubsetOf(_ready);
            return _patience.Starts(now, _others.Overlaps(_ready), allReady, full: _places <= 0 || _others.Count + 1 >= _places) ? Word("start") : null;
        }

        return _readyEchoed ? null : Word("ready");
    }

    public void Sent(CardBotIntent intent, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(intent);
        _answerAwaited = true;
        if (intent.Pace == CardBotPace.Word)
        {
            _wordSentAt = now;
        }
        else
        {
            _moveSent = true;
        }
    }

    public string? TakeRefusal()
    {
        var words = _refusal;
        _refusal = null;
        return words;
    }

    private void Snapshot(JsonObject payload)
    {
        _others.Clear();
        _ready.Clear();
        _readyEchoed = false;
        _places = TryInteger(payload["Mu"], out var places) ? (int)places : _places;
        // A running round says gS 4 and, to a seat back in it, re true on the generation-B wire (TableFrames.Snapshot,
        // TableFrames.ResumeMark), the only wire Catte's tables are told on.
        _playing = TryInteger(payload["gS"], out var phase) && (phase == (long)TablePhase.Playing || phase == TableFrames.GenerationBRunning);
        var resume = _playing && ((TryInteger(payload["re"], out var again) && again == 1) || IsTrue(payload["re"]));
        var rows = (payload["ps"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        JsonObject? mine = null;
        foreach (var row in rows)
        {
            if (Text(row["uid"]) is not { } uid)
            {
                continue;
            }

            if (IsTrue(row["C"]))
            {
                _owner = uid;
            }

            if (uid == _me)
            {
                _readyEchoed = IsTrue(row["r"]);
                mine = row;
            }
            else
            {
                _others.Add(uid);
                if (IsTrue(row["r"]))
                {
                    _ready.Add(uid);
                }
            }
        }

        if (resume && mine is not null && IsTrue(mine["pi"]) && mine["cs"] is JsonArray cards)
        {
            Resumed(rows, Cards(cards));
        }
        else if (!_playing)
        {
            EndRound(played: false);
        }
        else
        {
            // A round this seat watches.
            _dealt = false;
        }
    }

    // Back in a running round (contract §8): its cards left (cs, on its own row alone); for every seat dealt in (pi), by seat, the
    // cards it played round by round as the page shows them (dCs: a card face down or beaten is -1); whose turn (iTn). The cards say
    // the rest: the round is the one the seat to play has played one card fewer than; in rounds 1 to 4 the one card of a round that
    // still shows is its winner's (a later card that beats one turns it over); a seat with no trick once round 4 is over was shut out;
    // the round's cards so far are those of the seats that played in it, in the order of play — which ends with the seat before the
    // one to play. A card beaten in the round being played is known as face down: lower than the card that beat it, it wins nothing.
    private void Resumed(List<JsonObject> rows, CardSet hand)
    {
        var dealt = rows.Where(row => IsTrue(row["pi"]) && Text(row["uid"]) is not null).ToList();
        var order = dealt.Select(row => Text(row["uid"])!).ToArray();
        var played = dealt.Select(row => (row["dCs"] as JsonArray ?? []).Select(node => TryInteger(node, out var code) ? code : CatteWire.FaceDown).ToArray()).ToArray();
        var turn = dealt.FindIndex(row => IsTrue(row["iTn"]));
        var seat = Array.IndexOf(order, _me);
        if (seat < 0 || turn < 0)
        {
            _dealt = false;
            return;
        }

        var count = order.Length;
        var round = played[turn].Length + 1;
        var tricks = new int[count];
        for (var finished = 1; finished < round && finished <= TrickRounds; finished++)
        {
            var showing = Enumerable.Range(0, count).Where(other => played[other].Length >= finished && played[other][finished - 1] >= 0).ToArray();
            if (showing.Length == 1)
            {
                tricks[showing[0]]++;
            }
        }

        _order = order;
        _seat = seat;
        _hand = hand;
        _cardsLeft = [.. played.Select(cards => CatteWire.HandSize - cards.Length)];
        _tricks = tricks;
        _shutOut = [.. tricks.Select(won => round > TrickRounds && won == 0)];
        _round = round;
        _trick.Clear();
        _trick.AddRange(Enumerable.Range(1, count - 1)
            .Select(step => (turn + step) % count)
            .Where(other => played[other].Length == round)
            .Select(other => new TrickCard(other, CardOf(played[other][round - 1]))));
        _turn = order[turn];
        _dealt = true;
        NewMove();
    }

    private void SeatChanged(JsonObject payload)
    {
        if (payload["p"] is not JsonObject seat || Text(seat["uid"]) is not { } uid || uid == _me)
        {
            return;
        }

        if (TryInteger(payload["t"], out var change) && change == 2)
        {
            _others.Remove(uid);
            _ready.Remove(uid);
            return;
        }

        _others.Add(uid);
        if (IsTrue(seat["C"]))
        {
            _owner = uid;
        }

        if (IsTrue(seat["r"]))
        {
            _ready.Add(uid);
        }
    }

    private void Dealt(JsonObject payload)
    {
        _playing = true;
        _ready.Clear();
        _readyEchoed = false;
        _wordSentAt = null;
        _answerAwaited = false;
        _order = [.. (payload["lpi"] as JsonArray ?? []).Select(Text).OfType<string>()];
        _seat = Array.IndexOf(_order, _me);
        _hand = Cards(payload["cs"] as JsonArray);
        _dealt = _seat >= 0 && _hand.Count == CatteWire.HandSize;
        _cardsLeft = [.. _order.Select(_ => CatteWire.HandSize)];
        _tricks = new int[_order.Length];
        _shutOut = new bool[_order.Length];
        _round = 1;
        _trick.Clear();
        _turn = null;
        NewMove();
    }

    // 1802: the card played (fP) — every seat's but the first turn's —, the seats shut out by the card that ends round 4 (iDTA), and
    // who plays next in which round (tP, its round counted from 0); no tP once nobody plays any more.
    private void Turned(JsonObject payload)
    {
        _playing = true;
        if (_dealt && payload["fP"] is JsonObject played && SeatOf(Text(played["uid"])) is { } seat)
        {
            var card = TryInteger(played["c"], out var code) ? CardOf(code) : null;
            if (seat == _seat && (card ?? (TryInteger(played["iGC"], out var hidden) ? CardOf(hidden) : null)) is { } own)
            {
                _hand = _hand.Without(own);
            }

            _cardsLeft[seat]--;
            _trick.Add(new TrickCard(seat, card));
            foreach (var shut in (payload["iDTA"] as JsonArray ?? []).Select(Text))
            {
                if (SeatOf(shut) is { } shutOut)
                {
                    _shutOut[shutOut] = true;
                }
            }
        }

        if (payload["tP"] is JsonObject next && TryInteger(next["r"], out var counted))
        {
            var round = (int)counted + 1;
            if (_dealt && round != _round)
            {
                // The round just played is over: in rounds 1 to 4 its last card face up is the one that beat every other.
                if (_round <= TrickRounds && _trick.LastOrDefault(played => played.Card is not null) is { Card: not null } won)
                {
                    _tricks[won.Seat]++;
                }

                _trick.Clear();
            }

            _round = round;
            _turn = Text(next["uid"]);
        }
        else
        {
            _turn = null;
        }

        _answerAwaited = false;
        NewMove();
    }

    // How long the table shows the result 1801 tells (CatteRound.ResultPhaseOf): an instant win has no fP; the early end after round 4
    // an fP with no card; a showdown an fP with its card and a card on every other row of round 6.
    private static TimeSpan ResultPhaseOf(JsonObject payload)
    {
        if (payload["fP"] is not JsonObject leader)
        {
            return CatteClock.InstantWinResultPhase;
        }

        if (leader["c"] is null)
        {
            return CatteClock.LastStandingResultPhase;
        }

        var showing = 1 + (payload["ps"] as JsonArray ?? []).OfType<JsonObject>().Count(row => row["c"] is not null);
        return CatteClock.ShowdownResultPhase(Math.Max(2, showing));
    }

    private void EndRound(bool played, bool dealtIn = false)
    {
        if (played)
        {
            if (dealtIn)
            {
                RoundsPlayed++;
            }

            _justFinished = true;
        }

        _playing = false;
        _dealt = false;
        _hand = CardSet.Empty;
        _trick.Clear();
        _turn = null;
        _readyEchoed = false;
        _ready.Clear();
        _wordSentAt = null;
        _answerAwaited = false;
        NewMove();
    }

    // The result names the seat: its row, as the round's leader (fP) or among the others (ps).
    private bool Named(JsonObject payload) =>
        (payload["fP"] is JsonObject leader && Text(leader["uid"]) == _me)
        || (payload["ps"] as JsonArray ?? []).OfType<JsonObject>().Any(row => Text(row["uid"]) == _me);

    private void NewMove()
    {
        _move = null;
        _moveSent = false;
    }

    private CardBotIntent Decide()
    {
        var memory = new SeatMemory(
            _seat,
            _hand,
            _round,
            [.. _trick],
            [.. Enumerable.Range(0, _order.Length).Select(seat => new SeenSeat(seat, _cardsLeft[seat], _tricks[seat], _shutOut[seat]))]);
        var move = sees is not null && _sight is { } sight && OthersOf(sight) is { } others
            ? sees.Decide(memory, others, sight.Give ? RoundIntent.Give : RoundIntent.Win, random)
            : brain.Decide(memory, random);

        // The lead of a full hand is the plan of the round; any other card a move like most. A seat never has one move alone: two
        // cards are left at the least, and after the lead of rounds 1 to 4 any of them goes face down.
        var effort = memory.Leading && _round == 1 ? CardBotEffort.Hard : CardBotEffort.Usual;
        var command = move.FaceUp ? CatteWire.PlayUp : CatteWire.PlayDown;
        var key = (move.FaceUp ? "up:" : "down:") + move.Card.Code.ToString(CultureInfo.InvariantCulture);
        return new CardBotIntent(key, command, new JsonObject { ["cmd"] = command, ["cs"] = new JsonArray((JsonNode)move.Card.Code) }, CardBotPace.Move, effort);
    }

    // Every other seat's cards as the truth shows them, numbered as the seat's own frames number them — or null when the truth does
    // not fit what they say: a seat of the round with no view, its own cards that differ. A view is the 202 its seat would be told
    // back in the round: its cards on its own row alone.
    private ImmutableArray<SeenHand>? OthersOf(CardBotSight sight)
    {
        var hands = new Dictionary<string, CardSet>(StringComparer.Ordinal);
        foreach (var view in sight.Frames())
        {
            foreach (var row in (view[1]?["ps"] as JsonArray ?? []).OfType<JsonObject>())
            {
                if (Text(row["uid"]) is { } uid && row["cs"] is JsonArray cards)
                {
                    hands[uid] = Cards(cards);
                }
            }
        }

        if (!hands.TryGetValue(_me, out var own) || own != _hand)
        {
            return null;
        }

        var others = ImmutableArray.CreateBuilder<SeenHand>(_order.Length - 1);
        for (var seat = 0; seat < _order.Length; seat++)
        {
            if (seat == _seat)
            {
                continue;
            }

            if (!hands.TryGetValue(_order[seat], out var held))
            {
                return null;
            }

            others.Add(new SeenHand(seat, held, !sight.IsBot(PlayerOf(_order[seat]))));
        }

        return others.MoveToImmutable();
    }

    private int? SeatOf(string? uid) => uid is not null && Array.IndexOf(_order, uid) is var seat and >= 0 ? seat : null;

    private static CardBotIntent Word(string key) =>
        new(key, TableWire.Ready, new JsonObject { ["cmd"] = TableWire.Ready }, CardBotPace.Word);

    private static Card? CardOf(long code) => code is >= 0 and < CatteWire.DeckSize ? new Card((int)code) : null;

    private static CardSet Cards(JsonArray? codes)
    {
        var cards = CardSet.Empty;
        foreach (var node in codes ?? [])
        {
            if (TryInteger(node, out var code) && CardOf(code) is { } card)
            {
                cards = cards.With(card);
            }
        }

        return cards;
    }

    private static long PlayerOf(string uid) =>
        long.TryParse(uid, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0;

    private static bool TryInteger(JsonNode? node, out long value)
    {
        value = 0;
        return node is JsonValue number && number.TryGetValue(out value);
    }

    private static string? Text(JsonNode? node) => node is JsonValue text && text.TryGetValue(out string? value) ? value : null;

    private static bool IsTrue(JsonNode? node) => node?.GetValueKind() == JsonValueKind.True;
}
