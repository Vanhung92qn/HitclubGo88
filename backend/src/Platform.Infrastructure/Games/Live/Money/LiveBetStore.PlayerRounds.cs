namespace Platform.Infrastructure.Games.Live.Money;

public sealed partial class LiveBetStore
{
    /// <summary>The most rounds a page of a player's history may ask for.</summary>
    public const int MostPlayerRoundsPerPage = LivePlayerRoundReader.MostRoundsPerPage;

    /// <summary>A page of the player's own rounds of the game, newest first, and how many there are in all (<see cref="LivePlayerRoundReader.ReadAsync"/>).</summary>
    public Task<LivePlayerRounds> ReadPlayerRoundsAsync(
        short gameId, long playerId, int skip, int limit, bool inPlayToo, CancellationToken cancellationToken) =>
        new LivePlayerRoundReader(dataSource).ReadAsync(gameId, playerId, skip, limit, inPlayToo, cancellationToken);
}
