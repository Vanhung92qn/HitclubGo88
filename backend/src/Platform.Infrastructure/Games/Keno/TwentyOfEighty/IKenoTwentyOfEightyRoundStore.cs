namespace Platform.Infrastructure.Games.Keno.TwentyOfEighty;

/// <summary>
/// What Keno 2415's driver, REST and narrator ask of the database; <see cref="KenoTwentyOfEightyRoundStore"/> is the one implementation. The
/// game is <see cref="global::Games.Keno.TwentyOfEighty.TwentyOfEightyGame.GameId"/>, its table <see cref="global::Games.Keno.TwentyOfEighty.TwentyOfEightyGame.TableId"/>.
/// </summary>
public interface IKenoTwentyOfEightyRoundStore
{
    Task<KenoTwentyOfEightyLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> RenewLeaseAsync(KenoTwentyOfEightyLease lease, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> OfferLeaseAsync(KenoTwentyOfEightyLease lease, CancellationToken cancellationToken);

    Task<KenoTwentyOfEightyStanding> ReadStandingAsync(CancellationToken cancellationToken);

    /// <summary>The table's newest round, whatever its status; null before the first.</summary>
    Task<KenoTwentyOfEightyRoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken);

    /// <summary>A round of the game by its id; null when it is not one.</summary>
    Task<KenoTwentyOfEightyRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken);

    Task<KenoTwentyOfEightyRoundRecord?> OpenAsync(KenoTwentyOfEightyLease lease, CancellationToken cancellationToken);

    Task<KenoTwentyOfEightyClose> CloseAsync(KenoTwentyOfEightyLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> FreezeForVoidAsync(KenoTwentyOfEightyLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> FreezeMissedCloseAsync(KenoTwentyOfEightyLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> SettleAsync(KenoTwentyOfEightyLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> VoidAsync(KenoTwentyOfEightyLease lease, long roundId, CancellationToken cancellationToken);

    /// <summary>
    /// Takes one bet: the client's <c>bet</c>, a first attempt. Resend one whose outcome was not known by
    /// <see cref="PlaceBetAgainAsync"/>, under the same request id — never by this, whose look before the ledger cannot see a bet still committing.
    /// </summary>
    Task<KenoTwentyOfEightyBetOutcome> PlaceBetAsync(KenoTwentyOfEightyBetRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Sends a bet again under the request id of an attempt whose outcome was not known (CLAUDE.md rule 10). Nothing is looked at before the
    /// ledger: it claims the bet's key first — it waits for the first attempt while that one may still commit, then answers the bet it took
    /// (<see cref="KenoTwentyOfEightyBetVerdict.AlreadyTaken"/>), or decides the bet afresh under the round's lock. A refusal from here is the truth.
    /// </summary>
    Task<KenoTwentyOfEightyBetOutcome> PlaceBetAgainAsync(KenoTwentyOfEightyBetRequest request, CancellationToken cancellationToken);
}
