namespace Platform.Infrastructure.Outbox;

/// <summary>
/// Consumes the outbox messages of ONE topic. Registered explicitly with
/// <see cref="OutboxServiceCollectionExtensions.AddOutboxHandler{THandler}"/>; the relay refuses to start when two
/// handlers declare the same topic.
/// </summary>
/// <remarks>
/// <para>
/// Delivery is AT LEAST ONCE. The same message — same <see cref="OutboxMessage.Id"/> — is delivered again when the
/// relay dies or loses its database session after this handler returned but before the message was recorded as
/// processed. A second delivery may even run CONCURRENTLY with the first: when the relay's session dies while this
/// handler runs (its row lock is gone), or when a call overran the relay's handler timeout and was abandoned.
/// </para>
/// <para>
/// Handlers must therefore be idempotent, keyed by <see cref="OutboxMessage.Id"/>: it is unique per message and
/// stable across redeliveries. Record the id durably and atomically WITH the effect — for example insert it under a
/// unique constraint in the same database transaction as the effect — never "check whether it was done, then do it".
/// </para>
/// <para>
/// The payload is a NOTIFICATION, not proof: any process holding the runtime role can insert a message. A handler
/// that acts on money re-reads the ledger (for example by the <c>transactionId</c> of a ledger event) and trusts that.
/// </para>
/// <para>
/// Returning normally acknowledges the message: it is never delivered again. Throwing means "not delivered": the
/// message stays pending and is retried with a capped exponential backoff, without limit. Never catch a partial
/// failure and return — that acknowledges a message whose effect did not happen (CLAUDE.md rule 19).
/// </para>
/// <para>There is no ordering guarantee: a failed message is retried later while newer messages go ahead.</para>
/// <para>
/// A callback registered on the token must never throw: the relay's deadline cancels it from a timer, on a pool thread
/// nobody catches on — the worker process dies, the message is delivered again, and the worker dies again
/// (docs/THIET-KE-P4.md §4.5.4; review P4.6 round 11).
/// </para>
/// </remarks>
public interface IOutboxHandler
{
    /// <summary>The topic this handler consumes, for example <c>ledger.transaction.applied</c>. Compared ordinally.</summary>
    string Topic { get; }

    /// <summary>Delivers one message. Returning acknowledges it; throwing schedules a retry.</summary>
    /// <param name="message">The message; <see cref="OutboxMessage.Id"/> is the de-duplication key.</param>
    /// <param name="cancellationToken">
    /// Cancelled when the relay shuts down (the message then stays pending) and when the call exceeds
    /// <see cref="OutboxRelayOptions.HandlerTimeout"/> (it is then recorded as failed). Honour it.
    /// </param>
    Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken);
}
