using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Platform.Core.Cluster;
using Platform.Core.Identity;
using Platform.Core.Ledger;

namespace Platform.Infrastructure.Cluster;

/// <summary>
/// The bus's payloads (docs/THIET-KE-P4.md §4.4): versioned JSON, several events each, at most <see cref="MaxPayloadBytes"/>
/// bytes — PostgreSQL refuses a NOTIFY payload of 8,000 bytes or more. <c>{"v":1,"e":[{"t":"login.ended","ids":[…],"r":3},
/// {"t":"player.locked","p":42},{"t":"player.balance","p":42,"g":100,"gs":7,"s":0,"ss":1},{"t":"lobby.ticker","lines":[…]},
/// {"t":"player.inbox","p":42,"u":3,"n":1},{"t":"lobby.news"}]}</c>.
/// A login.ended too long for one payload is split; a lobby.ticker cannot be (its receivers replace the lines whole), so
/// one too long is refused when published (<see cref="Check"/>). An event of a kind this build does not know is skipped (a
/// newer sender during a deployment), never an error; a login.ended of a reason it does not know is read with reason
/// <see cref="LoginEnd.Unknown"/> — no receiver acts on the reason, the database decides (§4.5.3) — where it made the whole
/// payload unreadable, the events beside it lost with it (review P4.6 round 5). Text keeps its UTF-8 (Vietnamese ticker
/// lines unescaped).
/// </summary>
internal static class ClusterEventCodec
{
    public const int Version = 1;

    /// <summary>Below PostgreSQL's 8,000-byte limit, with room to spare.</summary>
    public const int MaxPayloadBytes = 7900;

    private const string LoginEndedType = "login.ended";
    private const string PlayerLockedType = "player.locked";
    private const string PlayerRestrictedType = "player.restricted";
    private const string PlayerBalanceType = "player.balance";
    private const string LobbyTickerType = "lobby.ticker";
    private const string PlayerInboxType = "player.inbox";
    private const string LobbyNewsType = "lobby.news";

    // A NOTIFY payload is not HTML: escaping every non-ASCII character six bytes long would only shrink what fits.
    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // {"v":1,"e":[ … ]}
    private static readonly int EnvelopeBytes = Encoding.UTF8.GetByteCount("{\"v\":1,\"e\":[]}");

    /// <summary>
    /// Throws <see cref="ArgumentException"/> when an event can never be sent: a lobby.ticker larger than a payload. Called
    /// when publishing, so the mistake is the publisher's to see, not a send loop's. Returns how many events it travels as —
    /// its receivers' count: one, or a long login.ended's pieces.
    /// </summary>
    public static int Check(ClusterEvent clusterEvent)
    {
        var pieces = 0;
        foreach (var piece in Pieces(clusterEvent))
        {
            if (EnvelopeBytes + Encoding.UTF8.GetByteCount(piece) > MaxPayloadBytes)
            {
                throw new ArgumentException(
                    $"A {clusterEvent.GetType().Name} of {Encoding.UTF8.GetByteCount(piece)} bytes does not fit a bus payload ({MaxPayloadBytes}).",
                    nameof(clusterEvent));
            }

            pieces++;
        }

        return pieces;
    }

    /// <summary>The events as payloads, in order, each within <see cref="MaxPayloadBytes"/>.</summary>
    public static List<Payload> Pack(IEnumerable<ClusterEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);

        var payloads = new List<Payload>();
        var pending = new List<string>();
        var size = EnvelopeBytes;
        foreach (var piece in events.SelectMany(Pieces))
        {
            var bytes = Encoding.UTF8.GetByteCount(piece) + (pending.Count > 0 ? 1 : 0);
            if (pending.Count > 0 && size + bytes > MaxPayloadBytes)
            {
                payloads.Add(new Payload(Envelope(pending), pending.Count));
                pending.Clear();
                size = EnvelopeBytes;
                bytes -= 1;
            }

            pending.Add(piece);
            size += bytes;
        }

        if (pending.Count > 0)
        {
            payloads.Add(new Payload(Envelope(pending), pending.Count));
        }

        return payloads;
    }

    /// <summary>The events of a payload; false with the reason when it is not one this build reads.</summary>
    public static bool TryUnpack(string payload, out List<ClusterEvent> events, out string? problem)
    {
        events = [];
        problem = null;
        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            if (!root.TryGetProperty("v", out var version) || version.ValueKind != JsonValueKind.Number || version.GetInt32() != Version)
            {
                problem = "unsupported version";
                return false;
            }

            if (!root.TryGetProperty("e", out var list) || list.ValueKind != JsonValueKind.Array)
            {
                problem = "no event list";
                return false;
            }

            foreach (var item in list.EnumerateArray())
            {
                switch (item.TryGetProperty("t", out var type) ? type.GetString() : null)
                {
                    case LoginEndedType:
                        var reason = (LoginEnd)item.GetProperty("r").GetInt16();
                        if (!Enum.IsDefined(reason))
                        {
                            reason = LoginEnd.Unknown;
                        }

                        events.Add(new LoginsEnded([.. item.GetProperty("ids").EnumerateArray().Select(id => id.GetInt64())], reason));
                        break;

                    case PlayerLockedType:
                        events.Add(new PlayerLocked(item.GetProperty("p").GetInt64()));
                        break;

                    case PlayerRestrictedType:
                        events.Add(new PlayerRestricted(item.GetProperty("p").GetInt64()));
                        break;

                    case PlayerBalanceType:
                        events.Add(new PlayerBalancesChanged(new PlayerBalances(
                            item.GetProperty("p").GetInt64(),
                            item.GetProperty("g").GetInt64(),
                            item.GetProperty("gs").GetInt64(),
                            item.GetProperty("s").GetInt64(),
                            item.GetProperty("ss").GetInt64())));
                        break;

                    case LobbyTickerType:
                        events.Add(new LobbyTickerChanged([.. item.GetProperty("lines").EnumerateArray().Select(line => line.GetString()
                            ?? throw new FormatException("A ticker line is null."))]));
                        break;

                    case PlayerInboxType:
                        events.Add(new PlayerInboxChanged(item.GetProperty("p").GetInt64(), item.GetProperty("u").GetInt32(), item.GetProperty("n").GetInt32() != 0));
                        break;

                    case LobbyNewsType:
                        events.Add(new LobbyNewsPublished());
                        break;

                    default:
                        // A kind a newer build sends: skipped here, its receivers reconcile anyway.
                        break;
                }
            }

            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or KeyNotFoundException)
        {
            problem = ex.GetType().Name;
            return false;
        }
    }

    /// <summary>One event as JSON objects that each fit a payload alone: a long login.ended becomes several.</summary>
    private static IEnumerable<string> Pieces(ClusterEvent clusterEvent) => clusterEvent switch
    {
        LoginsEnded ended => SplitLogins(ended),
        PlayerLocked locked => [Write(writer =>
        {
            writer.WriteString("t", PlayerLockedType);
            writer.WriteNumber("p", locked.PlayerId);
        })],
        PlayerRestricted restricted => [Write(writer =>
        {
            writer.WriteString("t", PlayerRestrictedType);
            writer.WriteNumber("p", restricted.PlayerId);
        })],
        PlayerBalancesChanged changed => [Write(writer =>
        {
            writer.WriteString("t", PlayerBalanceType);
            writer.WriteNumber("p", changed.Balances.PlayerId);
            writer.WriteNumber("g", changed.Balances.Gold);
            writer.WriteNumber("gs", changed.Balances.GoldSeq);
            writer.WriteNumber("s", changed.Balances.Safe);
            writer.WriteNumber("ss", changed.Balances.SafeSeq);
        })],
        LobbyTickerChanged ticker => [Write(writer =>
        {
            writer.WriteString("t", LobbyTickerType);
            writer.WriteStartArray("lines");
            foreach (var line in ticker.Lines)
            {
                writer.WriteStringValue(line);
            }

            writer.WriteEndArray();
        })],
        PlayerInboxChanged inbox => [Write(writer =>
        {
            writer.WriteString("t", PlayerInboxType);
            writer.WriteNumber("p", inbox.PlayerId);
            writer.WriteNumber("u", inbox.UnreadMail);
            writer.WriteNumber("n", inbox.NewNews ? 1 : 0);
        })],
        LobbyNewsPublished => [Write(writer => writer.WriteString("t", LobbyNewsType))],
        _ => throw new ArgumentException($"No wire form for {clusterEvent.GetType().Name}.", nameof(clusterEvent)),
    };

    private static IEnumerable<string> SplitLogins(LoginsEnded ended)
    {
        // Ids are at most 20 digits and a comma: this many always fit beside the envelope and the event's own keys.
        const int IdsPerPiece = (MaxPayloadBytes - 200) / 21;
        for (var start = 0; start < ended.LoginIds.Count; start += IdsPerPiece)
        {
            var ids = ended.LoginIds.Skip(start).Take(IdsPerPiece).ToArray();
            yield return Write(writer =>
            {
                writer.WriteString("t", LoginEndedType);
                writer.WriteStartArray("ids");
                foreach (var id in ids)
                {
                    writer.WriteNumberValue(id);
                }

                writer.WriteEndArray();
                writer.WriteNumber("r", (short)ended.Reason);
            });
        }
    }

    private static string Write(Action<Utf8JsonWriter> body)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            writer.WriteStartObject();
            body(writer);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static string Envelope(List<string> pieces) => $"{{\"v\":{Version},\"e\":[{string.Join(',', pieces)}]}}";

    /// <summary>A payload, and the events it carries as its receivers count them (a long login.ended's pieces each).</summary>
    public readonly record struct Payload(string Text, int Events);
}
