using System.Globalization;
using System.Text;
using System.Text.Json;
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
/// every frame, wherever they stand; a connection whose token or account id cannot be read records nothing. A write that fails is logged and that
/// game's recording ends: the feed itself is never stopped by its recorder.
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

            Write(game.GameId, recording, Line(game.GameId, cmd, sid, capture, Masked(frame, token, accountId)));
        }
    }

    /// <summary><paramref name="frame"/> with every <paramref name="token"/> and every whole <paramref name="accountId"/> masked.</summary>
    internal static string Masked(string frame, string token, string accountId) =>
        Regex.Replace(
            frame.Replace(token, MaskedToken, StringComparison.Ordinal),
            $"(?<![0-9A-Za-z]){Regex.Escape(accountId)}(?![0-9A-Za-z])", MaskedAccount, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private string Line(int gameId, int cmd, long? sid, string capture, string frame)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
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

    /// <summary>One game's recording: which round it is capturing, how many jackpot rounds and whether an ordinary one so far.</summary>
    private sealed class GameRecording(string path)
    {
        public string Path { get; } = path;

        public long? Bytes { get; set; }

        public bool Ended { get; set; }

        public bool NoSecretsTold { get; set; }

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
    }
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
