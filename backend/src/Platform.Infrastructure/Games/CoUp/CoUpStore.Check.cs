using System.Globalization;
using Games.CoUp;
using Npgsql;

namespace Platform.Infrastructure.Games.CoUp;

/// <summary>A settled round played again by the rules for the reconciliation: what it stores that the rules do not give, or null.</summary>
public sealed record CoUpResettled(long RoundId, long Gn, string? Wrong);

public sealed partial class CoUpStore
{
    /// <summary>
    /// Every round settled within <paramref name="window"/> played again from its arrangement and its moves (<see cref="PayoutOf"/>) and
    /// its stored result and money compared with what the rules give — on the reconciliation's own transaction. Only rounds that are
    /// over are read, and what is said of a wrong one names amounts and reasons, never the arrangement (docs/THIET-KE-CO-UP.md §9, §12).
    /// </summary>
    internal static async Task<IReadOnlyList<CoUpResettled>> ResettleAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, TimeSpan window, CancellationToken cancellationToken)
    {
        Sql sql = text => new NpgsqlCommand(text, connection, transaction);
        var settled = new List<(long Id, long Gn)>();
        await using (var find = sql("SELECT id, gn FROM game.coup_round WHERE status = 3 AND settled_at > now() - $1 * interval '1 millisecond' ORDER BY id"))
        {
            find.Parameters.Add(Bigint((long)window.TotalMilliseconds));
            await using var reader = await find.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                settled.Add((reader.GetInt64(0), reader.GetInt64(1)));
            }
        }

        var results = new List<CoUpResettled>(settled.Count);
        foreach (var (id, gn) in settled)
        {
            string? wrong;
            try
            {
                var (round, truth) = await ReadRoundAsync(sql, id, cancellationToken).ConfigureAwait(false);
                var stored = round.Result ?? throw new InvalidOperationException("it is settled without a result");
                wrong = Differs(PayoutOf(round, truth, stored), stored);
            }
            catch (Exception unreadable) when (unreadable is ArgumentException or InvalidOperationException or FormatException)
            {
                wrong = "it cannot be played again from what it stores: " + unreadable.Message;
            }

            results.Add(new CoUpResettled(id, gn, wrong));
        }

        return results;
    }

    private static string? Differs(Payout again, CoUpResult stored)
    {
        var given = (again.Gainer, again.Amount, again.Rake, again.TableMoney, again.CaptureMoney, again.CheckMoney, again.RedCaptureNet, again.Protected, Detail: again.Check?.Describe());
        var kept = (stored.Gainer, stored.Amount, stored.Rake, stored.TableMoney, stored.CaptureMoney, stored.CheckMoney, stored.RedCaptureNet, stored.Protected, Detail: stored.CheckDetail);
        return given == kept
            ? null
            : string.Create(CultureInfo.InvariantCulture, $"it stores {kept}, its moves give {given}");
    }
}
