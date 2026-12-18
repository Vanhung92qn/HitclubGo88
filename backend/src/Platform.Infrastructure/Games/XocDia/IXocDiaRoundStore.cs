using Games.XocDia;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Games.XocDia;

/// <summary>What a Xóc Đĩa version's driver, bet writer and narrator ask of the database; <see cref="XocDiaRoundStore"/> is the
/// one implementation. One lease drives all the version's rooms; rounds, reads and transitions that name a room take its index,
/// the rest a round id. Every statement is the version's (<see cref="GameId"/>): a round id of the family's other version is,
/// to this store, a round that does not exist — no read returns its rows, no transition or payout touches it, and a bet batch
/// for it is refused with no row written and no coin moved (only its escrow, the round's own account, may be ensured first,
/// empty: the ledger's lock list names it before the round is read).</summary>
public interface IXocDiaRoundStore
{
    /// <summary>
    /// The Xóc Đĩa version whose rounds these are (CLAUDE.md, a game's family and its versions): the client's gid, the rounds'
    /// game_id, and the game's row in game.lease and game.game_switch.
    /// </summary>
    short GameId { get; }

    /// <summary>How many rooms the version plays: the indexes 0 to Rooms − 1 of game.xocdia_round.room.</summary>
    short Rooms { get; }

    Task<XocDiaLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> RenewLeaseAsync(XocDiaLease lease, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> OfferLeaseAsync(XocDiaLease lease, CancellationToken cancellationToken);

    Task<XocDiaLeaseStanding> ReadLeaseStandingAsync(CancellationToken cancellationToken);

    Task<XocDiaRoundSeen> ReadLatestRoundSeenAsync(short room, CancellationToken cancellationToken);

    /// <summary>Every room's newest round, if any, with the database's clock — in ONE statement: the narrator's read of a tick.</summary>
    Task<XocDiaRoomsSeen> ReadLatestRoundsSeenAsync(CancellationToken cancellationToken);

    Task<XocDiaRoundRecord?> ReadLatestRoundAsync(short room, CancellationToken cancellationToken);

    Task<XocDiaRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken);

    Task<XocDiaRoundRecord?> OpenAsync(XocDiaLease lease, short room, RoundSchedule schedule, long minimumStake, RoundDraw draw, CancellationToken cancellationToken);

    Task<bool> CloseAsync(XocDiaLease lease, long roundId, CancellationToken cancellationToken);

    /// <summary>
    /// Closes the jackpot room's round as <see cref="CloseAsync(XocDiaLease, long, CancellationToken)"/> and, in the same
    /// transaction, counts it into the game's jackpot and decides the ask made of it (the shared core's
    /// <see cref="JackpotStore.CloseRoundWithinAsync"/> — LAB ONLY, Tứ Linh's Hoàng Kim Long); <paramref name="resultsOf"/> is
    /// what a pop on a gate shows, its history's. A store that keeps no jackpot refuses it.
    /// </summary>
    Task<bool> CloseAsync(XocDiaLease lease, long roundId, JackpotClose jackpot, Func<int, IReadOnlyList<int>> resultsOf, CancellationToken cancellationToken) =>
        throw new NotSupportedException("This store keeps no jackpot.");

    /// <summary>
    /// Closes a round of 2009's Phoenix room with its jackpot, "Hũ Phụng" (<see cref="XocDiaRoundStore.CloseWithJackpotAsync"/> — LAB
    /// ONLY): the four slot cells drawn on the final bowl and laid with the close, the round added to the pool, its ask decided on the
    /// bowl's gate or its cells popping it by the game's rule — one transaction. A store of another version refuses it.
    /// </summary>
    Task<SevenGates.XocDiaSevenGatesClose> CloseWithJackpotAsync(XocDiaLease lease, long roundId, JackpotClose jackpot, CancellationToken cancellationToken) =>
        throw new NotSupportedException("This store draws no jackpot slot.");

    Task<bool> FreezeForVoidAsync(XocDiaLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> FreezeMissedCloseAsync(XocDiaLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> SettleAsync(XocDiaLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> VoidAsync(XocDiaLease lease, long roundId, CancellationToken cancellationToken);

    Task<XocDiaBetBatchOutcome> PostBetBatchAsync(XocDiaBetBatch batch, CancellationToken cancellationToken);

    Task<XocDiaBetBatchOutcome?> ReadBetBatchFateAsync(XocDiaBetBatch batch, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>>> ReadPlayerStakesAsync(long roundId, IReadOnlyCollection<long> players, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<int, long>> ReadGateTotalsAsync(long roundId, CancellationToken cancellationToken);

    Task<IReadOnlyList<PlacedBet>> ReadRoundBetsAsync(long roundId, CancellationToken cancellationToken);

    Task<IReadOnlyList<PlacedBet>> ReadBetsAfterAsync(long roundId, long afterBetId, CancellationToken cancellationToken);

    /// <summary>The round's bets after <paramref name="afterBetId"/>, with each bettor's display name: what the narrator tells as new chips.</summary>
    Task<IReadOnlyList<XocDiaNamedBet>> ReadNamedBetsAfterAsync(long roundId, long afterBetId, CancellationToken cancellationToken);

    /// <summary>Every position of the round, with the player's display name: what its payout frame tells.</summary>
    Task<IReadOnlyList<XocDiaRoundPlayer>> ReadRoundPlayersAsync(long roundId, CancellationToken cancellationToken);

    /// <summary>A player's rounds in a room, newest first, a page of them: its bet history (1954).</summary>
    Task<IReadOnlyList<XocDiaHistoryRound>> ReadPlayerHistoryAsync(short room, long playerId, int limit, int skip, CancellationToken cancellationToken);

    /// <summary>
    /// The room's players by what they staked in the rounds opened in [<paramref name="openedFrom"/>, <paramref name="openedUntil"/>),
    /// most first, at most <paramref name="count"/>: refunded rounds, test accounts and the crowd left out (the ranking, 1960).
    /// </summary>
    Task<IReadOnlyList<XocDiaTopBettor>> ReadTopBettorsAsync(short room, DateTimeOffset openedFrom, DateTimeOffset openedUntil, int count, CancellationToken cancellationToken);

    Task<IReadOnlyList<XocDiaRoundRecord>> ReadShownRoundsAsync(short room, int limit, CancellationToken cancellationToken);

    /// <summary>
    /// The crowd's names the virtual table's guests are drawn from, by id: every player of kind 3 that is no game's pool — whose
    /// ids and names it shows and nothing else (no guest bets, nothing of them is written).
    /// </summary>
    Task<IReadOnlyList<XocDiaCrowdName>> ReadCrowdNamesAsync(CancellationToken cancellationToken);
}
