using System.Text.Json;
using System.Text.RegularExpressions;
using Npgsql;

namespace Platform.Infrastructure.Operations;

/// <summary>How a <see cref="TestAccountMark"/> ended.</summary>
public enum TestAccountMarkOutcome
{
    /// <summary>The player carries the mark from now on.</summary>
    Marked,

    /// <summary>The player carried it already: nothing was written.</summary>
    AlreadyMarked,

    /// <summary>No player has that name.</summary>
    NoSuchPlayer,

    /// <summary>The player has a position in a round already, and is not marked: refused.</summary>
    HasBet,
}

/// <summary>What <see cref="TestAccountMark.MarkAsync"/> found: the outcome, and the player when there is one.</summary>
public sealed record TestAccountMarkResult(TestAccountMarkOutcome Outcome, long? PlayerId);

/// <summary>
/// Marks a player the end-to-end harness created as a test account (identity.player.is_test_account, V011): kept out of
/// the daily ranking (review P5.6, C-10 — on production the harness plays among real players). The worker's
/// <c>e2e-mark-test-account</c> command runs it, from e2e/run.sh on the VPS, right after the harness signed the player up.
/// Nothing else writes the mark, and nothing but the ranking reads it: the ledger and its reconciliation do not know it.
/// </summary>
/// <remarks>
/// <para>
/// Bounded as <see cref="HarnessTransfer"/> is: players named as the harness names its own (e2e + 9 digits) — the table's
/// own check refuses the mark on any other name, whoever writes it.
/// </para>
/// <para>
/// And a player that has ALREADY BET is refused. The name is not reserved: the sign-up rules admit it, so a real player
/// may bear one. And the ranking adds each settled round to its day once and never reads it again (MiniGameRanking): a
/// mark set after a player's rounds were added would leave it on the board of every api process that had read them —
/// until the business day ends or the process restarts — and off the board of the others. A player with no position in
/// any round is on no board and in no process's sums: marked then, it never appears. The harness marks its player
/// before its first bet, and never meets this. Marked again later — whatever it has bet since — it is answered as marked.
/// </para>
/// </remarks>
public sealed partial class TestAccountMark(NpgsqlDataSource dataSource)
{
    /// <summary>Exit code of <see cref="RunAsync"/>: marked, now or before.</summary>
    public const int Done = 0;

    /// <summary>Exit code of <see cref="RunAsync"/>: no such player, or one that has already bet.</summary>
    public const int Refused = 1;

    /// <summary>Exit code of <see cref="RunAsync"/>: a name that is not a harness player's.</summary>
    public const int NotAHarnessPlayer = 2;

    /// <summary>The mark set — or found set — on the player of that name, or why it was not.</summary>
    /// <exception cref="ArgumentException">The name is not one the harness gives its players.</exception>
    public async Task<TestAccountMarkResult> MarkAsync(string username, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(username);
        if (!HarnessPlayer().IsMatch(username))
        {
            throw new ArgumentException($"'{username}' is not a player of the end-to-end harness (e2e + 9 digits).", nameof(username));
        }

        // One statement decides and writes: the player is marked only if, as this statement sees the database, it has no
        // position in any round — nor statistics of one: a compaction removes rounds older than 30 days, never their
        // statistics (docs/THIET-KE-P7B.md §8). (A bet committed while it runs is in a round still open — a round no
        // ranking has read.)
        await using (var mark = dataSource.CreateCommand(
            """
            UPDATE identity.player AS p
               SET is_test_account = true
             WHERE p.username = $1 AND NOT p.is_test_account
               AND NOT EXISTS (SELECT FROM game.round_player AS rp WHERE rp.player_id = p.id)
               AND NOT EXISTS (SELECT FROM report.player_day AS d WHERE d.player_id = p.id)
            RETURNING p.id
            """))
        {
            mark.Parameters.Add(new NpgsqlParameter { Value = username });
            if (await mark.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long marked)
            {
                return new TestAccountMarkResult(TestAccountMarkOutcome.Marked, marked);
            }
        }

        // Nothing written: no such player, one marked before, or one that has bet.
        await using var find = dataSource.CreateCommand("SELECT id, is_test_account FROM identity.player WHERE username = $1");
        find.Parameters.Add(new NpgsqlParameter { Value = username });
        await using var reader = await find.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return new TestAccountMarkResult(TestAccountMarkOutcome.NoSuchPlayer, null);
        }

        return new TestAccountMarkResult(
            reader.GetBoolean(1) ? TestAccountMarkOutcome.AlreadyMarked : TestAccountMarkOutcome.HasBet, reader.GetInt64(0));
    }

    /// <summary>
    /// The command's whole run: one JSON line on <paramref name="output"/> — what e2e/run.sh reads, its last line — and
    /// the exit code. <c>{"ok":true,"marked":true,...}</c> says the player IS a test account now, whether this run marked
    /// it or an earlier one did: the harness asks for both words (taixiu-flow.mjs), an answer without them is a failure.
    /// </summary>
    public async Task<int> RunAsync(string username, TextWriter output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        TestAccountMarkResult result;
        try
        {
            result = await MarkAsync(username, cancellationToken).ConfigureAwait(false);
        }
        catch (ArgumentException ex)
        {
            await WriteAsync(output, new { ok = false, marked = false, error = ex.Message }).ConfigureAwait(false);
            return NotAHarnessPlayer;
        }

        switch (result.Outcome)
        {
            case TestAccountMarkOutcome.Marked:
            case TestAccountMarkOutcome.AlreadyMarked:
                await WriteAsync(output, new
                {
                    ok = true,
                    marked = true,
                    already = result.Outcome == TestAccountMarkOutcome.AlreadyMarked,
                    playerId = result.PlayerId,
                }).ConfigureAwait(false);
                return Done;
            case TestAccountMarkOutcome.NoSuchPlayer:
                await WriteAsync(output, new { ok = false, marked = false, error = "no such player" }).ConfigureAwait(false);
                return Refused;
            default:
                await WriteAsync(output, new
                {
                    ok = false,
                    marked = false,
                    error = "the player has already bet: a mark set now would not take it off the rankings that have read its rounds",
                    playerId = result.PlayerId,
                }).ConfigureAwait(false);
                return Refused;
        }
    }

    private static Task WriteAsync(TextWriter output, object answer) => output.WriteLineAsync(JsonSerializer.Serialize(answer));

    /// <summary>The harness's own players (e2e/run.sh, HarnessTransfer; the table's check, V011, says the same).</summary>
    [GeneratedRegex("^e2e[0-9]{9}$", RegexOptions.CultureInvariant)]
    private static partial Regex HarnessPlayer();
}
