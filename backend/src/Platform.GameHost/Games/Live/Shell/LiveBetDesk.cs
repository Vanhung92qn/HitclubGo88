using System.Collections.Concurrent;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Core.Live;
using Platform.Core.Time;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Persistence;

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
    /// whole (LiveBetAdmission), through the bet writer. <see cref="LiveDeskAnswer.NoRound"/> when no round of ours takes bets as last
    /// read; a round that closed since is refused by the store. Every answer names the request (<see cref="LiveDeskAnswer.RequestId"/>):
    /// one that may be taken is asked about later (<see cref="ReadRequestAsync"/>). Cancelled once the request is handed over, it throws
    /// <see cref="LiveBetCanceledException"/> — an OperationCanceledException that names the round and the request: it may yet be taken.
    /// </summary>
    Task<LiveDeskAnswer> BetAsync(short gameId, long playerId, long loginId, IReadOnlyList<LiveBetLine> lines, CancellationToken cancellationToken);

    /// <summary>
    /// What became of <paramref name="playerId"/>'s request the desk sent to <paramref name="gameId"/>'s round <paramref name="roundId"/>
    /// (live-core-12, LiveBetStore.ReadRequestFateAsync): taken, not taken — only once the round no longer takes bets and none of it is
    /// anywhere —, or not known yet. The round and the request are the desk's answer's (<see cref="LiveDeskAnswer.RoundId"/>,
    /// <see cref="LiveDeskAnswer.RequestId"/>), the player the session's — never what a page sends. For a page that polls a request's
    /// status after <see cref="LiveBetPlacement.MayBeTaken"/>: never answer "failed" on Unknown (CLAUDE.md rule 10). A failure to read
    /// says nothing of the request: ask again.
    /// </summary>
    Task<LiveRequestFate> ReadRequestAsync(short gameId, long playerId, long roundId, Guid requestId, CancellationToken cancellationToken);

    /// <summary>What a player holds on each gate of a round, and the round's result for them once settled.</summary>
    Task<LivePlayerStanding> StandingAsync(long roundId, long playerId, CancellationToken cancellationToken);

    /// <summary>
    /// A page of a player's rounds of a game — ended ones, or with <paramref name="inPlayToo"/> theirs still in play as well; newest first,
    /// their own only — and how many there are in all: the in-game bet history (LiveBetStore.ReadPlayerRoundsAsync; the rounds P7b has
    /// compacted are not in it).
    /// </summary>
    Task<LivePlayerRounds> ReadPlayerRoundsAsync(short gameId, long playerId, int skip, int limit, bool inPlayToo, CancellationToken cancellationToken);

    /// <summary>
    /// A player's tip of <paramref name="amount"/> to the game's dealer, in real coins, to the house (docs/THIET-KE-LIVE.md §5.13): ONE
    /// ledger transaction (LiveTipStore), its chat line written in it; answered after its COMMIT. The lane checks the amount is one of its
    /// page's gifts first. A new key a call — a lane never asks again for an answer it did not get: <see cref="LiveTipFate.Unknown"/> is
    /// neither "taken" nor "refused", the balance tells.
    /// </summary>
    Task<LiveTipAnswer> TipAsync(short gameId, Session session, long amount, CancellationToken cancellationToken);

    /// <summary>The game's top tippers of today's business day (Asia/Ho_Chi_Minh), most first, at most <paramref name="count"/> (1 … 100).</summary>
    Task<IReadOnlyList<LiveTipper>> ReadTopTippersAsync(short gameId, int count, CancellationToken cancellationToken);

    /// <summary>
    /// The bets of our round on the Dealer's round <paramref name="sessionId"/>, in the order they were taken, at most <paramref name="limit"/>
    /// (1 … 1,000): null when there is none, or while it still takes bets (LiveBetStore.ReadRoundBetsAsync; live-core-6). A lane shows the
    /// display names, never the accounts.
    /// </summary>
    Task<LiveRoundBets?> ReadRoundBetsAsync(short gameId, long sessionId, int limit, CancellationToken cancellationToken);

    /// <summary>
    /// The game's top winners of today's business day (Asia/Ho_Chi_Minh): what came back less what was put on it over the rounds settled
    /// today, with their jackpot shares; only those ahead, most first, at most <paramref name="count"/> (1 … 100); test accounts left out
    /// (LiveBetStore.ReadTopWinnersAsync; live-core-6).
    /// </summary>
    Task<IReadOnlyList<LiveWinner>> ReadTopWinnersAsync(short gameId, int count, CancellationToken cancellationToken);
}

/// <summary>What became of a tip at the desk.</summary>
internal enum LiveTipFate
{
    /// <summary>Taken: the coins moved (<see cref="LiveTipAnswer.Balance"/> is the tipper's main balance after it).</summary>
    Taken = 1,

    /// <summary>Refused (<see cref="LiveTipAnswer.Refusal"/>): nothing was written.</summary>
    Refused = 2,

    /// <summary>Not attempted, or no attempt applied anything: another tip of the player's is on its way, or the database was out of reach.</summary>
    Busy = 3,

    /// <summary>An attempt may have been applied and none could tell: the tipper's balance does (the page's own refresh).</summary>
    Unknown = 4,
}

/// <summary>A tip's answer: its fate, and what the pages show of it.</summary>
/// <param name="Banned">The words of a person the admin banned from this game (part B2): refused as the game closed, these words told.</param>
internal sealed record LiveTipAnswer(LiveTipFate Fate, LiveTipRefusal? Refusal = null, long? Balance = null, long? TipId = null, string? Banned = null)
{
    public static LiveTipAnswer Busy { get; } = new(LiveTipFate.Busy);

    public static LiveTipAnswer Unknown { get; } = new(LiveTipFate.Unknown);

    public static LiveTipAnswer Refused(LiveTipRefusal refusal) => new(LiveTipFate.Refused, refusal);
}

/// <summary>
/// A bet whose answer was not waited for: the caller's token was cancelled once the request was handed to the writer, so it may yet be
/// taken (review of live-core-12). An <see cref="OperationCanceledException"/> — a lane that only stops when cancelled is unchanged —
/// that names the round and the request, for a page that asks about it later (<see cref="ILiveBetDesk.ReadRequestAsync"/>).
/// </summary>
internal sealed class LiveBetCanceledException(long roundId, Guid requestId, OperationCanceledException canceled)
    : OperationCanceledException(
        $"Live bet request {requestId} was handed over on round {roundId}; its answer was not waited for: it may yet be taken.",
        canceled,
        canceled.CancellationToken)
{
    public long RoundId { get; } = roundId;

    public Guid RequestId { get; } = requestId;
}

/// <summary>
/// What became of a request at the desk: its round and the writer's placement, or no round open — and, in every answer, the request's id
/// the desk chose (a live client numbers none), to ask about it later (<see cref="ILiveBetDesk.ReadRequestAsync"/>).
/// </summary>
/// <param name="Banned">
/// The words of a person the admin banned from this game (part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md, gate G5): nothing was sent. It
/// reads as no round open too (<see cref="NoRound"/>), so a page that does not tell these words still refuses the bet.
/// </param>
internal sealed record LiveDeskAnswer(long? RoundId, LiveBetPlacement Placement, Guid RequestId, string? Banned = null)
{
    /// <summary>No round of ours took bets when the request came: nothing was sent.</summary>
    public static LiveDeskAnswer NoRoundOpen(Guid requestId) => new(null, LiveBetPlacement.Busy, requestId);

    /// <summary>The person is banned from the game: nothing was sent.</summary>
    public static LiveDeskAnswer BannedFrom(Guid requestId, string words) => new(null, LiveBetPlacement.Busy, requestId, words);

    /// <summary>Whether no round of ours took bets, as last read.</summary>
    public bool NoRound => RoundId is null;
}

/// <inheritdoc />
internal sealed partial class LiveBetDesk(
    LiveTables tables,
    LiveBetWriter writer,
    LiveBetStore store,
    ILiveTipStore tips,
    Chat.ILivestreamChat chat,
    BusinessCalendar calendar,
    TimeProvider time,
    ILogger<LiveBetDesk> logger,
    Platform.GameHost.Realtime.PlayerRestrictions? restrictions = null) : ILiveBetDesk
{
    /// <summary>How many times a tip is asked, the same order each time, while an attempt's outcome is not known (as a slot spin).</summary>
    public const int TipAttempts = 3;

    public static readonly TimeSpan TipPause = TimeSpan.FromMilliseconds(200);

    /// <summary>The players whose tip is on its way on this host: a second one, meanwhile, is <see cref="LiveTipFate.Busy"/>.</summary>
    private readonly ConcurrentDictionary<long, byte> _tipping = new();

    public LiveTableView? TableOf(short gameId) => tables.TableOf(gameId);

    public Task<LiveTableView> WaitForChangeAsync(short gameId, long sinceVersion, CancellationToken cancellationToken) =>
        tables.WaitForChangeAsync(gameId, sinceVersion, cancellationToken);

    public async Task<LiveDeskAnswer> BetAsync(short gameId, long playerId, long loginId, IReadOnlyList<LiveBetLine> lines, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var requestId = Guid.NewGuid();
        // The admin's ban of this person from this game (gate G5): every page's bet comes here, the C5 and Sunwin pages' and Volta's.
        if (restrictions?.Refusal(playerId, gameId) is { } banned)
        {
            return LiveDeskAnswer.BannedFrom(requestId, banned);
        }

        if (tables.TableOf(gameId)?.Table.Round is not { Status: LiveBetRoundStatus.Open } round)
        {
            return LiveDeskAnswer.NoRoundOpen(requestId);
        }

        var placing = writer.PlaceAsync(round.Id, new LiveBetRequest(requestId, loginId, playerId, lines));
        try
        {
            return new LiveDeskAnswer(round.Id, await placing.WaitAsync(cancellationToken).ConfigureAwait(false), requestId);
        }
        catch (OperationCanceledException canceled) when (cancellationToken.IsCancellationRequested)
        {
            throw new LiveBetCanceledException(round.Id, requestId, canceled);
        }
    }

    public Task<LiveRequestFate> ReadRequestAsync(short gameId, long playerId, long roundId, Guid requestId, CancellationToken cancellationToken) =>
        store.ReadRequestFateAsync(gameId, playerId, roundId, requestId, cancellationToken);

    public Task<LivePlayerStanding> StandingAsync(long roundId, long playerId, CancellationToken cancellationToken) =>
        store.ReadPlayerStandingAsync(roundId, playerId, cancellationToken);

    public Task<LivePlayerRounds> ReadPlayerRoundsAsync(short gameId, long playerId, int skip, int limit, bool inPlayToo, CancellationToken cancellationToken) =>
        store.ReadPlayerRoundsAsync(gameId, playerId, skip, limit, inPlayToo, cancellationToken);

    public async Task<LiveTipAnswer> TipAsync(short gameId, Session session, long amount, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (amount is < 1 or > LiveTipStore.MostAmount)
        {
            return LiveTipAnswer.Refused(LiveTipRefusal.Malformed);
        }

        // Banned from the game: no tip either (part B2 §4.1) — refused as the game closed, with the ban's words.
        if (restrictions?.Refusal(session.PlayerId, gameId) is { } banned)
        {
            return new LiveTipAnswer(LiveTipFate.Refused, LiveTipRefusal.GameClosed, Banned: banned);
        }

        // A game whose table this host does not read is no live game of ours here (no rules given): nothing to tip.
        if (tables.TableOf(gameId) is not { } view)
        {
            return LiveTipAnswer.Refused(LiveTipRefusal.GameClosed);
        }

        if (!_tipping.TryAdd(session.PlayerId, 0))
        {
            return LiveTipAnswer.Busy;
        }

        try
        {
            return await TipOnceAsync(gameId, session, amount, view.Table.Dealer, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _tipping.TryRemove(session.PlayerId, out _);
        }
    }

    public Task<IReadOnlyList<LiveTipper>> ReadTopTippersAsync(short gameId, int count, CancellationToken cancellationToken)
    {
        var day = calendar.BusinessDayOf(time.GetUtcNow());
        return tips.ReadTopTippersAsync(gameId, calendar.StartOf(day), calendar.StartOf(day.AddDays(1)), count, cancellationToken);
    }

    public Task<LiveRoundBets?> ReadRoundBetsAsync(short gameId, long sessionId, int limit, CancellationToken cancellationToken) =>
        store.ReadRoundBetsAsync(gameId, sessionId, limit, cancellationToken);

    public Task<IReadOnlyList<LiveWinner>> ReadTopWinnersAsync(short gameId, int count, CancellationToken cancellationToken)
    {
        var day = calendar.BusinessDayOf(time.GetUtcNow());
        return store.ReadTopWinnersAsync(gameId, calendar.StartOf(day), calendar.StartOf(day.AddDays(1)), count, cancellationToken);
    }

    /// <summary>One tip, its order chosen once and asked again unchanged while an attempt's outcome is not known (as SlotCommands.SpinAsync).</summary>
    private async Task<LiveTipAnswer> TipOnceAsync(short gameId, Session session, long amount, LiveDealerRound? dealer, CancellationToken cancellationToken)
    {
        LiveTipOrder order;
        try
        {
            order = new LiveTipOrder(
                Guid.NewGuid(),
                await tips.NextTipIdAsync(cancellationToken).ConfigureAwait(false),
                gameId,
                session.PlayerId,
                session.LoginId,
                session.DisplayName,
                amount,
                dealer?.SessionId,
                dealer?.DealerName);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Nothing was attempted: no key exists yet.
            Log.TipNotAttempted(logger, ex, gameId);
            return LiveTipAnswer.Busy;
        }

        var mayBeApplied = false;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var result = await tips.TipAsync(order, cancellationToken).ConfigureAwait(false);
                if (result.Taken is not { } taken)
                {
                    return LiveTipAnswer.Refused(result.Refusal!.Value);
                }

                // After the COMMIT: the tip's chat line, kept in its transaction, is read and told by the chat's own turn — a wake that never
                // throws and never waits (no second connection while this one is held: the lesson of P1).
                chat.Wake();
                return new LiveTipAnswer(LiveTipFate.Taken, Balance: taken.Balance, TipId: taken.TipId);
            }
            catch (LedgerOutcomeUnknownException ex)
            {
                mayBeApplied = true;
                if (attempt == TipAttempts)
                {
                    Log.TipOutcomeUnknown(logger, ex, gameId, order.TipId);
                    return LiveTipAnswer.Unknown;
                }
            }
            catch (LedgerUnavailableException ex)
            {
                if (attempt == TipAttempts)
                {
                    Log.TipOutcomeUnknown(logger, ex, gameId, order.TipId);
                    return mayBeApplied ? LiveTipAnswer.Unknown : LiveTipAnswer.Busy;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException && DatabaseErrors.IsTransient(ex))
            {
                // A read around the ledger's own transaction, the database out of reach: this attempt applied nothing; an earlier one may
                // have, and the same order finds out.
                if (attempt == TipAttempts)
                {
                    Log.TipOutcomeUnknown(logger, ex, gameId, order.TipId);
                    return mayBeApplied ? LiveTipAnswer.Unknown : LiveTipAnswer.Busy;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                // Says only that this call stopped, nothing of the key (ILedger's contract).
                Log.TipFailed(logger, ex, gameId, order.TipId);
                return LiveTipAnswer.Unknown;
            }

            await Task.Delay(TipPause, time, cancellationToken).ConfigureAwait(false);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Live game {GameId}: a tip was not attempted (no tip id)")]
        public static partial void TipNotAttempted(ILogger logger, Exception exception, short gameId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live game {GameId}: tip {TipId}'s outcome is not known after its attempts")]
        public static partial void TipOutcomeUnknown(ILogger logger, Exception exception, short gameId, long tipId);

        [LoggerMessage(Level = LogLevel.Error, Message = "Live game {GameId}: tip {TipId} failed; its outcome is not known")]
        public static partial void TipFailed(ILogger logger, Exception exception, short gameId, long tipId);
    }
}
