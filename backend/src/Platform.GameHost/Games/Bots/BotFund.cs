using System.Globalization;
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
/// The idempotency key is per account per cycle. What is minted is decided on the balance as the account's lock finds it, in
/// the minting transaction (<see cref="PostgresLedger.PostComputedAsync"/>, CLAUDE.md rule 11): the read before it only picks
/// who may be low. So a top-up that fails transiently is retried next cycle under a new key, safely — a mint that committed
/// lifted the balance above the floor, and the next one finds it so under the lock — and two callers of cycles of their own
/// (Tài Xỉu's director and the slots' driver, keys apart) that pick the same bot in the same minute mint for it once: the
/// second finds it topped up. Callers bucket the cycle to the minute so two hosts of one caller share its key.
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
            try
            {
                var main = await ledger.EnsureAccountAsync(AccountKind.PlayerMain, balance.PlayerId, cancellationToken).ConfigureAwait(false);
                await MintUpToAsync(
                        IdempotencyKey.From($"bot-refill:{balance.PlayerId}:{cycle}"),
                        new LedgerReference(LedgerReferenceKind.Player, balance.PlayerId),
                        string.Create(CultureInfo.InvariantCulture, $"refill bot {balance.PlayerId} below {floor} up to {to}"),
                        issuance,
                        main,
                        floor,
                        to,
                        cancellationToken)
                    .ConfigureAwait(false);
                refilled++;
            }
            catch (AboveTheFloorException)
            {
                // Topped up since it was read (another caller's cycle, or an earlier attempt of ours): nothing to mint.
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
        if (current is not { } balance || balance >= floor || to <= balance)
        {
            return false;
        }

        try
        {
            var issuance = await ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, cancellationToken).ConfigureAwait(false);
            var account = await ledger.EnsureAccountAsync(kind, null, cancellationToken).ConfigureAwait(false);
            await MintUpToAsync(
                    IdempotencyKey.From($"house-topup:{(short)kind}:{cycle}"),
                    null,
                    string.Create(CultureInfo.InvariantCulture, $"top up system account kind {(short)kind} below {floor} up to {to}"),
                    issuance,
                    account,
                    floor,
                    to,
                    cancellationToken)
                .ConfigureAwait(false);
            return true;
        }
        catch (AboveTheFloorException)
        {
            return false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            Log.TopUpFailed(logger, ex, (short)kind);
            return false;
        }
    }

    /// <summary>
    /// One <c>coin_issue</c> from <paramref name="issuance"/> lifting <paramref name="account"/> to <paramref name="to"/>, decided on
    /// its balance under its lock: at or above <paramref name="floor"/> (or at or above the target) there, nothing is minted and
    /// <see cref="AboveTheFloorException"/> says so, the transaction and its key left unused. A key found applied is passed by
    /// (the same cycle asked again); applied with another intent it throws (the ledger's contract, rule 3).
    /// </summary>
    private Task<PostingResult> MintUpToAsync(
        IdempotencyKey key,
        LedgerReference? reference,
        string intent,
        AccountId issuance,
        AccountId account,
        long floor,
        long to,
        CancellationToken cancellationToken) =>
        ledger.PostComputedAsync(
            key,
            TransactionKind.CoinIssue,
            reference,
            intent,
            [issuance, account],
            balances =>
            {
                var held = balances[account];
                var delta = to - held;
                if (held >= floor || delta <= 0)
                {
                    throw new AboveTheFloorException();
                }

                return [new Posting(issuance, -delta), new Posting(account, delta)];
            },
            cancellationToken);

    /// <summary>The account was at or above its floor under the lock: nothing minted, nothing written.</summary>
    private sealed class AboveTheFloorException() : Exception("At or above the floor under the lock: nothing to mint.");

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Bots: could not refill bot {PlayerId}; retried next cycle")]
        public static partial void RefillFailed(ILogger logger, Exception exception, long playerId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Bots: could not top up system account kind {Kind}; retried next cycle")]
        public static partial void TopUpFailed(ILogger logger, Exception exception, short kind);
    }
}
