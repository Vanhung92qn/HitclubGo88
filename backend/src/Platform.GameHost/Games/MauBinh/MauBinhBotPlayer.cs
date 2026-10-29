using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.MauBinh;
using Platform.GameHost.CardBots;
using Platform.Protocol.MauBinh;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Games.MauBinh;

/// <summary>
/// ONE Mậu Binh bot at ONE table, made of the frames its seat is told and nothing else — the frames a client reads
/// (docs/HOP-DONG-MAU-BINH.md): who sits and who is ready (202, 200, 203, 5); the invitation to say "ready" (204); its own
/// thirteen cards (600, or the 202 of a resume); who is done (603); the round's end (602); a refusal (1). It says "ready"
/// when it is invited — the owner too: at a table that counts down every seat says it, and the countdown deals the ready
/// ones (the table's start policy, <c>StartPolicy.ReadyThenCountdown</c>). Dealt in, it lays its cards out once (its
/// arranger) and, after a person's while, says "Xếp Xong" with its rows (603) — or "Báo Binh" (605) for a Mậu Binh.
/// </summary>
internal sealed class MauBinhBotPlayer(long playerId, IArranger arranger, IRandomSource random) : ICardBotPlayer
{
    // gS of a 202 (MauBinhFrames): 4 while a round is arranged; 5 while its result shows.
    private const long Arranging = MauBinhWire.TableArranging;
    private const long Showing = MauBinhWire.TableShowing;

    // pS of a row of a resume: 3 done.
    private const long Done = 3;

    // A "ready" the table did not echo is said again after this.
    private static readonly TimeSpan SayAgain = TimeSpan.FromSeconds(3);

    private readonly string _me = TableWire.Uid(playerId);

    private bool _invited;
    private bool _readyEchoed;
    private DateTimeOffset? _wordSentAt;
    private bool _playing;

    // The round, when the seat was dealt into it — and the other seats of it that are done, as their 603 told.
    private bool _dealt;
    private ImmutableArray<Card> _hand = [];
    private int _players;
    private bool _done;
    private bool _declareRefused;
    private readonly HashSet<string> _othersDone = new(StringComparer.Ordinal);

    // The rows: laid out once, sent once.
    private ArrangedHand? _laid;
    private CardBotIntent? _rows;
    private bool _rowsSent;
    private bool _answerAwaited;
    private string? _refusal;

    public bool InRound => _playing && _dealt;

    /// <summary>Every other seat of the round is done: this one, not yet, is the last (docs/THIET-KE-BOT-GAME-BAI.md §4.7, part E).</summary>
    public bool NearTheEnd => InRound && !_done && _players > 1 && _othersDone.Count >= _players - 1;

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
            case MauBinhWire.Deal:
                Deal(payload);
                break;
            case MauBinhWire.Arranged:
                if (Text(payload["uid"]) is not { } arranged)
                {
                    break;
                }

                if (arranged == _me)
                {
                    _done = IsTrue(payload["iar"]);
                    _answerAwaited = false;
                }
                else if (IsTrue(payload["iar"]))
                {
                    _othersDone.Add(arranged);
                }
                else
                {
                    _othersDone.Remove(arranged);
                }

                break;
            case MauBinhWire.Finish:
                EndRound(played: true, dealtIn: _dealt || Named(payload).Contains(_me));
                break;
            case TableWire.Error:
                if (_answerAwaited)
                {
                    if (TryInteger(payload["c"], out var code) && code == MauBinhWire.DeclareRefusedCode)
                    {
                        // "Báo Binh không thành công": the server judged the rows no Mậu Binh. Said, and laid out as rows instead.
                        _declareRefused = true;
                        _rows = null;
                        _rowsSent = false;
                        _refusal = "Báo Binh refused";
                    }
                    else
                    {
                        _refusal = Text(payload["mgs"]) ?? "";
                    }

                    _answerAwaited = false;
                }

                break;
        }
    }

    public CardBotIntent? Want(DateTimeOffset now)
    {
        if (InRound)
        {
            return !_done && !_rowsSent && _hand.Length == Arrangement.Size ? _rows ??= Laid() : null;
        }

        // A round this seat watches, or a word just said: nothing. Otherwise "ready" once it is invited — or at a waiting
        // table it was not invited to yet (a seat that sat down meanwhile).
        if (_playing || _readyEchoed || (_wordSentAt is { } said && now - said < SayAgain) || !_invited)
        {
            return null;
        }

        return new CardBotIntent("ready", TableWire.Ready, new JsonObject { ["cmd"] = TableWire.Ready }, CardBotPace.Word);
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
            _rowsSent = true;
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
        var phase = TryInteger(payload["gS"], out var told) ? told : MauBinhWire.TableWaiting;
        var resume = IsTrue(payload["re"]);
        _playing = phase == Arranging;
        _readyEchoed = false;
        var rows = (payload["ps"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        var mine = rows.Find(row => Text(row["uid"]) == _me);
        if (mine is not null && IsTrue(mine["r"]))
        {
            _readyEchoed = true;
        }

        if (resume && _playing && mine?["cs"] is JsonArray cards)
        {
            // Back in a running round: its thirteen cards as last laid out, whether it is done, and which other seats are.
            _dealt = true;
            _hand = Cards(cards);
            _players = rows.Count(row => IsTrue(row["pi"]));
            _done = TryInteger(mine["pS"], out var status) && status == Done;
            _othersDone.Clear();
            foreach (var row in rows.Where(row => row != mine && IsTrue(row["pi"]) && TryInteger(row["pS"], out var other) && other == Done))
            {
                if (Text(row["uid"]) is { } uid)
                {
                    _othersDone.Add(uid);
                }
            }

            NewRows();
        }
        else if (!_playing)
        {
            // A waiting table, or one showing a result: a seat that sat down at a waiting table is invited by its snapshot.
            if (phase != Showing)
            {
                _invited = true;
            }

            EndRound(played: false, dealtIn: false);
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
        var cards = payload["cs"] as JsonArray ?? [];
        _dealt = cards.Count == Arrangement.Size;
        _hand = _dealt ? Cards(cards) : [];
        _players = (payload["lpi"] as JsonArray ?? []).Count;
        _done = false;
        _declareRefused = false;
        _othersDone.Clear();
        NewRows();
    }

    private void EndRound(bool played, bool dealtIn)
    {
        if (played && dealtIn)
        {
            RoundsPlayed++;
        }

        _playing = false;
        _dealt = false;
        _hand = [];
        _done = false;
        _declareRefused = false;
        _othersDone.Clear();
        _answerAwaited = false;
        _wordSentAt = null;
        NewRows();
    }

    private void NewRows()
    {
        _laid = null;
        _rows = null;
        _rowsSent = false;
    }

    // The rows, laid out once: "Báo Binh" with a Mậu Binh — unless the server refused it — and "Xếp Xong" otherwise.
    private CardBotIntent Laid()
    {
        _laid ??= arranger.Arrange(_hand, Math.Max(_players, 2), random);
        var declare = _laid.Natural is not null && !_declareRefused;
        var rows = declare || _laid.Natural is null ? _laid.Rows : AutoArrange.Best(_hand);
        var command = declare ? MauBinhWire.Declare : MauBinhWire.Arranged;
        return new CardBotIntent(
            (declare ? "declare:" : "arranged:") + string.Join(',', rows.Codes.Select(code => code.ToString(CultureInfo.InvariantCulture))),
            command,
            new JsonObject { ["cmd"] = command, ["cs"] = new JsonArray([.. rows.Codes.Select(code => (JsonNode)code)]) },
            CardBotPace.Arrange);
    }

    // The players a 602 names: every row.
    private static IEnumerable<string> Named(JsonObject payload) =>
        (payload["ps"] as JsonArray ?? []).OfType<JsonObject>().Select(row => Text(row["uid"])).OfType<string>();

    private static ImmutableArray<Card> Cards(JsonArray codes) =>
        [.. codes.Select(node => TryInteger(node, out var code) && code is >= 0 and < MauBinhWire.DeckSize ? new Card((int)code) : (Card?)null).OfType<Card>()];

    private static bool TryInteger(JsonNode? node, out long value)
    {
        value = 0;
        return node is JsonValue number && number.TryGetValue(out value);
    }

    private static string? Text(JsonNode? node) => node is JsonValue text && text.TryGetValue(out string? value) ? value : null;

    private static bool IsTrue(JsonNode? node) => node?.GetValueKind() == JsonValueKind.True;
}
