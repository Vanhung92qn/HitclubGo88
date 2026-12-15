using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.Poker;
using Platform.GameHost.CardBots;
using Platform.Protocol.Poker;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Games.Poker;

/// <summary>
/// ONE Poker bot at ONE table, made of the frames its seat is told and nothing else — the frames a client reads (docs/HOP-DONG-POKER.md):
/// the table, every seat's chips, the buy-in's bounds (202); a seat's chips after a buy-in (699); the invitation to say "ready" (204); its
/// own hole, who was dealt in and the blinds (750); every move, with the street's bet (751); a new street, the board and the pots (753); the
/// round's end and each seat's chips after it (752); a refusal (1). It buys its chips when it has fewer than a big blind — below that a seat
/// is not dealt — says "ready" when it is invited and has chips, and on its turn bets what its brain says, once, after the page has
/// shown the cards a street turned. It reads both wires (docs/cong/go88/HOP-DONG-POKER.md): the generation-B pots counted from 1 sum as
/// Sunwin's, a <c>tP</c> or <c>fP</c> of <c>{uid:""}</c> names nobody, and <c>iw</c> is not read.
/// <para>
/// Its bets come from the super-expert, on the whole truth its table shows it (<see cref="See"/>; docs/THIET-KE-BOT-GAME-BAI.md §4.9): every
/// hole, and whether the round is one to give away. Without a truth that fits what its frames say — one the seat's queue dropped — it
/// decides as a seat that sees its own hole (<paramref name="brain"/>).
/// </para>
/// </summary>
/// <param name="buyIn">The chips it buys when it sits down, and again when it runs short.</param>
internal sealed class PokerBotPlayer(long playerId, ISeatBrain brain, IShuffleSource random, long buyIn, SuperExpertBrain? sees = null) : ICardBotPlayer
{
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

    // The round, when the seat was dealt into it.
    private bool _dealt;
    private Hole? _hole;
    private readonly Dictionary<string, SeatInRound> _seats = new(StringComparer.Ordinal);
    private ImmutableArray<Card> _board = [];
    private long _maxBet;
    private long _gathered;
    private string? _turn;
    private int _streetRaises;

    // The whole truth of the round, the last the table showed.
    private CardBotSight? _sight;

    // This turn's move: decided once, sent once — and not before the page has turned the cards of the street.
    private TimeSpan _toShow;
    private DateTimeOffset? _shownAt;
    private CardBotIntent? _move;
    private bool _moveSent;
    private bool _answerAwaited;
    private string? _refusal;

    public bool InRound => _playing && _dealt;

    /// <summary>
    /// It is this seat's turn on the river and every other seat that can still bet has moved on it: the turn may be the round's last
    /// (docs/THIET-KE-BOT-GAME-BAI.md §4.8, part E).
    /// </summary>
    public bool NearTheEnd =>
        InRound && _turn == _me && _board.Length == PokerWire.BoardSize
        && _seats.Where(seat => seat.Key != _me && !seat.Value.Folded && seat.Value.Remaining > 0).All(seat => seat.Value.Acted);

    public int RoundsPlayed { get; private set; }

    private long MyChips => _chips.GetValueOrDefault(_me);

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
            case PokerWire.Deal:
                Deal(payload);
                break;
            case PokerWire.Turn:
                Moved(payload["fP"] as JsonObject);
                NextTurn(payload);
                break;
            case PokerWire.NewStreet:
                Moved(payload["fP"] as JsonObject);
                NewStreet(payload);
                break;
            case PokerWire.Finish:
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
            if (_turn != _me || _moveSent || _hole is null)
            {
                return null;
            }

            // The turn begins once the page has turned the street's cards; what the bot thinks over starts there.
            _shownAt ??= now + _toShow;
            return now < _shownAt ? null : _move ??= Decide();
        }

        if (_playing || (_wordSentAt is { } said && now - said < SayAgain))
        {
            return null;
        }

        // Fewer chips than a big blind are dealt no cards: buy — up to the most a sitting holds — before anything else.
        if (_stake > 0 && MyChips < _stake * RoundSetup.BigBlindStakes)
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
            _streetRaises += intent.Command == PokerWire.Raise ? 1 : 0;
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
        _stake = TryInteger(payload["b"], out var stake) ? stake : _stake;
        _leastBuyIn = TryInteger(payload["mMBI"], out var least) ? least : _leastBuyIn;
        _mostBuyIn = TryInteger(payload["MMBI"], out var most) ? most : _mostBuyIn;
        var playing = TryInteger(payload["gS"], out var phase) && phase == PokerWire.PlayingState;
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
        if (resume && rows.Find(row => Text(row["uid"]) == _me) is { } mine && Cards(mine["cs"] as JsonArray) is { Length: PokerWire.HoleSize } hole)
        {
            // Back in a running round: its hole, the board and the pots, each seat's chips left, its bet of the street and its state.
            // How a seat bet before the resume is not told: a resumed seat reads nobody's raises — it knows less, never more.
            _dealt = true;
            _hole = new Hole(hole[0], hole[1]);
            _board = [.. Cards(payload["cmc"] as JsonArray)];
            _gathered = PotsIn(payload);
            _maxBet = TryInteger(payload["mb"], out var maxBet) ? maxBet : 0;
            _turn = null;
            _seats.Clear();
            foreach (var row in rows.Where(row => IsTrue(row["pi"])))
            {
                var uid = Text(row["uid"])!;
                var status = TryInteger(row["pS"], out var state) ? state : 0;
                _seats[uid] = new SeatInRound(_chips[uid], TryInteger(row["cb"], out var cb) ? cb : 0, status == (long)PokerSeatStatus.Fold);
                if (status == (long)PokerSeatStatus.ToAct)
                {
                    _turn = uid;
                }
            }

            _streetRaises = 0;
            NewTurn(TimeSpan.Zero);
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

    private void Deal(JsonObject payload)
    {
        _playing = true;
        _invited = false;
        _readyEchoed = false;
        _wordSentAt = null;
        _answerAwaited = false;
        var cards = Cards(payload["cs"] as JsonArray);
        _dealt = cards.Length == PokerWire.HoleSize;
        _hole = _dealt ? new Hole(cards[0], cards[1]) : null;
        _board = [];
        _gathered = 0;
        _maxBet = _stake * RoundSetup.BigBlindStakes;
        _streetRaises = 0;
        var smallBlind = Text((payload["sb"] as JsonObject)?["uid"]);
        var bigBlind = Text((payload["bb"] as JsonObject)?["uid"]);
        _seats.Clear();
        foreach (var uid in (payload["lpi"] as JsonArray ?? []).Select(Text).OfType<string>())
        {
            // The client takes the blinds off its chips itself: all it has, when it has less.
            var chips = _chips.GetValueOrDefault(uid);
            var blind = uid == bigBlind ? Math.Min(_maxBet, chips) : uid == smallBlind ? Math.Min(_stake, chips) : 0;
            _seats[uid] = new SeatInRound(chips - blind, blind, Folded: false);
        }

        _turn = TurnOf(payload);
        NewTurn(TimeSpan.Zero);
    }

    // A seat's move, as every seat sees it: a bet of the street above the street's is a raise of the betting, a bet below or at it that
    // put chips in follows one — the blind itself asks for no reading before the flop.
    private void Moved(JsonObject? move)
    {
        if (move is null || Text(move["uid"]) is not { } uid || !_seats.TryGetValue(uid, out var seat))
        {
            return;
        }

        var bet = TryInteger(move["cb"], out var cb) ? cb : seat.StreetBet;
        var left = TryInteger(move["m"], out var m) ? m : seat.Remaining;
        var status = TryInteger(move["pS"], out var state) ? state : 0;
        var raised = bet > _maxBet;
        var followedABet = !raised && bet > seat.StreetBet && _maxBet > (_board.IsEmpty ? _stake * RoundSetup.BigBlindStakes : 0);
        _seats[uid] = seat with
        {
            Remaining = left,
            StreetBet = bet,
            Folded = status == (long)PokerSeatStatus.Fold,
            PreflopRaises = seat.PreflopRaises + (raised && _board.IsEmpty ? 1 : 0),
            LaterRaises = seat.LaterRaises + (raised && !_board.IsEmpty ? 1 : 0),
            CalledABet = seat.CalledABet || followedABet,
            Acted = true,
        };
        _maxBet = Math.Max(_maxBet, bet);
    }

    private void NextTurn(JsonObject payload)
    {
        _playing = true;
        if (TryInteger(payload["mb"], out var maxBet))
        {
            _maxBet = maxBet;
        }

        _turn = TurnOf(payload);
        _answerAwaited = false;
        NewTurn(TimeSpan.Zero);
    }

    private void NewStreet(JsonObject payload)
    {
        _playing = true;
        var before = _board.Length;
        _board = [.. Cards(payload["cmc"] as JsonArray)];
        _gathered = PotsIn(payload);
        _maxBet = 0;
        _streetRaises = 0;
        foreach (var uid in _seats.Keys.ToList())
        {
            _seats[uid] = _seats[uid] with { StreetBet = 0, Acted = false };
        }

        _turn = TurnOf(payload);
        _answerAwaited = false;
        NewTurn(_board.Length - before >= PokerWire.FlopSize ? PokerClock.Flop : PokerClock.OneCard);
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
        _hole = null;
        _board = [];
        _seats.Clear();
        _turn = null;
        _streetRaises = 0;
        _answerAwaited = false;
        _wordSentAt = null;
        NewTurn(TimeSpan.Zero);
    }

    private void NewTurn(TimeSpan toShow)
    {
        _toShow = toShow;
        _shownAt = null;
        _move = null;
        _moveSent = false;
    }

    private CardBotIntent Decide()
    {
        var mine = _seats.GetValueOrDefault(_me);
        var opponents = _seats.Where(seat => seat.Key != _me)
            .Select(seat => new Opponent(
                PlayerOf(seat.Key), seat.Value.Remaining, seat.Value.StreetBet, seat.Value.Folded, seat.Value.PreflopRaises, seat.Value.LaterRaises, seat.Value.CalledABet, seat.Value.Acted))
            .ToImmutableArray();
        var memory = new SeatMemory(_hole!.Value, _board, mine.Remaining, mine.StreetBet, _stake, _maxBet, _gathered, opponents, _streetRaises);
        var move = sees is not null && _sight is { } sight && HolesOf(sight) is { } holes
            ? sees.Decide(memory, holes, sight.Give ? RoundIntent.Give : RoundIntent.Win, random)
            : brain.Decide(memory, random);

        // A free check is little, a bet to answer more, the size of a raise or a call of much of the pot a real decision.
        return move.Kind switch
        {
            MoveKind.Raise => Intent("raise:" + move.Extra.ToString(CultureInfo.InvariantCulture), PokerWire.Raise, new JsonObject { ["cmd"] = PokerWire.Raise, ["b"] = move.Extra }, CardBotEffort.Hard),
            MoveKind.Call => Intent("call", PokerWire.Call, new JsonObject { ["cmd"] = PokerWire.Call }, memory.ToCall * 2 >= memory.Pot ? CardBotEffort.Hard : CardBotEffort.Usual),
            MoveKind.Fold => Intent("fold", PokerWire.Fold, new JsonObject { ["cmd"] = PokerWire.Fold }, CardBotEffort.Usual),
            _ => Intent("check", PokerWire.Check, new JsonObject { ["cmd"] = PokerWire.Check }, CardBotEffort.Easy),
        };
    }

    // Every other seat's hole as the truth shows it, by player — or null when the truth does not fit what the seat's own frames say: a
    // seat of the round with no view, its own hole that differs.
    private Dictionary<long, SeenHole>? HolesOf(CardBotSight sight)
    {
        var holes = new Dictionary<string, Card[]>(StringComparer.Ordinal);
        foreach (var view in sight.Frames())
        {
            foreach (var row in (view[1]?["ps"] as JsonArray ?? []).OfType<JsonObject>())
            {
                if (Text(row["uid"]) is { } uid && row["cs"] is JsonArray cards && Cards(cards) is { Length: PokerWire.HoleSize } held)
                {
                    holes[uid] = held;
                }
            }
        }

        if (_hole is not { } hole || !holes.TryGetValue(_me, out var own) || !own.Select(card => card.Code).Order().SequenceEqual(hole.Cards.Select(card => card.Code).Order()))
        {
            return null;
        }

        var seen = new Dictionary<long, SeenHole>(_seats.Count);
        foreach (var uid in _seats.Keys.Where(uid => uid != _me))
        {
            if (!holes.TryGetValue(uid, out var held))
            {
                return null;
            }

            seen[PlayerOf(uid)] = new SeenHole(new Hole(held[0], held[1]), !sight.IsBot(PlayerOf(uid)));
        }

        return seen;
    }

    private static CardBotIntent Intent(string key, long command, JsonObject body, CardBotEffort effort) => new(key, command, body, CardBotPace.Move, effort);

    // Who holds the turn a 750, 751 or 753 gives: nobody when tP is not told (Sunwin's wire) or names nobody — the generation-B
    // wire's {uid:""} while the board runs out (docs/cong/go88/HOP-DONG-POKER.md §6, §8). Either way the turn of before is over.
    private static string? TurnOf(JsonObject payload) =>
        payload["tP"] is JsonObject turn && Text(turn["uid"]) is { Length: > 0 } uid ? uid : null;

    private static long PotsIn(JsonObject payload) =>
        (payload["pots"] as JsonArray ?? []).OfType<JsonObject>().Sum(pot => TryInteger(pot["m"], out var amount) ? amount : 0);

    private static Card[] Cards(JsonArray? codes) =>
        [.. (codes ?? []).Select(node => TryInteger(node, out var code) && code is >= 0 and < PokerWire.DeckSize ? new Card((int)code) : (Card?)null).OfType<Card>()];

    private static long PlayerOf(string uid) =>
        long.TryParse(uid, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0;

    private static bool TryInteger(JsonNode? node, out long value)
    {
        value = 0;
        return node is JsonValue number && number.TryGetValue(out value);
    }

    private static string? Text(JsonNode? node) => node is JsonValue text && text.TryGetValue(out string? value) ? value : null;

    private static bool IsTrue(JsonNode? node) => node?.GetValueKind() == JsonValueKind.True;

    private readonly record struct SeatInRound(long Remaining, long StreetBet, bool Folded, int PreflopRaises = 0, int LaterRaises = 0, bool CalledABet = false, bool Acted = false);
}
