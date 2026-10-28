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
/// what its seat knows (<see cref="SeatMemory"/>) and on its turn asks its brain for a move — one move at a time, the next
/// once the table has told the last. Between two rounds it says "ready" — or, owning the table, starts once every other seat
/// is ready (the table's start policy, <c>StartPolicy.OwnerStarts</c>).
/// </summary>
internal sealed class PhomBotPlayer(long playerId, ISeatBrain brain, IShuffleSource random) : ICardBotPlayer
{
    // A "ready" or a start the table did not echo is said again after this.
    private static readonly TimeSpan SayAgain = TimeSpan.FromSeconds(3);

    private readonly string _me = TableWire.Uid(playerId);
    private readonly HashSet<string> _others = new(StringComparer.Ordinal);
    private readonly HashSet<string> _ready = new(StringComparer.Ordinal);

    private string? _owner;
    private bool _readyEchoed;
    private DateTimeOffset? _wordSentAt;
    private bool _playing;
    private bool _justFinished;
    private DateTimeOffset? _finishedAt;

    // The round, when the seat was dealt into it.
    private bool _dealt;
    private CardSet _hand;
    private CardSet _eaten;
    private bool _hasLaid;
    private int _discards;
    private bool _moved;
    private bool _dryWin;
    private string? _turn;
    private TurnStep _step;
    private bool _mayEat;
    private readonly Dictionary<int, LaidMeld> _othersMelds = [];

    // This move: decided once, sent once; the next once the table has told it.
    private CardBotIntent? _move;
    private bool _moveSent;
    private bool _answerAwaited;
    private string? _refusal;

    public bool InRound => _playing && _dealt;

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
                Deal(payload);
                break;
            case PhomWire.Turn:
                Thrown(payload);
                break;
            case PhomWire.Draw:
                if (Text(payload["uid"]) == _me && TryInteger(payload["cs"], out var drawn))
                {
                    _hand = _hand.With(new Card((int)drawn));
                    Acted();
                }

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
            return mayAct && !_moveSent && !_hand.IsEmpty ? _move ??= Decide() : null;
        }

        if (_playing
            || (_finishedAt is { } finished && now < finished + PhomClock.ResultDisplay)
            || (_wordSentAt is { } said && now - said < SayAgain))
        {
            return null;
        }

        if (_owner == _me)
        {
            return _others.Count > 0 && _others.IsSubsetOf(_ready) ? Word("start") : null;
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
        _playing = TryInteger(payload["gS"], out var phase) && phase == (long)TablePhase.Playing;
        var resume = _playing && TryInteger(payload["re"], out var again) && again == 1;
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

    private void Deal(JsonObject payload)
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

        // The seat that plays first holds its tenth card from the deal: it acts, it does not draw.
        _step = TurnStep.Act;
        _mayEat = false;
        NewMove();
    }

    private void Thrown(JsonObject payload)
    {
        _playing = true;
        if (payload["fP"] is JsonObject thrown && Text(thrown["uid"]) == _me && TryInteger(thrown["dCs"], out var card))
        {
            _hand = _hand.Without(new Card((int)card));
            _discards++;
            _moved = true;
        }

        _turn = payload["tP"] is JsonObject next ? Text(next["uid"]) : null;
        _step = TurnStep.Take;
        _mayEat = _turn == _me && IsTrue(payload["ssc"]);
        _answerAwaited = false;
        NewMove();
    }

    private void Eaten(JsonObject payload)
    {
        if (payload["fP"] is not JsonObject eat || !TryInteger(payload["cs"], out var code))
        {
            return;
        }

        var card = new Card((int)code);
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
        var mineLaid = Text(payload["uid"]) == _me;
        foreach (var meld in (payload["mes"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (mineLaid)
            {
                var cards = Cards(meld["cs"] as JsonArray);
                _hand = _hand.Except(cards);
                _eaten = _eaten.Except(cards);
            }
            else
            {
                Remember(meld);
            }
        }

        if (mineLaid)
        {
            _hasLaid = true;
            Acted();
        }
    }

    private void Sent(JsonObject payload)
    {
        var mineSent = Text(payload["uid"]) == _me;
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
        }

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
        _turn = null;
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
        var memory = new SeatMemory(_hand, _eaten, _hasLaid, _discards, _step, _mayEat, _dryWin && !_moved, [.. _othersMelds.Values.OrderBy(meld => meld.Id)]);
        var move = brain.Decide(memory, random);
        var codes = move.Cards.Select(card => card.Code).ToArray();
        var key = move.Kind + ":" + string.Join(',', codes.Select(code => code.ToString(CultureInfo.InvariantCulture)));
        return move.Kind switch
        {
            MoveKind.Draw => Intent(key, PhomWire.Draw, []),
            MoveKind.Eat => Intent(key, PhomWire.Eat, []),
            MoveKind.Lay => Intent(key, PhomWire.Lay, new JsonObject { ["cs"] = new JsonArray([.. codes.Select(code => (JsonNode)code)]) }),
            MoveKind.Send => Intent(key, PhomWire.Send, new JsonObject { ["cs"] = new JsonArray([.. codes.Select(code => (JsonNode)code)]) }),
            MoveKind.Discard => Intent(key, PhomWire.Discard, new JsonObject { ["cs"] = codes[0] }),
            _ => Intent(key, PhomWire.Declare, []),
        };
    }

    private static CardBotIntent Intent(string key, long command, JsonObject fields)
    {
        fields["cmd"] = command;
        return new CardBotIntent(key, command, fields, CardBotPace.Move);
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
}
