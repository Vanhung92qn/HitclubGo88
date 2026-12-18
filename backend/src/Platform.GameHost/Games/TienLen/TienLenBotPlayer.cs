using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.TienLen;
using Platform.GameHost.CardBots;
using Platform.Protocol.Tables;
using Platform.Protocol.TienLen;

namespace Platform.GameHost.Games.TienLen;

/// <summary>
/// ONE Tiến Lên bot at ONE table, made of the frames its seat is told and nothing else — the frames a client reads
/// (docs/HOP-DONG-TIEN-LEN.md): who sits, who owns the table and who said "ready" (202, 200, 203, 5); its own hand (250, or
/// the 202 of a resume); every play and pass, and whose turn it is (251); the round's end (252); a refusal (1). From them it
/// keeps what its seat knows of the round (<see cref="SeatMemory"/>) and asks its brain for a move on its turn, once. Between
/// two rounds it says "ready" — or, owning the table, starts once every other seat is ready (at once at a full table, else
/// after an owner's wait: <see cref="CardBotOwnerPatience"/>), as the client's owner does: the same cmd 5 (the table's start
/// policy, <c>StartPolicy.OwnerStarts</c>).
/// <para>
/// A round played until every place is taken (Miền Nam, <see cref="RoundEnding.AllPlaced"/>) marks every 251 with whether a free
/// trick follows it (<c>nR</c>, StakeMultiplesFrames.MarkTrick): the bot opens the trick on it and counts no pass — once a seat is
/// out, the passes of the seats still playing are not "everybody else". A seat that plays its last card takes the next place,
/// and once one has, every seat still holding thirteen is knocked out: the counts tell both.
/// </para>
/// <para>
/// Its moves come from the super-expert, on the whole truth its table shows it (<see cref="See"/>; docs/THIET-KE-BOT-GAME-BAI.md
/// §4.9): every hand, and whether the round is one to give away. Without a truth that fits what its frames say — one the
/// seat's queue dropped — it decides as a seat that sees its own hand (<paramref name="brain"/>).
/// </para>
/// </summary>
/// <param name="rules">The rules of the table's rounds: what a chop of the table costs, and what may lead.</param>
internal sealed class TienLenBotPlayer(long playerId, TienLenRules rules, ISeatBrain brain, IShuffleSource random, SuperExpertBrain? sees = null) : ICardBotPlayer
{
    // fP.pS of a 251 (TienLenFrames): 1 a play, 2 a pass.
    private const long PlayedCards = 1;
    private const long PassedTurn = 2;

    // A "ready" or a start the table did not echo is said again after this.
    private static readonly TimeSpan SayAgain = TimeSpan.FromSeconds(3);

    // A seat dealt in that holds this many cards or fewer: the round is in its last tricks (docs/THIET-KE-BOT-GAME-BAI.md §4.7, part E).
    private const int LastCards = 3;

    // A hand this long still has a plan to make: what it leads takes a person a while.
    private const int LongHand = 9;

    private readonly string _me = TableWire.Uid(playerId);
    private readonly HashSet<string> _others = new(StringComparer.Ordinal);
    private readonly HashSet<string> _ready = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);
    private readonly HashSet<string> _passed = new(StringComparer.Ordinal);

    private readonly CardBotOwnerPatience _patience = new(random.NextBelow);

    // Who this bot is at a table: the same whenever it sits down.
    private readonly PlayStyle _style = PlayStyle.Of(playerId);

    private string? _owner;
    private int _places;
    private bool _readyEchoed;
    private DateTimeOffset? _wordSentAt;
    private bool _playing;
    private bool _justFinished;
    private DateTimeOffset? _finishedAt;

    // How long the table shows the last result before an owner's start is taken (its result phase, not only the client's
    // display: a start inside it is refused "busy"); an instant win's is longer.
    private TimeSpan _resultShown = TienLenClock.ResultPhase;

    // The round, when the seat was dealt into it.
    private bool _dealt;
    private CardSet _hand;
    private bool _hasPlayed;
    private CardSet _played;
    private ImmutableArray<string> _order = [];
    private Combination? _onTable;
    private string? _onTableBy;
    private string? _turn;

    // When the play on the table chopped a chop: the units of the chain's earlier links (TableSight.OnTableChain); 0 otherwise.
    private int _chain;

    // The seats that played their last card while the round went on, first place first, and how the first went out.
    private readonly List<string> _placed = [];
    private Combination? _firstPlacePlay;

    // The whole truth of the round, the last the table showed.
    private CardBotSight? _sight;

    // This turn's move: decided once, sent once.
    private CardBotIntent? _move;
    private bool _moveSent;
    private bool _answerAwaited;
    private string? _refusal;

    public bool InRound => _playing && _dealt;

    /// <summary>A seat of the round — this one, or another still playing as its counts tell — holds <see cref="LastCards"/> cards or fewer.</summary>
    public bool NearTheEnd => InRound && (_hand.Count <= LastCards || _counts.Any(seat => seat.Key != _me && seat.Value is > 0 and <= LastCards));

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
                Ready(payload);
                break;
            case TienLenWire.Deal:
                Deal(payload);
                break;
            case TienLenWire.Move:
                Moved(payload);
                break;
            case TienLenWire.Finish:
                // An instant win is the one 252 with no fP (TienLenFrames.InstantWin): no 250 before it, and a row for every seat
                // dealt in, each with its cards — the page deals from its own row (TLFS:783-789). A round the bot played, then,
                // though it never held a hand: counted, as Sâm counts its own (SamLocBotPlayer).
                var instantWin = payload["fP"] is null;
                _resultShown = instantWin ? TienLenClock.InstantWinResultPhase : TienLenClock.ResultPhase;
                EndRound(played: true, dealtIn: _dealt || (instantWin && Rows(payload).Contains(_me)));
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
            return _turn == _me && !_moveSent && !_hand.IsEmpty ? _move ??= Decide() : null;
        }

        // A round this seat watches, the result of the last one still on the table, or a word just said.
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
        _counts.Clear();
        _passed.Clear();
        _turn = null;
        _places = TryInteger(payload["Mu"], out var places) ? (int)places : _places;

        // A resume (re 1; true on the generation-B wire) of a running round; a plain snapshot says the table's phase — 3 for a round
        // running on Sunwin's wire, 4 on the generation-B wire (TableFrames.Snapshot).
        var resume = (TryInteger(payload["re"], out var again) && again == 1) || IsTrue(payload["re"]);
        var phase = TryInteger(payload["gS"], out var told) ? told : 0;
        _playing = resume || phase == (long)TablePhase.Playing || phase == TableFrames.GenerationBRunning;
        var dealt = ImmutableArray.CreateBuilder<string>();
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
            }
            else
            {
                _others.Add(uid);
                if (IsTrue(row["r"]))
                {
                    _ready.Add(uid);
                }
            }

            if (resume && TryInteger(row["pS"], out var status) && status != (long)TienLenSeatStatus.NotDealt)
            {
                dealt.Add(uid);
                _counts[uid] = TryInteger(row["rmC"], out var left) ? (int)left : 0;
                if (status == (long)TienLenSeatStatus.Passed)
                {
                    _passed.Add(uid);
                }
                else if (status == (long)TienLenSeatStatus.ToAct)
                {
                    _turn = uid;
                }

                if (uid == _me && row["cs"] is JsonArray cards)
                {
                    _hand = Cards(cards);
                }
            }
        }

        if (resume && dealt.Contains(_me))
        {
            // Back in a running round: the hand, the play on the table and the turn — not who played what is on the table,
            // nor the cards played before, nor the order of the places taken or how the first went out. The seat knows less
            // after a resume, never more.
            _dealt = true;
            _order = dealt.ToImmutable();
            _onTable = payload["ldc"] is JsonArray onTable && onTable.Count > 0 ? Combination.Classify(Cards(onTable)) : null;
            _onTableBy = null;
            _chain = 0;
            _played = CardSet.Empty;
            _hasPlayed = _hand.Count < TienLenWire.HandSize;
            _placed.Clear();
            _placed.AddRange(_order.Where(uid => _counts.GetValueOrDefault(uid) == 0));
            _firstPlacePlay = null;
            NewTurn();
        }
        else if (!_playing)
        {
            EndRound(played: false, dealtIn: false);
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

    private void Ready(JsonObject payload)
    {
        if (Text(payload["uid"]) is not { } uid)
        {
            return;
        }

        if (uid == _me)
        {
            _readyEchoed = true;
            _answerAwaited = false;
        }
        else
        {
            _ready.Add(uid);
        }
    }

    private void Deal(JsonObject payload)
    {
        _playing = true;
        _ready.Clear();
        _readyEchoed = false;
        _wordSentAt = null;
        _answerAwaited = false;
        _dealt = payload["cs"] is JsonArray cards && cards.Count > 0;
        _hand = _dealt ? Cards((JsonArray)payload["cs"]!) : CardSet.Empty;
        _order = [.. (payload["lpi"] as JsonArray ?? []).Select(Text).OfType<string>()];
        _counts.Clear();
        foreach (var uid in _order)
        {
            _counts[uid] = TienLenWire.HandSize;
        }

        _passed.Clear();
        _onTable = null;
        _onTableBy = null;
        _chain = 0;
        _placed.Clear();
        _firstPlacePlay = null;
        _played = CardSet.Empty;
        _hasPlayed = false;
        _turn = payload["tP"] is JsonObject first ? Text(first["uid"]) : null;
        NewTurn();
    }

    private void Moved(JsonObject payload)
    {
        _playing = true;
        if (payload["fP"] is JsonObject moved && Text(moved["uid"]) is { } uid && TryInteger(moved["pS"], out var kind))
        {
            if (kind == PlayedCards && moved["dCs"] is JsonArray codes)
            {
                var cards = Cards(codes);
                var play = Combination.Classify(cards);
                _chain = play is not null && _onTable is { } chopped && play.IsChopOf(chopped) ? _chain + rules.Prices.ChopPriceInUnits(chopped) : 0;
                _onTable = play;
                _onTableBy = uid;
                _played = _played.Union(cards);
                int? left = null;
                if (uid == _me)
                {
                    _hand = _hand.Except(cards);
                    _hasPlayed = true;
                    left = _hand.Count;
                }
                else if (_counts.TryGetValue(uid, out var held))
                {
                    left = _counts[uid] = Math.Max(0, held - cards.Count);
                }

                if (left == 0 && !_placed.Contains(uid))
                {
                    _firstPlacePlay ??= play;
                    _placed.Add(uid);
                }
            }
            else if (kind == PassedTurn)
            {
                _passed.Add(uid);

                // Everybody else passed: the trick is over, and the seat that played last leads anything. A 251 that says
                // whether a free trick follows it is believed instead (below).
                if (payload["nR"] is null && _order.Length > 0 && _passed.Count >= _order.Length - 1)
                {
                    ClearTrick();
                }
            }
        }

        if (IsTrue(payload["nR"]))
        {
            ClearTrick();
        }

        if (payload["tP"] is JsonObject next && Text(next["uid"]) is { } turn)
        {
            _turn = turn;
        }

        _answerAwaited = false;
        NewTurn();
    }

    private void ClearTrick()
    {
        _onTable = null;
        _onTableBy = null;
        _chain = 0;
        _passed.Clear();
    }

    private void EndRound(bool played, bool dealtIn)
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
        _order = [];
        _counts.Clear();
        _passed.Clear();
        _onTable = null;
        _onTableBy = null;
        _chain = 0;
        _placed.Clear();
        _firstPlacePlay = null;
        _turn = null;
        _played = CardSet.Empty;
        _readyEchoed = false;
        _ready.Clear();
        _wordSentAt = null;
        _answerAwaited = false;
        NewTurn();
    }

    private void NewTurn()
    {
        _move = null;
        _moveSent = false;
    }

    private CardBotIntent Decide()
    {
        var move = sees is not null && _sight is { } sight && TableOf(sight) is { } table
            ? sees.Decide(table, sight.Give ? RoundIntent.Give : RoundIntent.Win, _style, random)
            : brain.Decide(
                new SeatMemory(_hand, _hasPlayed, Opponents(), _onTable, PlayerOf(_onTableBy), _played)
                {
                    Placed = [.. _placed.Select(uid => PlayerOf(uid) ?? 0)],
                    FirstPlacePlay = _firstPlacePlay,
                },
                random);
        if (move.IsPass)
        {
            return new CardBotIntent("pass", TienLenWire.Pass, new JsonObject { ["cmd"] = TienLenWire.Pass }, CardBotPace.Move, EffortOf(move));
        }

        return new CardBotIntent(
            "play:" + string.Join(',', move.Cards.Select(card => card.Code.ToString(CultureInfo.InvariantCulture))),
            TienLenWire.Play,
            new JsonObject { ["cmd"] = TienLenWire.Play, ["cs"] = new JsonArray([.. move.Cards.Select(card => (JsonNode)card.Code)]) },
            CardBotPace.Move,
            EffortOf(move),
            move.Cards.Count);
    }

    // What the move asks of a person: nothing, with no play that beats the table; a while over the opening of a long hand, a two or a
    // bomb on the table, and a catch let go; little over the last cards and the one play there is.
    private CardBotEffort EffortOf(Move move)
    {
        var legal = new HandAnalysis(_hand, rules).Legal(_onTable).Count();
        if (move.IsPass)
        {
            return legal == 0 ? CardBotEffort.Nothing : CardBotEffort.Hard;
        }

        if (move.Cards.Count == _hand.Count || legal == 1 || _hand.Count <= LastCards)
        {
            return CardBotEffort.Easy;
        }

        var spendsMuch = _onTable is not null && (move.Cards.HighestRank == Card.TwoRank || Combination.Classify(move.Cards) is { IsBomb: true });
        return spendsMuch || (_onTable is null && _hand.Count >= LongHand) ? CardBotEffort.Hard : CardBotEffort.Usual;
    }

    // The table as the truth shows it, the seats in the order of play — or null when it does not fit what the seat's own frames
    // say of this very moment: a seat dealt in with no view, a count that differs, its own hand that differs.
    private TableSight? TableOf(CardBotSight sight)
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

        var me = _order.IndexOf(_me);
        if (me < 0 || (_onTable is not null && _onTableBy is null))
        {
            return null;
        }

        var seats = ImmutableArray.CreateBuilder<SeenSeat>(_order.Length);
        foreach (var uid in _order)
        {
            if (!hands.TryGetValue(uid, out var hand) || (uid == _me ? hand != _hand : hand.Count != _counts.GetValueOrDefault(uid)))
            {
                return null;
            }

            seats.Add(new SeenSeat(hand, _passed.Contains(uid), PlayerOf(uid) is not { } player || !sight.IsBot(player)));
        }

        return new TableSight(seats.MoveToImmutable(), me, _onTable, _onTableBy is null ? null : _order.IndexOf(_onTableBy)) { OnTableChain = _chain };
    }

    // The other players dealt in, in the order of play from the seat after this one.
    private ImmutableArray<Opponent> Opponents()
    {
        var me = _order.IndexOf(_me);
        var opponents = ImmutableArray.CreateBuilder<Opponent>(Math.Max(0, _order.Length - 1));
        for (var step = 1; step < _order.Length; step++)
        {
            var uid = _order[(Math.Max(me, 0) + step) % _order.Length];
            if (uid != _me)
            {
                opponents.Add(new Opponent(PlayerOf(uid) ?? 0, _counts.GetValueOrDefault(uid), _passed.Contains(uid)));
            }
        }

        return opponents.ToImmutable();
    }

    private static CardBotIntent Word(string key) =>
        new(key, TableWire.Ready, new JsonObject { ["cmd"] = TableWire.Ready }, CardBotPace.Word);

    private static CardSet Cards(JsonArray codes)
    {
        var cards = CardSet.Empty;
        foreach (var node in codes)
        {
            if (TryInteger(node, out var code) && code is >= 0 and < TienLenWire.DeckSize)
            {
                cards = cards.Union(CardSet.Of(new Card((int)code)));
            }
        }

        return cards;
    }

    private static long? PlayerOf(string? uid) =>
        long.TryParse(uid, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;

    private static bool TryInteger(JsonNode? node, out long value)
    {
        value = 0;
        return node is JsonValue number && number.TryGetValue(out value);
    }

    private static string? Text(JsonNode? node) => node is JsonValue text && text.TryGetValue(out string? value) ? value : null;

    // The players a 252 has a row for.
    private static IEnumerable<string> Rows(JsonObject payload) =>
        (payload["ps"] as JsonArray ?? []).OfType<JsonObject>().Select(row => Text(row["uid"])).OfType<string>();

    private static bool IsTrue(JsonNode? node) => node?.GetValueKind() == JsonValueKind.True;
}
