using System.Collections.Immutable;
using Platform.Core.Ledger;

namespace Platform.Infrastructure.Tables;

// SEAM 1 of the card-table frame (docs/THIET-KE-P6.md §5.6, §5.8, §5.16; frozen at P6.0c, REVISION 2 of 2026-10-10 by the
// lead's decision, after the first review of the frame's core and before any stream built against it): what the frame may ask of the
// database, and every answer it can get. Three interfaces, one implementation (the card-table store, P6.2), split by WHO
// may wait for them:
//
//   ITableMoney    the table actor. It waits, inside its turn, for HoldAsync (phase Dealing) and SettleAsync (phase
//                  Settling) of its OWN round, and for VoidAsync / QuarantineAsync when its table is closing. Nothing else.
//   ISeatRegistry  the socket's work loop (a seat taken: database FIRST, memory after) and the host's registry writer (a
//                  seat given up: memory FIRST, database after, at least once). NEVER the table actor: a round in progress
//                  does not wait for the seat registry, a notice, a report or a balance to show (§4.2, §5.8).
//   ITableSlots    the table host: its start-up, its heartbeat, its retirement; and whoever must know which slot serves.
//
// HOW AN ANSWER IS TOLD. No method here throws because the database is slow, down, refuses a request for a reason this
// contract names, or because the caller's token was cancelled: each of those is a VALUE of the method's result, and the
// result says what the caller may do next. What still throws is a bug - an argument that cannot be (a seat twice, a hold
// of 0), a state this contract says cannot exist - or the process shutting down under the call. An exception therefore
// says only that THIS call stopped: it says nothing about a key (an earlier attempt may have applied it), nothing is
// retried on it in a loop, and no money is ever moved under a NEW key because of it (CLAUDE.md rule 10; ILedger).
//
// Changing a signature of this file turns Platform.Architecture.Tests red (FrozenSeamsTests): it goes through the lead.
//
// REVISION 2 changed five things here: a SITTING is its seat row's id (Seating.Seated carries it, SeatRow carries it,
// EndSeatAsync takes it) - a place and a player name where to sit, never which sitting to end; VoidReason.NotDealt; the
// resolver of rounds in doubt (ITableSlots.SweepRoundsInDoubtAsync); the words of HoldAsync on its key; and
// MoneyOutcome.Unknown carries the ledger's Cause in place of a bool.
//
// REVISION 3 (2026-10-26, the p6-framework pack, item 4 — docs/THIET-KE-VI-BAN.md) adds the card tables' second money
// model, the TABLE STACK (CardMoneyModel): HoldRequest.Model; the chips of a seat beside its main balance (SeatFunds,
// SettledSeat); the buy-in (ITableMoney.BuyInAsync, T1); the cash-out of a sitting at its end, in the transaction that ends
// it (the words of ISeatRegistry.EndSeatAsync, T4) and of the stacks nobody uses (ITableSlots.CashOutStrandedAsync); the
// stacks a slot's sweep leaves (SlotSweep.StacksCashedOut, SlotSweep.StacksLeft); and the table list of a game that lists
// its tables one by one (ISeatRegistry.ReadTablesAsync, TableCount).

/// <summary>
/// What a statement that moves NO money answered: a read, or a write that may be sent again.
/// </summary>
/// <typeparam name="T">What the database said.</typeparam>
public abstract record StoreAnswer<T>
{
    /// <summary>The database answered.</summary>
    public sealed record Done(T Value) : StoreAnswer<T>;

    /// <summary>
    /// No answer: the database could not be used just now, did not answer within its budget, or the caller's token was
    /// cancelled. A read read nothing. A write may or may not have been applied; every write that answers with this type
    /// may be sent again unchanged, and its method says what a second application does (for most: nothing).
    /// </summary>
    public sealed record Unavailable : StoreAnswer<T>;
}

/// <summary>
/// The outcome of ONE ledger transaction of a round — the hold, the settlement or the void — with the ledger's classes of
/// outcome kept apart (<see cref="ILedger"/>): applied / refused / the database could not say / applied by another intent.
/// </summary>
/// <typeparam name="TDone">What the transaction wrote, as its caller needs it.</typeparam>
/// <typeparam name="TRefusal">Why it was refused, where this contract names the reason.</typeparam>
public abstract record MoneyOutcome<TDone, TRefusal>
{
    /// <summary>
    /// The key is applied with THIS intent: by this call (<paramref name="Replayed"/> false) or by an earlier attempt
    /// (true — this call moved nothing and ran none of the transaction's work). <paramref name="Value"/> is the same on
    /// both paths: read back from what the transaction wrote, never recomputed.
    /// </summary>
    /// <param name="TransactionId">The ledger transaction that holds the key.</param>
    public sealed record Applied(TDone Value, bool Replayed, long TransactionId) : MoneyOutcome<TDone, TRefusal>;

    /// <summary>
    /// Examined and refused for a reason this contract names. The key is NOT applied: no money moved, nobody was debited,
    /// no round began and none changed. Sending the same request again cannot help: the caller acts on
    /// <paramref name="Why"/>. "Nothing was written" is NOT what this says: a HOLD that is refused records its refusal
    /// under the key (<see cref="ITableMoney.HoldAsync"/>, "A REFUSAL IS REMEMBERED FOR ITS KEY").
    /// </summary>
    public sealed record Refused(TRefusal Why) : MoneyOutcome<TDone, TRefusal>;

    /// <summary>
    /// Refused because the numbers do not add up or an invariant of the database says no: the brake of the settlement or of
    /// the void (a table stack below its hold; nets and rake that do not sum to 0; a net below −hold), a constraint, a
    /// second live round at the table. The key is NOT applied and nothing was written. Always a bug somewhere, or a
    /// balance edited by hand: never retried, never papered over — the caller takes the next rung DOWN (a settlement that
    /// is invalid is voided; a void that is invalid is quarantined) and an Error is logged.
    /// </summary>
    /// <param name="Detail">For the log. Never a card: a round in progress has no card in any message.</param>
    public sealed record Invalid(string Detail) : MoneyOutcome<TDone, TRefusal>;

    /// <summary>
    /// The transaction may or may not be applied: its COMMIT got no answer, or this call gave up (its budget, the caller's
    /// token) on another attempt with the key — one that could still commit, or one that did and whose result this call
    /// could not read. Send the SAME request again — same key, same intent — until an outcome that is not
    /// <see cref="Unknown"/> or <see cref="Unavailable"/> arrives. Never a new key, never the opposite transaction first:
    /// a round whose hold is unknown is not voided, a round whose settlement is unknown is not voided.
    /// </summary>
    /// <param name="Cause">
    /// As <see cref="LedgerOutcomeUnknownException.Cause"/>: what the ledger DOES know. None of the three is "not
    /// applied", and a table does the same on each — it sends again. It is for the log: a table that stands in a hold or
    /// a settlement says which of the three keeps it there.
    /// </param>
    public sealed record Unknown(UnknownOutcomeCause Cause) : MoneyOutcome<TDone, TRefusal>;

    /// <summary>
    /// This call applied NOTHING: the database could not be used just now. Send the SAME request again later. It says
    /// nothing of earlier attempts with the key.
    /// </summary>
    public sealed record Unavailable : MoneyOutcome<TDone, TRefusal>;

    /// <summary>
    /// The key is APPLIED — by another intent than this request's: money already moved under it, for something else. A
    /// bug (a round id used twice, a retry that changed its numbers). Never compensate, never retry, never void on it:
    /// the table closes on a fault and an operator looks at ledger transaction <paramref name="AppliedTransactionId"/>.
    /// </summary>
    public sealed record Conflict(long AppliedTransactionId) : MoneyOutcome<TDone, TRefusal>;
}

/// <summary>
/// How a card game's rounds hold their seats' money: the codes of <c>game.card_game.money_model</c> and of
/// <c>game.card_round.money_model</c> (docs/THIET-KE-VI-BAN.md). A round is dealt under its game's, for good (V050).
/// </summary>
public enum CardMoneyModel : short
{
    /// <summary>
    /// Every seat's MAIN account pays the round's hold into the same player's table stack at the deal; the settlement or
    /// the void returns it: between two rounds every table stack is 0 (Tiến Lên, Sâm, Phỏm, Mậu Binh).
    /// </summary>
    HoldPerRound = 1,

    /// <summary>
    /// A seat's chips are its player's table stack, across rounds: bought from the main account
    /// (<see cref="ITableMoney.BuyInAsync"/>), settled between the stacks of a round's seats, cashed out when the sitting
    /// ends (<see cref="ISeatRegistry.EndSeatAsync"/>). A deal moves no coin; a void moves none either (Liêng).
    /// </summary>
    TableStack = 2,
}

/// <summary>A round's status: the codes of <c>game.card_round.status</c>.</summary>
public enum CardRoundStatus : short
{
    /// <summary>Its holds are taken and it is being played — in the memory of the host that holds its table.</summary>
    Playing = 1,

    /// <summary>Paid: every hold returned, the losers' money with the winners, the rake booked.</summary>
    Settled = 2,

    /// <summary>Every hold returned whole, nothing else moved.</summary>
    Voided = 3,

    /// <summary>It could be neither settled nor voided: its holds stay where they are until an operator resolves it.</summary>
    Quarantined = 4,
}

/// <summary>Why a round was voided: the codes of <c>game.card_round.void_reason</c>.</summary>
public enum VoidReason : short
{
    /// <summary>Its host died; swept by the slot's next start-up or by the reaper.</summary>
    HostDied = 1,

    /// <summary>It was still running when its retiring host's limit came.</summary>
    RetireLimit = 2,

    /// <summary>Its table closed on a fault of the code.</summary>
    TableFault = 3,

    /// <summary>Its host was stopped while it ran.</summary>
    Stop = 4,

    /// <summary>An operator closed its table.</summary>
    Operator = 5,

    /// <summary>
    /// Its hold was applied and no card was ever dealt: when the hold came back, a seat of the request had nobody behind it
    /// any more (its socket gone, or silent). Nothing was played, so nothing is lost with it; the table waits again.
    /// </summary>
    NotDealt = 6,
}

/// <summary>What a slot is meant to do — the deployment's intent, not whether a process lives: <c>game.card_host.state</c>.</summary>
public enum SlotState : short
{
    Stopped = 0,

    /// <summary>It takes new tables and new seats.</summary>
    Serving = 1,

    /// <summary>No new seat, no new round; rounds in progress end, until its limit.</summary>
    Retiring = 2,
}

/// <summary>
/// The right to act for a table-server slot, as ONE process start claimed it. Every statement that names it is refused
/// once another start of the slot, or the reaper, has moved the slot's epoch on — whenever that happened: the fence has no
/// time condition, so a process that hung and woke up is still valid if nobody took its slot (§5.16).
/// </summary>
/// <param name="Slot">1 to 9: the client's <c>servers[].id</c>.</param>
public sealed record SlotClaim(int Slot, long Epoch, Guid Incarnation);

/// <summary>A slot as anybody may read it.</summary>
/// <param name="Epoch">Of its last claim or fencing.</param>
/// <param name="Held">A process holds it (<c>incarnation</c> is set) — whether that process still lives or not.</param>
/// <param name="Swept">Everything of its earlier epochs is closed, voided or quarantined (<c>ready_at</c> is set).</param>
/// <param name="HeartbeatAge">On the DATABASE's clock, now minus its last heartbeat.</param>
/// <param name="OpenTables">Tables open under its current epoch.</param>
public sealed record SlotRow(int Slot, SlotState State, long Epoch, bool Held, bool Swept, TimeSpan HeartbeatAge, int OpenTables);

/// <summary>
/// The "no new games" switch of one game, <c>game.game_switch</c>: ONE mechanism for every game of the platform, written
/// only by the worker's <c>game-switch</c> command. A game whose row says closed — or that has no row — starts no new unit
/// of play; closing never voids and never touches money, and what is in progress plays to its end.
/// </summary>
public readonly record struct GameSwitch(int GameId, bool Open);

/// <summary>Which slots there are and which games may start rounds, as ONE read saw them.</summary>
public sealed record TableServing(ImmutableArray<SlotRow> Slots, ImmutableArray<GameSwitch> Games);

/// <summary>A claim taken: the slot's new epoch, and what the slot is meant to do.</summary>
public sealed record SlotClaimed(SlotClaim Claim, SlotState State);

/// <summary>What one heartbeat learnt.</summary>
public abstract record SlotBeat
{
    /// <summary>The claim still holds the slot.</summary>
    /// <param name="RetireIn">
    /// With <see cref="SlotState.Retiring"/>: the limit minus now on the DATABASE's clock — at or below zero, the rounds
    /// still running are voided (<see cref="VoidReason.RetireLimit"/>). Null otherwise.
    /// </param>
    /// <param name="TablesToClose">The host's open tables an operator asked to close (<c>close_requested_at</c>).</param>
    public sealed record Alive(SlotState State, TimeSpan? RetireIn, ImmutableArray<long> TablesToClose) : SlotBeat;

    /// <summary>
    /// The slot was taken or fenced: this process may act for it no more. It stops every table WITHOUT voiding anything
    /// (whoever fenced it voids), fails its service and lets the host restart.
    /// </summary>
    public sealed record Fenced : SlotBeat;
}

/// <summary>The words the sweep of a slot leaves for the players it touches (<c>game.player_notice</c>).</summary>
/// <param name="RoundVoided">For every seat of a round the sweep voided — its refund has committed.</param>
/// <param name="RoundQuarantined">For every seat of a round the sweep could not void. Never says "refunded".</param>
/// <param name="TableClosed">For every other seat of a table the sweep closed.</param>
public sealed record SweepNotices(string RoundVoided, string RoundQuarantined, string TableClosed);

/// <summary>What one pass of a sweep did, and what is left for the next.</summary>
/// <param name="SeatsEnded">
/// The seats this pass's own statement ended. Seats ended by a quarantine inside the pass are not in it.
/// </param>
/// <param name="LiveRoundsLeft">
/// Rounds of the slot's earlier epochs still <see cref="CardRoundStatus.Playing"/> AFTER this pass, counted by the
/// database. The slot is swept only at 0: compared, never assumed.
/// </param>
/// <param name="StacksCashedOut">Table stacks of the sittings this pass ended (or found ended) that it cashed out.</param>
/// <param name="StacksLeft">
/// Table stacks of sittings at those tables still above 0 AFTER this pass whose player no round playing or quarantined
/// holds and whose sitting's cash-out is not applied — a cash-out that got no answer — counted by the database, less the
/// ones this pass handed to a person (a cash-out that can never apply: invalid, or its key another intent's; an Error is
/// logged). The slot is swept only at 0 here too: the old system's lesson, "sweep the stranded chips at start-up BEFORE the
/// door opens, and COMPARE at the end".
/// </param>
public sealed record SlotSweep(int TablesClosed, int RoundsVoided, int RoundsQuarantined, int SeatsEnded, int LiveRoundsLeft, int StacksCashedOut, int StacksLeft);

/// <summary>What one pass of the cash-out of table stacks nobody uses did (<see cref="ITableSlots.CashOutStrandedAsync"/>).</summary>
/// <param name="CashedOut">Stacks this pass moved back to their players' main accounts.</param>
/// <param name="Left">
/// Stacks the pass's predicate still names AFTER it, counted by the database — less the ones this pass handed to a person,
/// as <see cref="SlotSweep.StacksLeft"/>: a cash-out that got no answer. The next pass's work.
/// </param>
public sealed record StackSweep(int CashedOut, int Left);

/// <summary>What one pass of the resolver of rounds in doubt did, and what is left for the next.</summary>
/// <param name="RoundsVoided">Voided by this pass: every hold is back, every seat has its notice.</param>
/// <param name="RoundsQuarantined">Their void was invalid, or its key was another intent's: quarantined, as a sweep does.</param>
/// <param name="RoundsLeft">
/// Rounds the predicate still names AFTER this pass, counted by the database: a void or a quarantine that got no answer.
/// 0 is "nothing is in doubt past its grace" — compared, never assumed.
/// </param>
public sealed record DoubtSweep(int RoundsVoided, int RoundsQuarantined, int RoundsLeft);

/// <summary>
/// The slots of the table servers (<c>game.card_host</c>) and the games' switches, for the table host and for whoever
/// routes players to it. No method here is ever waited for by a table actor.
/// </summary>
public interface ITableSlots
{
    /// <summary>
    /// Start-up, step 1: takes <paramref name="slot"/> for this process — epoch + 1, the new incarnation, a fresh
    /// heartbeat, <c>ready_at</c> cleared — which fences every earlier start of the slot from that moment.
    /// </summary>
    /// <remarks>
    /// Caller: the table host, once, before its door opens. Not idempotent: each call that is applied moves the epoch on
    /// and the LAST one applied is the claim. After <see cref="StoreAnswer{T}.Unavailable"/> call again with the same
    /// incarnation, until answered; a call applied without its answer only costs an epoch.
    /// </remarks>
    Task<StoreAnswer<SlotClaimed>> ClaimAsync(int slot, Guid incarnation, CancellationToken cancellationToken);

    /// <summary>
    /// One pass of the sweep of everything a slot left from epochs BEFORE <paramref name="epoch"/>, in this order: close
    /// every table still open (which waits for the holds in flight at them, and every later hold finds its table closed);
    /// void every round still playing, one ledger transaction each (<see cref="VoidReason.HostDied"/>; a round of the table
    /// stack moves no coin), and quarantine the ones whose void is invalid — or whose void's key is applied by another
    /// intent (<see cref="MoneyOutcome{TDone, TRefusal}.Conflict"/>): no void can ever answer for them; end every open seat
    /// of those tables; leave each player a notice; then cash out the table stack of every sitting of those tables of the
    /// table-stack model (T4 under its sitting's key, as <see cref="ISeatRegistry.EndSeatAsync"/> does) — a stack a
    /// quarantined round still holds stays, for its operator.
    /// </summary>
    /// <remarks>
    /// Callers: the table host at start-up, with its own claim's slot and epoch, before <see cref="MarkSweptAsync"/>; the
    /// worker's reaper, after it fenced a slot nobody restarts. Idempotent: every void has its round's key, every cash-out
    /// its sitting's, every other write is conditional. Call again until <see cref="SlotSweep.LiveRoundsLeft"/> and
    /// <see cref="SlotSweep.StacksLeft"/> are 0 — on <see cref="StoreAnswer{T}.Unavailable"/> too; a round that cannot be
    /// voided leaves the count (it is quarantined), and so does the stack it holds; a stack whose cash-out can never apply
    /// leaves it too (a person's), so the loop ends once the database answers. The door stays shut meanwhile.
    /// </remarks>
    Task<StoreAnswer<SlotSweep>> SweepEarlierEpochsAsync(int slot, long epoch, SweepNotices notices, CancellationToken cancellationToken);

    /// <summary>
    /// One pass of THE CASH-OUT OF TABLE STACKS NOBODY USES, over every slot: each player whose table stack is above 0, who
    /// has no open seat, whom no round playing or quarantined holds, and whose LAST sitting was at a table of the
    /// table-stack model has that stack cashed out under that sitting's key (T4, as <see cref="ISeatRegistry.EndSeatAsync"/>
    /// does). A sitting whose end could not cash out at once — a round still held its chips — is cashed out here,
    /// without a restart of anything. A stack of the hold-per-round model is never touched: there it is a fault, an
    /// operator's to look at.
    /// </summary>
    /// <remarks>
    /// Caller: the worker, beside the resolver of rounds in doubt, on its period. Idempotent: every cash-out has its
    /// sitting's key, and is examined under the lock of the two accounts. On <see cref="StoreAnswer{T}.Unavailable"/> the
    /// next pass does it.
    /// </remarks>
    Task<StoreAnswer<StackSweep>> CashOutStrandedAsync(CancellationToken cancellationToken);

    /// <summary>
    /// One pass of THE RESOLVER OF ROUNDS IN DOUBT, over every slot: voids each round that is
    /// <see cref="CardRoundStatus.Playing"/> while its TABLE'S ROW IS CLOSED and has been closed for at least
    /// <paramref name="closedFor"/> on the database's clock — one ledger transaction each, the void's own key
    /// (<c>tx:card-void:{roundId}</c>), reason <see cref="VoidReason.TableFault"/>, <paramref name="voidedNotice"/> left for
    /// EVERY seat of the round. A round the void finds settled is left as it is: its result stands. A round whose void is
    /// invalid — or whose void's key is applied by another intent (<see cref="MoneyOutcome{TDone, TRefusal}.Conflict"/>):
    /// no void can ever answer for it — is quarantined, with <paramref name="quarantinedNotice"/>.
    /// <see cref="DoubtSweep.RoundsLeft"/> counts the rounds this pass could not end: a void or a quarantine that got no
    /// answer.
    /// </summary>
    /// <param name="closedFor">
    /// The grace: longer than any statement of a hold or of a settlement can stay in flight (the caller's number — the
    /// statement timeout of the store's money calls plus a margin; steps P6.2a and P6.6 fix it).
    /// </param>
    /// <param name="voidedNotice">Words that say "refunded": written by the void that committed, and by no other path.</param>
    /// <param name="quarantinedNotice">Words that do NOT say "refunded".</param>
    /// <remarks>
    /// <para>WHOSE ROUNDS THESE ARE. A table that closes while a hold, a settlement or a void of its round has no known
    /// outcome — the call threw, or answered <see cref="MoneyOutcome{TDone, TRefusal}.Conflict"/> — may not void that
    /// round itself (it may be settled; a hold may still commit): it closes, its seats read "under review", and the
    /// round stays <see cref="CardRoundStatus.Playing"/> under an epoch that is still alive, where no sweep of earlier
    /// epochs and no fence reaches it. This pass ends it, without a restart of the host.</para>
    /// <para>WHY THE PREDICATE IS EXACT. "Playing, and its table's row closed" is true of these rounds and of no healthy
    /// one: a table that closes in order voids its live round, waits for the void's outcome, and only THEN hands its row
    /// to the registry writer to be closed; a quarantine moves the round's status with the table's; a table's row is never
    /// closed while its actor plays. (A slot's sweep closes tables before it voids their rounds: for that moment its
    /// rounds match too, which is harmless — both void under the round's key, a replay.)</para>
    /// <para>WHY IT IS DEFERRED, and not the closing table's own act. A settlement in flight for a round that was fairly
    /// played gets its chance to land — it and the void exclude each other by the round's status, so whichever commits
    /// first stands and the other is refused; and a hold that commits late has a round row to be found by, where an
    /// immediate void would have answered "no such round" and left the hold stranded.</para>
    /// <para>Callers: the worker's reaper, on its period; the operator's <c>tables-void --round</c>, which accepts a
    /// round this predicate names. Idempotent: every void has its round's key. On
    /// <see cref="StoreAnswer{T}.Unavailable"/> call again; <see cref="DoubtSweep.RoundsLeft"/> above 0 is the next
    /// pass's work.</para>
    /// </remarks>
    Task<StoreAnswer<DoubtSweep>> SweepRoundsInDoubtAsync(TimeSpan closedFor, string voidedNotice, string quarantinedNotice, CancellationToken cancellationToken);

    /// <summary>
    /// The slot's earlier epochs are swept: sets <c>ready_at</c>, on the condition that the slot's epoch is still
    /// <paramref name="epoch"/>. From then on sockets on the slot's path are answered.
    /// </summary>
    /// <returns>False when the epoch has moved on: somebody else has the slot.</returns>
    /// <remarks>
    /// Idempotent; after <see cref="StoreAnswer{T}.Unavailable"/> call again. Fails closed — it THROWS — while the database
    /// still counts a round of the earlier epochs playing: compared, never assumed. The table stacks are compared by the
    /// sweep's own count, which the caller waits on (<see cref="SlotSweep.StacksLeft"/>): a stack a quarantine's void
    /// frees after that count is <see cref="CashOutStrandedAsync"/>'s, never a reason to throw here.
    /// </remarks>
    Task<StoreAnswer<bool>> MarkSweptAsync(int slot, long epoch, CancellationToken cancellationToken);

    /// <summary>
    /// The heartbeat: stamps <c>heartbeat_at</c> under <paramref name="claim"/> and reads what the host must hear.
    /// </summary>
    /// <remarks>
    /// Caller: the host's heartbeat loop alone, every 2 s. It runs on a database connection of its OWN, outside the pool
    /// (a pool emptied by a login storm must never fence a healthy host), each statement within 2 s. On
    /// <see cref="StoreAnswer{T}.Unavailable"/> the loop tries again and does nothing else: a database that is down fences
    /// nobody.
    /// </remarks>
    Task<StoreAnswer<SlotBeat>> BeatAsync(SlotClaim claim, CancellationToken cancellationToken);

    /// <summary>
    /// A retiring slot has no table left and its registry writer has written everything: state
    /// <see cref="SlotState.Retiring"/> to <see cref="SlotState.Stopped"/>, under <paramref name="claim"/>.
    /// </summary>
    /// <returns>False when the claim no longer holds the slot, or the slot is not retiring.</returns>
    /// <remarks>Idempotent; after <see cref="StoreAnswer{T}.Unavailable"/> call again.</remarks>
    Task<StoreAnswer<bool>> MarkStoppedAsync(SlotClaim claim, CancellationToken cancellationToken);

    /// <summary>
    /// A clean exit: the slot is held by nobody (<c>incarnation</c> cleared), <c>ready_at</c> and the state kept. Only once
    /// no round of the claim is playing and no table of it is open.
    /// </summary>
    /// <returns>False when the claim no longer holds the slot.</returns>
    /// <remarks>Idempotent; after <see cref="StoreAnswer{T}.Unavailable"/> the next start-up's sweep does the rest.</remarks>
    Task<StoreAnswer<bool>> ReleaseAsync(SlotClaim claim, CancellationToken cancellationToken);

    /// <summary>
    /// Every slot and every game's switch, in one read. For the lobby (which slot to send a player to, whether a game is
    /// open) and for a host answering a socket on another slot's path. Callers cache it for a second at most; they never
    /// DECIDE money on it — the hold reads the switch and the table again, in its transaction.
    /// </summary>
    Task<StoreAnswer<TableServing>> ReadServingAsync(CancellationToken cancellationToken);
}

/// <summary>
/// One place at one table and who asks for it: what names a seat to SIT at. It does not name a SITTING: the same player
/// may sit at the same place twice, and each sitting is a row of its own, known by the row's id
/// (<see cref="Seating.Seated"/>, <see cref="SeatRow.Id"/>). Nothing is ever ENDED by this key.
/// </summary>
/// <param name="Seat">From 0.</param>
public readonly record struct SeatKey(long TableId, int Seat, long PlayerId);

/// <summary>A new table's answer.</summary>
public abstract record TableOpening
{
    /// <summary>The table exists, open, under the claim's epoch.</summary>
    /// <param name="TableId">The client's <c>rid</c>: below 2,000,000,000.</param>
    public sealed record Opened(long TableId) : TableOpening;

    /// <summary>The claim no longer holds its slot. Nothing was written.</summary>
    public sealed record Fenced : TableOpening;

    /// <summary>Nothing was written: the database could not be used just now. The player is told "busy".</summary>
    public sealed record Unavailable : TableOpening;

    /// <summary>
    /// The row may or may not exist, and if it does nobody knows its id. The player is told "busy"; a row left behind is
    /// an open table without a seat, which nobody is sent to and the slot's next sweep closes.
    /// </summary>
    public sealed record Unknown : TableOpening;
}

/// <summary>A new seat's answer.</summary>
public abstract record Seating
{
    /// <summary>The seat's row is open and the player has a table stack. The table actor is told NOW (Confirm).</summary>
    /// <param name="SeatRowId">
    /// The id of the row this call opened: THIS sitting. The seat in memory keeps it from its confirmation, and it is
    /// what the registry writer is handed when the seat is given up (<see cref="ISeatRegistry.EndSeatAsync"/>).
    /// </param>
    public sealed record Seated(long SeatRowId) : Seating;

    /// <summary>The player has an open seat somewhere already ("one table per account"). Nothing was written.</summary>
    public sealed record SeatedElsewhere : Seating;

    /// <summary>
    /// The place has an open row already. Under a reservation that is a row no memory holds — a removal of that place
    /// still on its way to the database, in the registry writer's hands, or a row the writer is still looking for
    /// (<see cref="Unknown"/>). The reservation is released and the join asks ANOTHER table; it is refused ("busy")
    /// only when none can take it. Nothing was written.
    /// </summary>
    public sealed record PlaceTaken : Seating;

    /// <summary>The table is closed, or the claim no longer holds its slot. Nothing was written.</summary>
    public sealed record TableNotOpen : Seating;

    /// <summary>Nothing was written: the database could not be used just now. The reservation is released; "busy".</summary>
    public sealed record Unavailable : Seating;

    /// <summary>
    /// The row may or may not exist, and if it does nobody knows its id. The caller releases its reservation and refuses
    /// the join: "busy". A row left behind is garbage — no memory holds it — and is found the way garbage is, BY THE
    /// GARBAGE RULE AND NO OTHER (<see cref="ISeatRegistry"/>): whoever reads the player's open row
    /// (<see cref="ISeatRegistry.ReadStandingAsync"/>: the registry writer, told to look; the player's next login, tile
    /// or join) gets its id with it, asks memory about THAT id, and ends that row only when no seat in memory keeps it
    /// and its player has no reservation at its table. The row read may be the player's NEXT sitting at the same place
    /// (it retried and sat down): the place and the player never say which row to end. The writer's look is not dropped
    /// on a read that came too early or met a reservation: it is asked again until it has an answer — and an attempt of
    /// this INSERT can still commit for as long as the store lets one attempt live, so "no open row" is an answer only
    /// after that.
    /// </summary>
    public sealed record Unknown : Seating;
}

/// <summary>A player's open seat, as the database has it.</summary>
/// <param name="Id">The row's own id: the sitting. What the garbage rule ends, and what memory is asked about.</param>
/// <param name="TableEpoch">The epoch of the host that opened the table: a table of an epoch its slot has left is dead.</param>
public sealed record SeatRow(long Id, SeatKey Key, int GameId, long Stake, int Seats, int Slot, long TableEpoch);

/// <summary>Words a player must read (<c>game.player_notice</c>), not yet shown.</summary>
public readonly record struct PlayerNotice(long Id, string Body);

/// <summary>Where a player stands with the tables, in ONE read.</summary>
/// <param name="Balances">Main and safe, for cmd 100 and for a first "can this player cover the hold?" — refused early on it, decided only by the hold.</param>
/// <param name="TableStack">The balance of the player's table stack: not 0 without a live round is money stranded by a fault.</param>
/// <param name="Seat">The player's open seat, if any: at most one.</param>
/// <param name="Notices">Oldest first.</param>
public sealed record PlayerStanding(PlayerBalances Balances, long TableStack, SeatRow? Seat, ImmutableArray<PlayerNotice> Notices);

/// <summary>A (stake, seats) of a game with players seated: one row of the lobby's table list.</summary>
/// <param name="Seated">Open seats over every open table of the pool, whatever slot holds them.</param>
public readonly record struct PoolCount(long Stake, int Seats, int Seated);

/// <summary>An OPEN table of a game: one row of the lobby's table list of a game that lists its tables one by one (Liêng).</summary>
/// <param name="Slot">The table server that holds it: the client books it on that slot's socket.</param>
/// <param name="Seated">Its open seats.</param>
public readonly record struct TableCount(long TableId, long Stake, int Seats, int Slot, int Seated);

/// <summary>A "Báo quây" report: recorded, nothing else. (Who sat where is told by place and player: a record, not a sitting to end.)</summary>
/// <param name="RoundId">The round running at the table then, if any.</param>
/// <param name="Seated">Who sat where when it was sent.</param>
public sealed record TableReport(long TableId, long? RoundId, long ReporterId, ImmutableArray<SeatKey> Seated);

/// <summary>
/// Who sits where (<c>game.card_table</c>, <c>game.card_seat</c>): the database is the truth of it, and ONE protocol writes
/// it (§5.8). A seat is ADDED database first — by the socket's work loop, under a reservation the table actor gave it,
/// then confirmed to the actor. A seat is REMOVED memory first — the actor drops it and tells the players in its turn,
/// then hands its ROW'S ID to the host's registry writer, which calls <see cref="EndSeatAsync"/> until it is answered.
/// Invariant: a seat in memory has an open row — the row whose id it keeps. The reverse can be false for a while — a
/// removal waiting to be written, a death between the INSERT and the Confirm — and that row is garbage, cleared BY ROW:
/// whoever is asked about a player's open row at a table this host holds looks in memory for the seat that keeps THAT
/// row's id and, if none does (and the player has no reservation there), ends that row at once, in the asking socket's
/// own turn, and answers as for a player without a seat. A SITTING IS ITS ROW: a removal still on its way to the
/// database can only ever end the row it was handed, never the row of the same player's next sitting at the same place.
/// </summary>
/// <remarks>The table actor never calls this interface and never waits for it.</remarks>
public interface ISeatRegistry
{
    /// <summary>
    /// Opens a table of <paramref name="gameId"/> under <paramref name="claim"/>: a row, open, of the claim's epoch.
    /// </summary>
    /// <remarks>
    /// Caller: the socket's work loop, matching a join into a pool that has no table with room. Not idempotent — see
    /// <see cref="TableOpening.Unknown"/>; never retried for the same join.
    /// </remarks>
    Task<TableOpening> OpenTableAsync(SlotClaim claim, int gameId, long stake, int seats, CancellationToken cancellationToken);

    /// <summary>
    /// Opens the row of <paramref name="seat"/> — fenced by <paramref name="claim"/> and by its table being open — and
    /// makes sure the player has a table stack account (opened with 0, idempotent).
    /// </summary>
    /// <remarks>
    /// Caller: the socket's work loop, holding a reservation of that place from the table actor (5 s). Not retried: every
    /// answer but <see cref="Seating.Seated"/> releases the reservation and ends the join. "One table per account" and
    /// "one player per place" are the database's unique indexes, not a check made first.
    /// </remarks>
    Task<Seating> SeatAsync(SlotClaim claim, SeatKey seat, CancellationToken cancellationToken);

    /// <summary>
    /// Ends the seat row <paramref name="seatRowId"/> if it is still open: exactly that row
    /// (<c>UPDATE … SET left_at … WHERE id = $1 AND left_at IS NULL</c>), whoever sits at its place by now. No fence: a
    /// row of a host that was replaced may be ended by anybody.
    /// </summary>
    /// <param name="seatRowId">From <see cref="Seating.Seated"/> or from a <see cref="SeatRow"/> that was read.</param>
    /// <returns><see cref="StoreAnswer{T}.Done"/> with true when this call ended the row, false when it was not open — both are "done".</returns>
    /// <remarks>
    /// <para>Callers: the registry writer (at least once, in each table's order, again after every
    /// <see cref="StoreAnswer{T}.Unavailable"/> until answered — it never drops one); the socket's work loop, for a row
    /// that is garbage. Idempotent — and safe however late: a second application, or one that arrives after the same
    /// player sat down at the same place again, finds its row closed and touches no other.</para>
    /// <para>A SITTING AT A TABLE OF THE TABLE-STACK MODEL ENDS WITH ITS CASH-OUT (T4, docs/THIET-KE-VI-BAN.md §3): in the
    /// SAME transaction, a ledger transaction under the sitting's key (<c>tx:card-cashout:{seatRowId}</c>, kind
    /// <c>table_cash_out</c>), the player's main account and table stack locked, the row is ended and the WHOLE table
    /// stack, as the lock found it, moves to the main account. A stack of 0 moves nothing; a round playing or quarantined
    /// that holds the player's chips moves nothing either — the row is ended alone, and the cash-out of stacks nobody uses
    /// (<see cref="ITableSlots.CashOutStrandedAsync"/>) takes the stack once the round has ended. A cash-out whose COMMIT
    /// got no answer is <see cref="StoreAnswer{T}.Unavailable"/>: sent again, the key answers it.</para>
    /// </remarks>
    Task<StoreAnswer<bool>> EndSeatAsync(long seatRowId, CancellationToken cancellationToken);

    /// <summary>Closes a table that memory has closed: open to closed, whoever asks. Its rounds and seats are not touched.</summary>
    /// <returns>True when this call closed it, false when it was closed already — both are "done".</returns>
    /// <remarks>Caller: the registry writer, after the table's last <see cref="EndSeatAsync"/>. Idempotent; retried as that.</remarks>
    Task<StoreAnswer<bool>> CloseTableAsync(long tableId, CancellationToken cancellationToken);

    /// <summary>Records a report (<c>game.card_report</c>).</summary>
    /// <returns>The id of the row this call wrote.</returns>
    /// <remarks>
    /// Caller: the registry writer; the actor has answered the player already. At least once: a call applied without its
    /// answer is sent again and leaves the report twice, which is accepted; a host that dies first loses it, which is too.
    /// </remarks>
    Task<StoreAnswer<long>> RecordReportAsync(TableReport report, CancellationToken cancellationToken);

    /// <summary>
    /// Where <paramref name="playerId"/> stands, in ONE round trip: balances, table stack, open seat, notices not shown.
    /// </summary>
    /// <remarks>
    /// Callers: a LogIn of the card-game zone (in the same turn of the database door as the balance it already reads — no
    /// second permit); the lobby's 313 / 308; a join. A read: on <see cref="StoreAnswer{T}.Unavailable"/> the caller
    /// answers as for a database that is down. A player without ledger accounts is a broken invariant: it throws.
    /// </remarks>
    Task<StoreAnswer<PlayerStanding>> ReadStandingAsync(long playerId, CancellationToken cancellationToken);

    /// <summary>Marks notices shown — once their frames are in the socket's send queue.</summary>
    /// <returns>How many this call marked.</returns>
    /// <remarks>Idempotent. Not retried on <see cref="StoreAnswer{T}.Unavailable"/>: the player reads those words once more.</remarks>
    Task<StoreAnswer<int>> MarkNoticesShownAsync(ImmutableArray<long> noticeIds, CancellationToken cancellationToken);

    /// <summary>The pools of <paramref name="gameId"/> that have players seated, for the table list (cmd 300).</summary>
    /// <remarks>Caller: the lobby, at most once every 2 s a game, shared by everybody who asks.</remarks>
    Task<StoreAnswer<ImmutableArray<PoolCount>>> ReadPoolsAsync(int gameId, CancellationToken cancellationToken);

    /// <summary>
    /// The OPEN tables of <paramref name="gameId"/>, whatever slot holds them, each with its open seats — by stake, then
    /// by id. For the table list (cmd 300) of a game that lists its tables one by
    /// one (Liêng, the client's buy-in games). <c>CardTableStore.MostTablesListed</c> at most.
    /// </summary>
    /// <remarks>Caller: the lobby, at most once every 2 s a game, shared by everybody who asks.</remarks>
    Task<StoreAnswer<ImmutableArray<TableCount>>> ReadTablesAsync(int gameId, CancellationToken cancellationToken);
}

/// <summary>Round ids drawn from the database's sequence: <paramref name="First"/> and the <paramref name="Count"/> − 1 after it.</summary>
public readonly record struct RoundIdBlock(long First, int Count);

/// <summary>A seat at a hold.</summary>
/// <param name="LoginId">
/// The login of the socket bound to the seat at the deal. The hold checks it lives, belongs to an active account, and IS
/// this player's; its address and device are copied to the round's seat row then.
/// </param>
public readonly record struct HeldSeat(int Seat, long PlayerId, long LoginId);

/// <summary>Everything a hold states. All of it is its intent: the same round id with one value different is a conflict.</summary>
/// <param name="Host">The claim of the host that holds the table.</param>
/// <param name="RoundId">From <see cref="ITableMoney.DrawRoundIdsAsync"/> — never a counter of the process.</param>
/// <param name="Hold">
/// <see cref="CardMoneyModel.HoldPerRound"/>: what the round may cost ONE seat at most; the same for every seat dealt in.
/// <see cref="CardMoneyModel.TableStack"/>: the least chips a seat must have to be dealt in — its chips, read under the
/// lock, are what it holds. Above 0, at least the stake.
/// </param>
/// <param name="Parameters">What the game was told at the deal, as the text of a JSON object: opaque here, stored with the round.</param>
/// <param name="Seats">The seats dealt in: two or more, each seat and each player once.</param>
/// <param name="Model">The money model of the table's game: what the round is dealt under (V050 refuses another).</param>
public sealed record HoldRequest(
    SlotClaim Host,
    long RoundId,
    long TableId,
    int GameId,
    long Stake,
    long Hold,
    int RakeBasisPoints,
    int RulesVersion,
    string Parameters,
    ImmutableArray<HeldSeat> Seats,
    CardMoneyModel Model);

/// <summary>A seat's money as a transaction of its round left it — or, in a refusal, as the transaction's lock found it.</summary>
/// <param name="Balance">
/// The player's MAIN balance right then — what is left to spend elsewhere. To SHOW at the seat: no decision is taken on it.
/// For a replayed transaction it is the balance its first application left, not today's.
/// </param>
/// <param name="Chips">
/// The player's TABLE STACK right then: under <see cref="CardMoneyModel.TableStack"/> the seat's chips — at a deal, what it
/// holds in the round; under <see cref="CardMoneyModel.HoldPerRound"/> the round's hold after a hold, 0 after a void.
/// </param>
public readonly record struct SeatFunds(int Seat, long PlayerId, long Balance, long Chips);

/// <summary>
/// A round whose holds are taken: its row is <see cref="CardRoundStatus.Playing"/>; each seat's table stack holds its hold
/// (<see cref="CardMoneyModel.HoldPerRound"/>), or holds the chips it brings to the round, no coin moved
/// (<see cref="CardMoneyModel.TableStack"/>: <see cref="SeatFunds.Chips"/> is what the seat may lose at most).
/// </summary>
public sealed record HeldRound(ImmutableArray<SeatFunds> Seats);

/// <summary>Why ONE seat cannot be held.</summary>
public enum SeatHoldFault
{
    /// <summary>
    /// Its main balance, under lock, is below the hold — or, under <see cref="CardMoneyModel.TableStack"/>, its chips are
    /// below the least a seat must have. An everyday thing: it lost elsewhere since it sat down, or it lost its chips.
    /// </summary>
    CannotCover = 1,

    /// <summary>
    /// <see cref="CardMoneyModel.HoldPerRound"/>: its table stack, under lock, is not 0 — money stranded by a fault. An Error
    /// is logged; an operator resolves it. <see cref="CardMoneyModel.TableStack"/>: a round playing or quarantined holds its
    /// chips (B2) — a round at another table, which nothing of this deal may touch.
    /// </summary>
    StrandedStack = 2,

    /// <summary>It has no open seat row at this table and place: the registry and the memory disagree. A fault of the table.</summary>
    NoOpenSeat = 3,

    /// <summary>Its login ended, its account is not active, or the login is not this player's.</summary>
    LoginNotLive = 4,

    /// <summary>
    /// The admin banned its player from this game (part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §4.3), read in the hold's or the deal's
    /// own transaction (<see cref="Identity.PlayerRestrictionSql.MayPlay"/>): it stands up as a seat whose login ended — dealt no round,
    /// its chips cashed out the way a sitting's always are.
    /// </summary>
    GameBanned = 5,
}

/// <summary>A seat a hold refused, and why.</summary>
public readonly record struct SeatHoldRefusal(int Seat, SeatHoldFault Fault);

/// <summary>Why a hold was refused. Nobody was debited: it is ONE transaction.</summary>
public abstract record HoldRefusal
{
    /// <summary>
    /// The game's switch (<c>game.game_switch</c>) says closed, or the game has no row: read INSIDE the hold's transaction.
    /// No round starts; the table keeps waiting and nothing of it is closed.
    /// </summary>
    public sealed record GameClosed : HoldRefusal;

    /// <summary>
    /// The table is not open under the claim's epoch: read <c>FOR SHARE</c> inside the transaction — the structural latch
    /// against a fenced host's hold committing after its slot was swept. The host is fenced or the table was closed.
    /// </summary>
    public sealed record TableNotOpen : HoldRefusal;

    /// <summary>One or more seats cannot be held.</summary>
    /// <param name="Refused">Every seat this attempt found wanting: at least one.</param>
    /// <param name="Funds">
    /// The main balance of EVERY seat of the request as the transaction's lock found it: the caller refreshes what it
    /// shows from this on the error path too (CLAUDE.md rule 12), removes the refused seats and deals again under a NEW
    /// round id.
    /// </param>
    public sealed record Seats(ImmutableArray<SeatHoldRefusal> Refused, ImmutableArray<SeatFunds> Funds) : HoldRefusal;
}

/// <summary>What the round did to one seat, as its game computed it.</summary>
/// <param name="Net">What the round gives (+) or takes (−): never below −hold.</param>
/// <param name="Rake">The rake this seat pays: 0 or more. The game names the seat or seats that pay it.</param>
/// <param name="Turns">The turns the seat had.</param>
/// <param name="MachineTurns">How many of them the machine played.</param>
public readonly record struct SeatSettlement(int Seat, long Net, long Rake, int Turns, int MachineTurns);

/// <summary>Everything a settlement states. All of it is its intent — the record by its SHA-256.</summary>
/// <param name="Host">The claim of the host that played the round.</param>
/// <param name="Seats">
/// Every seat the hold named, once. Σ Net + <paramref name="Rake"/> = <paramref name="HousePaid"/> (0 but in a round the house pays
/// into). A net is of either sign whoever the seat is.
/// </param>
/// <param name="Collected">
/// THE RAKE'S BASE, as the game said it: what the rake was taken from. Written to the round as it is — the store never
/// derives it from the nets, which cannot say it (a seat that went out first may end below zero; what the seats below
/// zero lost is not what the rake was taken from). 0 ≤ Collected ≤ (seats − 1) × hold.
/// </param>
/// <param name="Rake">
/// Σ of the seats' rake: what the pending account of the round's rake receives (<c>AccountKind.HouseRakePending</c>:
/// the house's, collected into its rake account by the worker).
/// 0 ≤ Rake ≤ ⌊<paramref name="Collected"/> × the round's rake rate / 10,000⌋ — the rate its hold recorded
/// (<see cref="HoldRequest.RakeBasisPoints"/>).
/// </param>
/// <param name="RecordFormat">How <paramref name="Record"/> is encoded.</param>
/// <param name="Record">The deal, every move, which moves the machine made: written here, when all of it is public.</param>
/// <param name="HousePaid">
/// What the HOUSE pays into the round from its capital (<c>AccountKind.HouseCapital</c>), in this settlement's transaction —
/// Cào Rùa's bonus of J♥ Q♥ K♥; in the receiving seat's net, no part of <paramref name="Collected"/>. 0 ≤ HousePaid ≤ the
/// round's stake × its game's <c>house_bonus_stakes</c> (V761), and 0 for a round of the table stack. Written to the round
/// (<c>house_paid</c>). 0 — every game but those the house pays into — leaves the settlement, its locks, its postings and its
/// intent exactly as they were before the field existed.
/// </param>
public sealed record SettleRequest(
    SlotClaim Host,
    long RoundId,
    ImmutableArray<SeatSettlement> Seats,
    long Collected,
    long Rake,
    short RecordFormat,
    ReadOnlyMemory<byte> Record,
    long HousePaid = 0);

/// <summary>A seat's row of a settled round, read back after the COMMIT.</summary>
/// <param name="BalanceAfter">
/// The player's main balance right after the settlement, computed inside it from the locked balance: what cmd 252 tells
/// as <c>m</c>. Not taken from a ledger entry — a seat that lost exactly its hold has none on its main account. Under
/// <see cref="CardMoneyModel.TableStack"/> the settlement does not post on the main account: it is the balance its lock
/// found (Liêng's <c>rM</c> is it and the chips after).
/// </param>
/// <param name="Chips">
/// <see cref="CardMoneyModel.TableStack"/>: the seat's table stack right after the settlement — its chips at the deal and
/// its net (Liêng's <c>m</c>). <see cref="CardMoneyModel.HoldPerRound"/>: 0, the table stack after every settlement.
/// </param>
public readonly record struct SettledSeat(int Seat, long PlayerId, long Net, long Rake, long BalanceAfter, long Chips);

/// <summary>A settled round: the rows it wrote, by seat.</summary>
public sealed record SettledRound(ImmutableArray<SettledSeat> Seats);

/// <summary>Why a settlement was refused: the round is not this host's to settle any more. Nothing moved.</summary>
public enum SettleRefusal
{
    /// <summary>The round is still playing but the claim no longer holds its slot: whoever fenced it voids it.</summary>
    Fenced = 1,

    /// <summary>The round was voided: every hold is back. The table closes with the words of a void.</summary>
    RoundVoided = 2,

    /// <summary>The round was quarantined. The table closes with the words of a quarantine.</summary>
    RoundQuarantined = 3,

    /// <summary>No such round: its hold was never applied.</summary>
    NoSuchRound = 4,
}

/// <summary>
/// A voided round: every hold is back on its player's main account (<see cref="CardMoneyModel.HoldPerRound"/>), or every
/// seat keeps the chips it had at the deal, no coin having moved (<see cref="CardMoneyModel.TableStack"/>).
/// </summary>
public sealed record VoidedRound(ImmutableArray<SeatFunds> Seats);

/// <summary>
/// A buy-in (T1, docs/THIET-KE-VI-BAN.md §3): chips bought from the main account into the table stack of a sitting at a
/// table of the table-stack model. All of it is its intent: the same (sitting, number) with one value different is a conflict.
/// </summary>
/// <param name="Host">The claim of the host that holds the table.</param>
/// <param name="SeatRowId">The sitting: the row of its seat (<see cref="Seating.Seated"/>).</param>
/// <param name="Number">
/// Which buy-in of the sitting this is, from 0 — with the sitting, its key. Every attempt of ONE buy-in sends the same
/// number; once one is answered (applied or refused) the sitting's next buy-in takes the next number. A sitting is a row,
/// a new sitting a new row: a number never repeats across a restart.
/// </param>
/// <param name="Amount">The chips bought: 1 or more.</param>
/// <param name="Least">The least chips a sitting that has NONE buys (Liêng's <c>mMBI</c>).</param>
/// <param name="Most">The most chips a sitting may hold after the buy-in (Liêng's <c>MMBI</c>): above it the WHOLE buy-in is refused, never cut.</param>
public sealed record BuyInRequest(
    SlotClaim Host,
    long TableId,
    int GameId,
    long SeatRowId,
    int Seat,
    long PlayerId,
    int Number,
    long Amount,
    long Least,
    long Most);

/// <summary>A buy-in applied: the sitting's chips and the player's main balance right after it, read from what it wrote.</summary>
public sealed record BoughtIn(long Chips, long Balance);

/// <summary>
/// Why a buy-in was refused: no coin moved, and its number is SPENT — remembered under it, as a hold's refusal is.
/// The codes of <c>game.card_buy_in.refusal</c>.
/// </summary>
public enum BuyInRefusal : short
{
    /// <summary>The game's switch is closed: no chips for rounds that will not start.</summary>
    GameClosed = 1,

    /// <summary>The table is not open under the claim's epoch: closed, or its host fenced.</summary>
    TableNotOpen = 2,

    /// <summary>The sitting's row is not open, is not this player's, or is not at this table and place.</summary>
    SittingNotOpen = 3,

    /// <summary>A round playing or quarantined holds the player's chips: nothing is added under a round.</summary>
    InRound = 4,

    /// <summary>A sitting with no chips buys fewer than <see cref="BuyInRequest.Least"/>.</summary>
    BelowLeast = 5,

    /// <summary>The chips after it would be above <see cref="BuyInRequest.Most"/>.</summary>
    AboveMost = 6,

    /// <summary>The main balance, under lock, is below the amount.</summary>
    CannotCover = 7,
}

/// <summary>Why a void was refused. Nothing moved.</summary>
public enum VoidRefusal
{
    /// <summary>The round is settled: its result stands. Never told as a refund.</summary>
    RoundSettled = 1,

    /// <summary>The round is quarantined: only an operator's command voids it.</summary>
    RoundQuarantined = 2,

    /// <summary>No such round: its hold was never applied, there is nothing to give back.</summary>
    NoSuchRound = 3,
}

/// <summary>
/// The money of a round (§5.6): three ledger transactions — all through the ledger's locked posting, all referring to the
/// round — and one state that is none. Under <see cref="CardMoneyModel.HoldPerRound"/> at the deal each seat's main account
/// pays the round's hold into the SAME player's table stack; the settlement or the void returns every hold; between two
/// rounds every table stack is 0. Under <see cref="CardMoneyModel.TableStack"/> (docs/THIET-KE-VI-BAN.md) the chips are in
/// the table stacks already — bought by <see cref="BuyInAsync"/>: the deal posts NOTHING (it writes the round and each
/// seat's chips under the stacks' locks), the settlement is ONE transaction between the stacks of the round's seats and
/// the rake's pending account, and the void moves no coin.
/// </summary>
/// <remarks>
/// <para>Caller: the table actor (and the sweep of a slot and the resolver of rounds in doubt, through
/// <see cref="ITableSlots.SweepEarlierEpochsAsync"/> and <see cref="ITableSlots.SweepRoundsInDoubtAsync"/>).
/// The actor waits for <see cref="HoldAsync"/> and <see cref="SettleAsync"/> inside its turn, in phases where no move is
/// valid, and repeats the SAME request, with a jittered pause, while the answer is
/// <see cref="MoneyOutcome{TDone, TRefusal}.Unknown"/> or <see cref="MoneyOutcome{TDone, TRefusal}.Unavailable"/> — for as
/// long as the database is down; the turn clock does not run meanwhile.</para>
/// <para>A settlement and a void of one round exclude each other by structure: each moves the round's status from
/// <see cref="CardRoundStatus.Playing"/> in the transaction that moves the money, and exactly one of them finds it there
/// (CLAUDE.md rule 18).</para>
/// <para>Nothing is told to a player before the COMMIT it is about: the deal after the hold's, the result after the
/// settlement's, "refunded" only after the void's (CLAUDE.md rule 19).</para>
/// </remarks>
public interface ITableMoney
{
    /// <summary>Draws <paramref name="count"/> round ids from the database's sequence.</summary>
    /// <remarks>
    /// Caller: the table host, ahead of need (blocks of 64); a deal takes one from the host's block. Ids lost with a
    /// process leave gaps and are never reused. On <see cref="StoreAnswer{T}.Unavailable"/> call again: a block drawn
    /// without its answer is a gap.
    /// </remarks>
    Task<StoreAnswer<RoundIdBlock>> DrawRoundIdsAsync(int count, CancellationToken cancellationToken);

    /// <summary>
    /// THE HOLD, at the deal — before a card is shuffled. One transaction, key <c>tx:card-hold:{RoundId}</c>, ledger kind
    /// <c>table_hold</c>: locks the main account and the table stack of every seat; then, in this order, refuses unless the
    /// game's switch is open, the table is open under the host's epoch, every seat has its open row at this table, every
    /// seat's login is live and its own, every table stack is 0 and every main balance covers the hold; then inserts the
    /// round (<see cref="CardRoundStatus.Playing"/>) and its seat rows and posts, for each seat, main −hold, stack +hold.
    /// </summary>
    /// <remarks>
    /// <para>THE KEY IS CLAIMED FIRST, before any of the checks above. Two things follow, and the table relies on both.
    /// (1) A replay is recognised before the hold's own checks: the same request sent again after it was applied answers
    /// <see cref="MoneyOutcome{TDone, TRefusal}.Applied"/> with <c>Replayed</c> — never a refusal for the stacks its own
    /// first application filled. (2) While an earlier attempt of the key may still commit — one the database can SEE: it
    /// holds the key — a later attempt answers <see cref="MoneyOutcome{TDone, TRefusal}.Unknown"/>, never a refusal and
    /// never <see cref="MoneyOutcome{TDone, TRefusal}.Invalid"/>.</para>
    /// <para>A REFUSAL IS REMEMBERED FOR ITS KEY. A hold that is refused COMMITS the round id's fate before it answers —
    /// no money, no round, the id spent for good, recorded under the key with its reason. (Not in the transaction that
    /// examined it: a ledger transaction cannot commit without entries, so that one rolls back and the fate is committed
    /// in a transaction of its own, under the row a hold of the same id must claim first.) Every
    /// attempt of that key, whenever its bytes reach the database, then answers THAT SAME refusal, whether or not its
    /// reason still holds. Claiming the key inside the transaction is not enough: a refusal that rolls back frees the
    /// key, and an attempt the host gave up on a connection is still executed when it arrives — after the switch was
    /// opened again, after the seat that could not cover was paid — and would commit. The table takes "refused" as "this
    /// id holds nothing, and never will" and goes back to WAITING on it, its row open — where the resolver of rounds in
    /// doubt does not look: a hold that committed after such an answer would be a hold nobody releases.
    /// (<see cref="MoneyOutcome{TDone, TRefusal}.Refused"/> says what is NOT written by it: money, a debit, a round.)</para>
    /// Idempotent by the key: the same request again answers <see cref="MoneyOutcome{TDone, TRefusal}.Applied"/> with
    /// <c>Replayed</c>. Retried, unchanged, only on Unknown and Unavailable. On
    /// <see cref="MoneyOutcome{TDone, TRefusal}.Refused"/> the round id is spent: a next deal — the same table, fewer seats
    /// — takes a NEW id. On <see cref="MoneyOutcome{TDone, TRefusal}.Invalid"/> and
    /// <see cref="MoneyOutcome{TDone, TRefusal}.Conflict"/> the table closes on a fault; no void follows a hold that is not
    /// known to be applied (a hold of that key that commits all the same is a round "playing" under a table whose row is
    /// closed: the resolver's).
    /// <para>UNDER <see cref="CardMoneyModel.TableStack"/> (T2) no ledger transaction is posted and none is kept: the round
    /// id's ANSWER is the key, claimed first in the deal's own transaction with the SHA-256 of its intent; then every seat's
    /// table stack LOCKED (ascending, the ledger's own lock — accounts first, as every transaction of the tables takes
    /// them) and read; then the table latched, the switch, the table, every seat's row and login checked as above, and
    /// whether a round playing or quarantined holds a seat's player (<see cref="SeatHoldFault.StrandedStack"/>) — chips
    /// below <see cref="HoldRequest.Hold"/> are <see cref="SeatHoldFault.CannotCover"/> — and the round and its seats
    /// written, each seat holding its chips. A replay with the same intent is
    /// <see cref="MoneyOutcome{TDone, TRefusal}.Applied"/> with <c>Replayed</c> (and transaction id 0); with another,
    /// <see cref="MoneyOutcome{TDone, TRefusal}.Conflict"/> (0). A refusal is remembered exactly as above.</para>
    /// </remarks>
    Task<MoneyOutcome<HeldRound, HoldRefusal>> HoldAsync(HoldRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// THE BUY-IN of a sitting at a table of the table-stack model (T1): ONE ledger transaction, key
    /// <c>tx:card-buyin:{SeatRowId}:{Number}</c>, kind <c>table_buy_in</c>, the sitting as its reference. The buy-in's ANSWER
    /// (<c>game.card_buy_in</c>) is claimed first, inside it; then, under the locks of the player's main account and table
    /// stack, it refuses unless the game's switch is open, the table is open under the host's epoch, the sitting's row is
    /// open and is this player's at this table and place, no round playing or quarantined holds the player, the amount
    /// keeps the chips within <see cref="BuyInRequest.Least"/> and <see cref="BuyInRequest.Most"/>, and the main balance
    /// covers it; then posts main −amount, stack +amount.
    /// </summary>
    /// <remarks>
    /// Caller: the table actor, in its turn — never while its own round is being dealt or settled. Idempotent by the key:
    /// sent again it answers <see cref="MoneyOutcome{TDone, TRefusal}.Applied"/> with <c>Replayed</c>. Retried, unchanged,
    /// only on Unknown and Unavailable. A REFUSAL IS REMEMBERED FOR ITS KEY, as a hold's, with the buy-in's intent: every
    /// attempt of that buy-in answers it, whenever its bytes arrive; another buy-in under the same number is a
    /// <see cref="MoneyOutcome{TDone, TRefusal}.Conflict"/> (0), never that answer (CLAUDE.md rule 3) — and the sitting's
    /// next buy-in takes the next number. The chips and the balance it answers are read from what it wrote; nothing is
    /// told before its COMMIT (CLAUDE.md rule 19).
    /// </remarks>
    Task<MoneyOutcome<BoughtIn, BuyInRefusal>> BuyInAsync(BuyInRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// THE SETTLEMENT, when the game says the round is over. One transaction, key <c>tx:card-settle:{RoundId}</c>, ledger
    /// kind <c>settle</c>: locks the main account and the table stack of every seat of the round, and the pending account
    /// of the round's rake last (<c>AccountKind.HouseRakePending</c>: the house's, collected into its rake account by the
    /// worker); moves the round from <see cref="CardRoundStatus.Playing"/> to <see cref="CardRoundStatus.Settled"/>
    /// under the host's fence — refused when it is not there; applies the brake (below); writes the round's collected
    /// and rake, each seat's net, rake, balance after, turns and machine turns, and the record; posts, for each seat,
    /// stack −hold and main +(hold + net), and rake to that pending account.
    /// </summary>
    /// <remarks>
    /// <para>THE BRAKE — a request that fails any line of it is <see cref="MoneyOutcome{TDone, TRefusal}.Invalid"/>, and
    /// nothing has moved: every locked stack is at least its hold; the request names every seat of the hold once; every
    /// net is at least −hold; Σ net + rake = 0; <c>Rake</c> = Σ of the seats' rake, and no seat's rake is below zero;
    /// 0 ≤ <c>Collected</c> ≤ (seats − 1) × hold; 0 ≤ <c>Rake</c> ≤ ⌊<c>Collected</c> × rate / 10,000⌋, the rate being
    /// the round's own — the one its hold recorded. Without <c>Collected</c> the house's take could not be checked
    /// against anything but "not negative".</para>
    /// Idempotent by the key. Retried, unchanged, only on Unknown and Unavailable — never abandoned for a void while its
    /// outcome is unknown. <see cref="MoneyOutcome{TDone, TRefusal}.Applied"/> comes only with the seat rows read back
    /// after the COMMIT; a failure of that read is told as Unavailable, and the next attempt, finding the key applied,
    /// only reads. On <see cref="MoneyOutcome{TDone, TRefusal}.Invalid"/> the caller voids
    /// (<see cref="VoidReason.TableFault"/>).
    /// <para>UNDER <see cref="CardMoneyModel.TableStack"/> (T3) the same key, kind and reference kind 9 (the round of a
    /// table stack — never 3: what the hold model's compaction, reconciliation and history read): it locks the same
    /// accounts and moves the round under the same fence; posts, for each seat, its stack ±net (nothing when it is 0), and
    /// the rake to its pending account; writes each seat's chips after it (its chips at the deal and its net) and the main
    /// balance its lock found. The brake is the same — a seat's hold being ITS chips at the deal — with two lines in
    /// place of two: every locked table stack is EXACTLY its chips at the deal (no coin of it moved under the round), and
    /// 0 ≤ <c>Collected</c> ≤ Σ chips − the least of them.</para>
    /// </remarks>
    Task<MoneyOutcome<SettledRound, SettleRefusal>> SettleAsync(SettleRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// THE VOID of a round that is playing. One transaction, key <c>tx:card-void:{roundId}</c>, ledger kind
    /// <c>void_refund</c>, intent the round id ALONE — two honest voiders with two reasons meet as a replay, not as a
    /// conflict: moves the round from <see cref="CardRoundStatus.Playing"/> to <see cref="CardRoundStatus.Voided"/> with
    /// <paramref name="reason"/>; reads the round's seats inside the transaction; applies the brake (every locked stack at
    /// least its hold); posts, for each seat, stack −hold, main +hold; leaves each seat <paramref name="notice"/>. No host
    /// fence: anybody may void a round. The cards of a voided round were never written anywhere.
    /// </summary>
    /// <param name="notice">
    /// The words every seat of the round reads at its next lobby login: they say "refunded". Under
    /// <see cref="CardMoneyModel.TableStack"/> nothing was refunded — nothing moved — and the seats read
    /// <see cref="TableNotices.RoundVoidedChipsKept"/> whatever this says: no caller can tell them otherwise.
    /// </param>
    /// <remarks>
    /// Callers: the table actor when its table closes with a round running (a fault, the retire limit, a stop, an
    /// operator's close) and when a hold came back for a seat nobody is behind any more
    /// (<see cref="VoidReason.NotDealt"/>: before any card); the sweep of a slot; the resolver of rounds in doubt
    /// (<see cref="ITableSlots.SweepRoundsInDoubtAsync"/>). Idempotent by the key. Retried, unchanged, on Unknown and Unavailable. On
    /// <see cref="MoneyOutcome{TDone, TRefusal}.Invalid"/> the caller quarantines. A quarantined round is voided by the
    /// operator's command alone, which is not part of this contract.
    /// <para>UNDER <see cref="CardMoneyModel.TableStack"/> no coin moves and no ledger transaction is posted: the round
    /// moves from playing to voided on its row (the move that excludes its settlement), its seats are read and each left
    /// <see cref="TableNotices.RoundVoidedChipsKept"/> — not <paramref name="notice"/>, which says "refunded" — in one
    /// transaction. A round found voided already is a replay (transaction id 0). Every seat keeps the chips it had at the
    /// deal.</para>
    /// </remarks>
    Task<MoneyOutcome<VoidedRound, VoidRefusal>> VoidAsync(long roundId, VoidReason reason, string notice, CancellationToken cancellationToken);

    /// <summary>
    /// THE QUARANTINE of a round that could be neither settled nor voided. No ledger transaction and no coin moves: the
    /// round goes from <see cref="CardRoundStatus.Playing"/> to <see cref="CardRoundStatus.Quarantined"/>, each seat is left
    /// <paramref name="notice"/>, the round's table is closed and its open seats ended — so that no seat stays frozen at
    /// it and the host's door is not held shut by it. Reconciliation reports it as an Error until an operator resolves it.
    /// </summary>
    /// <param name="notice">Words that do NOT say "refunded": the holds are still held.</param>
    /// <returns>
    /// The round's status after the call: <see cref="CardRoundStatus.Quarantined"/> — by this call or before it — or the
    /// status somebody else gave it meanwhile, in which case this call changed nothing.
    /// </returns>
    /// <remarks>
    /// Idempotent; after <see cref="StoreAnswer{T}.Unavailable"/> call again. Called only for a round whose hold is known
    /// to be applied: a round that does not exist is a bug of the caller, and throws.
    /// </remarks>
    Task<StoreAnswer<CardRoundStatus>> QuarantineAsync(long roundId, string notice, CancellationToken cancellationToken);
}
