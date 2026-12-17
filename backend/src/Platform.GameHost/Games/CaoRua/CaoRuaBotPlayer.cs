using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Platform.GameHost.CardBots;
using Platform.GameHost.Tables;
using Platform.Protocol.CaoRua;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Games.CaoRua;

/// <summary>
/// ONE Cào Rùa bot at ONE table, made of the frames its seat is told and nothing else — the frames a page reads (contract
/// docs/cong/go88/HOP-DONG-CAO-RUA.md §5-§9): who sits and who is ready (202, 200, 203, 5); the invitation to say "ready" (204); its own
/// three cards and the seats dealt in (1500, or the 202 of a resume); the cards each seat turned over (1504); the round's end (1502); a
/// refusal (1). It says "ready" when it is invited — the owner too: the table counts down and deals the ready seats
/// (<c>StartPolicy.ReadyThenCountdown</c>).
/// <para>
/// Dealt in, it turns its three cards over as a page does (§7.1): it drags none, one, two or all three of them over one at a time, in
/// an order of its own, and turns what is left with "Lật tất cả" (all three codes, those turned before among them) — the first reveal
/// <see cref="FirstLeast"/> to <see cref="FirstMost"/> after the deal, each next one a person's while after the one before, none later
/// than <see cref="LastBy"/> (the button shakes at 13.5 s, BCC:190-199). Back in a round (202 <c>re</c>), it turns all three at once: the
/// page shows no card of its own turned. Nothing it does changes the round — the deal decides it (§4.5) — so it never looks at more
/// than its own cards (Q8).
/// </para>
/// </summary>
/// <param name="random">How it turns its cards, and when.</param>
internal sealed class CaoRuaBotPlayer(long playerId, IRandomSource random) : ICardBotPlayer
{
    /// <summary>The earliest a bot turns its first card after the deal: when the page's "Lật tất cả" shows (BCC:190-199).</summary>
    public static readonly TimeSpan FirstLeast = TimeSpan.FromSeconds(3);

    /// <summary>The latest a bot turns its first card after the deal.</summary>
    public static readonly TimeSpan FirstMost = TimeSpan.FromSeconds(10);

    /// <summary>The least between two of a bot's reveals: a finger on the next card, or on "Lật tất cả".</summary>
    public static readonly TimeSpan NextLeast = TimeSpan.FromMilliseconds(400);

    /// <summary>The most between two of a bot's reveals.</summary>
    public static readonly TimeSpan NextMost = TimeSpan.FromMilliseconds(1_600);

    /// <summary>
    /// After the deal, no reveal is planned later than this — or than <see cref="NextLeast"/> after the one before it: a bot late on its
    /// cards turns what is left with "Lật tất cả" then, well within the round's 15 s.
    /// </summary>
    public static readonly TimeSpan LastBy = TimeSpan.FromSeconds(12);

    private const int HandSize = CaoRuaWire.HandSize;

    // A "ready" the table did not echo is said again after this.
    private static readonly TimeSpan SayAgain = TimeSpan.FromSeconds(3);

    private readonly string _me = TableWire.Uid(playerId);

    private bool _invited;
    private bool _readyEchoed;
    private DateTimeOffset? _wordSentAt;
    private bool _playing;

    // The round, when the seat was dealt into it: its cards in deal order, the seats dealt in, the cards of its own the table told
    // turned, and how many cards each other seat turned — known from a deal alone: back in a round, its page knows nobody's.
    private bool _dealt;
    private ImmutableArray<int> _hand = [];
    private ImmutableArray<string> _order = [];
    private readonly HashSet<int> _mine = [];
    private readonly Dictionary<string, int> _turned = new(StringComparer.Ordinal);
    private bool _othersKnown;

    // How it turns them: the cards of each reveal and when it goes after the deal; when each goes on the host's clock, from the bot's
    // first look after the deal; how many have gone.
    private ImmutableArray<int[]> _reveals = [];
    private ImmutableArray<TimeSpan> _after = [];
    private DateTimeOffset[] _due = [];
    private int _sent;
    private bool _justDealt;
    private bool _renewed;

    private bool _answerAwaited;
    private string? _refusal;

    public bool InRound => _playing && _dealt;

    /// <summary>
    /// Every other seat of the round has turned its three cards and this one has not: it is the last (docs/THIET-KE-BOT-GAME-BAI.md §4.7,
    /// part E). Never after a resume: the page is not told what the others turned before it came back.
    /// </summary>
    public bool NearTheEnd =>
        InRound && _mine.Count < HandSize && _othersKnown && _order.Length > 1
        && _order.All(uid => uid == _me || _turned.GetValueOrDefault(uid) >= HandSize);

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
            case CaoRuaWire.Deal:
                Deal(payload);
                break;
            case CaoRuaWire.Revealed:
                Revealed(payload);
                break;
            case CaoRuaWire.Finish:
                EndRound(played: true, dealtIn: _dealt || Named(payload).Contains(_me));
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

    public void ClockRenewed() => _renewed = true;

    public CardBotIntent? Want(DateTimeOffset now)
    {
        if (_justDealt)
        {
            _justDealt = false;
            _due = [.. _after.Select(after => now + after)];
        }

        if (_renewed)
        {
            // A held round runs again, a whole reveal on its clock: what is left goes from now, a person's while apart.
            _renewed = false;
            var at = now;
            for (var next = _sent; next < _due.Length; next++)
            {
                _due[next] = at;
                at += Between(NextLeast, NextMost);
            }
        }

        if (InRound)
        {
            // A reveal whose every card the table told turned already says nothing: passed over.
            while (_sent < _reveals.Length && _reveals[_sent].All(_mine.Contains))
            {
                _sent++;
            }

            if (_sent >= _reveals.Length || _sent >= _due.Length || now < _due[_sent])
            {
                return null;
            }

            var codes = _reveals[_sent];
            return new CardBotIntent(
                KeyOf(codes),
                CaoRuaWire.Revealed,
                new JsonObject { ["cmd"] = CaoRuaWire.Revealed, ["uid"] = _me, ["cs"] = new JsonArray([.. codes.Select(code => (JsonNode)code)]) },
                CardBotPace.Move,
                CardBotEffort.Nothing,
                codes.Length,
                _due[_sent]);
        }

        // A round this seat watches, or a word just said: nothing. Otherwise "ready" once it is invited — or at a waiting table it was
        // not invited to yet (a seat that sat down meanwhile).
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
        else if (_sent < _reveals.Length && intent.Key == KeyOf(_reveals[_sent]))
        {
            _sent++;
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
        var phase = TryInteger(payload["gS"], out var told) ? told : CaoRuaWire.TableWaiting;
        _playing = phase == CaoRuaWire.TableRevealing;
        var rows = (payload["ps"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        var mine = rows.Find(row => Text(row["uid"]) == _me);
        _readyEchoed = mine is not null && IsTrue(mine["r"]);
        if (IsTrue(payload["re"]) && _playing && mine?["cs"] is JsonArray cards && Codes(cards) is { Length: HandSize } hand)
        {
            // Back in a running round: its three cards, the seats dealt in — and nothing of what anybody turned. All three at once.
            _dealt = true;
            _hand = hand;
            _order = [.. rows.Where(row => IsTrue(row["pi"])).Select(row => Text(row["uid"])).OfType<string>()];
            _mine.Clear();
            _turned.Clear();
            _othersKnown = false;
            Plan([[.. hand]], [Between(NextLeast, NextMost)]);
        }
        else if (!_playing)
        {
            // A waiting table, or one showing a result: a seat that sat down at a waiting table is invited by its snapshot.
            if (phase != CaoRuaWire.TableShowing)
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
        var hand = Codes(payload["cs"] as JsonArray ?? []);
        _dealt = hand.Length == HandSize;
        _hand = _dealt ? hand : [];
        _order = [.. (payload["lpi"] as JsonArray ?? []).Select(Text).OfType<string>()];
        _mine.Clear();
        _turned.Clear();
        _othersKnown = true;
        if (_dealt)
        {
            PlanReveals();
        }
        else
        {
            Plan([], []);
        }
    }

    // A 1504: the cards a seat turned that nobody had seen. Its own are the answer to what it sent.
    private void Revealed(JsonObject payload)
    {
        if (Text(payload["uid"]) is not { } uid)
        {
            return;
        }

        var codes = Codes(payload["cs"] as JsonArray ?? []);
        if (uid == _me)
        {
            _mine.UnionWith(codes);
            _answerAwaited = false;
        }
        else
        {
            _turned[uid] = _turned.GetValueOrDefault(uid) + codes.Length;
        }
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
        _order = [];
        _mine.Clear();
        _turned.Clear();
        _othersKnown = false;
        _answerAwaited = false;
        _wordSentAt = null;
        Plan([], []);
    }

    // How a person turns its three cards: none to three dragged one at a time, in an order of its own, then "Lật tất cả" for the rest
    // — all three codes, as the page sends them (BCC:625-639). The first 3 to 10 s after the deal; each next a person's while after; a
    // reveal past LastBy is "Lật tất cả" instead, and the last.
    private void PlanReveals()
    {
        var order = _hand.ToArray();
        for (var last = order.Length - 1; last > 0; last--)
        {
            var chosen = random.NextBelow(last + 1);
            (order[last], order[chosen]) = (order[chosen], order[last]);
        }

        var dragged = random.NextBelow(HandSize + 1);
        var reveals = new List<int[]>();
        var after = new List<TimeSpan>();
        var at = Between(FirstLeast, FirstMost);
        for (var card = 0; card < dragged; card++)
        {
            if (at > LastBy)
            {
                break;
            }

            reveals.Add([order[card]]);
            after.Add(at);
            at += Between(NextLeast, NextMost);
        }

        if (reveals.Count < HandSize)
        {
            reveals.Add([.. _hand]);
            after.Add(at > LastBy ? (after.Count == 0 ? LastBy : Max(LastBy, after[^1] + NextLeast)) : at);
        }

        Plan([.. reveals], [.. after]);
    }

    private void Plan(ImmutableArray<int[]> reveals, ImmutableArray<TimeSpan> after)
    {
        _reveals = reveals;
        _after = after;
        _due = [];
        _sent = 0;
        _justDealt = !reveals.IsEmpty;
        _renewed = false;
    }

    private TimeSpan Between(TimeSpan least, TimeSpan most) => least + ((most - least) * (random.NextBelow(1_001) / 1_000.0));

    private static TimeSpan Max(TimeSpan one, TimeSpan other) => one > other ? one : other;

    private static string KeyOf(int[] codes) => "reveal:" + string.Join(',', codes.Select(code => code.ToString(CultureInfo.InvariantCulture)));

    // The players a 1502 names: every row.
    private static IEnumerable<string> Named(JsonObject payload) =>
        (payload["ps"] as JsonArray ?? []).OfType<JsonObject>().Select(row => Text(row["uid"])).OfType<string>();

    private static ImmutableArray<int> Codes(JsonArray codes) =>
        [.. codes.Select(node => TryInteger(node, out var code) && code is >= 0 and < CaoRuaWire.DeckSize ? (int)code : -1).Where(code => code >= 0)];

    private static bool TryInteger(JsonNode? node, out long value)
    {
        value = 0;
        return node is JsonValue number && number.TryGetValue(out value);
    }

    private static string? Text(JsonNode? node) => node is JsonValue text && text.TryGetValue(out string? value) ? value : null;

    private static bool IsTrue(JsonNode? node) => node?.GetValueKind() == JsonValueKind.True;
}
