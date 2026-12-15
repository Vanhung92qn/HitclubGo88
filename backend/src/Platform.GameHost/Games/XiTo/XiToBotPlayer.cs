using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.XiTo;
using Platform.GameHost.CardBots;
using Platform.Protocol.Tables;
using Platform.Protocol.XiTo;

namespace Platform.GameHost.Games.XiTo;

/// <summary>
/// ONE Xì Tố bot at ONE table, made of the frames its seat is told and nothing else — the frames a client reads
/// (docs/HOP-DONG-XI-TO.md): the table, every seat's chips, the buy-in's bounds (202); a seat's chips after a buy-in (699); the
/// invitation to say "ready" (204); its own two cards and who was dealt in (801); the cards turned up at once (802); every bet
/// and every street's new cards (803); the round's end and each seat's chips after it (804); a refusal (1). It buys its chips
/// when it has fewer than a stake — the director's amount, within the table's bounds — says "ready" when it is invited and has
/// chips, chooses the card it turns up (805) inside the client's bar, and on its turn bets what its brain says, once.
/// <para>
/// Its bets come from the super-expert, on the whole truth its table shows it (<see cref="See"/>; docs/THIET-KE-BOT-GAME-BAI.md
/// §4.9, §5.7): every hole card, and whether the round is one to give away — no card of a later street: a seat's view holds none.
/// Without a truth that fits what its frames say — one the seat's queue dropped — it decides as a seat that sees its own cards
/// (<paramref name="brain"/>).
/// </para>
/// <para>
/// It reads the table under its version's rules (<paramref name="rules"/>): how far a raise may go. Where the betting starts it reads
/// from its frames, the same under every version: a street opened by an 803 with <c>ps</c> — with no <c>fP</c> when no move closed the
/// one before (Hitclub's and Go88's, which bet from the third card) — and a street's number is the cards a seat has face up.
/// </para>
/// </summary>
/// <param name="rules">The version the table plays (<see cref="XiToVariants"/>).</param>
/// <param name="buyIn">The chips it buys when it sits down, and again when it runs short.</param>
internal sealed class XiToBotPlayer(long playerId, XiToRuleSet rules, ISeatBrain brain, IShuffleSource random, long buyIn, SuperExpertBrain? sees = null) : ICardBotPlayer
{
    // pS of a move (XiToSeatStatus): 1 a fold.
    private const long Folded = (long)XiToSeatStatus.Fold;

    // A word the table did not answer is said again after this.
    private static readonly TimeSpan SayAgain = TimeSpan.FromSeconds(3);

    // Buy-ins refused before the bot stops asking: the table's rule for a short seat takes it away.
    private const int MostRefusedBuyIns = 2;

    private readonly string _me = TableWire.Uid(playerId);

    // The table, as the seat knows it between rounds and through them.
    private readonly Dictionary<string, long> _chips = new(StringComparer.Ordinal);
    private long _stake;
    private long _leastBuyIn;
    private long _mostBuyIn;
    private bool _invited;
    private bool _readyEchoed;
    private DateTimeOffset? _wordSentAt;
    private bool _playing;
    private bool _buyInAwaited;
    private int _refusedBuyIns;

    // The round, when the seat was dealt into it: its two first cards and which it kept, each seat's chips left, bet, fold, cards
    // face up and raises, the street's bet, the pots of the streets over.
    private bool _dealt;
    private ImmutableArray<Card> _first = [];
    private Card? _hole;
    private readonly Dictionary<string, Seen> _seats = new(StringComparer.Ordinal);
    private long _maxBet;
    private long _pots;
    private int _street;
    private string? _turn;

    // The seats that have bet in the street being played, as its 803s told: not known after a resume.
    private readonly HashSet<string> _acted = new(StringComparer.Ordinal);

    // The choice of the card has a clock shorter than any move: the latest it goes, from the first look after the deal.
    private bool _resumed;
    private DateTimeOffset? _latestReveal;

    // Cards have just landed on the table: the client gives the turn when they are down, and no bet comes before.
    private bool _cardsLanding;
    private DateTimeOffset? _cardsDown;

    // The whole truth of the round, the last the table showed.
    private CardBotSight? _sight;

    // This choice or this turn's move: decided once, sent once.
    private CardBotIntent? _move;
    private bool _moveSent;
    private bool _answerAwaited;
    private string? _refusal;

    public bool InRound => _playing && _dealt;

    /// <summary>
    /// It is this seat's turn in the last street and every other seat that can still bet has acted in it: the turn may be the
    /// round's last (docs/THIET-KE-BOT-GAME-BAI.md §4.8, part E).
    /// </summary>
    public bool NearTheEnd =>
        InRound && _turn == _me && _street == Round.Streets && _acted.Count > 0
        && _seats.Where(seat => seat.Key != _me && !seat.Value.Folded && seat.Value.Remaining > 0).All(seat => _acted.Contains(seat.Key));

    public int RoundsPlayed { get; private set; }

    private long MyChips => _chips.GetValueOrDefault(_me);

    /// <summary>What the seat knows of the round on its turn: what its brain decides from.</summary>
    internal SeatMemory Memory()
    {
        var mine = _seats.GetValueOrDefault(_me);
        return new SeatMemory(
            _hole ?? throw new InvalidOperationException("A seat bets once it chose its card."),
            mine.UpCards,
            mine.Remaining,
            mine.StreetBet,
            _stake,
            _maxBet,
            _pots + _seats.Values.Sum(seat => seat.StreetBet),
            [.. _seats.Where(seat => seat.Key != _me).Select(seat => new Opponent(PlayerOf(seat.Key), seat.Value.Remaining, seat.Value.StreetBet, seat.Value.Folded, seat.Value.UpCards, seat.Value.Raises))],
            mine.Raises,
            rules);
    }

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
            case TableWire.BuyIn:
                if (Text(payload["uid"]) is { } bought && TryInteger(payload["m"], out var chips))
                {
                    _chips[bought] = chips;
                    if (bought == _me)
                    {
                        _wordSentAt = null;
                        _answerAwaited = false;
                        _buyInAwaited = false;
                    }
                }

                break;
            case TableWire.ReadyInvite:
                _invited = true;
                _readyEchoed = false;
                break;
            case TableWire.Ready:
                if (Text(payload["uid"]) == _me)
                {
                    _readyEchoed = true;
                    _answerAwaited = false;
                }

                break;
            case XiToWire.Deal:
                Deal(payload);
                break;
            case XiToWire.CardsRevealed:
                Revealed(payload);
                break;
            case XiToWire.Turn:
                Turned(payload);
                break;
            case XiToWire.Finish:
                Finished(payload);
                break;
            case TableWire.Error:
                if (_answerAwaited)
                {
                    _refusal = Text(payload["mgs"]) ?? "";
                    _answerAwaited = false;
                    _refusedBuyIns += _buyInAwaited ? 1 : 0;
                    _buyInAwaited = false;
                }

                break;
        }
    }

    public void See(CardBotSight sight) => _sight = sight;

    public CardBotIntent? Want(DateTimeOffset now)
    {
        if (InRound)
        {
            return _hole is null ? Choosing(now) : Betting(now);
        }

        if (_playing || (_wordSentAt is { } said && now - said < SayAgain))
        {
            return null;
        }

        // Fewer chips than a stake: buy — up to the most a sitting holds — before anything else.
        if (_stake > 0 && MyChips < _stake)
        {
            var amount = Math.Min(Math.Max(buyIn, _leastBuyIn), _mostBuyIn - MyChips);
            return amount > 0 && amount >= _leastBuyIn && _refusedBuyIns < MostRefusedBuyIns
                ? new CardBotIntent("buy-in", TableWire.BuyIn, new JsonObject { ["cmd"] = TableWire.BuyIn, ["m"] = amount }, CardBotPace.Word)
                : null;
        }

        return _invited && !_readyEchoed && _stake > 0
            ? new CardBotIntent("ready", TableWire.Ready, new JsonObject { ["cmd"] = TableWire.Ready }, CardBotPace.Word)
            : null;
    }

    public void Sent(CardBotIntent intent, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(intent);
        _answerAwaited = true;
        _buyInAwaited = intent.Command == TableWire.BuyIn;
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

    // The card to turn up, once, inside the client's bar: a plain choice, and one with a clock of its own.
    private CardBotIntent? Choosing(DateTimeOffset now)
    {
        if (_moveSent || _first.Length != XiToWire.DealtFirst)
        {
            return null;
        }

        // Back in a choice already running: how much of its clock is left is not told, so at once.
        _latestReveal ??= _resumed ? now : now + XiToClock.LatestReveal;
        if (_move is not null)
        {
            return _move;
        }

        var up = sees is not null ? SuperExpertBrain.Reveal(_first[0], _first[1], random) : brain.Reveal(_first[0], _first[1], random);
        _move = new CardBotIntent(
            "reveal:" + up.Code.ToString(CultureInfo.InvariantCulture),
            XiToWire.Reveal,
            new JsonObject { ["cmd"] = XiToWire.Reveal, ["cs"] = (long)up.Code },
            CardBotPace.Move,
            CardBotEffort.Easy,
            Latest: _latestReveal);
        return _move;
    }

    private CardBotIntent? Betting(DateTimeOffset now)
    {
        if (_turn != _me || _moveSent)
        {
            return null;
        }

        if (_cardsLanding)
        {
            _cardsDown ??= now + XiToClock.StreetAnimation;
            if (now < _cardsDown)
            {
                return null;
            }

            _cardsLanding = false;
            _cardsDown = null;
        }

        return _move ??= Decide();
    }

    private void Snapshot(JsonObject payload)
    {
        _stake = TryInteger(payload["b"], out var stake) ? stake : _stake;
        _leastBuyIn = TryInteger(payload["mMBI"], out var least) ? least : _leastBuyIn;
        _mostBuyIn = TryInteger(payload["MMBI"], out var most) ? most : _mostBuyIn;
        var playing = TryInteger(payload["gS"], out var phase) && phase == XiToWire.PlayingState;
        var resume = playing && TryInteger(payload["re"], out var again) && again == 1;
        var rows = (payload["ps"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        _readyEchoed = false;
        foreach (var row in rows)
        {
            if (Text(row["uid"]) is not { } uid)
            {
                continue;
            }

            _chips[uid] = TryInteger(row["m"], out var m) ? m : 0;
            if (uid == _me && IsTrue(row["r"]))
            {
                _readyEchoed = true;
            }
        }

        _playing = playing;
        if (resume && rows.Find(row => Text(row["uid"]) == _me) is { } mine && mine["cs"] is JsonArray cards)
        {
            Resumed(payload, rows, mine, Cards(cards));
        }
        else if (!playing)
        {
            // A waiting table: a seat that sat down is invited by its snapshot.
            _invited = true;
            EndRound(dealtIn: false);
        }
        else
        {
            // A round this seat watches.
            _dealt = false;
        }
    }

    // Back in a running round: its cards, every seat's chips, bet, fold and cards face up, the street's bet and the turn. Who
    // raised before the resume is not told: a resumed seat reads nobody's raises — it knows less, never more.
    private void Resumed(JsonObject payload, List<JsonObject> rows, JsonObject mine, Card[] cards)
    {
        _dealt = true;
        _resumed = true;
        _hole = TryInteger(mine["fc"], out var hole) && Card.IsOfDeck(hole) ? new Card((int)hole) : null;
        _first = _hole is null ? [.. cards] : [];
        ImmutableArray<Card> up = _hole is null ? [] : [.. cards.Skip(1)];
        _seats.Clear();
        _acted.Clear();
        _turn = null;
        foreach (var row in rows.Where(row => IsTrue(row["pi"])))
        {
            var uid = Text(row["uid"])!;
            TryInteger(row["m"], out var left);
            TryInteger(row["cb"], out var bet);
            TryInteger(row["pS"], out var status);
            _seats[uid] = new Seen(left, bet, status == Folded, uid == _me ? up : [.. Cards(row["cs"] as JsonArray)], 0);
            if (status == (long)XiToSeatStatus.ToAct)
            {
                _turn = uid;
            }
        }

        _maxBet = TryInteger(payload["mb"], out var maxBet) ? maxBet : _stake;
        _pots = PotsIn(payload);
        _street = Math.Max(1, up.Length);
        _cardsLanding = false;
        _cardsDown = null;
        _latestReveal = null;
        NewTurn();
    }

    private void Deal(JsonObject payload)
    {
        _playing = true;
        _invited = false;
        _readyEchoed = false;
        _wordSentAt = null;
        _answerAwaited = false;
        _first = [.. Cards(payload["cs"] as JsonArray)];
        _dealt = _first.Length == XiToWire.DealtFirst;
        _hole = null;
        _seats.Clear();
        foreach (var uid in (payload["lpi"] as JsonArray ?? []).Select(Text).OfType<string>())
        {
            // Every seat dealt in has put the ante in: the first street's bet.
            _seats[uid] = new Seen(_chips.GetValueOrDefault(uid) - _stake, _stake, false, [], 0);
        }

        _maxBet = _stake;
        _pots = 0;
        _street = 1;
        _turn = null;
        _resumed = false;
        _latestReveal = null;
        _cardsLanding = false;
        _cardsDown = null;
        _acted.Clear();
        NewTurn();
    }

    // Every seat's card, turned at once: mine leaves the other as my hole card; tP bets first, or nobody when none can.
    private void Revealed(JsonObject payload)
    {
        var rows = (payload["ps"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        if (payload["tP"] is JsonObject first)
        {
            rows.Add(first);
        }

        foreach (var row in rows)
        {
            if (Text(row["uid"]) is not { } uid || !_seats.TryGetValue(uid, out var seat) || !TryInteger(row["cs"], out var code) || !Card.IsOfDeck(code))
            {
                continue;
            }

            var up = new Card((int)code);
            _seats[uid] = seat with { UpCards = [up] };
            if (uid == _me && _first.Length == XiToWire.DealtFirst)
            {
                _hole = _first[0] == up ? _first[1] : _first[0];
            }
        }

        _turn = payload["tP"] is JsonObject next ? Text(next["uid"]) : null;
        _cardsLanding = true;
        _cardsDown = null;
        _answerAwaited = false;
        NewTurn();
    }

    private void Turned(JsonObject payload)
    {
        _playing = true;
        if (payload["fP"] is JsonObject moved && Text(moved["uid"]) is { } uid && _seats.TryGetValue(uid, out var seat))
        {
            _acted.Add(uid);
            var bet = TryInteger(moved["cb"], out var cb) ? cb : seat.StreetBet;
            _seats[uid] = seat with
            {
                Remaining = TryInteger(moved["m"], out var m) ? m : seat.Remaining,
                StreetBet = bet,
                Folded = TryInteger(moved["pS"], out var status) && status == Folded,
                Raises = seat.Raises + (bet > _maxBet ? 1 : 0),
            };
        }

        if (TryInteger(payload["mb"], out var maxBet))
        {
            _maxBet = maxBet;
        }

        if (payload["ps"] is JsonArray street)
        {
            // A street's end: its bets are in the pots, each seat still in has its new card face up.
            foreach (var key in _seats.Keys.ToArray())
            {
                _seats[key] = _seats[key] with { StreetBet = 0 };
            }

            foreach (var row in street.OfType<JsonObject>())
            {
                if (Text(row["uid"]) is { } still && _seats.TryGetValue(still, out var known))
                {
                    _seats[still] = known with
                    {
                        Remaining = TryInteger(row["m"], out var left) ? left : known.Remaining,
                        UpCards = [.. Cards(row["cs"] as JsonArray)],
                    };
                }
            }

            _pots = PotsIn(payload);
            _street++;
            _acted.Clear();
            _cardsLanding = true;
            _cardsDown = null;
        }

        _turn = payload["tP"] is JsonObject next ? Text(next["uid"]) : null;
        _answerAwaited = false;
        NewTurn();
    }

    private void Finished(JsonObject payload)
    {
        foreach (var row in (payload["ps"] as JsonArray ?? []).OfType<JsonObject>().Append(payload["fP"] as JsonObject ?? new JsonObject()))
        {
            if (Text(row["uid"]) is { } uid && TryInteger(row["m"], out var chips))
            {
                _chips[uid] = chips;
            }
        }

        EndRound(dealtIn: _dealt);
    }

    private void EndRound(bool dealtIn)
    {
        if (dealtIn)
        {
            RoundsPlayed++;
        }

        _playing = false;
        _dealt = false;
        _first = [];
        _hole = null;
        _seats.Clear();
        _turn = null;
        _street = 0;
        _pots = 0;
        _acted.Clear();
        _resumed = false;
        _latestReveal = null;
        _cardsLanding = false;
        _cardsDown = null;
        _answerAwaited = false;
        _wordSentAt = null;
        NewTurn();
    }

    private void NewTurn()
    {
        _move = null;
        _moveSent = false;
    }

    private CardBotIntent Decide()
    {
        var memory = Memory();
        var move = sees is not null && _sight is { } sight && HandsOf(sight) is { } hands
            ? sees.Decide(memory, hands, sight.Give ? RoundIntent.Give : RoundIntent.Win, random)
            : brain.Decide(memory, random);

        // A free check is little, a bet to answer more, the size of a raise a real decision.
        return move.Kind switch
        {
            MoveKind.Raise => Intent("raise:" + move.Extra.ToString(CultureInfo.InvariantCulture), XiToWire.Raise, new JsonObject { ["cmd"] = XiToWire.Raise, ["b"] = move.Extra }, CardBotEffort.Hard),
            MoveKind.Call => Intent("call", XiToWire.Call, new JsonObject { ["cmd"] = XiToWire.Call }, CardBotEffort.Usual),
            MoveKind.Fold => Intent("fold", XiToWire.Fold, new JsonObject { ["cmd"] = XiToWire.Fold }, CardBotEffort.Usual),
            _ => Intent("check", XiToWire.Check, new JsonObject { ["cmd"] = XiToWire.Check }, CardBotEffort.Easy),
        };
    }

    // Every other seat's cards as the truth shows them, by player — or null when the truth does not fit what the seat's own frames
    // say: a seat of the round with no view, a card face up that differs. In a seat's view its own row alone names its hole card (fc).
    private Dictionary<long, SeenHand>? HandsOf(CardBotSight sight)
    {
        var hands = new Dictionary<string, Card[]>(StringComparer.Ordinal);
        foreach (var view in sight.Frames())
        {
            foreach (var row in (view[1]?["ps"] as JsonArray ?? []).OfType<JsonObject>())
            {
                if (Text(row["uid"]) is { } uid && row["fc"] is not null && row["cs"] is JsonArray cards)
                {
                    hands[uid] = Cards(cards);
                }
            }
        }

        if (!hands.TryGetValue(_me, out var own) || own.Length == 0 || own[0] != _hole || !own.Skip(1).SequenceEqual(_seats[_me].UpCards))
        {
            return null;
        }

        var seen = new Dictionary<long, SeenHand>(_seats.Count);
        foreach (var (uid, seat) in _seats.Where(seat => seat.Key != _me))
        {
            if (!hands.TryGetValue(uid, out var held) || !held.Skip(1).SequenceEqual(seat.UpCards))
            {
                return null;
            }

            seen[PlayerOf(uid)] = new SeenHand([.. held], !sight.IsBot(PlayerOf(uid)));
        }

        return seen;
    }

    private static CardBotIntent Intent(string key, long command, JsonObject body, CardBotEffort effort) => new(key, command, body, CardBotPace.Move, effort);

    // Every pot's whole amount: what the streets over left in them.
    private static long PotsIn(JsonObject payload) =>
        (payload["pots"] as JsonArray ?? []).OfType<JsonObject>().Sum(pot => TryInteger(pot["m"], out var amount) ? amount : 0);

    private static Card[] Cards(JsonArray? codes) =>
        [.. (codes ?? []).Select(node => TryInteger(node, out var code) && Card.IsOfDeck(code) ? new Card((int)code) : (Card?)null).OfType<Card>()];

    private static long PlayerOf(string uid) =>
        long.TryParse(uid, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0;

    private static bool TryInteger(JsonNode? node, out long value)
    {
        value = 0;
        return node is JsonValue number && number.TryGetValue(out value);
    }

    private static string? Text(JsonNode? node) => node is JsonValue text && text.TryGetValue(out string? value) ? value : null;

    private static bool IsTrue(JsonNode? node) => node?.GetValueKind() == JsonValueKind.True;

    /// <summary>A seat of the round, as its frames told.</summary>
    private readonly record struct Seen(long Remaining, long StreetBet, bool Folded, ImmutableArray<Card> UpCards, int Raises);
}
