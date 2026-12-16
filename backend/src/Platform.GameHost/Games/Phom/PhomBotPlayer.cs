using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.Phom;
using Platform.GameHost.CardBots;
using Platform.Protocol.Phom;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Games.Phom;

/// <summary>
/// ONE Phỏm bot at ONE table, made of the frames its seat is told and nothing else — the frames a client reads
/// (docs/HOP-DONG-PHOM.md): who sits, who owns the table and who said "ready" (202, 200, 203, 5); its own cards and whether
/// its hand is a dry win (850, or the 202 of a resume); every card thrown, whose turn it is and whether it may eat (851); the
/// card it drew (852); every eat (853), lay (854) and send (856); the round's end (855); a refusal (1). From them it keeps
/// what its seat knows (<see cref="SeatMemory"/>) — from the deal on, the whole table as every seat sees it too
/// (<see cref="TableSight"/>) — and on its turn asks its brain for a move — one move at a time, the next once the table has
/// told the last. Between two rounds it says "ready" — or, owning the table, starts once every other seat is ready (at once at
/// a full table, else after an owner's wait: <see cref="CardBotOwnerPatience"/>; the table's start policy,
/// <c>StartPolicy.OwnerStarts</c>).
/// </summary>
internal sealed class PhomBotPlayer(long playerId, PhomRuleSet rules, ISeatBrain brain, IShuffleSource random, SuperExpertBrain? sees = null) : ICardBotPlayer
{
    // A "ready" or a start the table did not echo is said again after this.
    private static readonly TimeSpan SayAgain = TimeSpan.FromSeconds(3);

    // A hand this long still has a plan to make: which card to throw takes a person a while.
    private const int LongHand = 9;

    // The steps of a turn share one clock (PhomRound: ClockRequest.Keep): however long each would take, the last goes while the bar
    // still runs, as a person hurries at its end. The admin's range and a slow bot's tempo could otherwise add up past it.
    private static readonly TimeSpan MostOfATurn = PhomClock.TurnBar - TimeSpan.FromSeconds(3);

    private readonly string _me = TableWire.Uid(playerId);
    private readonly HashSet<string> _others = new(StringComparer.Ordinal);
    private readonly HashSet<string> _ready = new(StringComparer.Ordinal);

    private readonly CardBotOwnerPatience _patience = new(random.NextBelow);

    /// <summary>The rules of the bot's version: its sight prices every eat under them.</summary>
    internal PhomRuleSet Rules => rules;

    private string? _owner;
    private int _places;
    private bool _readyEchoed;
    private DateTimeOffset? _wordSentAt;
    private bool _playing;
    private bool _justFinished;
    private DateTimeOffset? _finishedAt;

    // How long the table shows the last result before an owner's start is taken (its result phase, not only the client's
    // display: a start inside it is refused "busy"); a declared win's is longer.
    private TimeSpan _resultShown = PhomClock.ResultPhase;

    // The round, when the seat was dealt into it.
    private bool _dealt;
    private CardSet _hand;
    private CardSet _eaten;
    private bool _hasLaid;
    private int _discards;
    private bool _moved;
    private bool _dryWin;
    private string? _turn;
    private DateTimeOffset? _turnBegan;
    private TurnStep _step;
    private bool _mayEat;
    private readonly Dictionary<int, LaidMeld> _othersMelds = [];

    // The whole table, when the seat followed the round from its deal; null after a resume — the seat knows less then.
    private TableSight? _table;

    // The whole truth of the round, the last the table showed (docs/THIET-KE-BOT-GAME-BAI.md §4.9): what the super-expert decides
    // on; without one that fits what the frames say — one the seat's queue dropped — the seat decides on its own hand (brain).
    private CardBotSight? _sight;

    // This move: decided once, sent once; the next once the table has told it.
    private CardBotIntent? _move;
    private bool _moveSent;
    private bool _answerAwaited;
    private string? _refusal;

    public bool InRound => _playing && _dealt;

    /// <summary>The stock holds a draw a seat or fewer: the round's last lap (docs/THIET-KE-BOT-GAME-BAI.md §4.7, part E). Not known after a resume.</summary>
    public bool NearTheEnd => InRound && _table?.Seen is { } seen && seen.Stock <= seen.Seats.Length;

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
            case PhomWire.Deal:
                Dealt(payload);
                break;
            case PhomWire.Turn:
                Thrown(payload);
                break;
            case PhomWire.Draw:
                Drew(payload);
                break;
            case PhomWire.Eat:
                Eaten(payload);
                break;
            case PhomWire.Lay:
                Laid(payload);
                break;
            case PhomWire.Send:
                Sent(payload);
                break;
            case PhomWire.Finish:
                // A declared win (fP.pS 6) lays the winner's melds out before its result: its result phase is longer.
                _resultShown = payload["fP"] is JsonObject ended && TryInteger(ended["pS"], out var how) && how == (long)PhomSeatStatus.Declared
                    ? PhomClock.WinResultPhase
                    : PhomClock.ResultPhase;
                EndRound(played: true);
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

    public CardBotIntent? Want(DateTimeOffset now)
    {
        if (_justFinished)
        {
            _justFinished = false;
            _finishedAt = now;
        }

        if (InRound)
        {
            // A dry win is declared in its turn or not, before any move of its own.
            var mayAct = _turn == _me || (_dryWin && !_moved);
            if (!mayAct || _moveSent)
            {
                return null;
            }

            _turnBegan ??= now;
            _move ??= Decide();
            return _move with { Latest = _turnBegan + MostOfATurn };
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
        _table = null;
        _places = TryInteger(payload["Mu"], out var places) ? (int)places : _places;
        // A running round says gS 3 and, to a seat back in it, re 1 on Sunwin's wire; gS 4 and re true on the generation-B wire
        // (TableFrames.Snapshot, TableFrames.ResumeMark), where 2008's tables are told.
        _playing = TryInteger(payload["gS"], out var phase) && (phase == (long)TablePhase.Playing || phase == TableFrames.GenerationBRunning);
        var resume = _playing && ((TryInteger(payload["re"], out var again) && again == 1) || IsTrue(payload["re"]));
        JsonObject? mine = null;
        foreach (var row in (payload["ps"] as JsonArray ?? []).OfType<JsonObject>())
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
            // Back in a running round: the hand, the eaten cards, the discards on the table, the melds, the turn — not a dry
            // win, which only the deal says. The seat knows less after a resume, never more.
            _dealt = true;
            _hand = Cards(cards);
            _eaten = Cards(mine["sCs"] as JsonArray);
            _discards = (mine["dCs"] as JsonArray)?.Count ?? 0;
            _moved = true;
            _dryWin = false;
            _othersMelds.Clear();
            _hasLaid = false;
            foreach (var meld in (payload["mes"] as JsonArray ?? []).OfType<JsonObject>())
            {
                if (Text(meld["uid"]) == _me)
                {
                    _hasLaid = true;
                }
                else
                {
                    Remember(meld);
                }
            }

            _turn = Text(payload["cP"]);
            _turnBegan = null;
            var status = TryInteger(mine["pS"], out var told) ? (PhomSeatStatus)told : PhomSeatStatus.Waiting;
            _step = status == PhomSeatStatus.ToTake && _hand.Count <= PhomWire.HandSize ? TurnStep.Take : TurnStep.Act;
            _mayEat = IsTrue(mine["ssc"]);
            NewMove();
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
        _hand = Cards(payload["cs"] as JsonArray);
        _dealt = !_hand.IsEmpty;
        _eaten = CardSet.Empty;
        _hasLaid = false;
        _discards = 0;
        _moved = false;
        _dryWin = IsTrue(payload["cfl"]);
        _othersMelds.Clear();
        _turn = payload["tP"] is JsonObject first ? Text(first["uid"]) : null;
        _turnBegan = null;
        _table = _dealt ? TableSight.Dealt(payload["lpi"] as JsonArray, _turn, _me, rules) : null;

        // The seat that plays first holds its tenth card from the deal: it acts, it does not draw.
        _step = TurnStep.Act;
        _mayEat = false;
        NewMove();
    }

    private void Thrown(JsonObject payload)
    {
        _playing = true;
        _turn = payload["tP"] is JsonObject next ? Text(next["uid"]) : null;
        _turnBegan = null;
        if (payload["fP"] is JsonObject thrown && TryInteger(thrown["dCs"], out var code))
        {
            var card = new Card((int)code);
            var thrower = Text(thrown["uid"]);
            if (thrower == _me)
            {
                _hand = _hand.Without(card);
                _discards++;
                _moved = true;
            }

            _table?.Threw(thrower, card, _turn);
        }

        _step = TurnStep.Take;
        _mayEat = _turn == _me && IsTrue(payload["ssc"]);
        _answerAwaited = false;
        NewMove();
    }

    private void Drew(JsonObject payload)
    {
        var drawer = Text(payload["uid"]);
        Card? card = TryInteger(payload["cs"], out var code) ? new Card((int)code) : null;
        _table?.Drew(drawer, drawer == _me ? card : null);
        if (drawer == _me && card is { } drawn)
        {
            _hand = _hand.With(drawn);
            Acted();
        }
    }

    private void Eaten(JsonObject payload)
    {
        if (payload["fP"] is not JsonObject eat || !TryInteger(payload["cs"], out var code))
        {
            return;
        }

        var card = new Card((int)code);
        _table?.Ate(Text(eat["uid"]), Text(eat["puid"]), card, IsTrue(payload["ic"]));
        if (Text(eat["puid"]) == _me)
        {
            // One of this seat's discards left the table with the eat: its laying turn comes a turn later.
            _discards = Math.Max(0, _discards - 1);
        }

        if (Text(eat["uid"]) == _me)
        {
            _hand = _hand.With(card);
            _eaten = _eaten.With(card);
            Acted();
        }
    }

    private void Laid(JsonObject payload)
    {
        var layer = Text(payload["uid"]);
        var mineLaid = layer == _me;
        var laid = new List<(int Id, CardSet Cards)>();
        foreach (var meld in (payload["mes"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var cards = Cards(meld["cs"] as JsonArray);
            if (mineLaid)
            {
                _hand = _hand.Except(cards);
                _eaten = _eaten.Except(cards);
            }
            else
            {
                Remember(meld);
            }

            laid.Add((TryInteger(meld["meid"], out var id) ? (int)id : 0, cards));
        }

        _table?.Laid(layer, laid);
        if (mineLaid)
        {
            _hasLaid = true;
            Acted();
        }
    }

    private void Sent(JsonObject payload)
    {
        var sender = Text(payload["uid"]);
        var mineSent = sender == _me;
        var sent = new List<(int Id, Card Card)>();
        foreach (var row in (payload["aMs"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (!TryInteger(row["meid"], out var id) || !TryInteger(row["cs"], out var code))
            {
                continue;
            }

            var card = new Card((int)code);
            if (mineSent)
            {
                _hand = _hand.Without(card);
            }

            // A card sent onto another seat's meld grows it: the next send reads it as it is now.
            if (_othersMelds.TryGetValue((int)id, out var target) && target.Meld.Extend(card) is { } grown)
            {
                _othersMelds[(int)id] = target with { Meld = grown };
            }

            sent.Add(((int)id, card));
        }

        _table?.Sent(sender, sent);
        if (mineSent)
        {
            Acted();
        }
    }

    // Another seat's meld on the table, as a frame names it: its number and its cards.
    private void Remember(JsonObject meld)
    {
        if (TryInteger(meld["meid"], out var id) && Meld.Classify(Cards(meld["cs"] as JsonArray)) is { } classified)
        {
            _othersMelds[(int)id] = new LaidMeld((int)id, Seat: 1, classified);
        }
    }

    // A move of this seat in its turn, told by the table: it acts on, and its dealt hand is no longer what it holds.
    private void Acted()
    {
        _step = TurnStep.Act;
        _mayEat = false;
        _moved = true;
        _answerAwaited = false;
        NewMove();
    }

    private void EndRound(bool played)
    {
        if (played)
        {
            if (_dealt)
            {
                RoundsPlayed++;
            }

            _justFinished = true;
        }

        _playing = false;
        _dealt = false;
        _hand = CardSet.Empty;
        _eaten = CardSet.Empty;
        _othersMelds.Clear();
        _table = null;
        _turn = null;
        _turnBegan = null;
        _readyEchoed = false;
        _ready.Clear();
        _wordSentAt = null;
        _answerAwaited = false;
        NewMove();
    }

    private void NewMove()
    {
        _move = null;
        _moveSent = false;
    }

    private CardBotIntent Decide()
    {
        var memory = new SeatMemory(_hand, _eaten, _hasLaid, _discards, _step, _mayEat, _dryWin && !_moved, [.. _othersMelds.Values.OrderBy(meld => meld.Id)])
        {
            Table = _table?.Seen,
        };
        var move = sees is not null && _sight is { } sight && OthersOf(sight) is { } others
            ? sees.Decide(memory, others, sight.Give ? RoundIntent.Give : RoundIntent.Win, random)
            : brain.Decide(memory, random);
        var codes = move.Cards.Select(card => card.Code).ToArray();
        var key = move.Kind + ":" + string.Join(',', codes.Select(code => code.ToString(CultureInfo.InvariantCulture)));

        // A draw with nothing to eat is nothing; which card to throw, or a win to declare, is what a player stops over.
        return move.Kind switch
        {
            MoveKind.Draw => Intent(key, PhomWire.Draw, [], _mayEat ? CardBotEffort.Usual : CardBotEffort.Nothing),
            MoveKind.Eat => Intent(key, PhomWire.Eat, [], CardBotEffort.Usual),
            MoveKind.Lay => Intent(key, PhomWire.Lay, new JsonObject { ["cs"] = new JsonArray([.. codes.Select(code => (JsonNode)code)]) }, CardBotEffort.Usual, codes.Length),
            MoveKind.Send => Intent(key, PhomWire.Send, new JsonObject { ["cs"] = new JsonArray([.. codes.Select(code => (JsonNode)code)]) }, CardBotEffort.Easy, codes.Length),
            MoveKind.Discard => Intent(key, PhomWire.Discard, new JsonObject { ["cs"] = codes[0] }, _hand.Count >= LongHand ? CardBotEffort.Hard : CardBotEffort.Usual),
            _ => Intent(key, PhomWire.Declare, [], CardBotEffort.Easy),
        };
    }

    public void See(CardBotSight sight) => _sight = sight;

    public void ClockRenewed() => _turnBegan = null;

    // The other seats' cards as the truth shows them, numbered as the table the seat follows numbers them — or null when the truth
    // does not fit what the seat's own frames say: no table, a seat of the round with no view, its own cards that differ.
    private ImmutableArray<SeenHand>? OthersOf(CardBotSight sight)
    {
        if (_table?.Order is not { } order)
        {
            return null;
        }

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

        var others = ImmutableArray.CreateBuilder<SeenHand>(order.Count - 1);
        foreach (var uid in order.Skip(1))
        {
            if (!hands.TryGetValue(uid, out var hand) || !long.TryParse(uid, NumberStyles.None, CultureInfo.InvariantCulture, out var player))
            {
                return null;
            }

            others.Add(new SeenHand(hand, !sight.IsBot(player)));
        }

        return others.MoveToImmutable();
    }

    private static CardBotIntent Intent(string key, long command, JsonObject fields, CardBotEffort effort, int cards = 1)
    {
        fields["cmd"] = command;
        return new CardBotIntent(key, command, fields, CardBotPace.Move, effort, cards);
    }

    private static CardBotIntent Word(string key) =>
        new(key, TableWire.Ready, new JsonObject { ["cmd"] = TableWire.Ready }, CardBotPace.Word);

    private static CardSet Cards(JsonArray? codes)
    {
        var cards = CardSet.Empty;
        foreach (var node in codes ?? [])
        {
            if (TryInteger(node, out var code) && code is >= 0 and < PhomWire.DeckSize)
            {
                cards = cards.With(new Card((int)code));
            }
        }

        return cards;
    }

    private static bool TryInteger(JsonNode? node, out long value)
    {
        value = 0;
        return node is JsonValue number && number.TryGetValue(out value);
    }

    private static string? Text(JsonNode? node) => node is JsonValue text && text.TryGetValue(out string? value) ? value : null;

    private static bool IsTrue(JsonNode? node) => node?.GetValueKind() == JsonValueKind.True;

    /// <summary>
    /// The whole table as every seat sees it, followed from the deal (<see cref="SeenTable"/>, docs/THIET-KE-BOT-GAME-BAI.md
    /// §5.5): each seat's count of cards, the cards it ate and has not laid, its discards on the table, the place of its lay,
    /// whether it has moved; every meld, the stock, the last discard, every eat; this seat's last move and the card it drew —
    /// the seats numbered from this one, in the order of play. A frame that does not fit what it knows — a player not dealt
    /// in, an eat of a card that is not the last discard, a meld numbered out of turn, a turn that is not the next seat's —
    /// loses the table for the rest of the round: the seat knows less, never something wrong.
    /// </summary>
    private sealed class TableSight
    {
        private readonly PhomRuleSet _rules;
        private readonly string[] _order;
        private readonly SeenSeat[] _seats;
        private readonly SortedDictionary<int, LaidMeld> _melds = [];
        private readonly List<Eat> _eats = [];
        private int _stock;
        private (int Seat, Card Card)? _lastDiscard;
        private MoveKind? _lastMove;
        private Card? _drawn;
        private bool _lost;

        private TableSight(PhomRuleSet rules, string[] order, string first)
        {
            _rules = rules;
            _order = order;
            _seats = [.. order.Select(player => new SeenSeat(player == first ? Deal.HandSize + 1 : Deal.HandSize, CardSet.Empty, [], LaidOrder: null, HasActed: false))];
            _stock = Deal.StockSize(order.Length);
        }

        /// <summary>The table, or null once a frame did not fit it.</summary>
        /// <summary>The players of the round, this seat first, in the order of play; null once the table is lost.</summary>
        public IReadOnlyList<string>? Order => _lost ? null : _order;

        public SeenTable? Seen => _lost ? null : new SeenTable([.. _seats], [.. _melds.Values], _stock, _lastDiscard, [.. _eats], _lastMove, _drawn);

        /// <summary>
        /// The table of a deal: <c>lpi</c> names every player dealt in by seat, which is the order of play (the frame's own
        /// builder sorts it, <c>DealFrame</c>; the turn every 851 passes checks it). Null when the deal does not name this
        /// seat and the one that plays first among two to four players, each once.
        /// </summary>
        public static TableSight? Dealt(JsonArray? dealt, string? first, string me, PhomRuleSet rules)
        {
            var players = (dealt ?? []).Select(Text).ToList();
            var at = players.IndexOf(me);
            if (players.Count is < Deal.MinimumPlayers or > Deal.MaximumPlayers || at < 0 || first is null || !players.Contains(first)
                || players.Contains(null) || players.Distinct(StringComparer.Ordinal).Count() != players.Count)
            {
                return null;
            }

            return new TableSight(rules, [.. players.Skip(at).Concat(players.Take(at)).Select(player => player!)], first);
        }

        /// <summary>851: a card onto its thrower's discards — the card the next seat may eat — and the turn to the next seat with a turn left.</summary>
        public void Threw(string? thrower, Card card, string? next)
        {
            if (SeatOf(thrower) is not { } at)
            {
                return;
            }

            var seat = _seats[at];
            _seats[at] = seat with { Cards = seat.Cards - 1, Discards = seat.Discards.Add(card), HasActed = true };
            _lastDiscard = (at, card);
            _lastMove = null;
            _drawn = null;
            if (SeatOf(next) is { } turn && turn != NextToPlay(at))
            {
                _lost = true;
            }
        }

        /// <summary>852: a card from the stock — which, to the drawer alone.</summary>
        public void Drew(string? drawer, Card? card)
        {
            if (SeatOf(drawer) is not { } at)
            {
                return;
            }

            var seat = _seats[at];
            _seats[at] = seat with { Cards = seat.Cards + 1, HasActed = true };
            _stock--;
            Moved(at, MoveKind.Draw, card);
            _lost |= _stock < 0;
        }

        /// <summary>853: the last discard eaten — off its thrower's discards, into the eater's eaten cards — at the rules' price.</summary>
        public void Ate(string? eater, string? victim, Card card, bool isFinal)
        {
            if (SeatOf(eater) is not { } at || SeatOf(victim) is not { } from)
            {
                return;
            }

            var thrower = _seats[from];
            if (_lastDiscard is not { } discard || discard != (from, card) || thrower.Discards.IsEmpty || thrower.Discards[^1] != card)
            {
                _lost = true;
                return;
            }

            _seats[from] = thrower with { Discards = thrower.Discards.RemoveAt(thrower.Discards.Length - 1) };
            var seat = _seats[at];
            _seats[at] = seat with { Cards = seat.Cards + 1, Eaten = seat.Eaten.With(card), HasActed = true };
            _eats.Add(new Eat(at, from, card, isFinal, _rules.EatPriceInStakes(_eats.Count(eat => eat.EaterSeat == at), isFinal)));
            Moved(at, MoveKind.Eat);
        }

        /// <summary>854: a seat's melds onto the table, numbered on from the last, its eaten cards in them; the place of its lay.</summary>
        public void Laid(string? layer, List<(int Id, CardSet Cards)> melds)
        {
            if (SeatOf(layer) is not { } at)
            {
                return;
            }

            var seat = _seats[at];
            var place = _seats.Count(other => other.LaidOrder is not null);
            var laid = 0;
            foreach (var (id, cards) in melds)
            {
                if (id != _melds.Count + 1 || Meld.Classify(cards) is not { } meld)
                {
                    _lost = true;
                    return;
                }

                _melds.Add(id, new LaidMeld(id, at, meld));
                laid += cards.Count;
            }

            _seats[at] = seat with { Cards = seat.Cards - laid, Eaten = CardSet.Empty, LaidOrder = place };
            Moved(at, MoveKind.Lay);
            _lost |= seat.LaidOrder is not null || melds.Count == 0;
        }

        /// <summary>856: cards sent onto other seats' melds, each growing its meld.</summary>
        public void Sent(string? sender, List<(int Id, Card Card)> cards)
        {
            if (SeatOf(sender) is not { } at)
            {
                return;
            }

            foreach (var (id, card) in cards)
            {
                if (!_melds.TryGetValue(id, out var target) || target.Seat == at || target.Meld.Extend(card) is not { } grown)
                {
                    _lost = true;
                    return;
                }

                _melds[id] = target with { Meld = grown };
            }

            var seat = _seats[at];
            _seats[at] = seat with { Cards = seat.Cards - cards.Count };
            Moved(at, MoveKind.Send);
            _lost |= seat.LaidOrder is null || cards.Count == 0;
        }

        // A move of a seat in its turn: no discard is left to eat; this seat's own move is its last, and a draw its card.
        private void Moved(int at, MoveKind kind, Card? drawn = null)
        {
            _lastDiscard = null;
            _lastMove = at == 0 ? kind : null;
            _drawn = at == 0 ? drawn : null;
        }

        // A player of the round, numbered from this seat; null — and the table lost — for anybody else, or once it is lost.
        private int? SeatOf(string? player)
        {
            var at = _lost || player is null ? -1 : Array.IndexOf(_order, player);
            _lost |= at < 0;
            return at < 0 ? null : at;
        }

        // The rules' next seat: on around from the one that threw, the first with a turn left.
        private int? NextToPlay(int from)
        {
            for (var step = 1; step <= _seats.Length; step++)
            {
                var at = (from + step) % _seats.Length;
                if (_seats[at].Discards.Length < Deal.TurnsPerSeat)
                {
                    return at;
                }
            }

            return null;
        }
    }
}
