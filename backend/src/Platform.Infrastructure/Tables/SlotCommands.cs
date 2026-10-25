using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Platform.Core.Ledger;

namespace Platform.Infrastructure.Tables;

/// <summary>
/// The operator's and the deploy script's commands on the card tables — the worker's <c>tables-switch</c>,
/// <c>tables-list</c>, <c>tables-void</c> and <c>tables-collect-rake</c> (docs/THIET-KE-P6.md §4.4, the deploy's step 2;
/// §5.16; measurement M1). Each answers with ONE line of JSON on the
/// output, says what went wrong on the error stream, and exits with a code a script branches on — the codes of
/// <c>game-switch</c> / <c>game-status</c> (Platform.Infrastructure.Games.GameCommands): 0 done, 3 refused, 4 could not
/// run or cannot tell. Neither throws.
/// </summary>
public static class SlotCommands
{
    public const string SwitchName = "tables-switch";
    public const string ListName = "tables-list";
    public const string VoidName = "tables-void";
    public const string CollectRakeName = "tables-collect-rake";

    /// <summary>
    /// What each seat of a round an operator voided is left: the platform's sentence for a round voided and refunded on a
    /// fault (docs/THIET-KE-P6.md §12, p — the table's own <c>TableWords.RoundVoidedByFault</c>, held equal by a test of the
    /// game host). A sentence of its own for a void long after the round is the owner's to write.
    /// </summary>
    public const string OperatorVoidNotice = TableNotices.RoundRefunded;

    /// <summary>Done: the target serves (switched now, or already so); or the slots were read.</summary>
    public const int Done = 0;

    /// <summary>Refused: nothing was written, and the line says why (<see cref="SwitchRefusal"/>).</summary>
    public const int Refused = 3;

    /// <summary>Could not run, or cannot tell: the arguments are not a command, the database is out of reach, or the switch's answer was lost.</summary>
    public const int CouldNotRun = 4;

    /// <summary>The longest name of whoever asks: kept by the database (<see cref="CardTableStore.LongestName"/>).</summary>
    private const int LongestName = CardTableStore.LongestName;

    public const string SwitchUsage = $"usage: {SwitchName} --to <slot> --limit <seconds> --by <name>";
    public const string ListUsage = $"usage: {ListName}";
    public const string VoidUsage = $"usage: {VoidName} --round <id> --by <name> --note <why>";
    public const string CollectRakeUsage = $"usage: {CollectRakeName}";

    /// <summary>The longest note an operator's void takes: kept on the round (<see cref="CardTableStore.LongestNote"/>).</summary>
    private const int LongestNote = CardTableStore.LongestNote;

    private static readonly JsonSerializerOptions Compact = new() { WriteIndented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// <c>tables-switch --to &lt;slot&gt; --limit &lt;seconds&gt; --by &lt;name&gt;</c>: the switch of the serving slot
    /// (<see cref="CardTableStore.SwitchServingAsync"/>). One line: <c>{"outcome":"switched"|"already serving"|"refused",
    /// "to":…,"by":…,"limit_seconds":…,…}</c> — for a switch, the slots set retiring, their <c>retire_by</c> and the rounds they
    /// still play (what a limit of 0 voids at once); for a refusal, <c>why</c> and <c>detail</c>. Nothing on the output
    /// when it could not tell: run it again — it is idempotent — or read <c>tables-list</c>.
    /// </summary>
    /// <remarks><c>--by</c> is kept with the switch, one row of <c>game.card_host_switch</c>, and told back in the line.</remarks>
    public static async Task<int> SwitchAsync(CardTableStore store, string[] arguments, TextWriter output, TextWriter errors, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errors);
        if (!TryReadSwitch(arguments, out var to, out var limit, out var by))
        {
            await errors.WriteLineAsync(SwitchUsage).ConfigureAwait(false);
            return CouldNotRun;
        }

        ServingSwitch outcome;
        try
        {
            outcome = await store.SwitchServingAsync(to, limit, by, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await errors.WriteLineAsync($"{SwitchName} could not run, so slot {to} is NOT known to serve: {ex.GetType().Name}: {ex.Message}").ConfigureAwait(false);
            return CouldNotRun;
        }

        var line = new JsonObject { ["to"] = to, ["by"] = by, ["limit_seconds"] = (long)limit.TotalSeconds };
        switch (outcome)
        {
            case ServingSwitch.Switched switched:
                line["outcome"] = "switched";
                line["retiring"] = new JsonArray([.. switched.Retiring.Select(slot => (JsonNode?)JsonValue.Create(slot))]);
                line["retire_by"] = switched.RetireBy is { } retireBy ? Instant(retireBy) : null;
                line["rounds_playing_on_retiring"] = switched.RoundsPlayingOnRetiring;
                break;
            case ServingSwitch.AlreadyServing:
                line["outcome"] = "already serving";
                break;
            case ServingSwitch.Refused refused:
                line["outcome"] = "refused";
                line["why"] = RefusalName(refused.Why);
                line["detail"] = refused.Detail;
                await output.WriteLineAsync(line.ToJsonString(Compact)).ConfigureAwait(false);
                await errors.WriteLineAsync($"{SwitchName}: refused, nothing was changed — {refused.Detail}").ConfigureAwait(false);
                return Refused;
            case ServingSwitch.Unknown:
                await errors.WriteLineAsync(
                    $"{SwitchName}: the switch to slot {to} was sent and its answer was lost — it may have been applied. Run it again (it is idempotent), or read {ListName}")
                    .ConfigureAwait(false);
                return CouldNotRun;
            default:
                await errors.WriteLineAsync($"{SwitchName}: the database could not be asked; nothing was changed").ConfigureAwait(false);
                return CouldNotRun;
        }

        await output.WriteLineAsync(line.ToJsonString(Compact)).ConfigureAwait(false);
        return Done;
    }

    /// <summary>
    /// <c>tables-list</c>: ONE line, <c>{"slots":[{"slot":…,"state":"stopped"|"serving"|"retiring","epoch":…,"held":…,
    /// "heartbeat_age_seconds":…,"ready":…,"ready_at":…,"retire_by":…,"open_tables":…,"rounds_playing":…,
    /// "rounds_quarantined":…}, …]}</c> — every slot at one instant of the database's clock (<see cref="CardTableStore.ReadSlotsAsync"/>).
    /// </summary>
    public static async Task<int> ListAsync(CardTableStore store, string[] arguments, TextWriter output, TextWriter errors, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errors);
        if (arguments.Length != 0)
        {
            await errors.WriteLineAsync(ListUsage).ConfigureAwait(false);
            return CouldNotRun;
        }

        StoreAnswer<ImmutableArray<SlotStatus>> answer;
        try
        {
            answer = await store.ReadSlotsAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await errors.WriteLineAsync($"{ListName} could not run: {ex.GetType().Name}: {ex.Message}").ConfigureAwait(false);
            return CouldNotRun;
        }

        if (answer is not StoreAnswer<ImmutableArray<SlotStatus>>.Done { Value: var slots })
        {
            await errors.WriteLineAsync($"{ListName}: the database could not be asked").ConfigureAwait(false);
            return CouldNotRun;
        }

        var line = new JsonObject { ["slots"] = new JsonArray([.. slots.Select(slot => (JsonNode?)Json(slot))]) };
        await output.WriteLineAsync(line.ToJsonString(Compact)).ConfigureAwait(false);
        return Done;
    }

    /// <summary>
    /// <c>tables-void --round &lt;id&gt; --by &lt;name&gt; --note &lt;why&gt;</c>: an operator's void of one round
    /// (<see cref="CardTableStore.OperatorVoidAsync"/>) — a quarantined round, or one in doubt, or one whose host's slot was
    /// taken since. One line: <c>{"round":…,"by":…,"note":…,"outcome":"voided"|"already voided"|"refused",…}</c> — for a
    /// void, its ledger transaction and each seat's main balance after it; for a refusal, <c>why</c> and <c>detail</c>
    /// (exit 3: the round is settled, plays at a live table, does not exist, its void's brake refuses — a stack below its
    /// hold — or its void's key is another intent's). Nothing on the output when it cannot tell (exit 4): run it again —
    /// it is idempotent.
    /// </summary>
    /// <remarks><c>--by</c> and <c>--note</c> are kept on the round (<c>voided_by</c>, <c>void_note</c>; reason 5) and told back in the line.</remarks>
    public static async Task<int> VoidAsync(CardTableStore store, string[] arguments, TextWriter output, TextWriter errors, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errors);
        if (!TryReadVoid(arguments, out var round, out var by, out var note))
        {
            await errors.WriteLineAsync(VoidUsage).ConfigureAwait(false);
            return CouldNotRun;
        }

        MoneyOutcome<VoidedRound, OperatorVoidRefusal> outcome;
        try
        {
            outcome = await store.OperatorVoidAsync(round, OperatorVoidNotice, by, note, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await errors.WriteLineAsync($"{VoidName} could not run, so round {round} is NOT known to be voided: {ex.GetType().Name}: {ex.Message}").ConfigureAwait(false);
            return CouldNotRun;
        }

        var line = new JsonObject { ["round"] = round, ["by"] = by, ["note"] = note };
        switch (outcome)
        {
            case MoneyOutcome<VoidedRound, OperatorVoidRefusal>.Applied applied:
                line["outcome"] = applied.Replayed ? "already voided" : "voided";
                line["transaction"] = applied.TransactionId;
                line["seats"] = new JsonArray([.. applied.Value.Seats.Select(seat => (JsonNode?)new JsonObject
                {
                    ["seat"] = seat.Seat,
                    ["player"] = seat.PlayerId,
                    ["main"] = seat.Balance,
                })]);
                await output.WriteLineAsync(line.ToJsonString(Compact)).ConfigureAwait(false);
                return Done;
            case MoneyOutcome<VoidedRound, OperatorVoidRefusal>.Refused refused:
                return await RefuseAsync(line, refused.Why switch
                {
                    OperatorVoidRefusal.NoSuchRound => ("no such round", $"no round has id {round}"),
                    OperatorVoidRefusal.RoundSettled => ("round settled", $"round {round} is settled: its result stands"),
                    _ => ("playing at a live table", $"round {round} plays at an open table of the host that holds its slot and still beats: that host plays it — close its table first, or wait until that host has been silent for {CardTableStore.OperatorVoidHolderSilentFor.TotalSeconds:0} s"),
                }).ConfigureAwait(false);
            case MoneyOutcome<VoidedRound, OperatorVoidRefusal>.Invalid invalid:
                return await RefuseAsync(line, ("void refused by its brake", $"round {round}: {invalid.Detail} — its money must be put right before it can be voided")).ConfigureAwait(false);
            case MoneyOutcome<VoidedRound, OperatorVoidRefusal>.Conflict conflict:
                return await RefuseAsync(line, ("void key conflict", string.Create(
                    CultureInfo.InvariantCulture, $"the key of round {round}'s void is applied by another intent (ledger transaction {conflict.AppliedTransactionId}): look at it in the ledger"))).ConfigureAwait(false);
            case MoneyOutcome<VoidedRound, OperatorVoidRefusal>.Unknown unknown:
                await errors.WriteLineAsync($"{VoidName}: the void of round {round} has no known outcome ({unknown.Cause}) — run it again (it is idempotent)").ConfigureAwait(false);
                return CouldNotRun;
            default:
                await errors.WriteLineAsync($"{VoidName}: the database could not be asked; nothing was voided").ConfigureAwait(false);
                return CouldNotRun;
        }

        async Task<int> RefuseAsync(JsonObject refusal, (string Why, string Detail) said)
        {
            refusal["outcome"] = "refused";
            refusal["why"] = said.Why;
            refusal["detail"] = said.Detail;
            await output.WriteLineAsync(refusal.ToJsonString(Compact)).ConfigureAwait(false);
            await errors.WriteLineAsync($"{VoidName}: refused, nothing was changed — {said.Detail}").ConfigureAwait(false);
            return Refused;
        }
    }

    /// <summary>
    /// <c>tables-collect-rake</c>: the collection of the pending card rake into house_rake
    /// (<see cref="CardTableStore.CollectPendingRakeAsync"/>) — safe while tables settle, and as often as it is run. One
    /// line: <c>{"outcome":"collected"|"already collected"|"nothing pending",…}</c> — what it moved, from how many accounts,
    /// and its ledger transaction. Nothing on the output when it cannot tell (exit 4): run it again.
    /// </summary>
    public static async Task<int> CollectRakeAsync(CardTableStore store, string[] arguments, TextWriter output, TextWriter errors, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errors);
        if (arguments.Length != 0)
        {
            await errors.WriteLineAsync(CollectRakeUsage).ConfigureAwait(false);
            return CouldNotRun;
        }

        MoneyOutcome<CollectedRake, RakeCollectionRefusal> outcome;
        try
        {
            outcome = await store.CollectPendingRakeAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await errors.WriteLineAsync($"{CollectRakeName} could not run: {ex.GetType().Name}: {ex.Message}").ConfigureAwait(false);
            return CouldNotRun;
        }

        switch (outcome)
        {
            case MoneyOutcome<CollectedRake, RakeCollectionRefusal>.Applied applied:
                await output.WriteLineAsync(new JsonObject
                {
                    ["outcome"] = applied.Replayed ? "already collected" : "collected",
                    ["amount"] = applied.Value.Amount,
                    ["accounts"] = applied.Value.Accounts,
                    ["transaction"] = applied.TransactionId,
                }.ToJsonString(Compact)).ConfigureAwait(false);
                return Done;
            case MoneyOutcome<CollectedRake, RakeCollectionRefusal>.Refused:
                await output.WriteLineAsync(new JsonObject { ["outcome"] = "nothing pending", ["amount"] = 0 }.ToJsonString(Compact)).ConfigureAwait(false);
                return Done;
            case MoneyOutcome<CollectedRake, RakeCollectionRefusal>.Unknown unknown:
                await errors.WriteLineAsync($"{CollectRakeName}: the collection has no known outcome ({unknown.Cause}) — run it again: it moves only what is still pending").ConfigureAwait(false);
                return CouldNotRun;
            case MoneyOutcome<CollectedRake, RakeCollectionRefusal>.Unavailable:
                await errors.WriteLineAsync($"{CollectRakeName}: the database could not be asked; nothing was collected").ConfigureAwait(false);
                return CouldNotRun;
            default:
                await errors.WriteLineAsync($"{CollectRakeName}: the ledger refused the collection: {outcome}").ConfigureAwait(false);
                return CouldNotRun;
        }
    }

    private static JsonObject Json(SlotStatus slot) => new()
    {
        ["slot"] = slot.Slot,
        ["state"] = StateName(slot.State),
        ["epoch"] = slot.Epoch,
        ["held"] = slot.Incarnation is not null,
        ["incarnation"] = slot.Incarnation?.ToString(),
        ["heartbeat_age_seconds"] = slot.HeartbeatAge is { } age ? JsonValue.Create(Math.Round(age.TotalSeconds, 1)) : null,
        ["ready"] = slot.Ready,
        ["ready_at"] = slot.ReadyAt is { } readyAt ? Instant(readyAt) : null,
        ["retire_by"] = slot.RetireBy is { } retireBy ? Instant(retireBy) : null,
        ["open_tables"] = slot.OpenTables,
        ["rounds_playing"] = slot.RoundsPlaying,
        ["rounds_quarantined"] = slot.RoundsQuarantined,
    };

    private static bool TryReadSwitch(string[] arguments, out int to, out TimeSpan limit, out string by)
    {
        to = 0;
        limit = TimeSpan.Zero;
        by = "";
        int? slot = null;
        long? seconds = null;
        string? who = null;
        if (arguments.Length != 6)
        {
            return false;
        }

        for (var i = 0; i < arguments.Length; i += 2)
        {
            var value = arguments[i + 1];
            switch (arguments[i])
            {
                case "--to" when slot is null && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number is >= 1 and <= 9:
                    slot = number;
                    break;
                case "--limit" when seconds is null && long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var count)
                                                    && count <= (long)CardTableStore.LongestRetireLimit.TotalSeconds:
                    seconds = count;
                    break;
                case "--by" when who is null && !string.IsNullOrWhiteSpace(value) && value.Trim().Length <= LongestName:
                    who = value.Trim();
                    break;
                default:
                    return false;
            }
        }

        if (slot is not { } target || seconds is not { } limitSeconds || who is null)
        {
            return false;
        }

        (to, limit, by) = (target, TimeSpan.FromSeconds(limitSeconds), who);
        return true;
    }

    private static bool TryReadVoid(string[] arguments, out long round, out string by, out string note)
    {
        round = 0;
        by = "";
        note = "";
        long? id = null;
        string? who = null;
        string? why = null;
        if (arguments.Length != 6)
        {
            return false;
        }

        for (var i = 0; i < arguments.Length; i += 2)
        {
            var value = arguments[i + 1];
            switch (arguments[i])
            {
                case "--round" when id is null && long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0:
                    id = number;
                    break;
                case "--by" when who is null && !string.IsNullOrWhiteSpace(value) && value.Trim().Length <= LongestName:
                    who = value.Trim();
                    break;
                case "--note" when why is null && !string.IsNullOrWhiteSpace(value) && value.Trim().Length <= LongestNote:
                    why = value.Trim();
                    break;
                default:
                    return false;
            }
        }

        if (id is not { } target || who is null || why is null)
        {
            return false;
        }

        (round, by, note) = (target, who, why);
        return true;
    }

    private static string StateName(SlotState state) => state switch
    {
        SlotState.Stopped => "stopped",
        SlotState.Serving => "serving",
        SlotState.Retiring => "retiring",
        _ => ((short)state).ToString(CultureInfo.InvariantCulture),
    };

    private static string RefusalName(SwitchRefusal why) => why switch
    {
        SwitchRefusal.NoSuchSlot => "no such slot",
        SwitchRefusal.TargetNotReady => "target not ready",
        SwitchRefusal.RetirementUnderWay => "retirement under way",
        _ => ((int)why).ToString(CultureInfo.InvariantCulture),
    };

    private static string Instant(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
}
