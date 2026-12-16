using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace Platform.Infrastructure.Games.Live.Hit;

/// <summary>
/// Writes the HITCLUB feed's raw frames around jackpot rounds to a file — the live monitor's alone, off unless asked for
/// (docs/cong/THIET-KE-LIVE-DOI-B.md §7 measurement 8: what the upstream sends when its jackpot pays, before the jackpot step L5 is
/// planned). A round whose opening frame (15005 / 14005) says <c>iJp</c> is captured from that frame until the next round opens: its
/// opening, result (15006 / 14006) and jackpot-event (15100 / 14100) frames, verbatim but for the secrets; and one ordinary round per
/// game, to compare. At most <see cref="MostJackpotRounds"/> jackpot rounds a game and <see cref="MostBytes"/> a file, then it stops —
/// no rotation. Each game writes its own file, <c>hit-frames-&lt;game&gt;.jsonl</c>, a line a frame.
/// <para>
/// 🔴 Secrets never reach the file: the seed's access token and the feed account's id (the auth acknowledgement's uid) are masked out of
/// every frame, wherever they stand — the frame is parsed and every name and value masked as it reads once its escapes are undone
/// (<c>\/</c>, <c>+</c>…), then written anew —, and the line is read back before it is written: a secret still in it, in any form, ends
/// that game's recording unwritten (<see cref="HoldsSecret"/>). A connection whose token or account id cannot be read records nothing.
/// </para>
/// <para>
/// A jackpot-event frame (15100 / 14100) names the HITCLUB players who won, people of that site: every string in it, and every number under a
/// name ending in "id" (but the round's <c>sid</c> and the game's <c>gid</c>), is written as an alias <c>p1</c>, <c>p2</c>… — the same value
/// the same alias for a game while the monitor runs —, its names and its amounts as they are. The clients never read that frame, so which
/// fields name a person is not known: a numeric id under another name would be kept (the live monitor's runbook, in the Sunwin repository).
/// </para>
/// <para>
/// Nothing the recorder meets stops the feed: a frame that does not parse, a mask that fails or a write that fails is logged once and ends
/// that game's recording; <see cref="Heard"/> never throws.
/// </para>
/// </summary>
public sealed partial class HitFrameRecorder
{
    /// <summary>The jackpot rounds recorded a game at most.</summary>
    public const int MostJackpotRounds = 5;

    /// <summary>The longest a game's file grows to.</summary>
    public const long MostBytes = 5L * 1024 * 1024;

    /// <summary>What a masked token reads as in the file.</summary>
    public const string MaskedToken = "***token***";

    /// <summary>What a masked account id reads as in the file.</summary>
    public const string MaskedAccount = "***account***";

    // Vietnamese and the like as they are; the file is read by people, never served as HTML.
    private static readonly JsonSerializerOptions Written = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly string _directory;
    private readonly long _mostBytes;
    private readonly TimeProvider _time;
    private readonly ILogger<HitFrameRecorder> _logger;
    private readonly Dictionary<int, GameRecording> _games = [];
    private readonly Lock _gate = new();

    /// <param name="directory">The capture directory (the monitor's flag <c>--hit-frames-dir</c>); created if missing.</param>
    public HitFrameRecorder(string directory, TimeProvider time, ILogger<HitFrameRecorder> logger)
        : this(directory, MostBytes, time, logger)
    {
    }

    internal HitFrameRecorder(string directory, long mostBytes, TimeProvider time, ILogger<HitFrameRecorder> logger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = directory;
        _mostBytes = mostBytes;
        _time = time;
        _logger = logger;
    }

    /// <summary>The file a game's frames go to.</summary>
    public string PathOf(int gameId) => Path.Combine(_directory, string.Create(CultureInfo.InvariantCulture, $"hit-frames-{gameId}.jsonl"));

    /// <summary>
    /// One whole data frame the feed received for <paramref name="game"/>, with its cmd, round and jackpot flag as the feed read them,
    /// and the connection's secrets. Never throws.
    /// </summary>
    public void Heard(HitGame game, int cmd, long? sid, bool isJackpot, string frame, HitFrameSecrets secrets)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(frame);
        var opening = cmd == game.OpenCmd;
        if (!opening && cmd != game.ResultCmd && cmd != game.JackpotCmd)
        {
            return;
        }

        lock (_gate)
        {
            if (!_games.TryGetValue(game.GameId, out var recording))
            {
                recording = new GameRecording(PathOf(game.GameId));
                _games.Add(game.GameId, recording);
            }

            if (recording.Ended)
            {
                return;
            }

            if (opening)
            {
                if (recording.Capturing is not null)
                {
                    // The round captured so far has closed: the whole file is read back before anything more is written.
                    ReadBack(game.GameId, recording);
                    if (recording.Ended)
                    {
                        return;
                    }
                }

                recording.Open(sid, isJackpot);
            }

            if (recording.Capturing is not { } capture)
            {
                return;
            }

            if (secrets.Token is not { Length: > 0 } token || secrets.AccountId is not { Length: > 0 } accountId)
            {
                // A secret not known cannot be masked out: nothing is written rather than a frame that might hold it.
                if (!recording.NoSecretsTold)
                {
                    recording.NoSecretsTold = true;
                    Log.NoSecrets(_logger, game.GameId);
                }

                return;
            }

            recording.Seen.Add((token, accountId));
            string line;
            try
            {
                var masked = Masked(frame, token, accountId, cmd == game.JackpotCmd ? recording.Aliases : null);
                line = Line(game.GameId, cmd, sid, capture, masked);
                if (HoldsSecret(line, token, accountId))
                {
                    recording.Ended = true;
                    Log.SecretSurvived(_logger, game.GameId);
                    return;
                }
            }
            catch (Exception ex)
            {
                // A frame that does not parse, a mask that times out, anything else: nothing is written and nothing reaches the feed.
                recording.Ended = true;
                Log.MaskFailed(_logger, game.GameId, ex);
                return;
            }

            Write(game.GameId, recording, line);
        }
    }

    /// <summary>
    /// <paramref name="frame"/> parsed and written anew with every <paramref name="token"/> (as it reads, and URL-encoded: <see cref="WithoutToken"/>)
    /// and every whole <paramref name="accountId"/> masked in every name and value as it reads unescaped — a number that is the account id becomes
    /// the string <see cref="MaskedAccount"/> —, and, with
    /// <paramref name="aliases"/>, every string and every id-named number made an alias. Throws on a frame that is not JSON.
    /// </summary>
    internal static string Masked(string frame, string token, string accountId, FrameAliases? aliases = null)
    {
        var account = AccountPattern(accountId);
        var root = JsonNode.Parse(frame) ?? throw new JsonException("A frame that is a JSON null.");
        return Clean(root, null)!.ToJsonString(Written);

        JsonNode? Clean(JsonNode? node, string? name) => node switch
        {
            null => null,
            JsonObject members => CleanObject(members),
            JsonArray items => new JsonArray([.. items.Select(item => Clean(item, name))]),
            JsonValue value => CleanValue(value, name),
            _ => throw new JsonException("A JSON node of no known kind."),
        };

        JsonObject CleanObject(JsonObject members)
        {
            var cleaned = new JsonObject();
            foreach (var (name, value) in members)
            {
                // Two names that read the same once masked throw here: the frame is then not written.
                cleaned.Add(MaskText(name), Clean(value, name));
            }

            return cleaned;
        }

        JsonNode CleanValue(JsonValue value, string? name)
        {
            switch (value.GetValueKind())
            {
                case JsonValueKind.String:
                    var text = MaskText(value.GetValue<string>());
                    return JsonValue.Create(aliases is null ? text : aliases.Of(text));
                case JsonValueKind.Number:
                    var raw = value.ToJsonString();
                    if (raw.Contains(token, StringComparison.Ordinal) || account.IsMatch(raw))
                    {
                        return JsonValue.Create(MaskedAccount);
                    }

                    return aliases is not null && FrameAliases.NamesAnId(name) ? JsonValue.Create(aliases.Of(raw)) : value.DeepClone();
                default:
                    return value.DeepClone();
            }
        }

        string MaskText(string text) => account.Replace(WithoutToken(text, token), MaskedAccount);
    }

    /// <summary>
    /// <paramref name="text"/> with <paramref name="token"/> masked as it reads and URL-encoded (<c>%2F</c>, <c>%2B</c>, <c>%3D</c>, either case of the
    /// hex digits): a frame that carries a URL with <c>?token=</c> holds it encoded (the portals' lead, after review of the recorder fix).
    /// </summary>
    private static string WithoutToken(string text, string token)
    {
        var masked = text.Replace(token, MaskedToken, StringComparison.Ordinal);
        var encoded = Uri.EscapeDataString(token);
        return encoded == token ? masked : masked.Replace(encoded, MaskedToken, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Whether a line about to be written still holds <paramref name="token"/> (as it reads, or URL-encoded in either case) or a whole
    /// <paramref name="accountId"/> in any form: in its raw text, or in any name, string or number of the line or of the frame it carries once
    /// their escapes are undone. Throws on a line that is not one of the recorder's.
    /// </summary>
    internal static bool HoldsSecret(string line, string token, string accountId)
    {
        var account = AccountPattern(accountId);
        var encoded = Uri.EscapeDataString(token);
        if (Holds(line))
        {
            return true;
        }

        using var document = JsonDocument.Parse(line);
        if (Within(document.RootElement))
        {
            return true;
        }

        using var frame = JsonDocument.Parse(document.RootElement.GetProperty("frame").GetString()!);
        return Within(frame.RootElement);

        bool Holds(string text) =>
            text.Contains(token, StringComparison.Ordinal)
            || (encoded != token && text.Contains(encoded, StringComparison.OrdinalIgnoreCase))
            || account.IsMatch(text);

        bool Within(JsonElement element) => element.ValueKind switch
        {
            JsonValueKind.Object => element.EnumerateObject().Any(member => Holds(member.Name) || Within(member.Value)),
            JsonValueKind.Array => element.EnumerateArray().Any(Within),
            JsonValueKind.String => Holds(element.GetString()!),
            JsonValueKind.Number => Holds(element.GetRawText()),
            _ => false,
        };
    }

    private static Regex AccountPattern(string accountId) =>
        new($"(?<![0-9A-Za-z]){Regex.Escape(accountId)}(?![0-9A-Za-z])", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private string Line(int gameId, int cmd, long? sid, string capture, string frame)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            json.WriteStartObject();
            json.WriteString("at", _time.GetUtcNow());
            json.WriteNumber("game", gameId);
            json.WriteNumber("cmd", cmd);
            if (sid is { } session)
            {
                json.WriteNumber("sid", session);
            }
            else
            {
                json.WriteNull("sid");
            }

            json.WriteString("capture", capture);
            json.WriteString("frame", frame);
            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length) + "\n";
    }

    private void Write(int gameId, GameRecording recording, string line)
    {
        var bytes = Encoding.UTF8.GetBytes(line);
        try
        {
            if (recording.Bytes is null)
            {
                Directory.CreateDirectory(_directory);
                recording.Bytes = File.Exists(recording.Path) ? new FileInfo(recording.Path).Length : 0;
            }

            if (recording.Bytes + bytes.Length > _mostBytes)
            {
                recording.Ended = true;
                Log.Full(_logger, gameId, _mostBytes, recording.Path);
                ReadBack(gameId, recording);
                return;
            }

            using (var file = new FileStream(recording.Path, FileMode.Append, FileAccess.Write, FileShare.Read))
            {
                file.Write(bytes);
            }

            recording.Bytes += bytes.Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            recording.Ended = true;
            Log.WriteFailed(_logger, gameId, recording.Path, ex);
        }
    }

    /// <summary>
    /// The game's whole file read back with <see cref="HoldsSecret"/> against every token and account id this run has seen — the file is
    /// checked where it lies, before anyone takes it (the portals' lead, after review of the recorder fix): said with its count of lines and its
    /// size, which whoever takes it compares with <c>wc -l</c> and the file's size — the check has seen the whole file. A line that holds a secret,
    /// or that does not read, ends the game's recording and is said as a Warning: the file is then not to be taken.
    /// </summary>
    private void ReadBack(int gameId, GameRecording recording)
    {
        if (recording.Bytes is not > 0)
        {
            return;
        }

        var lines = 0;
        long bytes;
        try
        {
            using var file = new FileStream(recording.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            bytes = file.Length;
            using var reader = new StreamReader(file, Encoding.UTF8);
            while (reader.ReadLine() is { } line)
            {
                lines++;
                foreach (var (token, accountId) in recording.Seen)
                {
                    if (HoldsSecret(line, token, accountId))
                    {
                        recording.Ended = true;
                        Log.ReadBackHolds(_logger, gameId, lines, recording.Path);
                        return;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            // A line that is not the recorder's, a file gone: it cannot be shown clean, so it is not.
            recording.Ended = true;
            Log.ReadBackFailed(_logger, gameId, recording.Path, ex);
            return;
        }

        Log.ReadBackClean(_logger, gameId, lines, bytes, recording.Path);
    }

    /// <summary>One game's recording: which round it is capturing, how many jackpot rounds and whether an ordinary one so far.</summary>
    private sealed class GameRecording(string path)
    {
        public string Path { get; } = path;

        public long? Bytes { get; set; }

        public bool Ended { get; set; }

        public bool NoSecretsTold { get; set; }

        /// <summary>Every token and account id a connection handed while this game was being captured: what its file is read back against.</summary>
        public HashSet<(string Token, string AccountId)> Seen { get; } = [];

        /// <summary>The aliases of the people the game's jackpot-event frames name.</summary>
        public FrameAliases Aliases { get; } = new();

        public int JackpotRounds { get; private set; }

        public bool OrdinaryDone { get; private set; }

        /// <summary>"jackpot" or "ordinary" while a round is being captured, else null.</summary>
        public string? Capturing { get; private set; }

        /// <summary>A round opens: captured if it is a jackpot round within the cap, or the game's first ordinary one; any other ends the capture.</summary>
        public void Open(long? sid, bool isJackpot)
        {
            Capturing = null;
            if (sid is null)
            {
                return;
            }

            if (isJackpot && JackpotRounds < MostJackpotRounds)
            {
                JackpotRounds++;
                Capturing = "jackpot";
            }
            else if (!isJackpot && !OrdinaryDone)
            {
                OrdinaryDone = true;
                Capturing = "ordinary";
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "HIT frame recorder (game {GameId}): no token or account id to mask out of the frames; nothing written")]
        public static partial void NoSecrets(ILogger logger, int gameId);

        [LoggerMessage(Level = LogLevel.Information, Message = "HIT frame recorder (game {GameId}): {MostBytes} bytes reached in {Path}; recording ended")]
        public static partial void Full(ILogger logger, int gameId, long mostBytes, string path);

        [LoggerMessage(Level = LogLevel.Warning, Message = "HIT frame recorder (game {GameId}): writing {Path} failed; recording ended, the feed goes on")]
        public static partial void WriteFailed(ILogger logger, int gameId, string path, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "HIT frame recorder (game {GameId}): a frame could not be masked; nothing written, recording ended, the feed goes on")]
        public static partial void MaskFailed(ILogger logger, int gameId, Exception exception);

        [LoggerMessage(Level = LogLevel.Information, Message = "HIT frame recorder (game {GameId}): {Lines} lines, {Bytes} bytes of {Path} read back, none holds a secret")]
        public static partial void ReadBackClean(ILogger logger, int gameId, int lines, long bytes, string path);

        [LoggerMessage(Level = LogLevel.Warning, Message = "HIT frame recorder (game {GameId}): line {Line} of {Path} holds a secret; recording ended, do not take the file")]
        public static partial void ReadBackHolds(ILogger logger, int gameId, int line, string path);

        [LoggerMessage(Level = LogLevel.Warning, Message = "HIT frame recorder (game {GameId}): {Path} could not be read back; recording ended, do not take the file")]
        public static partial void ReadBackFailed(ILogger logger, int gameId, string path, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "HIT frame recorder (game {GameId}): a secret was still in a masked frame; nothing written, recording ended, the feed goes on")]
        public static partial void SecretSurvived(ILogger logger, int gameId);
    }
}

/// <summary>
/// The aliases a game's jackpot-event frames give the people they name: <c>p1</c>, <c>p2</c>… in the order first seen, one value one alias for
/// as long as the recorder runs. Not thread-safe: the recorder uses it under its lock.
/// </summary>
public sealed class FrameAliases
{
    private readonly Dictionary<string, string> _of = new(StringComparer.Ordinal);

    /// <summary>The alias of <paramref name="value"/>, given now if it has none yet.</summary>
    public string Of(string value)
    {
        if (!_of.TryGetValue(value, out var alias))
        {
            alias = string.Create(CultureInfo.InvariantCulture, $"p{_of.Count + 1}");
            _of.Add(value, alias);
        }

        return alias;
    }

    /// <summary>
    /// Whether a number under <paramref name="name"/> is taken for a person's id: a name ending in "id", any case, but the round's <c>sid</c>
    /// and the game's <c>gid</c>.
    /// </summary>
    public static bool NamesAnId(string? name) =>
        name is not null && name.EndsWith("id", StringComparison.OrdinalIgnoreCase)
        && !name.Equals("sid", StringComparison.OrdinalIgnoreCase) && !name.Equals("gid", StringComparison.OrdinalIgnoreCase);
}

/// <summary>A connection's secrets to mask out of what is recorded: the seed's access token and the feed account's id.</summary>
public sealed record HitFrameSecrets(string? Token, string? AccountId)
{
    /// <summary>The access token of an auth frame <c>[1, zone, "", "", {"accessToken": …}]</c>, or null when it does not read so.</summary>
    public static string? TokenOf(string authFrame)
    {
        try
        {
            using var document = JsonDocument.Parse(authFrame);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Array && root.GetArrayLength() >= 5 && root[4].ValueKind == JsonValueKind.Object
                && root[4].TryGetProperty("accessToken", out var token) && token.ValueKind == JsonValueKind.String
                ? token.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
