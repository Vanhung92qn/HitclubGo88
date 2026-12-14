using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.SamLoc;
using Platform.GameHost.CardBots;
using Platform.Protocol.SamLoc;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Games.SamLoc;

/// <summary>
/// ONE Sâm Lốc bot at ONE table, made of the frames its seat is told and nothing else — the frames a client reads
/// (docs/HOP-DONG-SAM-LOC.md): who sits, who owns the table and who said "ready" (202, 200, 203, 5); its own hand (700, or the
/// 202 of a resume); who said "Không Sâm" (702); who leads and whether that seat declared, every play and pass, and whose turn
/// it is (703); the round's end (701); a refusal (1). From them it keeps what its seat knows of the round
/// (<see cref="SeatMemory"/>); it answers "Báo Sâm?" once, after looking at its cards a while; and on its turn it asks its
/// brain for a move, once. Between two rounds it says "ready" — or, owning the table, starts once every other seat is ready
/// (at once at a full table, else after an owner's wait: <see cref="CardBotOwnerPatience"/>), as the client's owner does: the
/// same cmd 5 (the table's start policy, <c>StartPolicy.OwnerStarts</c>).
/// <para>
/// Its answers and its moves come from the super-expert, on the whole truth its table shows it (<see cref="See"/>;
/// docs/THIET-KE-BOT-GAME-BAI.md §4.9): every hand, and whether the round is one to give away. Without a truth that fits what its
/// frames say — one the seat's queue dropped — it decides as a seat that sees its own hand (<paramref name="brain"/>).
/// </para>
/// <para>What its frames' plays are, and what it may play, it reads by the table's rules (<paramref name="rules"/>): its brains are
/// made with the same.</para>
/// </summary>
internal sealed class SamLocBotPlayer(long playerId, SamLocRules rules, ISeatBrain brain, IShuffleSource random, SuperExpertBrain? sees = null) : ICardBotPlayer
{
    // fP.pS of a 703 (SamLocFrames): 1 a play, 2 a pass.
    private const long PlayedCards = 1;
    private const long PassedTurn = 2;

    // gS of a resume snapshot (SamLocFrames): 3 while the seats are asked "Báo Sâm?".
    private const long Asked = 3;

    // A "ready" or a start the table did not echo is said again after this.
    private static readonly TimeSpan SayAgain = TimeSpan.FromSeconds(3);

    // A seat dealt in that holds this many cards or fewer: the round is in its last tricks (docs/THIET-KE-BOT-GAME-BAI.md §4.7, part E).
    private const int LastCards = 3;

    // A hand this long still has a plan to make: what it leads takes a person a while.
    private const int LongHand = 7;

    // The client shows its two Sâm buttons 1.42 s after the 700 (SamLocClock.DealAnimation): a bot looks at its cards about
    // as long before its answer is thought over.
    private static readonly TimeSpan LookAtTheHand = TimeSpan.FromSeconds(1);

    // How long the table shows a result before it waits again — its result phase, not only the client's display: an owner's
    // start inside it is refused "busy". A win at the deal is dealt by the client first, then shown two seconds longer
    // (SamLocClock).
    private static readonly TimeSpan ResultShown = SamLocClock.ResultPhase;
    private static readonly TimeSpan InstantWinShown = SamLocClock.InstantWinResultPhase;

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
    private TimeSpan _resultShown = ResultShown;
    private DateTimeOffset? _finishedAt;

    // The round, when the seat was dealt into it.
    private bool _dealt;
    private bool _justDealt;
    private DateTimeOffset? _dealtAt;
    private bool _asking;
    private bool _answered;
    private Declaration _declared;
    private string? _declarer;
    private CardSet _hand;
    private bool _hasPlayed;
    private CardSet _played;
    private ImmutableArray<string> _order = [];
    private Combination? _onTable;
    private string? _onTableBy;

    // The chain of chops the play on the table ends, read from the public 703s alone: each play chopped and who played it, first
    // to last. Only told to the brains where the rules pay a chain to its last chopper (ChainSeen).
    private readonly List<(string By, Combination Play)> _chain = [];
    private string? _turn;

    // The whole truth of the round, the last the table showed.
    private CardBotSight? _sight;

    // This turn's move, and the answer to "Báo Sâm?": each decided once, sent once.
    private CardBotIntent? _move;
    private CardBotIntent? _answer;
    private bool _moveSent;
    private bool _answerAwaited;
    private bool _lastWasAnAnswer;
    private string? _refusal;

    public bool InRound => _playing && _dealt;

    /// <summary>The play is open, and a seat of the round — this one, or another as its counts tell — holds <see cref="LastCards"/> cards or fewer.</summary>
    public bool NearTheEnd => InRound && !_asking && (_hand.Count <= LastCards || _counts.Any(seat => seat.Key != _me && seat.Value <= LastCards));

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
            case SamLocWire.Deal:
                Deal(payload);
                break;
            case SamLocWire.Declined:
                if (Text(payload["uid"]) == _me)
                {
                    _answerAwaited = false;
                }

                break;
            case SamLocWire.Turn:
                Turned(payload);
                break;
            case SamLocWire.Finish:
                // A win at the deal comes with no 700 before it, a row for every seat dealt in, and no fP.
                var instantWin = payload["fP"] is null;
                EndRound(played: true, dealtIn: _dealt || (instantWin && Rows(payload).Contains(_me)), instantWin);
                break;
            case TableWire.Error:
                if (_answerAwaited)
                {
                    // An answer to "Báo Sâm?" refused is no fault of the bot: another seat declared first, or the asking
                    // ended while the answer was on its way — the table goes on without it.
                    _refusal = _lastWasAnAnswer ? null : Text(payload["mgs"]) ?? "";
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

        if (_justDealt)
        {
            _justDealt = false;
            _dealtAt = now;
        }

        if (InRound)
        {
            if (_asking)
            {
                return !_answered && _dealtAt is { } dealt && now - dealt >= LookAtTheHand ? _answer ??= Answer() : null;
            }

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
        _lastWasAnAnswer = intent.Command == SamLocWire.Declare;
        if (_lastWasAnAnswer)
        {
            _answered = true;
        }
        else if (intent.Pace == CardBotPace.Word)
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

        // A resume (re 1; true on the generation-B wire) says gS 3 while the seats are asked and 4 while they play; a plain snapshot
        // says the table's phase — 3 for a round running on Sunwin's wire, 4 on the generation-B wire (TableFrames.Snapshot).
        var resume = (TryInteger(payload["re"], out var again) && again == 1) || IsTrue(payload["re"]);
        var phase = TryInteger(payload["gS"], out var told) ? told : 0;
        _places = TryInteger(payload["Mu"], out var places) ? (int)places : _places;
        _playing = resume || phase == (long)TablePhase.Playing || phase == TableFrames.GenerationBRunning;
        var dealt = ImmutableArray.CreateBuilder<string>();
        string? declarer = null;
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

            if (resume && TryInteger(row["pS"], out var status) && status != (long)SamLocSeatStatus.NotDealt)
            {
                dealt.Add(uid);
                _counts[uid] = TryInteger(row["rmC"], out var left) ? (int)left : 0;
                if (status == (long)SamLocSeatStatus.Passed)
                {
                    _passed.Add(uid);
                }
                else if (status == (long)SamLocSeatStatus.ToAct)
                {
                    _turn = uid;
                }

                if (IsTrue(row["ib"]))
                {
                    declarer = uid;
                }

                if (uid == _me)
                {
                    _hand = row["cs"] is JsonArray cards ? Cards(cards) : CardSet.Empty;
                    _answered = IsTrue(row["icbs"]);
                }
            }
        }

        if (resume && dealt.Contains(_me))
        {
            // Back in a running round: the hand, the asking or the play on the table and the turn — not who played what is on
            // the table, nor the cards played before. The seat knows less after a resume, never more.
            _dealt = true;
            _asking = phase == Asked;
            _dealtAt = null;
            _justDealt = _asking;
            _declared = declarer is null ? Declaration.None : declarer == _me ? Declaration.Mine : Declaration.Another;
            _declarer = declarer;
            _order = dealt.ToImmutable();
            _onTable = payload["ldc"] is JsonArray onTable && onTable.Count > 0 ? rules.Classify(Cards(onTable)) : null;
            _onTableBy = null;
            _chain.Clear();
            _played = CardSet.Empty;
            _hasPlayed = _hand.Count < SamLocWire.HandSize;
            NewTurn();
        }
        else if (!_playing)
        {
            EndRound(played: false, dealtIn: false, instantWin: false);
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
            _counts[uid] = SamLocWire.HandSize;
        }

        _passed.Clear();
        _onTable = null;
        _onTableBy = null;
        _chain.Clear();
        _played = CardSet.Empty;
        _hasPlayed = false;
        _turn = null;
        _asking = _dealt;
        _answered = false;
        _answer = null;
        _declared = Declaration.None;
        _declarer = null;
        _justDealt = _dealt;
        _dealtAt = null;
        NewTurn();
    }

    private void Turned(JsonObject payload)
    {
        _playing = true;
        if (payload["fP"] is not JsonObject moved)
        {
            // The asking is over: who leads, and whether that seat declared (the key alone says it).
            _asking = false;
            var leader = payload["tP"] is JsonObject first ? Text(first["uid"]) : null;
            var declared = payload["tP"] is JsonObject told && told.ContainsKey("ib");
            _declared = declared
                ? leader == _me ? Declaration.Mine : Declaration.Another
                : Declaration.None;
            _declarer = declared ? leader : null;
        }
        else if (Text(moved["uid"]) is { } uid && TryInteger(moved["pS"], out var kind))
        {
            if (kind == PlayedCards && moved["dCs"] is JsonArray codes)
            {
                var cards = Cards(codes);
                var play = rules.Classify(cards);

                // A chop of the play on the table, by the rules (a chop that costs nothing carries no mX), links the chain; any other
                // play, or a play on the table of nobody known (after a resume), ends it. Under a declaration nothing is a chop.
                if (play is not null && _declared == Declaration.None && _onTable is { } chopped && _onTableBy is { } by && rules.IsChopOf(play, chopped))
                {
                    _chain.Add((by, chopped));
                }
                else
                {
                    _chain.Clear();
                }

                _onTable = play;
                _onTableBy = uid;
                _played = _played.Union(cards);
                if (uid == _me)
                {
                    _hand = _hand.Except(cards);
                    _hasPlayed = true;
                }
                else if (_counts.TryGetValue(uid, out var left))
                {
                    _counts[uid] = Math.Max(0, left - cards.Count);
                }
            }
            else if (kind == PassedTurn)
            {
                _passed.Add(uid);

                // Everybody else passed: the trick is over, and the seat that played last leads anything.
                if (_order.Length > 0 && _passed.Count >= _order.Length - 1)
                {
                    _onTable = null;
                    _onTableBy = null;
                    _chain.Clear();
                    _passed.Clear();
                }
            }
        }

        if (payload["tP"] is JsonObject next && Text(next["uid"]) is { } turn)
        {
            _turn = turn;
        }

        _answerAwaited = false;
        NewTurn();
    }

    private void EndRound(bool played, bool dealtIn, bool instantWin)
    {
        if (played)
        {
            if (dealtIn)
            {
                RoundsPlayed++;
            }

            _justFinished = true;
            _resultShown = instantWin ? InstantWinShown : ResultShown;
        }

        _playing = false;
        _dealt = false;
        _justDealt = false;
        _dealtAt = null;
        _asking = false;
        _answered = false;
        _answer = null;
        _declared = Declaration.None;
        _declarer = null;
        _hand = CardSet.Empty;
        _order = [];
        _counts.Clear();
        _passed.Clear();
        _onTable = null;
        _onTableBy = null;
        _chain.Clear();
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

    // The answer to "Báo Sâm?": part of the round, so paced as a move — a bot on its way out still answers.
    private CardBotIntent Answer()
    {
        var declare = sees is not null && _sight is { } sight && TableOf(sight) is { } table
            ? sees.Declares(table, sight.Give ? RoundIntent.Give : RoundIntent.Win)
            : brain.Declares(_hand, _order.Length, random);
        return new CardBotIntent(
            declare ? "declare" : "decline",
            SamLocWire.Declare,
            new JsonObject { ["cmd"] = SamLocWire.Declare, ["ib"] = declare },
            CardBotPace.Move,
            declare ? CardBotEffort.Hard : CardBotEffort.Easy,
            Latest: _dealtAt + SamLocClock.LatestAnswer);
    }

    private CardBotIntent Decide()
    {
        var move = sees is not null && _sight is { } sight && TableOf(sight) is { } table
            ? sees.Decide(table, sight.Give ? RoundIntent.Give : RoundIntent.Win, _style, random)
            : brain.Decide(MemoryNow(), random);
        if (move.IsPass)
        {
            return new CardBotIntent("pass", SamLocWire.Pass, new JsonObject { ["cmd"] = SamLocWire.Pass }, CardBotPace.Move, EffortOf(move));
        }

        return new CardBotIntent(
            "play:" + string.Join(',', move.Cards.Select(card => card.Code.ToString(CultureInfo.InvariantCulture))),
            SamLocWire.Play,
            new JsonObject { ["cmd"] = SamLocWire.Play, ["cs"] = new JsonArray([.. move.Cards.Select(card => (JsonNode)card.Code)]) },
            CardBotPace.Move,
            EffortOf(move),
            move.Cards.Count);
    }

    // What the seat knows now, as its brain is given it: the chain of chops on the table only where the rules pay it to its last
    // chopper and it fits the table, so that the brains of Sunwin's tables are given exactly what they always were.
    internal SeatMemory MemoryNow()
    {
        var memory = new SeatMemory(_hand, _hasPlayed, Opponents(), _onTable, PlayerOf(_onTableBy), _played, _declared);
        var chain = ChainSeen();
        return chain.IsEmpty
            ? memory
            : memory with { ChopChain = [.. chain.Select(link => new ChoppedPlay(link.By == _me ? null : PlayerOf(link.By), link.Play))] };
    }

    // The chain as the brains are given it: where the rules pay a chain to its last chopper, and only when it fits the table — each
    // play chopped by the next and the last by the play on the table, each played by a player dealt in. A chain that does not fit
    // is none: a brain refuses one (ArgumentException), and the bot's seat would stop mid-round.
    private ImmutableArray<(int Seat, string By, Combination Play)> ChainSeen()
    {
        if (rules.ChainedChops != ChainedChopPayee.LastChopper || _chain.Count == 0 || _onTable is not { } onTable || _onTableBy is null)
        {
            return [];
        }

        var links = ImmutableArray.CreateBuilder<(int Seat, string By, Combination Play)>(_chain.Count);
        for (var i = 0; i < _chain.Count; i++)
        {
            var (by, play) = _chain[i];
            var seat = _order.IndexOf(by);
            var chopper = i + 1 < _chain.Count ? _chain[i + 1].Play : onTable;
            if (seat < 0 || (by != _me && PlayerOf(by) is null) || !rules.IsChopOf(chopper, play))
            {
                return [];
            }

            links.Add((seat, by, play));
        }

        return links.MoveToImmutable();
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

        var spendsMuch = _onTable is not null
            && (move.Cards.HighestRank == Card.TwoRank || rules.Classify(move.Cards) is { } spent && (Combination.IsBomb(spent.Kind) || spent.Kind == CombinationKind.TwoFoursOfAKind));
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
        if (me < 0 || (_onTable is not null && _onTableBy is null) || (_declared != Declaration.None && _declarer is null))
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

        var chain = ChainSeen();
        return new TableSight(
            seats.MoveToImmutable(),
            me,
            _onTable,
            _onTableBy is null ? null : _order.IndexOf(_onTableBy),
            _declarer is null ? null : _order.IndexOf(_declarer),
            chain.IsEmpty ? default : [.. chain.Select(link => new SeenChop(link.Seat, link.Play))]);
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

    // The players a 701 names: fP and every row.
    private static IEnumerable<string> Rows(JsonObject payload) =>
        (payload["ps"] as JsonArray ?? []).OfType<JsonObject>().Append(payload["fP"] as JsonObject ?? new JsonObject()).Select(row => Text(row["uid"])).OfType<string>();

    private static CardBotIntent Word(string key) =>
        new(key, TableWire.Ready, new JsonObject { ["cmd"] = TableWire.Ready }, CardBotPace.Word);

    private static CardSet Cards(JsonArray codes)
    {
        var cards = CardSet.Empty;
        foreach (var node in codes)
        {
            if (TryInteger(node, out var code) && code is >= 0 and < SamLocWire.DeckSize)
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

    private static bool IsTrue(JsonNode? node) => node?.GetValueKind() == JsonValueKind.True;
}
