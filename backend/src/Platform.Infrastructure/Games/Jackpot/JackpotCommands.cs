using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Jackpot;

/// <summary>
/// The operator's jackpot commands (docs/THIET-KE-HU.md model A — LAB ONLY; docs/VAN-HANH.md "Hũ"), run once in the worker's
/// container by a person: <c>jackpot-pop</c> asks a game's open round to pop on a gate and waits for that round's close to
/// decide; <c>jackpot-status</c> shows the pool and the newest asks. Each prints ONE line of JSON on stdout — no log line,
/// no credential. Exit codes (server-39's, one set for every game): 0 popped / shown, 3 no jackpot for the game, 4 could not
/// run (arguments refused, no database), 5 refused or cancelled — the reason in the line —, 6 still undecided after the
/// wait.
/// </summary>
public static class JackpotCommands
{
    public const string PopName = "jackpot-pop";
    public const string StatusName = "jackpot-status";

    public const int Done = 0;
    public const int NoJackpot = 3;
    public const int CouldNotRun = 4;
    public const int Refused = 5;
    public const int Undecided = 6;

    public const string PopUsage = $"usage: {PopName} <game id> --gate <eid> --by <name> [--note <text>]";
    public const string StatusUsage = $"usage: {StatusName} <game id>";

    /// <summary>How long <c>jackpot-pop</c> waits for the round's close: a round's betting is under half a minute.</summary>
    public static readonly TimeSpan DecisionWait = TimeSpan.FromSeconds(90);

    private static readonly TimeSpan DecisionPoll = TimeSpan.FromMilliseconds(500);

    private static readonly JsonSerializerOptions Compact = new() { WriteIndented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// The premise of the strict gate (THIET-KE-HU, "Bầu Cua theo Mô hình A"; lead 2026-10-18, choice (a)): while a game's
    /// jackpot is on, every kind-1 account is the owner's. The worker's create-account keeps it: refused — why, or null when
    /// it may go on — unless the operator says the account is the owner's (<c>--owner-account</c>).
    /// </summary>
    public static string? RefusesAnAccount(IConfiguration configuration, bool ownerAccount)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (ownerAccount)
        {
            return null;
        }

        var on = JackpotSwitch.On(configuration);
        if (on.Count > 0)
        {
            return $"the jackpot of game {string.Join(", ", on.Select(game => game.ToString(CultureInfo.InvariantCulture)))} is on, and it pays no account but the owner's while sign-up is closed: add --owner-account if this account is the owner's";
        }

        // Set-result (chỉnh cầu) is on whenever sign-up is closed; it forges a road only the owner may see, so the same
        // premise holds — every kind-1 account is the owner's.
        return IdentityOptions.RegistrationClosed(configuration)
            ? "set-result is on while sign-up is closed, and it forges a road shown only to the owner: add --owner-account if this account is the owner's"
            : null;
    }

    /// <summary>
    /// <c>jackpot-pop &lt;game id&gt; --gate &lt;eid&gt; --by &lt;name&gt; [--note &lt;text&gt;]</c>: the game's family asks its
    /// open round (<paramref name="askers"/>), then the command waits up to <paramref name="wait"/> for the round's close to
    /// decide (popped, or cancelled with the reason the operator is told).
    /// </summary>
    public static async Task<int> PopAsync(
        IConfiguration configuration,
        JackpotStore store,
        IReadOnlyList<IJackpotRoundAsker> askers,
        string[] arguments,
        TextWriter output,
        TextWriter errors,
        TimeSpan wait,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(askers);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errors);
        ArgumentNullException.ThrowIfNull(time);
        if (!TryReadPop(arguments, out var game, out var gate, out var by, out var note))
        {
            await errors.WriteLineAsync(PopUsage).ConfigureAwait(false);
            return CouldNotRun;
        }

        var (on, off) = JackpotSwitch.Read(configuration, game);
        var asker = askers.FirstOrDefault(candidate => candidate.Games.Contains(game));
        if (!on || asker is null)
        {
            await WriteAsync(output, new JsonObject { ["ok"] = false, ["game"] = game, ["off"] = off ?? "no game family asks for this game" }).ConfigureAwait(false);
            return NoJackpot;
        }

        if (gate >= asker.Gates(game))
        {
            await errors.WriteLineAsync($"{PopName}: game {game} has gates 0 to {asker.Gates(game) - 1}").ConfigureAwait(false);
            return CouldNotRun;
        }

        JackpotAsked asked;
        try
        {
            asked = await asker.AskAsync(game, gate, by, note, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await errors.WriteLineAsync($"{PopName} could not run, so no pop was asked of game {game}: {DatabaseErrors.Describe(ex)}").ConfigureAwait(false);
            return CouldNotRun;
        }

        if (asked.Pop is not { } pop || !asked.Stands)
        {
            var refused = new JsonObject { ["ok"] = false, ["game"] = game, ["reason"] = asked.Refusal };
            if (asked.Pop is { } written)
            {
                refused["pop"] = Json(written);
            }

            await WriteAsync(output, refused).ConfigureAwait(false);
            return Refused;
        }

        var until = time.GetUtcNow() + wait;
        while (true)
        {
            var now = await store.ReadPopAsync(pop.Id, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"The jackpot ask {pop.Id} is gone.");
            switch (now.Status)
            {
                case JackpotPopStatus.Popped:
                    var shares = await store.ReadSharesAsync(now.Id, JackpotStore.WinnersShown, cancellationToken).ConfigureAwait(false);
                    var line = new JsonObject { ["ok"] = true, ["game"] = game, ["pop"] = Json(now) };
                    line["shares"] = new JsonArray([.. shares.Select(share => (JsonNode)new JsonObject
                    {
                        ["playerId"] = share.PlayerId,
                        ["name"] = share.DisplayName,
                        ["stake"] = share.Stake,
                        ["won"] = share.Won,
                    })]);
                    await WriteAsync(output, line).ConfigureAwait(false);
                    return Done;
                case JackpotPopStatus.Cancelled:
                    await WriteAsync(output, new JsonObject { ["ok"] = false, ["game"] = game, ["reason"] = now.Reason, ["pop"] = Json(now) }).ConfigureAwait(false);
                    return Refused;
            }

            if (time.GetUtcNow() >= until)
            {
                await WriteAsync(output, new JsonObject { ["ok"] = false, ["game"] = game, ["undecided"] = true, ["pop"] = Json(now) }).ConfigureAwait(false);
                return Undecided;
            }

            await Task.Delay(DecisionPoll, time, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary><c>jackpot-status &lt;game id&gt;</c>: whether it runs (and why not), the pool, and the ten newest asks.</summary>
    public static async Task<int> StatusAsync(IConfiguration configuration, JackpotStore store, string[] arguments, TextWriter output, TextWriter errors, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errors);
        if (arguments is not [var id] || !TryGame(id, out var game))
        {
            await errors.WriteLineAsync(StatusUsage).ConfigureAwait(false);
            return CouldNotRun;
        }

        JackpotPool? pool;
        IReadOnlyList<JackpotPop> asks;
        try
        {
            pool = await store.ReadPoolAsync(game, cancellationToken).ConfigureAwait(false);
            asks = pool is null ? [] : await store.ReadAsksAsync(game, 10, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await errors.WriteLineAsync($"{StatusName} could not run: {DatabaseErrors.Describe(ex)}").ConfigureAwait(false);
            return CouldNotRun;
        }

        var (on, off) = JackpotSwitch.Read(configuration, game);
        if (pool is null)
        {
            await WriteAsync(output, new JsonObject { ["ok"] = false, ["game"] = game, ["off"] = "the game has no pool: a game gets its row from the migration that brings its jackpot" }).ConfigureAwait(false);
            return NoJackpot;
        }

        await WriteAsync(output, new JsonObject
        {
            ["ok"] = true,
            ["game"] = game,
            ["on"] = on,
            ["off"] = off,
            ["pool"] = new JsonObject
            {
                ["amount"] = pool.Amount,
                ["seed"] = pool.Seed,
                ["contributionBps"] = pool.ContributionBasisPoints,
                ["cap"] = pool.Cap,
                ["lastRoundId"] = pool.LastRoundId,
                ["updatedAt"] = pool.UpdatedAt,
            },
            ["asks"] = new JsonArray([.. asks.Select(ask => (JsonNode)Json(ask))]),
        }).ConfigureAwait(false);
        return Done;
    }

    private static bool TryReadPop(string[] arguments, out short game, out int gate, out string by, out string? note)
    {
        game = 0;
        gate = -1;
        by = string.Empty;
        note = null;
        if (arguments.Length < 1 || !TryGame(arguments[0], out game))
        {
            return false;
        }

        string? who = null;
        for (var i = 1; i < arguments.Length; i += 2)
        {
            if (i + 1 >= arguments.Length)
            {
                return false;
            }

            var value = arguments[i + 1];
            switch (arguments[i])
            {
                case "--gate" when gate < 0 && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var eid):
                    gate = eid;
                    break;
                case "--by" when who is null && value.Trim().Length is >= 1 and <= 100:
                    who = value.Trim();
                    break;
                case "--note" when note is null && value.Length <= 500:
                    note = value;
                    break;
                default:
                    return false;
            }
        }

        by = who ?? string.Empty;
        return gate >= 0 && who is not null;
    }

    private static bool TryGame(string text, out short game) =>
        short.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out game) && game > 0;

    private static JsonObject Json(JackpotPop pop) => new()
    {
        ["id"] = pop.Id,
        ["roundId"] = pop.RoundId,
        ["gn"] = pop.Gn,
        ["gate"] = pop.Gate,
        ["askedAt"] = pop.AskedAt,
        ["askedBy"] = pop.AskedBy,
        ["note"] = pop.Note,
        ["status"] = pop.Status.ToString().ToLowerInvariant(),
        ["decidedAt"] = pop.DecidedAt,
        ["reason"] = pop.Reason,
        ["amount"] = pop.Amount,
        ["results"] = pop.Results is { } results ? new JsonArray([.. results.Select(result => (JsonNode)result)]) : null,
    };

    private static Task WriteAsync(TextWriter output, JsonObject line) => output.WriteLineAsync(line.ToJsonString(Compact));
}
