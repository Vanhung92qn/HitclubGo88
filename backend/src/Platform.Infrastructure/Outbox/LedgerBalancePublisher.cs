using System.Text.Json;
using Microsoft.Extensions.Logging;
using Platform.Core.Cluster;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;

namespace Platform.Infrastructure.Outbox;

/// <summary>
/// The consumer of <see cref="PostgresLedger.OutboxTopic"/> (docs/THIET-KE-P4.md §4.6): every player whose main or safe
/// account a ledger transaction touched learns its balances — <c>player.balance</c> on the cluster bus, which each game host
/// pushes to the player's lobby sockets as cmd 310.
/// <list type="number">
/// <item>The message is a notification, not proof (<see cref="IOutboxHandler"/>): only its <c>transactionId</c> is read, and
///   the ledger is read again by it — the players it touched, their balances and each account's entry_seq, in one
///   snapshot.</item>
/// <item>The balances are those of NOW, not of that transaction: a later one may already show. Newer, never wrong — the
///   receivers keep the newest by entry_seq, so this message delivered again, or late, moves no balance back.</item>
/// <item>Published and awaited (<see cref="IClusterBus.PublishAsync"/>): a send that fails throws, and the message stays
///   pending, retried (CLAUDE.md rule 19). Published twice, the second shows nothing new.</item>
/// </list>
/// A message without a readable <c>transactionId</c> can never be delivered: it is logged as an error and acknowledged, not
/// retried forever. A transaction that touched no player publishes nothing.
/// <para>A mini slot's spin publishes only where the portal's <see cref="BalancePushPolicy"/> says so. Sunwin's: nothing — its COMMIT
/// comes before the reels stop, and a label that moves at once tells the result while they still turn (a pop's above all); the client
/// asks for its balance when the machine stops (MiniPokerGameView.ts:177, KimCuongGameView.ts:196, DragonBallGameView.ts:196), and a
/// label's next push shows the newest anyway. The generation-B clients': like any other transaction — their label is locked from the
/// click to the stop, and the last pushed balance is what they show then, never asking for one (docs/cong/go88/HOP-DONG-MINI-SLOT.md §6).</para>
/// </summary>
public sealed partial class LedgerBalancePublisher(
    ILedgerAccounts ledger, IClusterBus bus, BalancePushPolicy policy, ILogger<LedgerBalancePublisher> logger)
    : IOutboxHandler
{
    public string Topic => PostgresLedger.OutboxTopic;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (TransactionIdOf(message.Payload) is not { } transactionId)
        {
            Log.Unreadable(logger, message.Id);
            return;
        }

        if (!policy.PushesSlotSpins && ReferenceKindOf(message.Payload) == LedgerReferenceKind.SlotSpin)
        {
            return;
        }

        var balances = await ledger.ReadPlayerBalancesTouchedByAsync(transactionId, cancellationToken).ConfigureAwait(false);
        if (balances.Count > 0)
        {
            await bus.PublishAsync([.. balances.Select(b => new PlayerBalancesChanged(b))], cancellationToken).ConfigureAwait(false);
        }

        Log.Published(logger, message.Id, transactionId, balances.Count);
    }

    /// <summary>What the message says its transaction is about. A claim, as all of it: a forged one can only spare a label a push.</summary>
    private static short? ReferenceKindOf(string payload)
    {
        using var document = JsonDocument.Parse(payload);
        return document.RootElement.TryGetProperty("reference", out var reference)
               && reference.ValueKind == JsonValueKind.Object
               && reference.TryGetProperty("kind", out var kind)
               && kind.TryGetInt16(out var value)
            ? value
            : null;
    }

    private static long? TransactionIdOf(string payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            return document.RootElement.ValueKind == JsonValueKind.Object
                   && document.RootElement.TryGetProperty("transactionId", out var id)
                   && id.ValueKind == JsonValueKind.Number
                   && id.TryGetInt64(out var value)
                   && value > 0
                ? value
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error,
            Message = "Outbox message {MessageId} names no ledger transaction: acknowledged without effect (it never could have one)")]
        public static partial void Unreadable(ILogger logger, long messageId);

        [LoggerMessage(Level = LogLevel.Debug,
            Message = "Outbox message {MessageId}: transaction {TransactionId} touched {Players} player(s), their balances published")]
        public static partial void Published(ILogger logger, long messageId, long transactionId, int players);
    }
}
