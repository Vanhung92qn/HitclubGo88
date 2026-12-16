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

    /// <summary>Takes one bet: the client's <c>bet</c>. Resend one whose outcome was not known with the same request id.</summary>
    Task<KenoTwentyOfEightyBetOutcome> PlaceBetAsync(KenoTwentyOfEightyBetRequest request, CancellationToken cancellationToken);
}
