using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;

namespace Platform.GameHost.Games.Bots;

/// <summary>
/// Keeps the sandbox's play money topped up (owner's decisions 2026-10-11/12: no loss cap). Shared by every game's bot
/// director. Both top-ups are a <c>coin_issue</c> from coin_issuance — the same ledger path as a sign-up grant — so the
/// books stay balanced and every coin is accounted for:
/// <list type="bullet">
/// <item><see cref="RefillAsync"/>: a bot whose main wallet ran low is refilled, so it keeps playing instead of stopping.</item>
/// <item><see cref="TopUpSystemAsync"/>: a system account (house_capital of a house-banked game like Sicbo, which may go
///   negative) is kept above a floor for tidy books — run OUTSIDE any settlement transaction, where a negative house
///   balance is a valid intermediate state.</item>
/// </list>
/// The idempotency key is per account per cycle. A top-up that fails transiently is retried next cycle under a new key,
/// safely: a mint that committed lifted the balance above the floor, so the next read passes it by, and a stale
/// re-selection is a no-op (the delta from a balance already at the target is zero). Callers bucket the cycle to the minute
/// so two hosts cannot both mint.
/// </summary>
internal sealed partial class BotFund(PostgresLedger ledger, ILogger<BotFund> logger)
{
    /// <summary>Tops every bot below <paramref name="floor"/> up to <paramref name="to"/>. Returns how many were topped up.</summary>
    public async Task<int> RefillAsync(
        IReadOnlyCollection<long> botPlayerIds, long floor, long to, string cycle, CancellationToken cancellationToken)
    {
        if (botPlayerIds.Count == 0)
        {
            return 0;
        }

        var balances = await ledger.ReadPlayerBalancesAsync(botPlayerIds, cancellationToken).ConfigureAwait(false);
        var low = balances.Where(balance => balance.Gold < floor).ToList();
        if (low.Count == 0)
        {
            return 0;
        }

        var issuance = await ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, cancellationToken).ConfigureAwait(false);
        var refilled = 0;
        foreach (var balance in low)
        {
            var delta = to - balance.Gold;
            if (delta <= 0)
            {
                continue;
            }

            var main = await ledger.EnsureAccountAsync(AccountKind.PlayerMain, balance.PlayerId, cancellationToken).ConfigureAwait(false);
            var command = LedgerCommand.Create(
                IdempotencyKey.From($"bot-refill:{balance.PlayerId}:{cycle}"),
                TransactionKind.CoinIssue,
                [new Posting(issuance, -delta), new Posting(main, delta)],
                new LedgerReference(LedgerReferenceKind.Player, balance.PlayerId));
            try
            {
                await ledger.PostAsync(command, cancellationToken).ConfigureAwait(false);
                refilled++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                Log.RefillFailed(logger, ex, balance.PlayerId);
            }
        }

        return refilled;
    }

    /// <summary>
    /// Mints the singleton system account of <paramref name="kind"/> up to <paramref name="to"/> when it is below
    /// <paramref name="floor"/> (house_capital, kept non-negative with a buffer). Returns whether it minted. Must run
    /// outside a settlement transaction.
    /// </summary>
    public async Task<bool> TopUpSystemAsync(AccountKind kind, long floor, long to, string cycle, CancellationToken cancellationToken)
    {
        var current = await ledger.FindBalanceAsync(kind, null, cancellationToken).ConfigureAwait(false);
        if (current is not { } balance || balance >= floor)
        {
            return false;
        }

        var delta = to - balance;
        if (delta <= 0)
        {
            return false;
        }

        var issuance = await ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, cancellationToken).ConfigureAwait(false);
        var account = await ledger.EnsureAccountAsync(kind, null, cancellationToken).ConfigureAwait(false);
        var command = LedgerCommand.Create(
            IdempotencyKey.From($"house-topup:{(short)kind}:{cycle}"),
            TransactionKind.CoinIssue,
            [new Posting(issuance, -delta), new Posting(account, delta)]);
        try
        {
            await ledger.PostAsync(command, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            Log.TopUpFailed(logger, ex, (short)kind);
            return false;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Bots: could not refill bot {PlayerId}; retried next cycle")]
        public static partial void RefillFailed(ILogger logger, Exception exception, long playerId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Bots: could not top up system account kind {Kind}; retried next cycle")]
        public static partial void TopUpFailed(ILogger logger, Exception exception, short kind);
    }
}
