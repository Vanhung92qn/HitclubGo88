using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tables;

// SEAM 2 of the card-table frame (docs/THIET-KE-P6.md §5.1; frozen at P6.0c, REVISION 2 of 2026-10-10 by the lead's
// decision — its point 8: a finished round says its rake's base; REVISION 3 of 2026-10-26, the p6-framework pack: the
// game's table snapshot, the second start policy, the table list, the narration to the seats not dealt in; REVISION 4
// of 2026-10-27, the p6-framework-2 pack: the table stack — TableRules.BuyIn, the chips a seat brings to a round and
// keeps after it (DealRequest.Chips, SeatPayout), the table list of a game that lists its tables one by one
// (TableListing.EveryTable) — and the machine's moves for several seats in one step): everything a GAME
// implements. Nothing here knows a card, a turn or a trick, and nothing a game implements knows a socket, the ledger or
// the database: the frame owns seats, the table's owner, readiness, the start, the hold, the clocks, bindings, resumes,
// leaving, the settlement and the lobby; a game brings its deal, its own room commands, its frames, its snapshot of a
// seat and its result.
//
// Two money models (docs/THIET-KE-VI-BAN.md). HOLD-PER-ROUND (TableRules.BuyIn null): at the deal each seat dealt in has
// HoldFor(...) taken from its main balance; the round's end gives each seat a net of either sign, never below −hold, and
// between two rounds nothing is held. THE TABLE STACK (TableRules.BuyIn set — Liêng): a seat's chips are bought into its
// player's table stack and stay there across rounds; a seat is dealt in with the chips it has, and the round's end
// gives it a net never below −those chips.
//
// Changing a signature of this file turns Platform.Architecture.Tests red (FrozenSeamsTests): it goes through the lead.

/// <summary>A game the card tables can host. One instance serves every table of the game on the host; it holds no round.</summary>
internal interface ITableGame
{
    /// <summary>The client's <c>gid</c>.</summary>
    int GameId { get; }

    TableRules Rules { get; }

    /// <summary>
    /// The room commands (<c>cmd</c> of <c>[5, "Simms", rid, {cmd, …}]</c>) the game's rounds take. The frame routes a room
    /// frame by socket → binding → table → game → cmd, so two games may use one number; it keeps 5, 102 and 106 for itself.
    /// Each is an Ordered command (never dropped for a busy socket) spent from the player's budget for moves.
    /// </summary>
    IReadOnlySet<long> RoomCommands { get; }

    /// <summary>
    /// The most ONE seat can lose in a round of <paramref name="dealt"/> seats at <paramref name="stake"/>: what the frame
    /// holds from each of them at the deal. Asked with a table's SIZE, it is the least balance the frame asks of a player
    /// before seating it there. Pure. Above 0, at least the stake, at most 2^53 − 1.
    /// </summary>
    long HoldFor(long stake, int dealt);

    /// <summary>
    /// What the round to be dealt from <paramref name="request"/> is told, as the text of a JSON object (Tiến Lên:
    /// <c>{"opening":true}</c>) — the same text for the same request. Pure, and draws NOTHING: the frame stores it with
    /// the round in the transaction of the hold, which commits before a card exists. A replay of the round's record reads
    /// it back.
    /// </summary>
    string ParametersOf(DealRequest request);

    /// <summary>
    /// Deals. Called once the hold of every seat of <paramref name="request"/> has COMMITTED, never before; every random
    /// choice of the round comes from <paramref name="random"/> and from nowhere else.
    /// </summary>
    ITableRound Deal(DealRequest request, IRandomSource random);

    /// <summary>
    /// The table's snapshot (202) the frame sends to a seat between rounds and to a viewer during one: built from the
    /// plain data the frame owns (<paramref name="table"/>) and the game's own fields and state number (<c>gS</c>). The
    /// per-seat snapshot of a round in progress is <see cref="ITableRound.ViewOf"/>; this is the table-wide one and
    /// carries no card. Tiến Lên returns <c>TableFrames.Snapshot(table)</c> unchanged (Sâm adds <c>tfbs</c>, Mậu Binh its
    /// own <c>gS</c> and fields). Pure.
    /// </summary>
    JsonArray Snapshot(TableSnapshot table);
}

/// <summary>What a game states about its tables. Data: the frame reads it, the lobby lists from it.</summary>
/// <param name="TableSizes">The seat counts a table may have (the client's <c>Mu</c>): Tiến Lên 2 and 4.</param>
/// <param name="Stakes">The stakes served, ascending.</param>
/// <param name="MinimumPlayers">A round is dealt to this many seats or more.</param>
/// <param name="Start">Whose word deals a round at a table of the game.</param>
/// <param name="RulesVersion">Stored with every round: its record is replayed under the rules it was played under.</param>
/// <param name="RakeBasisPoints">Stored with every round. The game itself computes the rake of a result.</param>
/// <param name="ResultDisplay">
/// How long the CLIENT shows a result: told to it in every table snapshot (<c>tfeg</c>), so it is known before any round.
/// How long the table waits before its next deal is each result's own <see cref="RoundEnd.ResultPhase"/>.
/// </param>
/// <param name="Listing">What the client's table list (cmd 300) of the game needs the server to send.</param>
/// <param name="BuyIn">
/// Null: the game's money is HELD PER ROUND (<see cref="ITableGame.HoldFor"/>). Set: its tables are of the TABLE STACK —
/// a seat buys chips (cmd 699, served by the frame), is dealt in when it has <see cref="BuyInRules.DealtFromStakes"/>
/// stakes of them at least, and keeps what it has across rounds; <see cref="ITableGame.HoldFor"/> is never asked.
/// </param>
/// <param name="HouseBonusStakes">
/// The most the HOUSE may pay into one round of the game, in stakes of its table (<see cref="RoundEnd.HousePaid"/>): 0 for
/// every game whose rounds the house pays nothing — all but Cào Rùa (3: its bonus of J♥ Q♥ K♥). The same number as the
/// game's row of <c>game.card_game</c> (<c>house_bonus_stakes</c>, V761), which the store and the database hold a round to.
/// Only a game held per round has one: a table stack's round is never paid by the house.
/// </param>
internal sealed record TableRules(
    ImmutableArray<int> TableSizes,
    ImmutableArray<long> Stakes,
    int MinimumPlayers,
    StartPolicy Start,
    int RulesVersion,
    int RakeBasisPoints,
    TimeSpan ResultDisplay,
    TableListing Listing,
    BuyInRules? BuyIn = null,
    int HouseBonusStakes = 0);

/// <summary>
/// How a seat buys its chips at a table of the table stack (docs/THIET-KE-VI-BAN.md §3 T1), in stakes of the table. The
/// client's slider reads both numbers (<c>mMBI</c>, <c>MMBI</c>) from every frame that carries them.
/// </summary>
/// <param name="LeastStakes">A sitting with no chips buys this many stakes at least (Liêng: 10 — <c>mMBI</c>). Above 0.</param>
/// <param name="MostStakes">A sitting holds this many stakes at most after a buy-in (Liêng: 100 — <c>MMBI</c>); above it the WHOLE buy-in is refused.</param>
/// <param name="DealtFromStakes">
/// A seat is dealt in with this many stakes of chips at least, and is short below it (K3): Liêng 1; Poker 2 — the big
/// blind is two stakes, and its page opens the top-up below <c>betRatio() × b</c> (seam 2 revision 5). From 1 to
/// <paramref name="LeastStakes"/>, so that the least buy-in is always dealt in.
/// </param>
internal sealed record BuyInRules(int LeastStakes, int MostStakes, int DealtFromStakes = 1);

/// <summary>Whose word deals a round at a table of the game: one of two ways, each a family of the client's table pages.</summary>
internal abstract record StartPolicy
{
    /// <summary>
    /// The table's owner deals, once another seat is ready: Tiến Lên, Sâm, Phỏm (the owner's "start" is the ready
    /// command). Nothing counts down; the frame never invites (204).
    /// </summary>
    public sealed record OwnerStarts : StartPolicy;

    /// <summary>
    /// The client's family <c>BaseBettingGame</c> (Mậu Binh, Liêng): the frame invites every seat to say "ready" (204);
    /// "ready" (5) is a mark from EVERY seat, the owner's too; once <see cref="TableRules.MinimumPlayers"/> seats are
    /// ready the frame counts down (<c>{cmd: CountdownCommand, T}</c>), and deals the ready seats somebody is behind when
    /// it runs out — or at once, when the owner presses START (698).
    /// </summary>
    /// <param name="CountdownCommand">The game's START_BETTING: the cmd of the countdown frame (Mậu Binh 607, Liêng 708).</param>
    /// <param name="Countdown">How long the countdown runs (Mậu Binh 7 s, Liêng 15 s). Above zero.</param>
    public sealed record ReadyThenCountdown(long CountdownCommand, TimeSpan Countdown) : StartPolicy;
}

/// <summary>What the client's table list (cmd 300) of a game needs the server to send (TableListView.ts:297-445).</summary>
internal enum TableListing
{
    /// <summary>
    /// The client draws a tile for each of its fifteen stakes itself and adds the players of the rows to them (Tiến Lên,
    /// Sâm: TableListView.ts:414-441): a row is sent for a pool somebody sits in.
    /// </summary>
    PoolsWithPlayers = 1,

    /// <summary>
    /// The client draws a tile only for a stake a row names (Mậu Binh, Phỏm: TableListView.ts:390-412): a row is sent for
    /// every stake and size the game serves, nobody seated in it included.
    /// </summary>
    EveryStake = 2,

    /// <summary>
    /// The client of a game that buys in lists TABLES (Liêng: TableListView.ts:321-353) — a row a table, its own id as
    /// <c>rid</c>, booked (cmd 315) before it is joined — and adds a "create a table" row of its own for every stake a row
    /// names: a row is sent for every open table, and for every stake and size the game serves that has none, its pool's
    /// number (the booking finds or opens a table of it). Only for a game whose <see cref="TableRules.BuyIn"/> is set.
    /// </summary>
    EveryTable = 3,
}

/// <summary>A seat dealt in, and the player in it — who stays in it until the round has ended.</summary>
/// <param name="Seat">From 0; ascending seats are the order the frame seated them in.</param>
internal readonly record struct DealtSeat(int Seat, long PlayerId);

/// <summary>What the frame hands a game at a deal.</summary>
/// <param name="Seats">The seats dealt in, ascending: at least <see cref="TableRules.MinimumPlayers"/>.</param>
/// <param name="Memory">
/// What the game returned with its previous round at this table (<see cref="RoundEnd.Memory"/>); null at the table's
/// first deal. Opaque to the frame. Tiến Lên keeps "a round was dealt here".
/// </param>
internal sealed record DealRequest(ImmutableArray<DealtSeat> Seats, long Stake, object? Memory)
{
    /// <summary>
    /// What each seat of <see cref="Seats"/> brings to the round, in the same order, as the hold's transaction read or wrote
    /// it: the hold (hold-per-round) or its chips at the deal (the table stack) — the most that seat can lose. Known only
    /// once the hold is applied: the request <see cref="ITableGame.ParametersOf"/> reads has none.
    /// </summary>
    public ImmutableArray<long> Chips { get; init; } = [];
}

/// <summary>
/// Where a round's chance comes from. The frame owns the one implementation that serves players — the operating system's
/// cryptographic generator, with nothing in it that could choose a result (CLAUDE.md rule 15); tests inject their own.
/// </summary>
internal interface IRandomSource
{
    /// <summary>A whole number from 0 up to, not including, <paramref name="exclusiveUpperBound"/>, each equally likely.</summary>
    int NextBelow(int exclusiveUpperBound);
}

/// <summary>
/// ONE round in progress — an immutable VALUE: a step returns the round that follows it and never changes the round it
/// was asked of; the table swaps to the new one only when the whole step succeeded (its frames queued), so a step that
/// throws or is abandoned leaves the round as it was.
/// </summary>
/// <remarks>
/// <see cref="Begin"/>, <see cref="Handle"/> and <see cref="Elapsed"/> are TOTAL: for any seat, command, body and moment
/// they return a step — a wrong body, a wrong turn, an unknown command, a round already over are refusals, never
/// exceptions. A player's input can therefore never end a round. (An exception that still escapes
/// <see cref="Handle"/> is a failure of that ONE command; one that escapes <see cref="Begin"/> or <see cref="Elapsed"/>,
/// which no player's input reaches, closes the table.) The frame only passes commands of seats that were dealt in, from
/// the seat's current binding.
/// </remarks>
internal interface ITableRound
{
    /// <summary>What to tell first, once, right after the deal: each seat its hand, and the first clock. It may be over at once (an instant win).</summary>
    RoundStep Begin();

    /// <summary>
    /// A room command of the game from a seat that was dealt in. <paramref name="body"/> is the client's object as it came,
    /// <c>cmd</c> included: read every value of it as hostile.
    /// </summary>
    RoundStep Handle(int seat, long command, JsonObject body);

    /// <summary>
    /// The clock the round last asked for ran out. The round does what its rules do then — a default move for the seat,
    /// marked as the machine's (<see cref="RoundStep.Moved.MachineMoveFor"/>). A token that is not the round's current
    /// one changes nothing (<see cref="RoundStep.Unchanged"/>).
    /// </summary>
    /// <remarks>
    /// The frame calls it with the round's CURRENT token only (a deadline that is no longer the round's is the frame's
    /// to drop), and the clock that ran out is CONSUMED: nothing runs any more. The step it answers is therefore a
    /// <see cref="RoundStep.Moved"/> that asks for a new clock (<see cref="ClockRequest.For"/>) or ends the round
    /// (<see cref="RoundStep.Moved.Finished"/>) — never <see cref="ClockRequest.Keep"/>, and never anything but a
    /// <see cref="RoundStep.Moved"/>. Anything else is a round nothing would ever end: the frame closes the table on it
    /// and the round is voided.
    /// </remarks>
    RoundStep Elapsed(ClockToken token);

    /// <summary>
    /// Whether <paramref name="seat"/> may leave the table now. Tiến Lên: never while the seat is dealt in. A seat that
    /// may not leave keeps its place to the round's end, absent or not, and the machine plays its turns.
    /// </summary>
    bool MayLeave(int seat);

    /// <summary>
    /// The snapshot for ONE seat that was dealt in and comes back to the round: the table as the frame draws it, plus
    /// what that seat alone may see — its own cards — and what anybody may. NOT total: only for a seat of the deal.
    /// </summary>
    /// <param name="table">The table's plain snapshot as the frame would send it, its phase "playing".</param>
    /// <param name="clockLeft">What is left of the clock the round last asked for; zero when none runs.</param>
    SeatFrame ViewOf(int seat, TableSnapshot table, TimeSpan clockLeft);
}

/// <summary>What became of one call into a round.</summary>
internal abstract record RoundStep
{
    /// <summary>
    /// Refused: NOTHING changed and the round goes on as it was. <paramref name="Words"/> go to the sender alone (cmd 1);
    /// nobody else learns that it tried.
    /// </summary>
    public sealed record Refused(string Words) : RoundStep;

    /// <summary>Nothing changed and nothing is said: a clock token that is no longer the round's.</summary>
    public sealed record Unchanged : RoundStep;

    /// <summary>The round moved on.</summary>
    /// <param name="Next">The round after this step.</param>
    /// <param name="Tell">
    /// ALL the round has to say about the step, in order: nothing else of a round ever reaches a socket. Empty for the
    /// step that ends the round: its result is told by <see cref="RoundEnd.Result"/>, after the settlement.
    /// </param>
    /// <param name="Clock">What becomes of the round's clock.</param>
    /// <param name="MachineMoveFor">The seat the round made its default move for, when the step is one; the frame counts them and removes a seat that never played a turn itself.</param>
    /// <param name="Finished">Set: the round is over. <paramref name="Next"/> takes no further step.</param>
    public sealed record Moved(
        ITableRound Next,
        ImmutableArray<Narration> Tell,
        ClockRequest Clock,
        int? MachineMoveFor,
        RoundEnd? Finished) : RoundStep
    {
        /// <summary>
        /// The OTHER seats the round made its default move for in this same step — a clock that ran out for several
        /// seats at once (Mậu Binh arranges every hand not yet arranged): each is counted as <see cref="MachineMoveFor"/>
        /// is. Each a seat of the deal, once, never <see cref="MachineMoveFor"/> itself.
        /// </summary>
        public ImmutableArray<int> MachineMovesAlsoFor { get; init; } = [];
    }
}

/// <summary>The four ways a round may speak. The frame decides nothing about who hears what beyond these.</summary>
internal abstract record Narration
{
    /// <summary>To every seat of the table and every viewer: the same frame for all.</summary>
    public sealed record Public(TableFrame Frame) : Narration;

    /// <summary>
    /// To the socket bound to <see cref="SeatFrame.Seat"/> and to nobody else — the frame carries its own recipient, so a
    /// hand and the seat it is sent to cannot be two things. A seat without a binding does not get it later: it resumes
    /// through <see cref="ITableRound.ViewOf"/>.
    /// </summary>
    public sealed record Private(SeatFrame Frame) : Narration;

    /// <summary>To everybody but <paramref name="Seat"/> — which gets its own, fuller frame beside it (a card drawn: the cards to one, the fact to the rest).</summary>
    public sealed record AllExcept(int Seat, TableFrame Frame) : Narration;

    /// <summary>
    /// To every seat that is NOT of the deal — those that only watch the round —, the same frame for all: Mậu Binh's 600
    /// and Liêng's 700 with no card. A round whose <see cref="ITableRound.Begin"/> says one speaks to those seats itself:
    /// the frame then sends them no snapshot of its own at the deal.
    /// </summary>
    public sealed record Undealt(TableFrame Frame) : Narration;
}

/// <summary>
/// A frame anybody at the table may read. A type deriving from it has NO member that holds a hand, and none that holds a
/// seat's view of the round (Platform.Architecture.Tests).
/// </summary>
internal abstract record TableFrame
{
    /// <summary>The frame as the client reads it: built anew at each call, encoded by the frame in each codec.</summary>
    public abstract JsonArray ToWire();
}

/// <summary>
/// A frame for ONE seat: the only kind that may carry cards nobody else has seen. A type deriving from it is built from
/// one seat's view of the round and from nothing wider (docs/THIET-KE-P6.md §5.4).
/// </summary>
internal abstract record SeatFrame
{
    /// <summary>The seat the frame is for: the seat whose view it was built from.</summary>
    public abstract int Seat { get; }

    public abstract JsonArray ToWire();
}

/// <summary>What a step makes of the round's clock. A round has one clock at most.</summary>
/// <remarks>
/// A ROUND THAT GOES ON HAS A CLOCK. The seat to act may have nobody behind it and the others may not leave: a round
/// with no clock is a round nothing ever ends, and the table could never leave "playing" by itself. The frame checks
/// every step for it BEFORE anything is told or changed, and takes a step that goes on without a clock as a failure:
/// from <see cref="ITableRound.Handle"/> it is the failure of that ONE command (nothing changed; its sender reads
/// "busy" — every time), from <see cref="ITableRound.Begin"/> or <see cref="ITableRound.Elapsed"/> it closes the table
/// and the round is voided.
/// </remarks>
internal abstract record ClockRequest
{
    /// <summary>
    /// The running clock runs on untouched (a command that did not end a turn). Only where a clock RUNS: never from
    /// <see cref="ITableRound.Begin"/> (none runs yet) and never from <see cref="ITableRound.Elapsed"/> (the one that
    /// ran out is consumed).
    /// </summary>
    public sealed record Keep : ClockRequest;

    /// <summary>
    /// No clock: the running one is dropped. ONLY with <see cref="RoundStep.Moved.Finished"/> — the round is over and
    /// nothing is left to time. A step that goes on must ask for one (<see cref="For"/>) or keep the one that runs.
    /// </summary>
    public sealed record None : ClockRequest;

    /// <summary>
    /// A new clock in place of the running one: <see cref="ITableRound.Elapsed"/> is called with
    /// <paramref name="Token"/> once <paramref name="After"/> has passed on the host's monotonic clock.
    /// </summary>
    /// <param name="Seat">
    /// The seat the clock is for, or null for one of the whole table. The frame may let a seat's clock run LONGER — never
    /// shorter — by what is left of the quiet it keeps after that seat's snapshot.
    /// </param>
    /// <param name="After">Above zero.</param>
    public sealed record For(int? Seat, TimeSpan After, ClockToken Token) : ClockRequest;
}

/// <summary>Names one clock of a round: minted by the game, opaque to the frame.</summary>
internal readonly record struct ClockToken(long Value);

/// <summary>What a finished round did to one seat.</summary>
/// <param name="Net">What it gives (+) or takes (−): of either sign for any seat, never below −hold.</param>
/// <param name="RakePaid">The rake this seat pays: 0 or more. The game names the seat or seats that pay it.</param>
internal readonly record struct SeatResult(int Seat, long Net, long RakePaid);

/// <summary>A round's record: the deal, every move, which moves the machine made — written with the settlement.</summary>
/// <param name="Format">How <paramref name="Bytes"/> are encoded; stored beside them.</param>
internal sealed record RoundRecord(short Format, ReadOnlyMemory<byte> Bytes);

/// <summary>What a seat's row of the settlement says, once it has committed.</summary>
/// <param name="Net">As the settlement stored it: the seat's <see cref="SeatResult.Net"/>.</param>
/// <param name="BalanceAfter">The player's main balance right after the settlement (the table stack: as the settlement's lock found it — it posts nothing there).</param>
/// <param name="Chips">The table stack: the seat's chips right after the settlement (Liêng's <c>m</c>). Hold-per-round: 0.</param>
internal readonly record struct SeatPayout(int Seat, long Net, long BalanceAfter, long Chips = 0);

/// <summary>The result of a finished round, told when its settlement has committed and not before.</summary>
internal interface IRoundResult
{
    /// <summary>The frame that tells the result (Tiến Lên: 252), to everybody at the table. Pure.</summary>
    /// <param name="settled">Every seat of the deal, as the settlement wrote it.</param>
    TableFrame Tell(ImmutableArray<SeatPayout> settled);
}

/// <summary>A finished round.</summary>
/// <param name="Seats">
/// Every seat of the deal, once. Σ Net + <paramref name="Rake"/> = <paramref name="HousePaid"/> (0 but in a round the house
/// pays into), and no Net is below −what its seat brought
/// (<see cref="DealRequest.Chips"/>: the hold). A net is of either sign WHOEVER the seat is — the seat that went out first
/// too (Tiến Lên: a winner that was chopped ends below zero).
/// </param>
/// <param name="Collected">
/// THE RAKE'S BASE: what the rake was taken from, as the game computed it. It is SAID, never derived — the nets cannot
/// say it (Tiến Lên: the bills of the end of the round, <c>RoundSettlement.Collected</c>; chop money is no part of it and
/// pays no rake). 0 ≤ Collected ≤ Σ chips of the deal − the least of them ((seats − 1) × hold, holding per round).
/// </param>
/// <param name="Rake">
/// Σ of the seats' <see cref="SeatResult.RakePaid"/>: what the house receives.
/// 0 ≤ Rake ≤ ⌊<paramref name="Collected"/> × <see cref="TableRules.RakeBasisPoints"/> / 10,000⌋. The frame checks every
/// line of this before the settlement is sent, and the store's brake checks them again.
/// </param>
/// <param name="ResultPhase">How long the table shows the result before it may deal again: at least the client's own display of it.</param>
/// <param name="Memory">What the game wants back at this table's next deal (<see cref="DealRequest.Memory"/>).</param>
/// <param name="HousePaid">
/// What the HOUSE pays into the round, from its capital, in the round's own settlement (Cào Rùa: the bonus of J♥ Q♥ K♥) —
/// in the receiving seat's Net, no part of <paramref name="Collected"/>: it pays no rake. 0 ≤ HousePaid ≤
/// <see cref="TableRules.HouseBonusStakes"/> × the table's stake; 0 for every game whose rounds the house pays nothing, and
/// then Σ Net + Rake = 0 as ever. The frame checks it, the store's brake again, the database a third time (V761).
/// </param>
internal sealed record RoundEnd(
    ImmutableArray<SeatResult> Seats,
    long Collected,
    long Rake,
    TimeSpan ResultPhase,
    RoundRecord Record,
    object? Memory,
    IRoundResult Result,
    long HousePaid = 0);
