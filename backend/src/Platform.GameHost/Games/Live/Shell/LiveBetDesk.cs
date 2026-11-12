using Platform.Core.Live;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Live.Shell;

/// <summary>
/// The core's betting desk for the live games' lanes (docs/THIET-KE-LIVE.md §6.1): a lane's command hands over what a player asks for in
/// the game's own wire words turned into gates, and answers from what comes back; it never touches money, a round or the ledger itself.
/// </summary>
internal interface ILiveBetDesk
{
    /// <summary>The game's table as this host last read it (null before its first read).</summary>
    LiveTableView? TableOf(short gameId);

    /// <summary>The game's table once it has changed past <paramref name="sinceVersion"/>: what a narrator waits on.</summary>
    Task<LiveTableView> WaitForChangeAsync(short gameId, long sinceVersion, CancellationToken cancellationToken);

    /// <summary>
    /// One request of one player — its lines, each a gate and an amount — on the game's round now taking bets: taken whole or refused
    /// whole (LiveBetAdmission), through the bet writer. <see cref="LiveDeskAnswer.NoRoundOpen"/> when no round of ours takes bets as
    /// last read; a round that closed since is refused by the store.
    /// </summary>
    Task<LiveDeskAnswer> BetAsync(short gameId, long playerId, long loginId, IReadOnlyList<LiveBetLine> lines, CancellationToken cancellationToken);

    /// <summary>What a player holds on each gate of a round, and the round's result for them once settled.</summary>
    Task<LivePlayerStanding> StandingAsync(long roundId, long playerId, CancellationToken cancellationToken);

    /// <summary>
    /// A page of a player's rounds of a game — ended ones, or with <paramref name="inPlayToo"/> theirs still in play as well; newest first,
    /// their own only — and how many there are in all: the in-game bet history (LiveBetStore.ReadPlayerRoundsAsync; the rounds P7b has
    /// compacted are not in it).
    /// </summary>
    Task<LivePlayerRounds> ReadPlayerRoundsAsync(short gameId, long playerId, int skip, int limit, bool inPlayToo, CancellationToken cancellationToken);
}

/// <summary>What became of a request at the desk: its round and the writer's placement, or no round open.</summary>
internal sealed record LiveDeskAnswer(long? RoundId, LiveBetPlacement Placement)
{
    /// <summary>No round of ours took bets when the request came: nothing was sent.</summary>
    public static LiveDeskAnswer NoRoundOpen { get; } = new(null, LiveBetPlacement.Busy);

    /// <summary>Whether no round of ours took bets, as last read.</summary>
    public bool NoRound => RoundId is null;
}

/// <inheritdoc />
internal sealed class LiveBetDesk(LiveTables tables, LiveBetWriter writer, LiveBetStore store) : ILiveBetDesk
{
    public LiveTableView? TableOf(short gameId) => tables.TableOf(gameId);

    public Task<LiveTableView> WaitForChangeAsync(short gameId, long sinceVersion, CancellationToken cancellationToken) =>
        tables.WaitForChangeAsync(gameId, sinceVersion, cancellationToken);

    public async Task<LiveDeskAnswer> BetAsync(short gameId, long playerId, long loginId, IReadOnlyList<LiveBetLine> lines, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (tables.TableOf(gameId)?.Table.Round is not { Status: LiveBetRoundStatus.Open } round)
        {
            return LiveDeskAnswer.NoRoundOpen;
        }

        var placement = await writer.PlaceAsync(round.Id, new LiveBetRequest(Guid.NewGuid(), loginId, playerId, lines)).WaitAsync(cancellationToken).ConfigureAwait(false);
        return new LiveDeskAnswer(round.Id, placement);
    }

    public Task<LivePlayerStanding> StandingAsync(long roundId, long playerId, CancellationToken cancellationToken) =>
        store.ReadPlayerStandingAsync(roundId, playerId, cancellationToken);

    public Task<LivePlayerRounds> ReadPlayerRoundsAsync(short gameId, long playerId, int skip, int limit, bool inPlayToo, CancellationToken cancellationToken) =>
        store.ReadPlayerRoundsAsync(gameId, playerId, skip, limit, inPlayToo, cancellationToken);
}
