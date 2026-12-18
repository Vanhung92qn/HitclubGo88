using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games;

/// <summary>
/// The operator's two commands on a game, for a command line — the worker's <c>game-switch</c> and <c>game-status</c>
/// (docs/VAN-HANH.md "Tạm dừng một game"; docs/THIET-KE-P5.md §4.14). Each answers with ONE line of JSON on the output,
/// says what went wrong on the error stream, and exits with a code a script branches on. Neither throws: what it meets
/// is the third exit code.
/// </summary>
/// <remarks>
/// The codes are 0, 3 and 4 — none that something else on the way returns (review P5.6 round 4, M4-10): 1 is what
/// <c>docker exec</c> itself answers when the container is not running or does not exist, and what a process that died
/// leaves; 2 is the worker's refusal of a command it does not have (Platform.Infrastructure.Hosting.HostArguments: an
/// image of before these commands); 125–127 are Docker's "could not run it"; 128 and above, a signal.
/// </remarks>
public static class GameCommands
{
    public const string SwitchName = "game-switch";
    public const string StatusName = "game-status";

    /// <summary>Done: the switch is as asked (changed now, or already so); or the status was read.</summary>
    public const int Done = 0;

    /// <summary>Refused: the game has no switch — it is not a game this database knows.</summary>
    public const int UnknownGame = 3;

    /// <summary>Could not run: the arguments are not a command, or the database is out of reach.</summary>
    public const int CouldNotRun = 4;

    public const string SwitchUsage = $"usage: {SwitchName} <game id> open|close --by <name> [--note <text>]";
    public const string StatusUsage = $"usage: {StatusName} <game id>";

    private static readonly JsonSerializerOptions Compact = new() { WriteIndented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// <c>game-switch &lt;game id&gt; open|close --by &lt;name&gt; [--note &lt;text&gt;]</c>: one line,
    /// <c>{"game":…,"changed":…,"before":{…},"after":{…},"switch_unknown_to_driver":…,"tell_after_seconds":…}</c> — the
    /// row before and after; the same row twice, and <c>"changed":false</c>, when the game was already as asked and
    /// nothing was written. The last two fields, and the sentence that may follow them, are those of
    /// <c>game-status</c> (<see cref="Tell"/>): a close just written answers <c>null</c> — it cannot tell yet — and
    /// after how many seconds the status can.
    /// </summary>
    /// <param name="arguments">What follows the command's name.</param>
    public static Task<int> SwitchAsync(GameSwitchStore switches, string[] arguments, TextWriter output, TextWriter errors, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(switches);
        return SwitchAsync(switches.SetAsync, arguments, output, errors, cancellationToken);
    }

    /// <summary>
    /// TEST SEAM ONLY — production never calls this: the worker calls the overload above, which passes
    /// <see cref="GameSwitchStore.SetAsync"/> and nothing else. A test passes that same method wrapped, to keep the status the
    /// line was printed from: the seconds the line says are then checked against the database's own two readings of its
    /// clock, not against a window a slow machine falls out of.
    /// </summary>
    internal static async Task<int> SwitchAsync(
        Func<short, bool, string, string?, CancellationToken, Task<(GameSwitchRow Before, GameSwitchRow After, GameStatus Status)?>> set,
        string[] arguments,
        TextWriter output,
        TextWriter errors,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(set);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errors);
        if (!TryReadSwitch(arguments, out var game, out var open, out var by, out var note))
        {
            await errors.WriteLineAsync(SwitchUsage).ConfigureAwait(false);
            return CouldNotRun;
        }

        (GameSwitchRow Before, GameSwitchRow After, GameStatus Status)? changed;
        try
        {
            changed = await set(game, open, by, note, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await errors.WriteLineAsync($"{SwitchName} could not run, so the switch of game {game} is NOT known to be {(open ? "open" : "closed")}: {DatabaseErrors.Describe(ex)}")
                .ConfigureAwait(false);
            return CouldNotRun;
        }

        if (changed is not { } rows)
        {
            await errors.WriteLineAsync($"{SwitchName}: game {game} has no switch — a game gets its row from the migration that brings it; nothing was changed")
                .ConfigureAwait(false);
            return UnknownGame;
        }

        var line = new JsonObject
        {
            ["game"] = rows.After.GameId,
            ["changed"] = rows.Before != rows.After,
            ["before"] = Json(rows.Before),
            ["after"] = Json(rows.After),
        };
        Tell(line, rows.Status);
        await output.WriteLineAsync(line.ToJsonString(Compact)).ConfigureAwait(false);
        return Done;
    }

    /// <summary>
    /// <c>game-status &lt;game id&gt;</c>: ONE line of JSON — the switch, whose the lease is and for how long, the newest
    /// round's status and age — as the database has them at one instant, and whether the host that drives the game
    /// knows the switch (<see cref="Tell"/>). For a probe after a deploy, and for an operator.
    /// </summary>
    public static Task<int> StatusAsync(GameSwitchStore switches, string[] arguments, TextWriter output, TextWriter errors, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(switches);
        return StatusAsync(switches.ReadStatusAsync, arguments, output, errors, cancellationToken);
    }

    /// <summary>
    /// TEST SEAM ONLY — production never calls this: the worker calls the overload above, which passes
    /// <see cref="GameSwitchStore.ReadStatusAsync(short, CancellationToken)"/> and nothing else. For the same reason as the
    /// switch command's.
    /// </summary>
    internal static async Task<int> StatusAsync(
        Func<short, CancellationToken, Task<GameStatus?>> read, string[] arguments, TextWriter output, TextWriter errors, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errors);
        if (arguments is not [var id] || !TryGame(id, out var game))
        {
            await errors.WriteLineAsync(StatusUsage).ConfigureAwait(false);
            return CouldNotRun;
        }

        GameStatus? status;
        try
        {
            status = await read(game, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await errors.WriteLineAsync($"{StatusName} could not run, so nothing is known of game {game}: {DatabaseErrors.Describe(ex)}").ConfigureAwait(false);
            return CouldNotRun;
        }

        if (status is null)
        {
            await errors.WriteLineAsync($"{StatusName}: game {game} has no switch — it is not a game this database knows").ConfigureAwait(false);
            return UnknownGame;
        }

        var line = new JsonObject
        {
            ["game"] = status.Switch.GameId,
            ["at"] = Instant(status.At),
            ["switch"] = Json(status.Switch),
            ["lease"] = status.Lease is { } lease
                ? new JsonObject
                {
                    ["holder_host"] = lease.HolderHost,
                    ["epoch"] = lease.Epoch,
                    ["held"] = lease.Held,
                    ["offered"] = lease.Offered,
                    ["held_seconds"] = Seconds(lease.HeldSeconds),
                    ["expires_in_seconds"] = Seconds(lease.ExpiresInSeconds),
                }
                : null,
            ["round"] = status.Round is { } round
                ? new JsonObject
                {
                    ["sid"] = round.Sid,
                    ["status"] = RoundStatusName(round.Status),
                    ["age_seconds"] = Seconds(round.AgeSeconds),
                    ["closes_in_seconds"] = Seconds(round.ClosesInSeconds),
                    // Until the latest its own schedule lets it stand in its state, for the deploy's probe (docs/VAN-HANH.md): Aviator's flight
                    // alone; null for every other game and state.
                    ["deadline_in_seconds"] = Seconds(round.DeadlineInSeconds),
                }
                : null,
            // A live game's rhythm, for the deploy's probe (docs/VAN-HANH.md): null for every other game.
            ["cadence"] = status.Cadence is { } cadence
                ? new JsonObject
                {
                    ["rounds"] = cadence.Rounds,
                    ["closed_seconds"] = Seconds(cadence.ClosedSeconds),
                    ["settled_seconds"] = Seconds(cadence.SettledSeconds),
                }
                : null,
        };
        Tell(line, status);
        await output.WriteLineAsync(line.ToJsonString(Compact)).ConfigureAwait(false);
        return Done;
    }

    /// <summary>
    /// The end of both commands' line — whether the host that drives knows the switch, as a value a script branches on:
    /// <list type="bullet">
    /// <item><c>"switch_unknown_to_driver":true</c> and a <c>"warning"</c>: a round opened after the switch was closed,
    ///   and it — or its schedule — is still running;</item>
    /// <item><c>false</c>, and nothing after it: the game is open, or closed and honoured;</item>
    /// <item><c>null</c>, <c>"tell_after_seconds":N</c> and a <c>"pending"</c> sentence: cannot tell yet — look again
    ///   after N seconds.</item>
    /// </list>
    /// <c>"tell_after_seconds"</c> is always there, null unless the answer is null
    /// (<see cref="GameStatus.SwitchUnknownToDriver"/>, <see cref="GameStatus.TellAfterSeconds"/>).
    /// </summary>
    private static void Tell(JsonObject line, GameStatus status)
    {
        var unknown = status.SwitchUnknownToDriver;
        var game = status.Switch.GameId.ToString(CultureInfo.InvariantCulture);
        line["switch_unknown_to_driver"] = unknown is { } known ? JsonValue.Create(known) : null;
        line["tell_after_seconds"] = Seconds(status.TellAfterSeconds);
        if (unknown == true && status.Round is { } round)
        {
            line["warning"] =
                $"round #{round.Sid.ToString(CultureInfo.InvariantCulture)} opened after the switch was closed: the host that drives game {game} "
                + "does not know the switch — an older game host, a rollout that has not finished: finish the rollout. (A round whose opening was "
                + "in flight when the switch closed reads the same: no round follows that one, and this ends with its schedule.)";
        }
        else if (unknown is null)
        {
            var after = Seconds(status.TellAfterSeconds)!.ToJsonString();
            line["pending"] = $"cannot tell yet whether the host that drives game {game} knows the switch: look again after {after} s";
        }
    }

    private static bool TryReadSwitch(string[] arguments, out short game, out bool open, out string by, out string? note)
    {
        game = 0;
        open = false;
        by = "";
        note = null;
        if (arguments.Length < 2 || !TryGame(arguments[0], out game) || arguments[1] is not ("open" or "close"))
        {
            return false;
        }

        open = arguments[1] == "open";
        string? who = null;
        for (var i = 2; i < arguments.Length; i += 2)
        {
            if (i + 1 >= arguments.Length)
            {
                return false;
            }

            switch (arguments[i])
            {
                case "--by" when who is null:
                    who = arguments[i + 1];
                    break;
                case "--note" when note is null:
                    note = arguments[i + 1];
                    break;
                default:
                    return false;
            }
        }

        // The row's own limits (V012), told here as usage rather than as a constraint's name.
        if (string.IsNullOrWhiteSpace(who) || who.Trim().Length > 100 || note is { Length: > 500 })
        {
            return false;
        }

        by = who;
        return true;
    }

    private static bool TryGame(string text, out short game) =>
        short.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out game) && game > 0;

    private static JsonObject Json(GameSwitchRow row) => new()
    {
        ["open"] = row.Open,
        ["changed_at"] = Instant(row.ChangedAt),
        ["changed_by"] = row.ChangedBy,
        ["note"] = row.Note,
    };

    private static string Instant(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    private static JsonValue? Seconds(double? seconds) => seconds is { } value ? JsonValue.Create(Math.Round(value, 1)) : null;

    private static string RoundStatusName(short status) => status switch
    {
        1 => "open",
        2 => "closed",
        3 => "settled",
        4 => "voided",
        5 => "voiding",
        _ => status.ToString(CultureInfo.InvariantCulture),
    };
}
