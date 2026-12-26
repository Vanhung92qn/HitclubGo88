using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Games.BatMon;

/// <summary>
/// What Bát Môn's driver, its narrator and its REST ask of the database; <see cref="BatMonRoundStore"/> is the one implementation. The game
/// is <see cref="global::Games.BatMon.BatMonGame.GameId"/>.
/// </summary>
public interface IBatMonRoundStore
{
    Task<BatMonLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> RenewLeaseAsync(BatMonLease lease, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> OfferLeaseAsync(BatMonLease lease, CancellationToken cancellationToken);

    Task<BatMonStanding> ReadStandingAsync(CancellationToken cancellationToken);

    /// <summary>The game's newest round, whatever its status; null before the first.</summary>
    Task<BatMonRoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken);

    /// <summary>The game's newest round (null before the first) and the database's clock, read in one statement: the narrator's view.</summary>
    Task<BatMonRoundSeen> ReadLatestRoundSeenAsync(CancellationToken cancellationToken);

    /// <summary>The game's <paramref name="count"/> newest settled rounds, newest first: the road a table shows (6000 <c>htr</c>).</summary>
    Task<IReadOnlyList<BatMonPaidRound>> ReadPaidRoundsAsync(int count, CancellationToken cancellationToken);

    /// <summary>
    /// The game's pops, newest first, each with its <paramref name="winnersEach"/> largest shares (6011) — 🔴 only the pops of SETTLED rounds:
    /// a round's pop is decided and written at its close, three seconds before its result is told (6006), and its pattern is that result.
    /// </summary>
    Task<IReadOnlyList<BatMonJackpotLine>> ReadJackpotHistoryAsync(int limit, int winnersEach, CancellationToken cancellationToken);

    /// <summary>
    /// The pool as the game has told it, for the generation-B lobby's row (10000, contract §11): the pool, unless a round not yet settled
    /// popped it — from its close the pool is back at its seed, which would tell the pop before the 6006 does —, then what that round popped.
    /// 🔴 Only while the game is open, its switch read in the same statement. Null when the game is closed or has no pool.
    /// </summary>
    Task<long?> ReadLobbyPoolAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The pool as a table tells it (6000, 6005, 6006; the narrator), masked as <see cref="ReadLobbyPoolAsync"/>'s — the pool, unless a round
    /// neither paid nor refunded popped it, then what that round popped — whatever the game's switch says: a narrator that starts between a
    /// pop's close and its payment (a host started mid-round) would otherwise tell the seed, and the pop before the 6006. Null when the game
    /// has no pool.
    /// </summary>
    Task<long?> ReadShownPoolAsync(CancellationToken cancellationToken);

    /// <summary>A round of the game by its id; null when it is not one.</summary>
    Task<BatMonRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken);

    Task<BatMonRoundRecord?> OpenAsync(BatMonLease lease, CancellationToken cancellationToken);

    /// <param name="shown">What the virtual table showed by the close: into the pool, and the names a pop is shared to beside the wallets. Null
    /// when the host cannot say: the round passes the jackpot by, its ask cancelled at the next close.</param>
    Task<BatMonClose> CloseAsync(BatMonLease lease, long roundId, JackpotClose? shown, CancellationToken cancellationToken);

    Task<bool> FreezeForVoidAsync(BatMonLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> FreezeMissedCloseAsync(BatMonLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> SettleAsync(BatMonLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> VoidAsync(BatMonLease lease, long roundId, CancellationToken cancellationToken);

    /// <summary>
    /// Takes one request: the client's <c>6002</c> or <c>6010</c>, a first attempt. Resend one whose outcome was not known by
    /// <see cref="PlaceBetAgainAsync"/>, under the same request id — never by this, whose look before the ledger cannot see a request still
    /// committing.
    /// </summary>
    Task<BatMonBetOutcome> PlaceBetAsync(BatMonBetRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Sends a request again under the id of an attempt whose outcome was not known (CLAUDE.md rule 10). Nothing is looked at before the
    /// ledger: it claims the request's key first — it waits for the first attempt while that one may still commit, then answers the bets it
    /// took (<see cref="BatMonBetVerdict.AlreadyTaken"/>), or decides the request afresh under the round's lock. A refusal from here is the truth.
    /// </summary>
    Task<BatMonBetOutcome> PlaceBetAgainAsync(BatMonBetRequest request, CancellationToken cancellationToken);

    /// <summary>What <paramref name="playerId"/> holds on each of the eight gates of the round (zeros when nothing).</summary>
    Task<IReadOnlyList<long>> ReadHoldingAsync(long roundId, long playerId, CancellationToken cancellationToken);

    /// <summary>What the whole table holds on each of the eight gates of the round, and how many players bet in it.</summary>
    Task<(IReadOnlyList<long> Gates, int Players)> ReadTableAsync(long roundId, CancellationToken cancellationToken);

    /// <summary>
    /// What each player of a settled round got back (the stake included, the jackpot's share not), and each one's share of the round's pop
    /// paid to its wallet: the narrator's <c>6006 p.wm</c> is their sum (the lead, 2026-12-17, question 6).
    /// </summary>
    Task<IReadOnlyDictionary<long, long>> ReadReturnsAsync(long roundId, CancellationToken cancellationToken);
}
