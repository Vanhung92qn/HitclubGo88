using Games.HacHong;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Games.HacHong;

/// <summary>
/// What Hắc Hồng's driver, its narrator and its REST ask of the database; <see cref="HacHongRoundStore"/> is the one implementation. The
/// game is <see cref="global::Games.HacHong.HacHongGame.GameId"/>. 🔴 No read here hands over a round's cards or key before the round is
/// settled, nor ever the cards drawn at its open (docs/cong/go88/HOP-DONG-HAC-HONG.md §7).
/// </summary>
public interface IHacHongRoundStore
{
    Task<HacHongLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> RenewLeaseAsync(HacHongLease lease, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> OfferLeaseAsync(HacHongLease lease, CancellationToken cancellationToken);

    Task<HacHongStanding> ReadStandingAsync(CancellationToken cancellationToken);

    /// <summary>The game's newest round, whatever its status; null before the first.</summary>
    Task<HacHongRoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken);

    /// <summary>The game's newest round (null before the first) and the database's clock, read in one statement: the narrator's view.</summary>
    Task<HacHongRoundSeen> ReadLatestRoundSeenAsync(CancellationToken cancellationToken);

    /// <summary>The game's <paramref name="count"/> newest settled rounds, newest first: the road (5000 <c>htr</c>).</summary>
    Task<IReadOnlyList<HacHongPaidRound>> ReadPaidRoundsAsync(int count, CancellationToken cancellationToken);

    /// <summary>
    /// The game's pops, newest first, each with its <paramref name="winnersEach"/> largest shares (5011) — 🔴 only the pops of SETTLED
    /// rounds: a round's pop is decided and written at its close, before its cards are told (5006).
    /// </summary>
    Task<IReadOnlyList<HacHongJackpotLine>> ReadJackpotHistoryAsync(int limit, int winnersEach, CancellationToken cancellationToken);

    /// <summary>
    /// The pool as the game has told it, for the generation-B lobby's row: the pool, unless a round not yet settled popped it — from its
    /// close the pool is back at its seed, which would tell the pop before the 5006 does —, then what that round popped. 🔴 Only while the
    /// game is open, its switch read in the same statement. Null when the game is closed or has no pool.
    /// </summary>
    Task<long?> ReadLobbyPoolAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The pool as the table tells it (<c>5000 tJpV</c>, <c>5006 p.jpV</c>), masked as <see cref="ReadLobbyPoolAsync"/>'s whatever the
    /// game's switch says. Null when the game has no pool.
    /// </summary>
    Task<long?> ReadShownPoolAsync(CancellationToken cancellationToken);

    /// <summary>A round of the game by its id; null when it is not one.</summary>
    Task<HacHongRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken);

    Task<HacHongRoundRecord?> OpenAsync(HacHongLease lease, CancellationToken cancellationToken);

    /// <param name="shown">What the virtual table showed by the close: into the pool, and the names a pop is shared to beside the wallets. Null
    /// when the host cannot say: the round passes the jackpot by, its ask cancelled at the next close.</param>
    Task<HacHongClose> CloseAsync(HacHongLease lease, long roundId, JackpotClose? shown, CancellationToken cancellationToken);

    Task<bool> FreezeForVoidAsync(HacHongLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> FreezeMissedCloseAsync(HacHongLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> SettleAsync(HacHongLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> VoidAsync(HacHongLease lease, long roundId, CancellationToken cancellationToken);

    /// <summary>
    /// Takes one request: the client's <c>5002</c> or <c>5010</c>, a first attempt. Resend one whose outcome was not known by
    /// <see cref="PlaceBetAgainAsync"/>, under the same request id — never by this, whose look before the ledger cannot see a request still
    /// committing.
    /// </summary>
    Task<HacHongBetOutcome> PlaceBetAsync(HacHongBetRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Sends a request again under the id of an attempt whose outcome was not known (CLAUDE.md rule 10). Nothing is looked at before the
    /// ledger: it claims the request's key first — it waits for the first attempt while that one may still commit, then answers the bets it
    /// took (<see cref="HacHongBetVerdict.AlreadyTaken"/>), or decides the request afresh under the round's lock. A refusal from here is
    /// the truth.
    /// </summary>
    Task<HacHongBetOutcome> PlaceBetAgainAsync(HacHongBetRequest request, CancellationToken cancellationToken);

    /// <summary>What <paramref name="playerId"/> holds on each of the nine entries of the round, entry 0 first (zeros when nothing).</summary>
    Task<IReadOnlyList<long>> ReadHoldingAsync(long roundId, long playerId, CancellationToken cancellationToken);

    /// <summary>
    /// What each of <paramref name="playerIds"/> holds on each of the nine entries of the round, in ONE statement: the chips the felt
    /// shows on the seats (<c>5000 ps</c>, <c>5007 ps</c>; contract §6.3). A player who bet nothing is left out.
    /// </summary>
    Task<IReadOnlyDictionary<long, IReadOnlyList<long>>> ReadHoldingsAsync(
        long roundId, IReadOnlyCollection<long> playerIds, CancellationToken cancellationToken);

    /// <summary>What the whole table holds on each of the nine entries of the round, the players on each, and the players who bet.</summary>
    Task<HacHongTable> ReadTableAsync(long roundId, CancellationToken cancellationToken);

    /// <summary>
    /// What each player of a settled round got back (the stake included, the jackpot's share not), and apart each one's share of the
    /// round's pop paid to its wallet: the narrator's <c>5006 p.wm</c> and <c>p.jpV</c>. Every player who bet in the round, whatever its
    /// status — a refunded round's bettors are told why —, but 🔴 both amounts 0 until the round is settled: a pop's shares are written at
    /// its close, and would tell it before the 5006 (contract §7).
    /// </summary>
    Task<IReadOnlyDictionary<long, HacHongPlayerReturn>> ReadReturnsAsync(long roundId, CancellationToken cancellationToken);
}
