using System.Globalization;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// A pop's shares rewritten as a close that shared it among other stakes would have written them: each one's stake and won by
/// <see cref="JackpotShares.Split"/>, the rule every close shares by. <see cref="ReconciliationCheck.JackpotPopSharedAsItsAmountSays"/>
/// still holds, so a test of another check breaks only what that check reads. Every share named must exist (insert it first); the
/// statement touches one row each. Written before the settlement pays the shares, the payment follows them.
/// </summary>
internal static class JackpotResharing
{
    /// <summary>The pop of <paramref name="amount"/> shared among exactly <paramref name="stakes"/>.</summary>
    public static string Sql(long popId, long amount, params (long PlayerId, long Stake)[] stakes)
    {
        var shares = JackpotShares.Split(amount, [.. stakes.Select(stake => new JackpotStake(stake.PlayerId, "-", stake.Stake))]);
        var values = string.Join(", ", shares.Select(share => $"({share.PlayerId}::bigint, {share.Stake}::bigint, {share.Won}::bigint)"));
        return $"UPDATE game.jackpot_share AS s SET stake = v.stake, won = v.won FROM (VALUES {values}) AS v (player_id, stake, won) "
            + $"WHERE s.pop_id = {popId} AND s.player_id = v.player_id";
    }

    /// <summary>
    /// The pop shared among its shares as they stand — its amount and their stakes read here —, <paramref name="restaked"/> staked
    /// instead: the statement, and the rows it touches.
    /// </summary>
    public static async Task<(string Sql, int Rows)> SqlAsync(TestDatabase db, long popId, params (long PlayerId, long Stake)[] restaked)
    {
        var amount = await db.ScalarAsync<long>($"SELECT amount FROM game.jackpot_pop WHERE id = {popId}");
        var instead = restaked.ToDictionary(stake => stake.PlayerId, stake => stake.Stake);
        var stakes = (await db.ScalarAsync<string>($"SELECT string_agg(player_id || ':' || stake, ',' ORDER BY player_id) FROM game.jackpot_share WHERE pop_id = {popId}"))
            .Split(',')
            .Select(pair => pair.Split(':'))
            .Select(pair => (PlayerId: long.Parse(pair[0], CultureInfo.InvariantCulture), Stake: long.Parse(pair[1], CultureInfo.InvariantCulture)))
            .Select(share => (share.PlayerId, instead.GetValueOrDefault(share.PlayerId, share.Stake)))
            .ToArray();
        return (Sql(popId, amount, stakes), stakes.Length);
    }
}
