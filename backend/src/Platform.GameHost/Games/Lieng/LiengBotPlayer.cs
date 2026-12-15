using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.Lieng;
using Platform.GameHost.CardBots;
using Platform.Protocol.Lieng;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Games.Lieng;

/// <summary>
/// ONE Liêng bot at ONE table, made of the frames its seat is told and nothing else — the frames a client reads
/// (docs/HOP-DONG-LIENG.md): the table, every seat's chips, the buy-in's bounds (202); a seat's chips after a buy-in (699);
/// the invitation to say "ready" (204); its own three cards and who was dealt in (700); the betting's start and every move,
/// with the table's bet (701); cards shown (709); the round's end and each seat's chips after it (702); a refusal (1). It
/// buys its chips when it has fewer than a stake — the director's amount, within the table's bounds — says "ready" when it
/// is invited and has chips, and on its turn bets what its brain says, once.
/// <para>
/// Its bets come from the super-expert, on the whole truth its table shows it (<see cref="See"/>; docs/THIET-KE-BOT-GAME-BAI.md
/// §4.9): every hand, and whether the round is one to give away. Without a truth that fits what its frames say — one the seat's
/// queue dropped — it decides as a seat that sees its own hand (<paramref name="brain"/>).
/// </para>
/// </summary>
/// <param name="rules">The rules of the bot's version: how many betting rounds a round has, so that it knows which is the last.</param>
/// <param name="buyIn">The chips it buys when it sits down, and again when it runs short.</param>
internal sealed class LiengBotPlayer(long playerId, LiengRuleSet rules, ISeatBrain brain, IShuffleSource random, long buyIn, SuperExpertBrain? sees = null) : ICardBotPlayer
{
    // pS of a move (LiengSeatStatus): 1 a fold.
    private const long Folded = (long)LiengSeatStatus.Fold;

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

    // The round, when the seat was dealt into it: each seat's chips at the deal, bet, fold and shown cards, and the moves of
    // it that put the table's bet up (a 701 whose cb is above the bet before it) — what the expert reads the table by.
    private bool _dealt;
    private Hand? _hand;
    private readonly Dictionary<string, (long Chips, long Bet, bool Folded, ImmutableArray<Card> Shown, int Raises)> _seats = new(StringComparer.Ordinal);
    private long _maxBet;
    private string? _turn;
    private int _raises;

    // The seats that have bet, called, checked or folded in the betting round, as its 701 told: not known after a resume.
    private readonly HashSet<string> _acted = new(StringComparer.Ordinal);

    // The betting round the 701s are of, from 1: null when the seat cannot know it — back in a round of more than one betting round,
    // whose snapshot does not tell it.
    private int? _bettingRound;

    // The whole truth of the round, the last the table showed.
    private CardBotSight? _sight;

    // This turn's move: decided once, sent once.
    private CardBotIntent? _move;
    private bool _moveSent;
    private bool _answerAwaited;
    private string? _refusal;

    public bool InRound => _playing && _dealt;

    /// <summary>
    /// It is this seat's turn in the round's last betting round and every other seat still in the round has acted once at least in
    /// it: the turn may be the betting's last (docs/THIET-KE-BOT-GAME-BAI.md §4.7, part E) — once every seat has acted, the betting
    /// may close with no turn left. In an earlier betting round it closes into the next one, never into the end.
    /// </summary>
    public bool NearTheEnd =>
        InRound && _bettingRound == rules.BettingRounds && _turn == _me && _acted.Count > 0
        && _seats.Where(seat => seat.Key != _me && !seat.Value.Folded).All(seat => _acted.Contains(seat.Key));

    /// <summary>The rules of the bot's version.</summary>
    internal LiengRuleSet Rules => rules;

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
            case LiengWire.Deal:
                Deal(payload);
                break;
            case LiengWire.Turn:
                Turned(payload);
                break;
            case LiengWire.Show:
                if (Text(payload["uid"]) is { } showing && _seats.TryGetValue(showing, out var seat))
                {
                    _seats[showing] = seat with { Shown = seat.Shown.AddRange(Cards(payload["cs"] as JsonArray)) };
                }

                break;
            case LiengWire.Finish:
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
            return _turn == _me && !_moveSent && _hand is not null ? _move ??= Decide() : null;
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
            _raises += intent.Command == LiengWire.Raise ? 1 : 0;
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
        var playing = TryInteger(payload["gS"], out var phase) && phase == LiengWire.PlayingState;
        // re is 1 on Sunwin's wire and true on the generation-B wire (TableFrames.ResumeMark).
        var resume = playing && ((TryInteger(payload["re"], out var again) && again == 1) || IsTrue(payload["re"]));
        var rows = (payload["ps"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        _readyEchoed = false;
        foreach (var row in rows)
        {
            if (Text(row["uid"]) is not { } uid)
            {
                continue;
            }

            var chips = TryInteger(row["m"], out var m) ? m : 0;
            var bet = TryInteger(row["cb"], out var cb) ? cb : 0;
            _chips[uid] = playing && IsTrue(row["pi"]) ? chips + bet : chips;
            if (uid == _me && IsTrue(row["r"]))
            {
                _readyEchoed = true;
            }
        }

        _playing = playing;
        if (resume && rows.Find(row => Text(row["uid"]) == _me) is { } mine && mine["cs"] is JsonArray cards && Cards(cards) is { Length: Hand.Size } hand)
        {
            // Back in a running round: its cards, every seat's chips, bet, fold and shown cards, the table's bet and the turn.
            _dealt = true;
            _hand = new Hand(hand);
            _seats.Clear();
            _acted.Clear();
            foreach (var row in rows.Where(row => IsTrue(row["pi"])))
            {
                var uid = Text(row["uid"])!;
                var bet = TryInteger(row["cb"], out var cb) ? cb : 0;
                // Who raised before the resume is not told: a resumed seat reads nobody's raises — it knows less, never more.
                _seats[uid] = (_chips[uid], bet, TryInteger(row["pS"], out var status) && status == Folded, [.. Cards(row["fc"] as JsonArray)], 0);
                if (TryInteger(row["pS"], out var acting) && acting == (long)LiengSeatStatus.ToAct)
                {
                    _turn = uid;
                }
            }

            _maxBet = TryInteger(payload["mb"], out var maxBet) ? maxBet : _stake;
            _bettingRound = rules.BettingRounds == 1 ? 1 : null;
            NewTurn();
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
        _dealt = cards.Length == Hand.Size;
        _hand = _dealt ? new Hand(cards) : null;
        _seats.Clear();
        foreach (var uid in (payload["lpi"] as JsonArray ?? []).Select(Text).OfType<string>())
        {
            // Every seat dealt in has put the ante in.
            _seats[uid] = (_chips.GetValueOrDefault(uid), _stake, false, [], 0);
        }

        _maxBet = _stake;
        _turn = null;
        _raises = 0;
        _acted.Clear();
        _bettingRound = 1;
        NewTurn();
    }

    private void Turned(JsonObject payload)
    {
        _playing = true;
        if (payload["fP"] is JsonObject moved && Text(moved["uid"]) is { } uid && _seats.TryGetValue(uid, out var seat))
        {
            _acted.Add(uid);
            var bet = TryInteger(moved["cb"], out var cb) ? cb : seat.Bet;
            var left = TryInteger(moved["m"], out var m) ? m : seat.Chips - bet;
            _seats[uid] = seat with
            {
                Chips = bet + left,
                Bet = bet,
                Folded = TryInteger(moved["pS"], out var status) && status == Folded,
                Raises = seat.Raises + (bet > _maxBet ? 1 : 0),
            };
        }

        if (TryInteger(payload["mb"], out var maxBet))
        {
            _maxBet = maxBet;
        }

        _turn = payload["tP"] is JsonObject next ? Text(next["uid"]) : null;

        // A seat that acted in this betting round and has the table's bet is in turn again only once the next one opened: the move
        // that closes a betting round is told by ONE 701 that names the next one's opener (Games.Lieng, T6). Every seat acts afresh.
        if (_bettingRound is { } bettingRound && bettingRound < rules.BettingRounds
            && _turn is { } turn && _acted.Contains(turn) && _seats.TryGetValue(turn, out var turning) && turning.Bet == _maxBet)
        {
            _acted.Clear();
            _bettingRound = bettingRound + 1;
        }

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
        _hand = null;
        _seats.Clear();
        _turn = null;
        _raises = 0;
        _acted.Clear();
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
        var mine = _seats.GetValueOrDefault(_me);
        var opponents = _seats.Where(seat => seat.Key != _me)
            .Select(seat => new Opponent(PlayerOf(seat.Key), seat.Value.Chips, seat.Value.Bet, seat.Value.Folded, seat.Value.Shown, seat.Value.Raises))
            .ToImmutableArray();
        var memory = new SeatMemory(_hand!, mine.Chips, mine.Bet, _stake, _maxBet, opponents, _raises);
        var move = sees is not null && _sight is { } sight && HandsOf(sight) is { } hands
            ? sees.Decide(memory, hands, sight.Give ? RoundIntent.Give : RoundIntent.Win, random)
            : brain.Decide(memory, random);
        // A free check is little, a bet to answer more, the size of a raise a real decision.
        return move.Kind switch
        {
            MoveKind.Raise => Intent("raise:" + move.Extra.ToString(CultureInfo.InvariantCulture), LiengWire.Raise, new JsonObject { ["cmd"] = LiengWire.Raise, ["b"] = move.Extra }, CardBotEffort.Hard),
            MoveKind.Call => Intent("call", LiengWire.Call, new JsonObject { ["cmd"] = LiengWire.Call }, CardBotEffort.Usual),
            MoveKind.Fold => Intent("fold", LiengWire.Fold, new JsonObject { ["cmd"] = LiengWire.Fold }, CardBotEffort.Usual),
            _ => Intent("check", LiengWire.Check, new JsonObject { ["cmd"] = LiengWire.Check }, CardBotEffort.Easy),
        };
    }

    // Every other seat's cards as the truth shows them, by player — or null when the truth does not fit what the seat's own frames
    // say: a seat of the round with no view, its own hand that differs.
    private Dictionary<long, SeenHand>? HandsOf(CardBotSight sight)
    {
        var hands = new Dictionary<string, Card[]>(StringComparer.Ordinal);
        foreach (var view in sight.Frames())
        {
            foreach (var row in (view[1]?["ps"] as JsonArray ?? []).OfType<JsonObject>())
            {
                if (Text(row["uid"]) is { } uid && row["cs"] is JsonArray cards && Cards(cards) is { Length: Hand.Size } held)
                {
                    hands[uid] = held;
                }
            }
        }

        if (_hand is null || !hands.TryGetValue(_me, out var own) || !own.Order().SequenceEqual(_hand.Cards.Order()))
        {
            return null;
        }

        var seen = new Dictionary<long, SeenHand>(_seats.Count);
        foreach (var uid in _seats.Keys.Where(uid => uid != _me))
        {
            if (!hands.TryGetValue(uid, out var held))
            {
                return null;
            }

            seen[PlayerOf(uid)] = new SeenHand(new Hand(held), !sight.IsBot(PlayerOf(uid)));
        }

        return seen;
    }

    private static CardBotIntent Intent(string key, long command, JsonObject body, CardBotEffort effort) => new(key, command, body, CardBotPace.Move, effort);

    private static Card[] Cards(JsonArray? codes) =>
        [.. (codes ?? []).Select(node => TryInteger(node, out var code) && code is >= 0 and < LiengWire.DeckSize ? new Card((int)code) : (Card?)null).OfType<Card>()];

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
