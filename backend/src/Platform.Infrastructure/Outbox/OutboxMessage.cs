namespace Platform.Infrastructure.Outbox;

/// <summary>A row of <c>outbox.message</c>, as handed to an <see cref="IOutboxHandler"/>.</summary>
/// <param name="Id">Unique per message and stable across redeliveries: the key handlers de-duplicate on.</param>
/// <param name="Topic">Selects the handler.</param>
/// <param name="Payload">
/// The JSON payload as PostgreSQL returns it from <c>jsonb</c>: same content, but key order and whitespace may differ
/// from what the writer produced.
/// </param>
/// <param name="CreatedAt">When the message was written (start of the writing database transaction).</param>
/// <param name="FailedAttempts">
/// Failed deliveries recorded so far. A redelivery after a crash is not counted: the crash rolled back its record.
/// </param>
public sealed record OutboxMessage(long Id, string Topic, string Payload, DateTimeOffset CreatedAt, int FailedAttempts);
