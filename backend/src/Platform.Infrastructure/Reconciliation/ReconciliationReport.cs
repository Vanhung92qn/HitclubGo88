using Platform.Infrastructure.Outbox;

namespace Platform.Infrastructure.Reconciliation;

/// <summary>
/// An invariant <see cref="LedgerReconciler"/> checks. Each violation names the one it breaks, by its <see cref="Name"/>: all that
/// leaves the process of a check is its name (the log lines, report.reconcile_run's violations, the compaction's refusals), never a
/// number. A check is run by the one set that holds it (<see cref="IReconciliationCheckSet"/>); a host with a check in two sets, or
/// two checks of one name, refuses to start.
/// </summary>
/// <remarks>
/// An enum until step B2 of the restructure (docs/KE-HOACH-TAI-CAU-TRUC.md): a name and a kind now, so that a block can bring checks
/// of its own. The static fields below are every check there was, under the names they had: a bridge, so that what names a check
/// keeps naming it here, until step C. At step C each block keeps the identities of its own checks — a game's fields move to the
/// block that runs them — and only the platform's checks stay here.
/// </remarks>
public readonly record struct ReconciliationCheck
{
    /// <param name="name">What a violation says it broke: ASCII letters and digits, one name a check among the host's.</param>
    /// <param name="isOperational">Whether it is about the running of the games rather than the books (<see cref="IsOperational"/>).</param>
    public ReconciliationCheck(string name, bool isOperational = false)
    {
        RequireName(name, "a check's name");
        Name = name;
        IsOperational = isOperational;
    }

    /// <summary>What a violation says it broke.</summary>
    public string Name { get; }

    /// <summary>
    /// A check about the RUNNING of the games, not the books: a game standing still, an outbox lagging, a card round a host
    /// left behind or an operator must void. Such a violation does not stop a compaction — it removes only rounds that
    /// ended, and these checks are about rounds that did not. Every other check, and every check added later, is about
    /// the books: one violation of it and nothing is compacted (docs/THIET-KE-P7B.md §8). The crowd shown otherwise than it
    /// bet is about what players see, not the books, either: its money is checked by Tài Xỉu's checks like any bet's.
    /// </summary>
    public bool IsOperational { get; }

    /// <summary>The name: what the log lines and report.reconcile_run say.</summary>
    public override string ToString() => Name;

    // Here, not elsewhere: the fields below are built by the type's initializer, which must not wait on another type's.
    /// <summary>Whether <paramref name="value"/> is a name of the reconciliation's — a check's, a set's, a notice's: ASCII letters and digits.</summary>
    internal static bool IsName(string value) => value.Length > 0 && value.All(char.IsAsciiLetterOrDigit);

    /// <exception cref="ArgumentException"><paramref name="value"/> is not a name (<see cref="IsName"/>).</exception>
    internal static void RequireName(string value, string what)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!IsName(value))
        {
            throw new ArgumentException($"{what} is ASCII letters and digits, not '{value}'", nameof(value));
        }
    }

    /// <summary>
    /// The reconciler actually saw a ledger: the <c>coin_issuance</c> system account, created by the migration, must be
    /// among the accounts examined. A check that looked at nothing would otherwise report "clean".
    /// </summary>
    public static readonly ReconciliationCheck LedgerVisible = new(nameof(LedgerVisible));

    /// <summary>Per asset, the balances of all accounts sum to zero.</summary>
    public static readonly ReconciliationCheck BalancesSumToZeroPerAsset = new(nameof(BalancesSumToZeroPerAsset));

    /// <summary>Every account balance equals the sum of its entries.</summary>
    public static readonly ReconciliationCheck BalanceEqualsSumOfEntries = new(nameof(BalanceEqualsSumOfEntries));

    /// <summary>Every ledger transaction sums to zero per asset.</summary>
    public static readonly ReconciliationCheck TransactionSumsToZeroPerAsset = new(nameof(TransactionSumsToZeroPerAsset));

    /// <summary>Every ledger transaction has at least two entries.</summary>
    public static readonly ReconciliationCheck TransactionHasAtLeastTwoEntries = new(nameof(TransactionHasAtLeastTwoEntries));

    /// <summary>
    /// No balance is negative unless the account's KIND allows it — read from <c>ledger.account_kind</c>, not from the
    /// copy on the account row. An unknown kind allows nothing.
    /// </summary>
    public static readonly ReconciliationCheck NegativeBalanceAllowedByKind = new(nameof(NegativeBalanceAllowedByKind));

    /// <summary>The oldest pending outbox message is younger than the configured threshold.</summary>
    public static readonly ReconciliationCheck OutboxLagWithinThreshold = new(nameof(OutboxLagWithinThreshold), isOperational: true);

    /// <summary>A game round settled or voided has emptied its escrow (docs/THIET-KE-P5.md §4.13).</summary>
    public static readonly ReconciliationCheck EndedRoundEscrowIsEmpty = new(nameof(EndedRoundEscrowIsEmpty));

    /// <summary>A live game round's escrow holds exactly the bets taken in it.</summary>
    public static readonly ReconciliationCheck LiveRoundEscrowHoldsItsBets = new(nameof(LiveRoundEscrowHoldsItsBets));

    /// <summary>A game round's stored outcome returns its stakes exactly: refunds + payouts + rake = stakes.</summary>
    public static readonly ReconciliationCheck RoundOutcomeReturnsItsStakes = new(nameof(RoundOutcomeReturnsItsStakes));

    /// <summary>The house rake booked for a game round is the rake its positions stored — none for a round not settled.</summary>
    public static readonly ReconciliationCheck RoundRakeIsBooked = new(nameof(RoundRakeIsBooked));

    /// <summary>
    /// No game round is still live a minute after the next one should have opened: the game would be standing still (a
    /// settlement the database kept failing, or the escrow brake closed). Nor is a game without a live round, a minute
    /// after its last one's paying time, while a host holds its lease: the next round does not open.
    /// </summary>
    public static readonly ReconciliationCheck GameKeepsItsSchedule = new(nameof(GameKeepsItsSchedule), isOperational: true);

    /// <summary>
    /// Every stored outcome of a round with dice is the one its dice give: a position on the winning side is paid twice
    /// its matched stake less the round's rake, a position on the losing side nothing (Games.TaiXiu.RoundRules).
    /// </summary>
    public static readonly ReconciliationCheck RoundOutcomeFollowsItsDice = new(nameof(RoundOutcomeFollowsItsDice));

    /// <summary>A round's <c>matched</c> is what each side holds after balancing: its stakes less its refunds.</summary>
    public static readonly ReconciliationCheck RoundMatchedIsEachSidesStake = new(nameof(RoundMatchedIsEachSidesStake));

    /// <summary>Every position's stake, and its refund once stored, are the sums over its bets.</summary>
    public static readonly ReconciliationCheck RoundPositionsEqualTheirBets = new(nameof(RoundPositionsEqualTheirBets));

    /// <summary>
    /// The settlement of a round credited each player what its position stores (refund + payout), and a void each
    /// player's stake: the right total paid to the wrong players is reported too.
    /// </summary>
    public static readonly ReconciliationCheck RoundPaidEachPlayerItsOutcome = new(nameof(RoundPaidEachPlayerItsOutcome));

    /// <summary>
    /// Every game that has a lease row has a switch row (game.game_switch, docs/THIET-KE-P5.md §4.14). A game without
    /// one opens no round, and no command gives it one: its switch comes from the migration that brings the game.
    /// </summary>
    public static readonly ReconciliationCheck GameHasItsSwitch = new(nameof(GameHasItsSwitch), isOperational: true);

    /// <summary>
    /// Every table stack of the hold-per-round model holds exactly the holds of its player's card rounds of that model that
    /// are playing or quarantined — both ways (docs/THIET-KE-P6.md §5.17, TableStackMatchesLiveHold; docs/THIET-KE-VI-BAN.md
    /// §9 R4: a stack whose player last sat at a table of the table stack is <see cref="CardStackIsExplained"/>'s). The
    /// subject is the player.
    /// </summary>
    public static readonly ReconciliationCheck CardTableStackHoldsItsLiveHolds = new(nameof(CardTableStackHoldsItsLiveHolds));

    /// <summary>
    /// Every ledger transaction of a card round posted, account by account, what the round's rows say: the hold each
    /// seat's main −hold and its own stack +hold; the settlement each seat's stack −hold, main +(hold + net), and the rake
    /// on the pending account the round's id names; the void each seat's stack −hold and main +hold (§5.17,
    /// CardRoundHoldsEachSeat and CardRoundPaysEachSeat). A round of the table stack: its settlement each seat's stack
    /// ±net, and the rake on its pending account (docs/THIET-KE-VI-BAN.md §9 R2).
    /// </summary>
    public static readonly ReconciliationCheck CardRoundPostsWhatItsRowsSay = new(nameof(CardRoundPostsWhatItsRowsSay));

    /// <summary>
    /// A card round's rows add up: its seats are those dealt, each holding its hold; settled, every seat has its result,
    /// nets and rake sum to zero, the rake is its seats' rake and within the bounds of its base, and each seat's balance
    /// after is where its main account's entry left it (§5.17, CardRoundPaysEachSeat). A round of the table stack: each seat
    /// holds its chips at the deal, and its chips after are those and its net, where its stack's entry left them (R2).
    /// </summary>
    public static readonly ReconciliationCheck CardRoundRowsAddUp = new(nameof(CardRoundRowsAddUp));

    /// <summary>
    /// A card round has one hold, and one settlement or one void as its status says, and nothing else — one of the table
    /// stack, one settlement when it is settled and moved a chip, and nothing else (R2); no transaction refers to a round
    /// that does not exist.
    /// </summary>
    public static readonly ReconciliationCheck CardRoundHasExactlyItsTransactions = new(nameof(CardRoundHasExactlyItsTransactions));

    /// <summary>
    /// The pending card rake accounts are credited only by card rounds' settlements (of either money model) and debited only by collections into
    /// house_rake; and every coin the settled rounds took is pending or collected (§5.17, CardRoundRakeIsBooked). The
    /// last is a total: its subject is null.
    /// </summary>
    public static readonly ReconciliationCheck CardRakeIsAccountedFor = new(nameof(CardRakeIsAccountedFor));

    /// <summary>No card round is quarantined: its holds are frozen until an operator voids it (§5.17, NoQuarantinedRound).</summary>
    public static readonly ReconciliationCheck NoQuarantinedCardRound = new(nameof(NoQuarantinedCardRound), isOperational: true);

    /// <summary>
    /// No card round plays under a table that closed longer ago than <see cref="LedgerReconciler.CardRoundInDoubtAfter"/>:
    /// nobody would end it (§5.17, NoRoundLeftInDoubt).
    /// </summary>
    public static readonly ReconciliationCheck NoCardRoundLeftInDoubt = new(nameof(NoCardRoundLeftInDoubt), isOperational: true);

    /// <summary>
    /// No card round plays under an epoch its slot has left, nor for longer than
    /// <see cref="LedgerReconciler.CardRoundOutlivesItsHostAfter"/>: its host hangs, or a sweep missed it (§5.17).
    /// </summary>
    public static readonly ReconciliationCheck NoCardRoundOutlivesItsHost = new(nameof(NoCardRoundOutlivesItsHost), isOperational: true);

    /// <summary>A Sicbo round settled or refunded has emptied its escrow (docs/THIET-KE-SICBO.md §4.9).</summary>
    public static readonly ReconciliationCheck SicboEndedRoundEscrowIsEmpty = new(nameof(SicboEndedRoundEscrowIsEmpty));

    /// <summary>A live Sicbo round's escrow, its bets and its positions hold the same stakes.</summary>
    public static readonly ReconciliationCheck SicboLiveRoundEscrowHoldsItsBets = new(nameof(SicboLiveRoundEscrowHoldsItsBets));

    /// <summary>Every Sicbo position is the sum of its player's bets in the round, and no bet is without its position.</summary>
    public static readonly ReconciliationCheck SicboPositionsEqualTheirBets = new(nameof(SicboPositionsEqualTheirBets));

    /// <summary>
    /// A settled Sicbo round credited each player the return it stored, a refunded one each player's stake, and a live one
    /// neither stored nor paid anything.
    /// </summary>
    public static readonly ReconciliationCheck SicboRoundPaidEachPlayerItsReturn = new(nameof(SicboRoundPaidEachPlayerItsReturn));

    /// <summary>No Sicbo round is still live past its settlement time and the grace: its stakes would sit in its escrow.</summary>
    public static readonly ReconciliationCheck SicboGameKeepsItsSchedule = new(nameof(SicboGameKeepsItsSchedule), isOperational: true);

    /// <summary>A Lô Đề draw settled or refunded has emptied its escrow (docs/THIET-KE-LO-DE.md §10).</summary>
    public static readonly ReconciliationCheck LoDeEndedDrawEscrowIsEmpty = new(nameof(LoDeEndedDrawEscrowIsEmpty));

    /// <summary>A live Lô Đề draw's escrow holds exactly what its tickets cost.</summary>
    public static readonly ReconciliationCheck LoDeLiveDrawEscrowHoldsItsTickets = new(nameof(LoDeLiveDrawEscrowHoldsItsTickets));

    /// <summary>
    /// A settled Lô Đề draw credited each buyer the returns its tickets store, a refunded one each buyer its tickets' cost, and a
    /// live one nobody anything.
    /// </summary>
    public static readonly ReconciliationCheck LoDeDrawPaidEachBuyerItsReturn = new(nameof(LoDeDrawPaidEachBuyerItsReturn));

    /// <summary>No Lô Đề draw is still live past its settlement time (Lô Đề: the 24 hours its results may take) and the grace.</summary>
    public static readonly ReconciliationCheck LoDeGameKeepsItsSchedule = new(nameof(LoDeGameKeepsItsSchedule), isOperational: true);

    /// <summary>A settled Lô Đề draw gave house_capital exactly what its tickets cost less what they got back.</summary>
    public static readonly ReconciliationCheck LoDeHouseTookWhatTheDrawLeft = new(nameof(LoDeHouseTookWhatTheDrawLeft));

    /// <summary>An open Trên Dưới session's escrow holds exactly its credit.</summary>
    public static readonly ReconciliationCheck TrenDuoiOpenEscrowHoldsTheCredit = new(nameof(TrenDuoiOpenEscrowHoldsTheCredit));

    /// <summary>A Trên Dưới session stopped or lost has emptied its escrow.</summary>
    public static readonly ReconciliationCheck TrenDuoiEndedEscrowIsEmpty = new(nameof(TrenDuoiEndedEscrowIsEmpty));

    /// <summary>A Trên Dưới session moved its player's main account by its stake, its stop and its jackpot.</summary>
    public static readonly ReconciliationCheck TrenDuoiMainMovedAsTheSessionSays = new(nameof(TrenDuoiMainMovedAsTheSessionSays));

    /// <summary>A Trên Dưới session's steps follow one another and lead to where the session stands.</summary>
    public static readonly ReconciliationCheck TrenDuoiStepsLeadToTheSession = new(nameof(TrenDuoiStepsLeadToTheSession));

    /// <summary>A Trên Dưới jackpot holds at least its seed.</summary>
    public static readonly ReconciliationCheck TrenDuoiJackpotHoldsItsSeed = new(nameof(TrenDuoiJackpotHoldsItsSeed));

    /// <summary>No Trên Dưới session stays long past its deadline: some host sweeps them.</summary>
    public static readonly ReconciliationCheck TrenDuoiNoSessionIsLeftBehind = new(nameof(TrenDuoiNoSessionIsLeftBehind));

    /// <summary>
    /// The returns a settled Lô Đề draw stored are the ones its stored sheet gives, the family's rules run again
    /// (<see cref="Games.LoDe.Settlement"/>): a reading of the sheet gone wrong — or a lever that wrote what it should not —
    /// shows here, where the checks against the stored returns cannot see it.
    /// </summary>
    public static readonly ReconciliationCheck LoDeTicketsGotWhatTheirSheetSays = new(nameof(LoDeTicketsGotWhatTheirSheetSays));

    /// <summary>A Bầu Cua round settled or refunded has emptied its escrow (docs/THIET-KE-BAU-CUA.md §4.9).</summary>
    public static readonly ReconciliationCheck BauCuaEndedRoundEscrowIsEmpty = new(nameof(BauCuaEndedRoundEscrowIsEmpty));

    /// <summary>A live Bầu Cua round's escrow, its bets and its positions hold the same stakes.</summary>
    public static readonly ReconciliationCheck BauCuaLiveRoundEscrowHoldsItsBets = new(nameof(BauCuaLiveRoundEscrowHoldsItsBets));

    /// <summary>Every Bầu Cua position is the sum of its player's bets in the round, and no bet is without its position.</summary>
    public static readonly ReconciliationCheck BauCuaPositionsEqualTheirBets = new(nameof(BauCuaPositionsEqualTheirBets));

    /// <summary>
    /// A settled Bầu Cua round credited each player the return it stored, a refunded one each player's stake, and a live one
    /// neither stored nor paid anything.
    /// </summary>
    public static readonly ReconciliationCheck BauCuaRoundPaidEachPlayerItsReturn = new(nameof(BauCuaRoundPaidEachPlayerItsReturn));

    /// <summary>
    /// Each player of a settled Bầu Cua round, every version, was stored what its bets get on the round's dice and its bonus cells if it
    /// has any, worked out again in SQL from the odds written there (docs/THIET-KE-BAU-CUA.md §4.9; docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md
    /// §8.1): a settlement that pays off the wrong multiple stores and posts the same wrong sum, which
    /// <see cref="BauCuaRoundPaidEachPlayerItsReturn"/> cannot see.
    /// </summary>
    public static readonly ReconciliationCheck BauCuaRoundReturnsFollowItsDiceAndCells = new(nameof(BauCuaRoundReturnsFollowItsDiceAndCells));

    /// <summary>
    /// A popped Bầu Cua jackpot shared every player that bet its gate, each with its stake there, and no other real player
    /// (docs/THIET-KE-HU.md §5; 2012's version 2) — read while the round is kept. The shares' transfer is held to the shares
    /// (<see cref="JackpotPopPaidItsRealPlayers"/>) and the returns to the dice: a share left out or given to the wrong gate's
    /// player passes both. The subject is the pop.
    /// </summary>
    public static readonly ReconciliationCheck BauCuaPopSharedEveryWalletOnItsGate = new(nameof(BauCuaPopSharedEveryWalletOnItsGate));

    /// <summary>
    /// A Bầu Cua round with four slot cells (2012's) shows them alike exactly when its jackpot popped, and on the popped gate
    /// (docs/cong/go88/HOP-DONG-BAU-CUA.md §9.2; V640 could not write "four alike ⇒ it popped" on the row). Operational: the
    /// cells move no money — the pool is held to its pops and the shares to the bets (<see cref="BauCuaPopSharedEveryWalletOnItsGate"/>)
    /// — but four alike without a pop is a jackpot the client shows and nobody is paid, and a pop without them one paid unseen.
    /// The subject is the round.
    /// </summary>
    public static readonly ReconciliationCheck BauCuaFourCellsAlikeExactlyWhenPopped = new(nameof(BauCuaFourCellsAlikeExactlyWhenPopped), isOperational: true);

    /// <summary>No Bầu Cua round is still live past its settlement time and the grace: its stakes would sit in its escrow.</summary>
    public static readonly ReconciliationCheck BauCuaGameKeepsItsSchedule = new(nameof(BauCuaGameKeepsItsSchedule), isOperational: true);

    /// <summary>
    /// Every compaction batch sums to zero over the accounts it recorded, and recorded every entry it deleted but those of
    /// the escrows it deleted (docs/THIET-KE-P7B.md §7.2, N1). The subject is the batch.
    /// </summary>
    public static readonly ReconciliationCheck CompactionBatchBalances = new(nameof(CompactionBatchBalances));

    /// <summary>
    /// The statistics of a rolled-up day whose rounds are all still there are what those rounds come to, player by player
    /// and game by game — its table-stack rounds too once it is supplemented (V505); and every rolled-up day holds the rows its
    /// roll-up and its supplement wrote (N2). The subject is the player.
    /// </summary>
    public static readonly ReconciliationCheck StatisticsMatchRoundRows = new(nameof(StatisticsMatchRoundRows));

    /// <summary>
    /// "Lifetime = statistics + raw rows", against the ledger: what compactions recorded leaving and reaching a player's
    /// main account for a game is what the statistics say of its compacted rounds (N3) — for a game of the table stack, its
    /// net: the rounds moved the table stacks, the sittings' buy-ins and cash-outs the main account (V505). The subject is the
    /// player.
    /// </summary>
    public static readonly ReconciliationCheck StatisticsMatchCompactedLedger = new(nameof(StatisticsMatchCompactedLedger));

    /// <summary>
    /// No ledger transaction and no escrow account of a Tài Xỉu or Sicbo round that does not exist: a request sent again
    /// after its round was compacted (N4). The subject is the round.
    /// </summary>
    public static readonly ReconciliationCheck NoRoundTransactionOutlivesItsRound = new(nameof(NoRoundTransactionOutlivesItsRound));

    /// <summary>
    /// The rolled-up days follow one another, no compaction went past the statistics, and nothing it could compact is left
    /// below the newest finished compaction's limit (N5).
    /// </summary>
    public static readonly ReconciliationCheck CompactionHorizonHolds = new(nameof(CompactionHorizonHolds));

    /// <summary>
    /// The Tài Xỉu crowd is shown as it bet (P7c §6.2): every bet of a crowd pool has its chunk, and every chunk whose bet
    /// landed is the bet of its side's pool, on its side, in its round, for the sum of its shares — or the round's session
    /// detail is not served. About what is shown, not the books. Only the rounds opened in the last two hours are read
    /// (<c>LedgerReconciler.CrowdCheckWindow</c>): nothing of a round changes once it has ended. The subject is the round.
    /// </summary>
    public static readonly ReconciliationCheck CrowdShownAsItBet = new(nameof(CrowdShownAsItBet), isOperational: true);

    /// <summary>A Xóc Đĩa round settled or refunded has emptied its escrow (docs/THIET-KE-XOC-DIA.md §4.9). The subject is the round.</summary>
    public static readonly ReconciliationCheck XocDiaEndedRoundEscrowIsEmpty = new(nameof(XocDiaEndedRoundEscrowIsEmpty));

    /// <summary>A live Xóc Đĩa round's escrow, its bets and its positions hold the same stakes.</summary>
    public static readonly ReconciliationCheck XocDiaLiveRoundEscrowHoldsItsBets = new(nameof(XocDiaLiveRoundEscrowHoldsItsBets));

    /// <summary>Every Xóc Đĩa position is the sum of its player's bets (increments) in the round, and no bet is without its position.</summary>
    public static readonly ReconciliationCheck XocDiaPositionsEqualTheirBets = new(nameof(XocDiaPositionsEqualTheirBets));

    /// <summary>
    /// A settled Xóc Đĩa round credited each player the return it stored, a refunded one each player's stake, and a live one
    /// neither stored nor paid anything.
    /// </summary>
    public static readonly ReconciliationCheck XocDiaRoundPaidEachPlayerItsReturn = new(nameof(XocDiaRoundPaidEachPlayerItsReturn));

    /// <summary>
    /// A popped Xóc Đĩa jackpot shared every player that bet its gate, each with its stake there, and no other real player
    /// (docs/cong/go88/HOP-DONG-XOC-DIA.md "Hũ Phụng"; as <see cref="BauCuaPopSharedEveryWalletOnItsGate"/>) — read while the
    /// round is kept. The shares' transfer is held to the shares (<see cref="JackpotPopPaidItsRealPlayers"/>): a share left out or
    /// given to another gate's player passes it. The subject is the pop.
    /// </summary>
    public static readonly ReconciliationCheck XocDiaPopSharedEveryWalletOnItsGate = new(nameof(XocDiaPopSharedEveryWalletOnItsGate));

    /// <summary>
    /// A Xóc Đĩa round with four slot cells (2009's Phoenix room) shows three or four of them alike the bowl exactly when its jackpot
    /// popped, on the bowl's gate and with the cells as its results (docs/cong/go88/HOP-DONG-XOC-DIA.md "Hũ Phụng"; V803 asserts it at
    /// COMMIT, this reads it back). Operational: the cells move no money — the pool is held to its pops and the shares to the bets
    /// (<see cref="XocDiaPopSharedEveryWalletOnItsGate"/>) — but cells that pop without a pop are a jackpot the client shows and
    /// nobody is paid, and a pop without them one paid unseen. The subject is the round.
    /// </summary>
    public static readonly ReconciliationCheck XocDiaSlotShowsItsPop = new(nameof(XocDiaSlotShowsItsPop), isOperational: true);

    /// <summary>No Xóc Đĩa round, in any room, is still live past its settlement time and the grace: its stakes would sit in its escrow.</summary>
    public static readonly ReconciliationCheck XocDiaGameKeepsItsSchedule = new(nameof(XocDiaGameKeepsItsSchedule), isOperational: true);

    /// <summary>
    /// A player's safe moves only against its own main account (docs/HOP-DONG-TAI-KHOAN-SANH.md §1): every entry on a
    /// <c>player_safe</c> account belongs to a transfer of exactly two entries whose other one is on the SAME owner's
    /// <c>player_main</c>, for the opposite amount — so no bet, hold or payout ever reaches a safe. Any reference: the
    /// end-to-end harness's transfers carry none. The subject is the ledger transaction.
    /// </summary>
    public static readonly ReconciliationCheck SafeMovesOnlyWithItsOwnMain = new(nameof(SafeMovesOnlyWithItsOwnMain));

    /// <summary>
    /// Every transaction referenced as a safe move (<c>LedgerReferenceKind.SafeTransfer</c>) is a transfer of exactly two
    /// entries, on the main account and on the safe of the player its reference names — what the check above cannot see from
    /// the safes: a "safe move" between two main accounts, or one that names another player. The subject is the transaction.
    /// </summary>
    public static readonly ReconciliationCheck SafeTransferIsItsPlayersOwn = new(nameof(SafeTransferIsItsPlayersOwn));

    /// <summary>
    /// R1 (docs/THIET-KE-VI-BAN.md §9): a table stack of the table-stack model is explained (B1) — its player's last sitting
    /// open, the stack is exactly what that sitting bought and won; ended, a stack above 0 is held by a round playing or
    /// quarantined, or that sitting (or the player's last round of the model) ended less than
    /// <see cref="LedgerReconciler.CardStackStrandedAfter"/> ago. Otherwise its chips are stranded. The subject is the player.
    /// </summary>
    public static readonly ReconciliationCheck CardStackIsExplained = new(nameof(CardStackIsExplained));

    /// <summary>
    /// R3 (docs/THIET-KE-VI-BAN.md §9): an ended sitting at a table of the table stack, none of whose rounds still plays,
    /// paid back what it bought and what its settled rounds gave it, to the coin — or, with no cash-out, had nothing to
    /// pay back once <see cref="LedgerReconciler.CardStackStrandedAfter"/> has passed. The subject is the sitting (its seat row).
    /// </summary>
    public static readonly ReconciliationCheck CardSittingPaysBackItsChips = new(nameof(CardSittingPaysBackItsChips));

    /// <summary>
    /// Only the card tables move a table stack: a round of the hold model (its hold, settlement or void), a settlement
    /// between the stacks, a sitting's buy-in or cash-out — no other transaction has an entry on one (review round 2, M1).
    /// The subject is the ledger transaction.
    /// </summary>
    public static readonly ReconciliationCheck CardStackMovesOnlyAtTheTables = new(nameof(CardStackMovesOnlyAtTheTables));

    /// <summary>
    /// Every transaction referenced as a sitting is its buy-in or its cash-out, of two entries between the sitting's own
    /// player's main account and table stack, in the direction its kind says (review round 2, M1). The subject is the
    /// ledger transaction.
    /// </summary>
    public static readonly ReconciliationCheck CardSittingMovesItsPlayersOwnChips = new(nameof(CardSittingMovesItsPlayersOwnChips));

    /// <summary>A Rồng Hổ round settled or refunded has emptied its escrow (docs/THIET-KE-RONG-HO.md §9).</summary>
    public static readonly ReconciliationCheck RongHoEndedRoundEscrowIsEmpty = new(nameof(RongHoEndedRoundEscrowIsEmpty));

    /// <summary>A live Rồng Hổ round's escrow, its bets and its positions hold the same stakes.</summary>
    public static readonly ReconciliationCheck RongHoLiveRoundEscrowHoldsItsBets = new(nameof(RongHoLiveRoundEscrowHoldsItsBets));

    /// <summary>Every Rồng Hổ position is the sum of its player's bets in the round, and no bet is without its position.</summary>
    public static readonly ReconciliationCheck RongHoPositionsEqualTheirBets = new(nameof(RongHoPositionsEqualTheirBets));

    /// <summary>
    /// A settled Rồng Hổ round credited each player the return it stored (a tie's refunds included), a refunded one each
    /// player's stake, and a live one neither stored nor paid anything.
    /// </summary>
    public static readonly ReconciliationCheck RongHoRoundPaidEachPlayerItsReturn = new(nameof(RongHoRoundPaidEachPlayerItsReturn));

    /// <summary>No Rồng Hổ round is still live past its settlement time and the grace: its stakes would sit in its escrow.</summary>
    public static readonly ReconciliationCheck RongHoGameKeepsItsSchedule = new(nameof(RongHoGameKeepsItsSchedule), isOperational: true);

    /// <summary>An Aviator round settled or refunded has emptied its escrow and left no bet open (docs/THIET-KE-AVIATOR.md §6.5).</summary>
    public static readonly ReconciliationCheck AviatorEndedRoundIsEmpty = new(nameof(AviatorEndedRoundIsEmpty));

    /// <summary>A live Aviator round's escrow holds exactly the stakes of its open bets.</summary>
    public static readonly ReconciliationCheck AviatorLiveRoundEscrowHoldsItsOpenBets = new(nameof(AviatorLiveRoundEscrowHoldsItsOpenBets));

    /// <summary>What the ledger moved on a player's main account for a round is what its bets of the round say, cash-outs and refunds included.</summary>
    public static readonly ReconciliationCheck AviatorRoundPaidEachPlayerItsBets = new(nameof(AviatorRoundPaidEachPlayerItsBets));

    /// <summary>
    /// A cash-out is within its round's flight: never above the crash, a hand's never at or after it, an automatic one at its own rate,
    /// one the jackpot paid only in a settled round that popped it, at its crash.
    /// </summary>
    public static readonly ReconciliationCheck AviatorCashOutIsWithinTheFlight = new(nameof(AviatorCashOutIsWithinTheFlight));

    /// <summary>No Aviator round is still live past the end of a full flight and the grace: the game would stand still.</summary>
    public static readonly ReconciliationCheck AviatorGameKeepsItsSchedule = new(nameof(AviatorGameKeepsItsSchedule), isOperational: true);

    /// <summary>A Baccarat round settled or refunded has emptied its escrow (docs/THIET-KE-BACCARAT.md §4.9).</summary>
    public static readonly ReconciliationCheck BaccaratEndedRoundEscrowIsEmpty = new(nameof(BaccaratEndedRoundEscrowIsEmpty));

    /// <summary>A live Baccarat round's escrow, its bets and its positions hold the same stakes.</summary>
    public static readonly ReconciliationCheck BaccaratLiveRoundEscrowHoldsItsBets = new(nameof(BaccaratLiveRoundEscrowHoldsItsBets));

    /// <summary>Every Baccarat position is the sum of its player's bets in the round, and no bet is without its position.</summary>
    public static readonly ReconciliationCheck BaccaratPositionsEqualTheirBets = new(nameof(BaccaratPositionsEqualTheirBets));

    /// <summary>
    /// A settled Baccarat round credited each player the return it stored (a tie's Player and Banker refunds included), a
    /// refunded one each player's stake, and a live one neither stored nor paid anything.
    /// </summary>
    public static readonly ReconciliationCheck BaccaratRoundPaidEachPlayerItsReturn = new(nameof(BaccaratRoundPaidEachPlayerItsReturn));

    /// <summary>No Baccarat round is still live past its settlement time and the grace: its stakes would sit in its escrow.</summary>
    public static readonly ReconciliationCheck BaccaratGameKeepsItsSchedule = new(nameof(BaccaratGameKeepsItsSchedule), isOperational: true);

    /// <summary>A spin moved exactly what its row says, in exactly one transaction, on its player's main, its jackpot and the house's capital.</summary>
    public static readonly ReconciliationCheck SlotSpinMovedWhatItSays = new(nameof(SlotSpinMovedWhatItSays));

    /// <summary>A jackpot holds what its spins left in it, the compacted ones' by what the compactions recorded.</summary>
    public static readonly ReconciliationCheck SlotJackpotHoldsWhatItsSpinsLeft = new(nameof(SlotJackpotHoldsWhatItsSpinsLeft));

    /// <summary>Only a spin moves a jackpot.</summary>
    public static readonly ReconciliationCheck SlotJackpotMovesOnlyWithASpin = new(nameof(SlotJackpotMovesOnlyWithASpin));

    /// <summary>A jackpot past its first spin holds its seed at the least, and every pop left it at exactly its seed.</summary>
    public static readonly ReconciliationCheck SlotJackpotHoldsItsSeed = new(nameof(SlotJackpotHoldsItsSeed));

    /// <summary>
    /// A big slot's free spins at a player's game and stake follow from spin to spin, by the link each spin keeps to the one whose
    /// free spins it found: it left what that one left, less the free spin it spent, plus what it won; it was free exactly when
    /// some were left (docs/THIET-KE-SLOT-LON.md §10).
    /// </summary>
    public static readonly ReconciliationCheck SlotFreeSpinsFollowTheirSpins = new(nameof(SlotFreeSpinsFollowTheirSpins));

    /// <summary>A player's free spins at a game and stake are what the spin that last changed them left.</summary>
    public static readonly ReconciliationCheck SlotFreeSpinsAreWhatTheLastSpinLeft = new(nameof(SlotFreeSpinsAreWhatTheLastSpinLeft));

    /// <summary>
    /// A chain of free spins of its own (Hải Tặc, docs/THIET-KE-SLOT-LON.md HT7-HT9) plays as its state says: each free spin, read again by the
    /// version's rules from the state the spin before it left, shows a grid that state can show, was paid at its multiplier, sticks the reels
    /// the rules stick and paid what the chain's table says; the free spins that wait keep the state their last spin left.
    /// </summary>
    public static readonly ReconciliationCheck SlotChainPlaysAsItsStateSays = new(nameof(SlotChainPlaysAsItsStateSays));

    /// <summary>An X2 gamble that plays keeps exactly its credit in its escrow.</summary>
    public static readonly ReconciliationCheck SlotGambleOpenEscrowHoldsTheCredit = new(nameof(SlotGambleOpenEscrowHoldsTheCredit));

    /// <summary>An X2 gamble collected or lost has emptied its escrow.</summary>
    public static readonly ReconciliationCheck SlotGambleEndedEscrowIsEmpty = new(nameof(SlotGambleEndedEscrowIsEmpty));

    /// <summary>An X2 gamble moved its player's main account by its win out and, collected, its credit back - nothing else.</summary>
    public static readonly ReconciliationCheck SlotGambleMainMovedAsTheGambleSays = new(nameof(SlotGambleMainMovedAsTheGambleSays));

    /// <summary>An X2 gamble's picks follow one another from its win to where it stands.</summary>
    public static readonly ReconciliationCheck SlotGamblePicksLeadToTheGamble = new(nameof(SlotGamblePicksLeadToTheGamble));

    /// <summary>X2's money moves between its player's main, its own escrow and the house's capital alone; an escrow only with its own gamble.</summary>
    public static readonly ReconciliationCheck SlotGambleMovesOnlyItsOwn = new(nameof(SlotGambleMovesOnlyItsOwn));

    /// <summary>An X2 gamble left idle is collected within minutes, from any host.</summary>
    public static readonly ReconciliationCheck SlotGambleNotLeftBehind = new(nameof(SlotGambleNotLeftBehind), isOperational: true);

    /// <summary>
    /// Every transaction referenced as a jackpot pop (<c>LedgerReferenceKind.JackpotPop</c>, docs/THIET-KE-HU.md §6, §9) is a
    /// transfer of a popped pop, and its entries are exactly the pop's real players' shares: each one credited to its
    /// player's main account, their sum debited to the house's capital, nothing else. The subject is the ledger transaction.
    /// </summary>
    public static readonly ReconciliationCheck JackpotPopPaidItsRealPlayers = new(nameof(JackpotPopPaidItsRealPlayers));

    /// <summary>
    /// Every popped jackpot pop (<c>game.jackpot_pop</c>, every game) is shared as its amount says: its shares add up to it exactly,
    /// and each is its stake's part of it, floored, or one coin more (<c>JackpotShares.Split</c>: the floors' leftover, one each). The
    /// real players' transfer is held to the shares (<see cref="JackpotPopPaidItsRealPlayers"/>) and their stakes to their bets by
    /// each game's own check; a share's won is held here alone. The subject is the pop.
    /// </summary>
    public static readonly ReconciliationCheck JackpotPopSharedAsItsAmountSays = new(nameof(JackpotPopSharedAsItsAmountSays));

    /// <summary>
    /// No pop that real players shared is still unpaid well after it popped: the round's settlement pays them first, so an
    /// unpaid one is a settlement that does not happen. The subject is the pop.
    /// </summary>
    public static readonly ReconciliationCheck JackpotRealPlayersPaidInTime = new(nameof(JackpotRealPlayersPaidInTime), isOperational: true);

    /// <summary>
    /// A popped Rồng Hổ jackpot shared every wallet that bet its gate, with that wallet's stake there, and no other real
    /// player (docs/THIET-KE-HU.md §5) — read while the round's bets are kept. The subject is the pop.
    /// </summary>
    public static readonly ReconciliationCheck RongHoPopSharedEveryWalletOnItsGate = new(nameof(RongHoPopSharedEveryWalletOnItsGate));

    /// <summary>
    /// An Aviator round marked popping is the round of a popped ask of its game, a popped ask's round is marked so, and a popping
    /// round lost no bet (docs/THIET-KE-AVIATOR.md §17). The subject is the round.
    /// </summary>
    public static readonly ReconciliationCheck AviatorPopRoundIsItsPopAndLosesNoBet = new(nameof(AviatorPopRoundIsItsPopAndLosesNoBet));

    /// <summary>
    /// A popped Aviator jackpot shared every wallet that bet in its round, with what that wallet staked there, and no other real
    /// player (docs/THIET-KE-HU.md §5) — read while the round's bets are kept. The subject is the pop.
    /// </summary>
    public static readonly ReconciliationCheck AviatorPopSharedEveryWallet = new(nameof(AviatorPopSharedEveryWallet));

    /// <summary>
    /// An Aviator bet lost by its round's settlement had no automatic rate, or one above its round's crash: the bird reaching a rate on the
    /// crash point itself too (RoundRules.Crash, Payout.AutoWins), a bet it carried there is paid that rate, in every round of every version
    /// (V672 guards it). The subject is the bet.
    /// </summary>
    public static readonly ReconciliationCheck AviatorAutoRateReachedIsNeverLost = new(nameof(AviatorAutoRateReachedIsNeverLost));

    /// <summary>A Keno 2415 round settled or refunded has emptied its escrow (docs/cong/go88/HOP-DONG-KENO.md).</summary>
    public static readonly ReconciliationCheck KenoTwentyOfEightyEndedRoundEscrowIsEmpty = new(nameof(KenoTwentyOfEightyEndedRoundEscrowIsEmpty));

    /// <summary>A live Keno 2415 round's escrow, its bets and its positions hold the same stakes.</summary>
    public static readonly ReconciliationCheck KenoTwentyOfEightyLiveRoundEscrowHoldsItsBets = new(nameof(KenoTwentyOfEightyLiveRoundEscrowHoldsItsBets));

    /// <summary>Every Keno 2415 position's stake is the sum of its player's bets, and no bet is without its position.</summary>
    public static readonly ReconciliationCheck KenoTwentyOfEightyPositionsEqualTheirBets = new(nameof(KenoTwentyOfEightyPositionsEqualTheirBets));

    /// <summary>
    /// The ledger moved each player of a Keno 2415 round as its rows say: debited all they staked; credited what the round stored for them (a
    /// settled round its return, a refunded one the stake). And the other way, of the transactions made in the window: a round's transaction
    /// moves no account but its players' main accounts, its own escrow and the house's capital, and names a round.
    /// </summary>
    public static readonly ReconciliationCheck KenoTwentyOfEightyRoundPaidEachPlayerItsReturn = new(nameof(KenoTwentyOfEightyRoundPaidEachPlayerItsReturn));

    /// <summary>No Keno 2415 round is still live past its settlement time and the grace: its stakes would sit in its escrow.</summary>
    public static readonly ReconciliationCheck KenoTwentyOfEightyGameKeepsItsSchedule = new(nameof(KenoTwentyOfEightyGameKeepsItsSchedule), isOperational: true);

    /// <summary>
    /// What each player of a Keno 2415 round settled lately stores as its return is what the version's rules give for its bets — each at the
    /// rate it was taken at — and the round's twenty balls: the other checks compare the money with the stored returns; only this one says
    /// whether those returns are the balls'.
    /// </summary>
    public static readonly ReconciliationCheck KenoTwentyOfEightyRoundGotWhatItsBallsSay = new(nameof(KenoTwentyOfEightyRoundGotWhatItsBallsSay));

    /// <summary>A Number Game 609 round settled or refunded has emptied its escrow (docs/cong/go88/HOP-DONG-NUMBER-GAME.md §3).</summary>
    public static readonly ReconciliationCheck NumberGameEndedRoundEscrowIsEmpty = new(nameof(NumberGameEndedRoundEscrowIsEmpty));

    /// <summary>
    /// A live Number Game 609 round's escrow holds exactly the stakes of its positions that have not been paid: a round pays one window at a
    /// time, so the stakes of the windows still to come stay in it.
    /// </summary>
    public static readonly ReconciliationCheck NumberGameLiveRoundEscrowHoldsItsBets = new(nameof(NumberGameLiveRoundEscrowHoldsItsBets));

    /// <summary>
    /// Every Number Game 609 position's stake is the sum of the bets its window SETTLES — a Warrior bet of the first window among the third's —
    /// and no bet is without its position.
    /// </summary>
    public static readonly ReconciliationCheck NumberGamePositionsEqualTheirBets = new(nameof(NumberGamePositionsEqualTheirBets));

    /// <summary>
    /// The ledger moved each player of a Number Game 609 round as its rows say: debited all they staked; credited what each window of it stored
    /// for them (a settled window its return, a voided one the stake). And the other way, of the transactions made in the window: a round's
    /// transaction moves no account but its players' main accounts, its own escrow and the house's capital, and names a round.
    /// </summary>
    public static readonly ReconciliationCheck NumberGameRoundPaidEachPlayerItsReturn = new(nameof(NumberGameRoundPaidEachPlayerItsReturn));

    /// <summary>No Number Game 609 round is still live past its last window's close and the grace: its stakes would sit in its escrow.</summary>
    public static readonly ReconciliationCheck NumberGameKeepsItsSchedule = new(nameof(NumberGameKeepsItsSchedule), isOperational: true);

    /// <summary>
    /// What each player of a Number Game 609 window settled lately stores as its return is what the rules give for the bets that window
    /// settles — each at the rate it was taken at — and the balls the round had drawn by then: the other checks compare the money with the
    /// stored returns; only this one says whether those returns are the balls'.
    /// </summary>
    public static readonly ReconciliationCheck NumberGameWindowGotWhatItsBallsSay = new(nameof(NumberGameWindowGotWhatItsBallsSay));

    /// <summary>A Bát Môn round settled or refunded has emptied its escrow (docs/cong/go88/HOP-DONG-BAT-MON.md §8.2).</summary>
    public static readonly ReconciliationCheck BatMonEndedRoundEscrowIsEmpty = new(nameof(BatMonEndedRoundEscrowIsEmpty));

    /// <summary>A live Bát Môn round's escrow, its bets and its positions hold the same stakes.</summary>
    public static readonly ReconciliationCheck BatMonLiveRoundEscrowHoldsItsBets = new(nameof(BatMonLiveRoundEscrowHoldsItsBets));

    /// <summary>Every Bát Môn position's stake is the sum of its player's bets, and no bet is without its position.</summary>
    public static readonly ReconciliationCheck BatMonPositionsEqualTheirBets = new(nameof(BatMonPositionsEqualTheirBets));

    /// <summary>
    /// The ledger moved each player of a Bát Môn round as its rows say: debited all they staked; credited what the round stored for them (a
    /// settled round its return, a refunded one the stake). A pop's share is the jackpot's own transaction, not the round's. And the other way:
    /// a round's transaction moves no account but its players' main accounts, its own escrow and the house's capital, and names a round.
    /// </summary>
    public static readonly ReconciliationCheck BatMonRoundPaidEachPlayerItsReturn = new(nameof(BatMonRoundPaidEachPlayerItsReturn));

    /// <summary>
    /// A popped Bát Môn jackpot shared every player that bet its gate, each with all it staked there, and no one else (docs/THIET-KE-HU.md
    /// §5; as <see cref="BauCuaPopSharedEveryWalletOnItsGate"/>) — read while its round is recent. The shares' transfer is held to the shares
    /// (<see cref="JackpotPopPaidItsRealPlayers"/>) and their sum to the pop's amount: a share left out, its part given to the others, passes
    /// both. The subject is the pop.
    /// </summary>
    public static readonly ReconciliationCheck BatMonPopSharedEveryWalletOnItsGate = new(nameof(BatMonPopSharedEveryWalletOnItsGate));

    /// <summary>No Bát Môn round is still live past its settlement time and the grace: its stakes would sit in its escrow.</summary>
    public static readonly ReconciliationCheck BatMonGameKeepsItsSchedule = new(nameof(BatMonGameKeepsItsSchedule), isOperational: true);

    /// <summary>
    /// What each player of a Bát Môn round settled lately stores as its return is what the game's rules give for its bets, the gate each wheel
    /// stopped on and the wheels' X2 cells: the other checks compare the money with the stored returns; only this one says whether those
    /// returns are the wheels'.
    /// </summary>
    public static readonly ReconciliationCheck BatMonRoundGotWhatItsWheelsSay = new(nameof(BatMonRoundGotWhatItsWheelsSay));

    /// <summary>A Tam Hoa round settled or refunded has emptied its escrow (docs/cong/go88/HOP-DONG-TAM-HOA.md §8.2).</summary>
    public static readonly ReconciliationCheck TamHoaEndedRoundEscrowIsEmpty = new(nameof(TamHoaEndedRoundEscrowIsEmpty));

    /// <summary>A live Tam Hoa round's escrow, its bets and its positions hold the same stakes.</summary>
    public static readonly ReconciliationCheck TamHoaLiveRoundEscrowHoldsItsBets = new(nameof(TamHoaLiveRoundEscrowHoldsItsBets));

    /// <summary>Every Tam Hoa position's stake is the sum of its player's bets, and no bet is without its position.</summary>
    public static readonly ReconciliationCheck TamHoaPositionsEqualTheirBets = new(nameof(TamHoaPositionsEqualTheirBets));

    /// <summary>
    /// The ledger moved each player of a Tam Hoa round as its rows say: debited all they staked; credited what the round stored for them (a
    /// settled round its return, a refunded one the stake). A pop's share is the jackpot's own transaction, not the round's. And the other way:
    /// a round's transaction moves no account but its players' main accounts, its own escrow and the house's capital, and names a round.
    /// </summary>
    public static readonly ReconciliationCheck TamHoaRoundPaidEachPlayerItsReturn = new(nameof(TamHoaRoundPaidEachPlayerItsReturn));

    /// <summary>
    /// A popped Tam Hoa jackpot shared every player that bet its gate, each with all it staked there, and no one else (docs/THIET-KE-HU.md
    /// §5; as <see cref="BatMonPopSharedEveryWalletOnItsGate"/>) — read while its round is recent. The subject is the pop.
    /// </summary>
    public static readonly ReconciliationCheck TamHoaPopSharedEveryWalletOnItsGate = new(nameof(TamHoaPopSharedEveryWalletOnItsGate));

    /// <summary>
    /// 🔴 A settled Tam Hoa round of the draw (result_source 1) shows the result its hash was made of: '#&lt;counter&gt;{&lt;result shown&gt;}&lt;key&gt;'
    /// hashes to the md5 its open published (docs/cong/go88/HOP-DONG-TAM-HOA.md §7). A round a lever chose is skipped by its mark alone
    /// (result_source 2, 3, 4), never by the result it shows (the lead, 2026-12-17): a steered round without its mark is reported.
    /// </summary>
    public static readonly ReconciliationCheck TamHoaRoundOfTheDrawKeepsItsCommitment = new(nameof(TamHoaRoundOfTheDrawKeepsItsCommitment));

    /// <summary>No Tam Hoa round is still live past its settlement time and the grace: its stakes would sit in its escrow.</summary>
    public static readonly ReconciliationCheck TamHoaGameKeepsItsSchedule = new(nameof(TamHoaGameKeepsItsSchedule), isOperational: true);

    /// <summary>
    /// What each player of a Tam Hoa round settled lately stores as its return is what the game's rules give for its bets and the gate the
    /// round showed (2.94 times the stake on it): the other checks compare the money with the stored returns; only this one says whether those
    /// returns are the result's.
    /// </summary>
    public static readonly ReconciliationCheck TamHoaRoundGotWhatItsResultSays = new(nameof(TamHoaRoundGotWhatItsResultSays));

    /// <summary>A Hắc Hồng round settled or refunded has emptied its escrow (docs/cong/go88/HOP-DONG-HAC-HONG.md §8.2).</summary>
    public static readonly ReconciliationCheck HacHongEndedRoundEscrowIsEmpty = new(nameof(HacHongEndedRoundEscrowIsEmpty));

    /// <summary>A live Hắc Hồng round's escrow, its bets and its positions hold the same stakes.</summary>
    public static readonly ReconciliationCheck HacHongLiveRoundEscrowHoldsItsBets = new(nameof(HacHongLiveRoundEscrowHoldsItsBets));

    /// <summary>Every Hắc Hồng position's stake is the sum of its player's bets, and no bet is without its position.</summary>
    public static readonly ReconciliationCheck HacHongPositionsEqualTheirBets = new(nameof(HacHongPositionsEqualTheirBets));

    /// <summary>
    /// The ledger moved each player of a Hắc Hồng round as its rows say: debited all they staked; credited what the round stored for them (a
    /// settled round its return, a refunded one the stake). A pop's share is the jackpot's own transaction, not the round's. And the other way:
    /// a round's transaction moves no account but its players' main accounts, its own escrow and the house's capital, and names a round.
    /// </summary>
    public static readonly ReconciliationCheck HacHongRoundPaidEachPlayerItsReturn = new(nameof(HacHongRoundPaidEachPlayerItsReturn));

    /// <summary>
    /// A popped Hắc Hồng jackpot shared every player that bet its entry, each with all it staked there, and no one else
    /// (docs/THIET-KE-HU.md §5; as <see cref="TamHoaPopSharedEveryWalletOnItsGate"/>) — read while its round is recent. The subject is the pop.
    /// </summary>
    public static readonly ReconciliationCheck HacHongPopSharedEveryWalletOnItsEntry = new(nameof(HacHongPopSharedEveryWalletOnItsEntry));

    /// <summary>
    /// 🔴 A popped Hắc Hồng round shows a straight flush of the suit that was popped, and carries the pop's mark (result_source 4): the entry
    /// the pool pays (5 bích, 6 nhép, 7 rô, 8 cơ) and the entry the round pays are one (docs/cong/go88/HOP-DONG-HAC-HONG.md §8.4).
    /// </summary>
    public static readonly ReconciliationCheck HacHongPoppedRoundShowsItsSuitsStraightFlush = new(nameof(HacHongPoppedRoundShowsItsSuitsStraightFlush));

    /// <summary>
    /// 🔴 A settled Hắc Hồng round of the draw (result_source 1) shows the cards its hash was made of:
    /// '#&lt;counter&gt;{&lt;c1,c2,c3&gt;}&lt;key&gt;' hashes to the md5 its open published (docs/cong/go88/HOP-DONG-HAC-HONG.md §7). A round a
    /// lever chose is skipped by its mark alone (result_source 2, 3, 4), never by the cards it shows: a steered round without its mark is reported.
    /// </summary>
    public static readonly ReconciliationCheck HacHongRoundOfTheDrawKeepsItsCommitment = new(nameof(HacHongRoundOfTheDrawKeepsItsCommitment));

    /// <summary>No Hắc Hồng round is still live past its settlement time and the grace: its stakes would sit in its escrow.</summary>
    public static readonly ReconciliationCheck HacHongGameKeepsItsSchedule = new(nameof(HacHongGameKeepsItsSchedule), isOperational: true);

    /// <summary>
    /// What each player of a Hắc Hồng round settled lately stores as its return is what the game's rules give for its bets and the three cards
    /// the round showed: the other checks compare the money with the stored returns; only this one says whether those returns are the cards'.
    /// </summary>
    public static readonly ReconciliationCheck HacHongRoundGotWhatItsCardsSay = new(nameof(HacHongRoundGotWhatItsCardsSay));

    /// <summary>A Long Tu round settled or refunded has emptied its escrow (docs/cong/go88/HOP-DONG-LONG-TU.md §8.2).</summary>
    public static readonly ReconciliationCheck LongTuEndedRoundEscrowIsEmpty = new(nameof(LongTuEndedRoundEscrowIsEmpty));

    /// <summary>A live Long Tu round's escrow, its bets and its positions hold the same stakes.</summary>
    public static readonly ReconciliationCheck LongTuLiveRoundEscrowHoldsItsBets = new(nameof(LongTuLiveRoundEscrowHoldsItsBets));

    /// <summary>Every Long Tu position's stake is the sum of its player's bets, and no bet is without its position.</summary>
    public static readonly ReconciliationCheck LongTuPositionsEqualTheirBets = new(nameof(LongTuPositionsEqualTheirBets));

    /// <summary>
    /// The ledger moved each player of a Long Tu round as its rows say: debited all they staked; credited what the round stored for them (a
    /// settled round its return, a refunded one the stake). And the other way: a round's transaction moves no account but its players' main
    /// accounts, its own escrow and the house's capital, and names a round.
    /// </summary>
    public static readonly ReconciliationCheck LongTuRoundPaidEachPlayerItsReturn = new(nameof(LongTuRoundPaidEachPlayerItsReturn));

    /// <summary>
    /// 🔴 A settled Long Tu round of the deal (result_source 1) shows the cards its hash was made of:
    /// '#&lt;counter&gt;{&lt;blue codes&gt;|&lt;red codes&gt;}&lt;key&gt;' hashes to the md5 its open published
    /// (docs/cong/go88/HOP-DONG-LONG-TU.md §7). A round a lever chose is skipped by its mark alone (result_source 2, 3), never by the cards
    /// it shows: a steered round without its mark is reported.
    /// </summary>
    public static readonly ReconciliationCheck LongTuRoundOfTheDrawKeepsItsCommitment = new(nameof(LongTuRoundOfTheDrawKeepsItsCommitment));

    /// <summary>
    /// 🔴 A settled Long Tu round shows eight cards of one deck, KEEPS THE THREE A SIDE IT DEALT — a lever may swap the fourth alone,
    /// because the first three were face up and the turns were priced off them — and calls the winner its cards give.
    /// </summary>
    public static readonly ReconciliationCheck LongTuRoundShowsTheCardsItWasDealt = new(nameof(LongTuRoundShowsTheCardsItWasDealt));

    /// <summary>No Long Tu round is still live past its settlement time and the grace: its stakes would sit in its escrow.</summary>
    public static readonly ReconciliationCheck LongTuGameKeepsItsSchedule = new(nameof(LongTuGameKeepsItsSchedule), isOperational: true);

    /// <summary>
    /// What each player of a Long Tu round settled lately stores as its return is what the game's rules give for its bets, the quote each
    /// was taken at and the winner the round showed: the other checks compare the money with the stored returns; only this one says whether
    /// those returns are the result's.
    /// </summary>
    public static readonly ReconciliationCheck LongTuRoundGotWhatItsResultSays = new(nameof(LongTuRoundGotWhatItsResultSays));

    /// <summary>
    /// 🔴 Every cell of a Long Tu round settled lately is quoted at what the board in front of it is worth — the quotes counted again from
    /// the cards the round shows (Games.LongTu.Odds) — and every bet of it was taken at its cell's quote. Long Tu prices each cell off its
    /// board instead of paying a fixed table, so this is what holds the price a bet was paid at to something nobody chose.
    /// </summary>
    public static readonly ReconciliationCheck LongTuCellsArePricedOffTheirBoard = new(nameof(LongTuCellsArePricedOffTheirBoard));

    /// <summary>A Russian Roulette round settled or refunded has emptied its escrow (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §8.2).</summary>
    public static readonly ReconciliationCheck RussianRouletteEndedRoundEscrowIsEmpty = new(nameof(RussianRouletteEndedRoundEscrowIsEmpty));

    /// <summary>A live Russian Roulette round's escrow, its bets and its positions hold the same stakes.</summary>
    public static readonly ReconciliationCheck RussianRouletteLiveRoundEscrowHoldsItsBets = new(nameof(RussianRouletteLiveRoundEscrowHoldsItsBets));

    /// <summary>Every Russian Roulette position's stake is the sum of its player's bets, and no bet is without its position.</summary>
    public static readonly ReconciliationCheck RussianRoulettePositionsEqualTheirBets = new(nameof(RussianRoulettePositionsEqualTheirBets));

    /// <summary>
    /// The ledger moved each player of a Russian Roulette round as its rows say: debited all they staked; credited what the round stored for
    /// them (a settled round its return, a refunded one the stake). A pop's share is the jackpot's own transaction, not the round's. And the
    /// other way: a round's transaction moves no account but its players' main accounts, its own escrow and the house's capital, and names a
    /// round.
    /// </summary>
    public static readonly ReconciliationCheck RussianRouletteRoundPaidEachPlayerItsReturn = new(nameof(RussianRouletteRoundPaidEachPlayerItsReturn));

    /// <summary>
    /// A popped Russian Roulette jackpot shared every player that bet its chamber, each with all it staked there, and no one else
    /// (docs/THIET-KE-HU.md §5; as <see cref="TamHoaPopSharedEveryWalletOnItsGate"/>) — read while its round is recent. The subject is the pop.
    /// </summary>
    public static readonly ReconciliationCheck RussianRoulettePopSharedEveryWalletOnItsChamber = new(nameof(RussianRoulettePopSharedEveryWalletOnItsChamber));

    /// <summary>
    /// 🔴 A settled Russian Roulette round of the draw (result_source 1) shows the outcome its hash was made of:
    /// '#&lt;counter&gt;:___[RED|GREEN - Viên đạn &lt;chamber&gt;]___[&lt;key&gt;]' hashes to the md5 its open published
    /// (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §7). A round a lever chose is skipped by its mark alone (result_source 2, 3, 4), never by the
    /// outcome it shows: a steered round without its mark is reported.
    /// </summary>
    public static readonly ReconciliationCheck RussianRouletteRoundOfTheDrawKeepsItsCommitment = new(nameof(RussianRouletteRoundOfTheDrawKeepsItsCommitment));

    /// <summary>No Russian Roulette round is still live past its settlement time and the grace: its stakes would sit in its escrow.</summary>
    public static readonly ReconciliationCheck RussianRouletteGameKeepsItsSchedule = new(nameof(RussianRouletteGameKeepsItsSchedule), isOperational: true);

    /// <summary>
    /// What each player of a Russian Roulette round settled lately stores as its return is what the game's rules give for its bets and the
    /// outcome the round showed (twice the stake on the colour left standing, six times the stake on the live chamber): the other checks
    /// compare the money with the stored returns; only this one says whether those returns are the outcome's.
    /// </summary>
    public static readonly ReconciliationCheck RussianRouletteRoundGotWhatItsResultSays = new(nameof(RussianRouletteRoundGotWhatItsResultSays));

    // Đào Vàng (docs/cong/go88/HOP-DONG-DAO-VANG.md §8): one player's session, its own escrow, no round and no table.

    /// <summary>An open Đào Vàng session's escrow holds exactly its stake: the money is there the whole time the board is being broken.</summary>
    public static readonly ReconciliationCheck DaoVangOpenEscrowHoldsTheStake = new(nameof(DaoVangOpenEscrowHoldsTheStake));

    /// <summary>A Đào Vàng session that was taken or blown has emptied its escrow.</summary>
    public static readonly ReconciliationCheck DaoVangEndedEscrowIsEmpty = new(nameof(DaoVangEndedEscrowIsEmpty));

    /// <summary>The ledger moved each Đào Vàng player as the session says: the stake out, and what a session taken paid back in.</summary>
    public static readonly ReconciliationCheck DaoVangMainMovedAsTheSessionSays = new(nameof(DaoVangMainMovedAsTheSessionSays));

    /// <summary>What a Đào Vàng session holds is its stake at the factor of the gold it broke, from the one paytable the player was shown.</summary>
    public static readonly ReconciliationCheck DaoVangHeldIsTheTablesFactor = new(nameof(DaoVangHeldIsTheTablesFactor));

    /// <summary>A Đào Vàng session whose clock ran out is taken within seconds, from any host: one this late means no host is sweeping.</summary>
    public static readonly ReconciliationCheck DaoVangNoSessionIsLeftBehind = new(nameof(DaoVangNoSessionIsLeftBehind), isOperational: true);

    /// <summary>A Xì Dách round settled, ended with no main stake or refunded has emptied its escrow (docs/THIET-KE-XI-HOANG-GIA.md §9).</summary>
    public static readonly ReconciliationCheck XiDachEndedRoundEscrowIsEmpty = new(nameof(XiDachEndedRoundEscrowIsEmpty));

    /// <summary>A live Xì Dách round's escrow, its bets and its positions hold the same stakes.</summary>
    public static readonly ReconciliationCheck XiDachLiveRoundEscrowHoldsItsStakes = new(nameof(XiDachLiveRoundEscrowHoldsItsStakes));

    /// <summary>Every Xì Dách position's stake is the sum of its player's bets, and no bet is without its position.</summary>
    public static readonly ReconciliationCheck XiDachPositionsEqualTheirBets = new(nameof(XiDachPositionsEqualTheirBets));

    /// <summary>
    /// The ledger moved each player of a Xì Dách round as its row says: debited its stake — and, settled, what a double loss asked beyond what
    /// came back — credited what came back beyond that; refunded, its stake; live, nothing.
    /// </summary>
    public static readonly ReconciliationCheck XiDachRoundPaidEachPlayerItsNet = new(nameof(XiDachRoundPaidEachPlayerItsNet));

    /// <summary>No Xì Dách round is still live past its next step and the grace: its stakes would sit in its escrow.</summary>
    public static readonly ReconciliationCheck XiDachGameKeepsItsSchedule = new(nameof(XiDachGameKeepsItsSchedule), isOperational: true);

    /// <summary>
    /// What each player of a Xì Dách round settled lately stores — what came back, what a double loss asked on top — is what the rules give for its
    /// stored cards and bets, its dealer's turn played again from the stored cards: only this check says whether the stored results are the cards'.
    /// </summary>
    public static readonly ReconciliationCheck XiDachRoundGotWhatItsCardsSay = new(nameof(XiDachRoundGotWhatItsCardsSay));

    /// <summary>
    /// A Xì Dách position whose double loss was paid short (extra_paid &lt; extra_due) left its player's wallet at 0: the settlement took what there was
    /// (docs/THIET-KE-XI-HOANG-GIA.md §6 M7, §9).
    /// </summary>
    public static readonly ReconciliationCheck XiDachShortDoubleLossLeftTheWalletEmpty = new(nameof(XiDachShortDoubleLossLeftTheWalletEmpty));

    /// <summary>
    /// A Xì Dách guest stakes nothing (docs/THIET-KE-XI-HOANG-GIA.md §19): no crowd name holds a position or a bet, no guest of a round stakes in it, and
    /// every hand dealt is a position's or a guest's.
    /// </summary>
    public static readonly ReconciliationCheck XiDachGuestsStakeNothing = new(nameof(XiDachGuestsStakeNothing));

    /// <summary>
    /// Each step of a cc30 slot session that moved money did it in its own transaction (key cc30slot:session:version), exactly as its
    /// row says on the main account and on its game's pools of its bet level, and on no other account but the house; a step that
    /// moved nothing has no transaction (docs/THIET-KE-SLOT-CC30.md §5, §10).
    /// </summary>
    public static readonly ReconciliationCheck Cc30SlotStepMovedAsItSays = new(nameof(Cc30SlotStepMovedAsItSays));

    /// <summary>Every ledger transaction that names a cc30 slot session is one of its steps'.</summary>
    public static readonly ReconciliationCheck Cc30SlotSessionHasOnlyItsSteps = new(nameof(Cc30SlotSessionHasOnlyItsSteps));

    /// <summary>A cc30 slot session's steps are its versions 1 to the one it stands at, all its player's, and paid what it says it won.</summary>
    public static readonly ReconciliationCheck Cc30SlotStepsLeadToTheSession = new(nameof(Cc30SlotStepsLeadToTheSession));

    /// <summary>A cc30 slot pool moves only with the steps of its game's sessions at its bet level.</summary>
    public static readonly ReconciliationCheck Cc30SlotPoolMovesOnlyWithItsSessions = new(nameof(Cc30SlotPoolMovesOnlyWithItsSessions));

    /// <summary>Every cc30 slot pool that was written holds its seed at the least.</summary>
    public static readonly ReconciliationCheck Cc30SlotPoolHoldsItsSeed = new(nameof(Cc30SlotPoolHoldsItsSeed));

    /// <summary>
    /// Each pool a cc30 slot step moved moved by its own tier: its share of a paid spin on top of what it held (brought to its seed), or,
    /// popped, back to its seed after paying all it held — read on the pool's own entry, which the step's sums cannot see.
    /// </summary>
    public static readonly ReconciliationCheck Cc30SlotPoolMovedByItsTier = new(nameof(Cc30SlotPoolMovedByItsTier));
    /// <summary>A Bắn Cá session's escrow holds what its sums say while it is open (buy-in and top-ups, less the bullets charged, plus the catches and refunds), nothing once it is closed (docs/THIET-KE-BAN-CA.md §13).</summary>
    public static readonly ReconciliationCheck BanCaEscrowHoldsWhatTheSessionSays = new(nameof(BanCaEscrowHoldsWhatTheSessionSays));

    /// <summary>
    /// Each Bắn Cá batch moved what its row says in its own transaction - escrow against house, no other account - and one whose money nets to nothing has none;
    /// in a room of the gods each of its jackpots took of its bullets' share no more than that, and less only when full (V605).
    /// </summary>
    public static readonly ReconciliationCheck BanCaBatchMovedAsItSays = new(nameof(BanCaBatchMovedAsItSays));

    /// <summary>A Bắn Cá session moved its player's main account by its buy-in and top-ups out and what its close paid back in.</summary>
    public static readonly ReconciliationCheck BanCaMainMovedAsTheSessionSays = new(nameof(BanCaMainMovedAsTheSessionSays));

    /// <summary>Every ledger transaction that names a Bắn Cá session is its buy-in, one of its top-ups, one of its batches or its close.</summary>
    public static readonly ReconciliationCheck BanCaSessionHasOnlyItsTransactions = new(nameof(BanCaSessionHasOnlyItsTransactions));

    /// <summary>Each Bắn Cá bullet goes one way, once - missed, caught or refunded - no earlier than its charge; flying only while its session is open; caught exactly when it has its catch.</summary>
    public static readonly ReconciliationCheck BanCaBulletGoesOneWay = new(nameof(BanCaBulletGoesOneWay));

    /// <summary>A Bắn Cá session's batches are its numbers 1 to the one it stands at, and they, its bullets and its catches sum to what it says it staked, won and refunded.</summary>
    public static readonly ReconciliationCheck BanCaBatchesLeadToTheSession = new(nameof(BanCaBatchesLeadToTheSession));

    /// <summary>A Bắn Cá laser fired paid its beam's fish worth exactly what it spent, all in the batch that fired it; one held or expired paid none.</summary>
    public static readonly ReconciliationCheck BanCaLaserPaidWithinItsBudget = new(nameof(BanCaLaserPaidWithinItsBudget));

    /// <summary>What a Bắn Cá catch took along came with a special fish that takes fish along, of the kinds it takes and no more than its rule allows.</summary>
    public static readonly ReconciliationCheck BanCaAlongComesWithItsFeature = new(nameof(BanCaAlongComesWithItsFeature));

    /// <summary>A Bắn Cá pop is of its desk's room and paid what its jackpot held before its batch — its room's one, or its god's (V605); the dragon's came with the six balls of its visit (docs/THIET-KE-BAN-CA.md §10.1).</summary>
    public static readonly ReconciliationCheck BanCaPopPaidWhatItsJackpotHeld = new(nameof(BanCaPopPaidWhatItsJackpotHeld));

    /// <summary>A Bắn Cá room's jackpot moves only by its seed and the batches of the sessions at its room's desks.</summary>
    public static readonly ReconciliationCheck BanCaJackpotMovesOnlyWithItsRoom = new(nameof(BanCaJackpotMovesOnlyWithItsRoom));

    /// <summary>A Bắn Cá room's jackpot, once written, holds its seed at the least; a god's never went above where it is full (V605).</summary>
    public static readonly ReconciliationCheck BanCaJackpotHoldsItsSeed = new(nameof(BanCaJackpotHoldsItsSeed));

    /// <summary>The Bắn Cá golden frog's roar killed plain fish only, worth at most its budget.</summary>
    public static readonly ReconciliationCheck BanCaRoarKilledWithinItsWorth = new(nameof(BanCaRoarKilledWithinItsWorth));

    /// <summary>A Bắn Cá frog gun was granted by its session's frog pop, at its room's lowest bullet and the gun's bullets, and fired what its shots say, in its time; live only while its session is open.</summary>
    public static readonly ReconciliationCheck BanCaCannonFiresWhatItWasGranted = new(nameof(BanCaCannonFiresWhatItWasGranted));

    /// <summary>Each Bắn Cá free bullet goes one way, once - missed, caught or dropped; flying only while its session is open; caught exactly when it has its catch, a plain fish.</summary>
    public static readonly ReconciliationCheck BanCaCannonShotGoesOneWay = new(nameof(BanCaCannonShotGoesOneWay));

    /// <summary>A Bắn Cá Trấn Hải Thần only at a desk of a version that has it: each piece of its armour once, in its order, within its row's stage; caught (its gem, by a bullet) only with its row so (docs/THIET-KE-BAN-CA.md §2.8).</summary>
    public static readonly ReconciliationCheck BanCaMiniBossBrokeInOrder = new(nameof(BanCaMiniBossBrokeInOrder));

    /// <summary>A Bắn Cá lucky fish only of a version and room whose world draws them, a plain fish of it, caught by a bullet or a laser's beam - never taken along (docs/THIET-KE-BAN-CA.md §2.8).</summary>
    public static readonly ReconciliationCheck BanCaLuckyFishOfItsVersion = new(nameof(BanCaLuckyFishOfItsVersion));

    /// <summary>A Bắn Cá item of the golden god only at a desk of a room of the gods, Hải Thần's room 4 (docs/THIET-KE-BAN-CA.md §2.9, V605).</summary>
    public static readonly ReconciliationCheck BanCaGodItemOfItsRoom = new(nameof(BanCaGodItemOfItsRoom));

    // Plinko 608 (docs/cong/go88/HOP-DONG-PLINKO.md §8): a spin writes its row and its one ledger transaction together, so each is
    // the other's check, and the "Thử Vận May" meter is spent by the tries alone.

    /// <summary>
    /// A Plinko spin moved exactly what its row says on each of the three accounts: the player's main, the jackpot of its bet level and the
    /// house's capital. A spin with no transaction at all is one that says it moved money and did not.
    /// </summary>
    public static readonly ReconciliationCheck PlinkoSpinMovedWhatItSays = new(nameof(PlinkoSpinMovedWhatItSays));

    /// <summary>What a Plinko spin's row says it won is what its bins, its lucky wheel and its mini game pay at its bet level, by the game's own rules.</summary>
    public static readonly ReconciliationCheck PlinkoSpinWonWhatItsBallsPay = new(nameof(PlinkoSpinWonWhatItsBallsPay));

    /// <summary>A Plinko jackpot holds what its spins left in it, the compacted ones' by what the compactions recorded.</summary>
    public static readonly ReconciliationCheck PlinkoJackpotHoldsWhatItsSpinsLeft = new(nameof(PlinkoJackpotHoldsWhatItsSpinsLeft));

    /// <summary>Only a Plinko spin moves a Plinko jackpot: a transaction of its account naming anything else came through some other door.</summary>
    public static readonly ReconciliationCheck PlinkoJackpotMovesOnlyWithASpin = new(nameof(PlinkoJackpotMovesOnlyWithASpin));

    /// <summary>What a player sees is what a pop pays: a Plinko jackpot that has had its first spin holds its seed at the least, and a pop left it at exactly its seed.</summary>
    public static readonly ReconciliationCheck PlinkoJackpotHoldsItsSeed = new(nameof(PlinkoJackpotHoldsItsSeed));

    /// <summary>
    /// A Plinko "Thử Vận May" won exactly when it opened a mini game, and the mini game it opened bet nothing, dropped no balls of its own
    /// and belongs to the player and bet level that pressed.
    /// </summary>
    public static readonly ReconciliationCheck PlinkoTryOpenedWhatItWon = new(nameof(PlinkoTryOpenedWhatItWon));

    // The live games' ONE money layer (docs/THIET-KE-LIVE.md §5.9; "Livestream", for "LiveRound" already says "a round not ended").

    /// <summary>A live round of ours settled or refunded has emptied its escrow.</summary>
    public static readonly ReconciliationCheck LivestreamEndedRoundEscrowIsEmpty = new(nameof(LivestreamEndedRoundEscrowIsEmpty));

    /// <summary>A live round of ours not ended holds its stakes three times over: its escrow, its bets and its positions agree.</summary>
    public static readonly ReconciliationCheck LivestreamOpenRoundEscrowHoldsItsBets = new(nameof(LivestreamOpenRoundEscrowHoldsItsBets));

    /// <summary>The ledger moved each player of a live round as its rows say: debited the stake, credited the return of a settled round, the stake of a refunded one.</summary>
    public static readonly ReconciliationCheck LivestreamRoundPaidEachPlayerItsReturn = new(nameof(LivestreamRoundPaidEachPlayerItsReturn));

    /// <summary>Every live round settled within the window, settled AGAIN by its game's rules from its stored result and bets, gives every player what was stored.</summary>
    public static readonly ReconciliationCheck LivestreamRoundPaidAsItsResultSays = new(nameof(LivestreamRoundPaidAsItsResultSays));

    /// <summary>
    /// A settled live round of ours was settled on its Dealer round's result, the one the mirror holds, recorded at or after our close (one
    /// recorded before it is voided, never paid).
    /// </summary>
    public static readonly ReconciliationCheck LivestreamRoundSettledOnTheDealersResult = new(nameof(LivestreamRoundSettledOnTheDealersResult));

    /// <summary>
    /// A live round's rake is the rake account's: what its positions took is what its transactions credited the rake account, and none
    /// of them takes from it (docs/THIET-KE-LIVE.md §5.9; review of C2.6).
    /// </summary>
    public static readonly ReconciliationCheck LivestreamRoundRakeIsBooked = new(nameof(LivestreamRoundRakeIsBooked));

    /// <summary>A live round's ledger transactions are its bets, its settlement or its void, and move only its escrow, its players' main accounts and the house.</summary>
    public static readonly ReconciliationCheck LivestreamRoundMovesOnlyItsOwn = new(nameof(LivestreamRoundMovesOnlyItsOwn));

    /// <summary>Every live bet was placed before its round's close and before its Dealer's result was recorded.</summary>
    public static readonly ReconciliationCheck LivestreamBetsTakenWhileOpen = new(nameof(LivestreamBetsTakenWhileOpen));

    /// <summary>No live round of ours stands where no driver left it: open past its close, or not ended long after it.</summary>
    public static readonly ReconciliationCheck LivestreamGameKeepsItsSchedule = new(nameof(LivestreamGameKeepsItsSchedule), isOperational: true);

    /// <summary>
    /// The live tips account moves only in tips: every entry on it is a transfer of two entries referenced as a live tip, crediting it what
    /// a player's main account pays (docs/THIET-KE-LIVE.md §5.13).
    /// </summary>
    public static readonly ReconciliationCheck LivestreamTipAccountMovesOnlyByTips = new(nameof(LivestreamTipAccountMovesOnlyByTips));

    /// <summary>
    /// Every transaction referenced as a live tip is its <c>game.live_tip</c> row exactly — the tipper's own main account pays the tip's
    /// amount to the live tips account — and every tip row has its transaction.
    /// </summary>
    public static readonly ReconciliationCheck LivestreamTipMovedWhatItsTipSays = new(nameof(LivestreamTipMovedWhatItsTipSays));

    /// <summary>
    /// Every transaction referenced as a live jackpot pop is the one transfer of a pop that paid — the house's capital pays what the pop
    /// says, each player's share goes into that player's main account, nothing else — and every pop that paid has it (§5.14).
    /// </summary>
    public static readonly ReconciliationCheck LivestreamJackpotPopPaidItsShares = new(nameof(LivestreamJackpotPopPaidItsShares));

    /// <summary>
    /// Every live jackpot pop shared adds up to its jackpot exactly, each share its stake's part floored or one more, its players' shares to
    /// what it paid; a pop not shared has no share.
    /// </summary>
    public static readonly ReconciliationCheck LivestreamJackpotSharedAsItsAmountSays = new(nameof(LivestreamJackpotSharedAsItsAmountSays));

    /// <summary>
    /// Every live jackpot pop shared stands on its round as the round stands — closed or settled, never voided, marked paid exactly when
    /// the pop paid — and, while the round's bets are kept, gives its players exactly their bets on the popped gates; every round marked
    /// paid has a pop that paid.
    /// </summary>
    public static readonly ReconciliationCheck LivestreamJackpotSharesAreItsRoundsBets = new(nameof(LivestreamJackpotSharesAreItsRoundsBets));

    /// <summary>
    /// Every live jackpot pop — our table's, or one of Sunwin's recorded for the history — stands on a Dealer round Sunwin itself popped
    /// (<c>is_jackpot</c>): the games' rules say which gates, never whether (live-core-8).
    /// </summary>
    public static readonly ReconciliationCheck LivestreamJackpotOnSunwinsWord = new(nameof(LivestreamJackpotOnSunwinsWord));

    /// <summary>
    /// Every round of a jackpot game ended within the window, its jackpot known, has a pop exactly when its rules say the Dealer's result
    /// and jackpot result pop, on exactly those gates.
    /// </summary>
    public static readonly ReconciliationCheck LivestreamJackpotPoppedAsItsRulesSay = new(nameof(LivestreamJackpotPoppedAsItsRulesSay));

    /// <summary>
    /// A pop of a live table's jackpot (2305, 2306; docs/THIET-KE-HU.md §13.10), the portal's own or its source's, stands on its round: the round is
    /// marked paid a jackpot exactly when the pop shared a player — not one of the source's shared once the round had settled —, and is then closed
    /// or settled, never refunded; and, while the round's bets are kept, the pop shared every player that bet its gate, each with all it staked
    /// there, and no one else. Its money is the shared jackpot's to check
    /// (<see cref="JackpotPopPaidItsRealPlayers"/>). The subject is the pop.
    /// </summary>
    public static readonly ReconciliationCheck LivePortalPopSharedEveryWalletOnItsGate = new(nameof(LivePortalPopSharedEveryWalletOnItsGate));

    /// <summary>
    /// A pop of a live table's source (V812, V813) on a round of ours it is shared at came to something, once: a player who bet its gate has it
    /// shared, or a reason why not that the round bears out; and every pop shared of a source is one the source told, on that round and gate.
    /// How the shares were reckoned and paid is the shared jackpot's to check. The subject is the source's round.
    /// </summary>
    public static readonly ReconciliationCheck LiveSourcePopCameToSomething = new(nameof(LiveSourcePopCameToSomething));

    /// <summary>
    /// Every slot day built while its spins and sessions are still raw (report.slot_day, V472) holds what they add up to — played, put
    /// in, paid, popped, and its gambles — counted with the check's own SQL, once nothing of the day moved after its build
    /// (docs/THIET-KE-ADMIN-SLOT.md §6).
    /// </summary>
    public static readonly ReconciliationCheck SlotDayMatchesItsRawRows = new(nameof(SlotDayMatchesItsRawRows));

    /// <summary>
    /// Every transaction referenced as a money adjustment (V475, V476) is one its order calls for, by its key's role — the coin issue of a
    /// done order (coin_issuance and the player's main account, the amount, the balance the order says; or a withdrawal request's hold out
    /// of circulation), a withdrawal request's hold, a refused one's return — and every order has the transactions it calls for
    /// (docs/THIET-KE-NAP-RUT.md §2, §4).
    /// </summary>
    public static readonly ReconciliationCheck MoneyAdjustmentMovedAsItsOrderSays = new(nameof(MoneyAdjustmentMovedAsItsOrderSays));

    /// <summary>
    /// Every withdrawal request's hold (account kind 91, V476) holds the request's amount while it waits and nothing once it ended, belongs
    /// to a withdrawal request, and moves only in its own request's transactions.
    /// </summary>
    public static readonly ReconciliationCheck MoneyRequestHoldHoldsItsRequest = new(nameof(MoneyRequestHoldHoldsItsRequest));

    /// <summary>
    /// Every transaction referenced as a giftcode (36, V520) is the coin issue of one use of that code — its key giftcode:&lt;code&gt;:&lt;player&gt;,
    /// exactly the use's amount from coin_issuance into the main account of the use's own player, a person — and every use has it
    /// (docs/THIET-KE-GIFTCODE.md §9).
    /// </summary>
    public static readonly ReconciliationCheck GiftcodePaidAsItsRedemptionSays = new(nameof(GiftcodePaidAsItsRedemptionSays));

    /// <summary>A giftcode campaign's counters (used, paid) and a code's count are its uses: they move only with a use, in its transaction.</summary>
    public static readonly ReconciliationCheck GiftcodeCountersAreItsRedemptions = new(nameof(GiftcodeCountersAreItsRedemptions));

    /// <summary>
    /// A giftcode campaign's uses stay within it: its uses and its codes' uses, its budget, its codes a player, its amounts, persons only,
    /// a personal code by its own account.
    /// </summary>
    public static readonly ReconciliationCheck GiftcodeWithinItsLimits = new(nameof(GiftcodeWithinItsLimits));

    /// <summary>
    /// Every transaction referenced as a quest's reward (41, V775) pays one claim of that quest — its key quest:&lt;player&gt;:&lt;code&gt;:&lt;period&gt;,
    /// exactly the claim's amount from the promotion budget into the main account of the claim's own player, a person — and every claim has it
    /// (docs/cong/go88/HOP-DONG-DANG-NHAP.md §4.8).
    /// </summary>
    public static readonly ReconciliationCheck QuestRewardPaidAsItsClaimSays = new(nameof(QuestRewardPaidAsItsClaimSays));

    /// <summary>
    /// Every transaction referenced as a promo budget move (42, V775) is the coin issue of that move, done — its key promo-budget-move:&lt;id&gt;,
    /// exactly the move's amount between coin_issuance and the promotion budget — and every move done has it.
    /// </summary>
    public static readonly ReconciliationCheck PromoBudgetMovedAsItsMoveSays = new(nameof(PromoBudgetMovedAsItsMoveSays));

    /// <summary>The promotion budget (account kind 50) moves by a quest's reward (41) or a promo budget move (42), and by nothing else.</summary>
    public static readonly ReconciliationCheck PromoBudgetMovesOnlyByQuestsAndMoves = new(nameof(PromoBudgetMovesOnlyByQuestsAndMoves));

    /// <summary>
    /// Every rolled-up day counts its table-stack rounds (V505): it has its row in report.rollup_supplement, written with the rows
    /// report.supplement_day added — in the transaction that rolled it up, or after it for a day the release before V505 rolled up
    /// (StatisticsSupplement). A day without it lacks them in report.player_day, and none of its card tables may be compacted
    /// (docs/THIET-KE-P7B-BAN-BAI.md). The subject is null: a day.
    /// </summary>
    public static readonly ReconciliationCheck RolledUpDayHasItsTableStacks = new(nameof(RolledUpDayHasItsTableStacks));

    /// <summary>
    /// What the compactions recorded leaving and reaching a player's table stack for a game nets to zero (V505): a card table is
    /// compacted closed and whole, every sitting at it paying back every chip its buy-ins and its rounds left on the stack
    /// (docs/THIET-KE-P7B-BAN-BAI.md). The subject is the player.
    /// </summary>
    public static readonly ReconciliationCheck CompactedTableStacksNetToZero = new(nameof(CompactedTableStacksNetToZero));

    /// <summary>
    /// A popped Tài Xỉu jackpot shared every real player (kind 1) whose bets on its side matched something, with exactly what they
    /// matched, marked a wallet; no share of anyone else is marked a wallet, and no real player is shown as a name
    /// (docs/THIET-KE-HU.md §13.8) — read while the round's bets are kept. The subject is the pop.
    /// </summary>
    public static readonly ReconciliationCheck TaiXiuPopSharedEveryRealPlayerOnItsSide = new(nameof(TaiXiuPopSharedEveryRealPlayerOnItsSide));

    /// <summary>
    /// A jackpot popped by the game's rule (game.jackpot_pop.origin 2, V772; no round pops so since 2026-12-26) is Tài Xỉu 100's, and
    /// its round's dice with the bets its session detail lists on each side (CrowdDisplay.RowsOnEachSide) pop exactly its side by the rule
    /// (TaiXiuClassicJackpotRule.GateByRule: 1-1-1 with Xỉu's bets even, 6-6-6 with Tài's; docs/THIET-KE-HU.md §13.8) — read for the
    /// pops decided within the house-banked games' window, while their round's bets are kept. Xóc Đĩa 2009's pops by its rule are held by
    /// <see cref="XocDiaSlotShowsItsPop"/>, not here. The subject is the pop.
    /// </summary>
    public static readonly ReconciliationCheck TaiXiuRulePopMatchesItsRound = new(nameof(TaiXiuRulePopMatchesItsRound));

    /// <summary>
    /// A live round of a house-banked game (game.house_fund, V581: Tài Xỉu MD5) holds in its escrow its bets AND its reserve — what its
    /// winners could take above the stakes, moved there from the house's capital by its bet batches (from the game's fund before V770).
    /// The subject is the round.
    /// </summary>
    public static readonly ReconciliationCheck HouseFundRoundEscrowHoldsItsReserve = new(nameof(HouseFundRoundEscrowHoldsItsReserve));

    /// <summary>
    /// A Tài Xỉu MD5 round's book is its bets': each side's return the sum of ⌊1.98 × stake⌋ of its bets, the reserve
    /// max(0, max(Tài, Xỉu) − stakes) — recomputed here, not taken from the game. The subject is the round.
    /// </summary>
    public static readonly ReconciliationCheck Md5BookIsItsBets = new(nameof(Md5BookIsItsBets));

    /// <summary>
    /// Every position of a Tài Xỉu MD5 round with dice holds what those dice return: no refund, no rake, a payout of ⌊1.98 × stake⌋ of
    /// each of its bets on the side they win, nothing for the others. The subject is the round.
    /// </summary>
    public static readonly ReconciliationCheck Md5PayoutFollowsItsDice = new(nameof(Md5PayoutFollowsItsDice));

    /// <summary>
    /// Every round of a house-banked game has its commitment, of the same game and session, and every commitment is of a round of its
    /// game and session, of a house-banked game. What keeps the balanced game's checks from being skipped for a game wrongly marked
    /// house-banked: its rounds have no commitment. The subject is the round.
    /// </summary>
    public static readonly ReconciliationCheck Md5RoundHasItsCommitment = new(nameof(Md5RoundHasItsCommitment));

    /// <summary>
    /// What the house's capital moved in each of a house-banked game's rounds' transactions is what the round's state calls for: −reserve
    /// while live, nothing once refunded, the stakes less the payouts once settled (the owner, 2026-12-17: the house pays out of its
    /// capital; the name is of before V770, when the game's fund did). The subject is the round.
    /// </summary>
    public static readonly ReconciliationCheck HouseFundRoundNetsItsOutcome = new(nameof(HouseFundRoundNetsItsOutcome));

    /// <summary>
    /// A house fund moves only with its moves done (game.house_fund_move: one transfer of the move's amount between the house's capital
    /// and the fund) — never with a round any more, since the house pays out of its capital (V770; the name is of before, when its rounds
    /// moved it); every move done has that transfer and no other move has one; every fund is an account of kind 75 its game owns, and
    /// every such account a fund. The subject is the transaction, the move, the account or the game.
    /// </summary>
    public static readonly ReconciliationCheck HouseFundMovesOnlyWithItsRoundsAndMoves = new(nameof(HouseFundMovesOnlyWithItsRoundsAndMoves));

    /// <summary>
    /// P7b records nothing of a house fund (ledger.compaction_account, V581's ledger.compact_rounds): a batch takes a fund's entries only
    /// with the rounds that moved it, and since V770 no round moves a fund — the house pays out of its capital. Before V770 a record under
    /// the fund's own game was its rounds', and only one under another game was reported; the name is of then. The subject is the batch.
    /// </summary>
    public static readonly ReconciliationCheck HouseFundCompactedUnderItsGame = new(nameof(HouseFundCompactedUnderItsGame));

    /// <summary>
    /// Every reference kind the ledger's transactions name is claimed — by a set the host runs (<see cref="IReconciliationCheckSet.Claims"/>)
    /// or by the reconciler itself: transactions of a kind nobody claims are money no check of the host reads but the ledger's own — a
    /// game whose block the host does not run, or a kind brought in without its checks (docs/KE-HOACH-TAI-CAU-TRUC.md §4 B2). The
    /// subject is the kind.
    /// </summary>
    public static readonly ReconciliationCheck ReferenceKindHasItsChecks = new(nameof(ReferenceKindHasItsChecks));

    /// <summary>
    /// Every account kind with an account that holds money or ever moved it is claimed, as <see cref="ReferenceKindHasItsChecks"/> a
    /// reference kind: accounts of a kind nobody claims hold money no check of the host reads but the ledger's own. An account no money
    /// ever reached (a migration opens some for every block) is not reported. The subject is the kind.
    /// </summary>
    public static readonly ReconciliationCheck AccountKindHasItsChecks = new(nameof(AccountKindHasItsChecks));
}

/// <summary>What each check is about: the books, or the running of the games.</summary>
public static class ReconciliationChecks
{
    /// <summary>Whether the check is about the running of the games rather than the books: <see cref="ReconciliationCheck.IsOperational"/>.</summary>
    public static bool IsOperational(ReconciliationCheck check) => check.IsOperational;
}

/// <param name="Check">The invariant that is broken.</param>
/// <param name="Subject">
/// The account, ledger transaction or asset that breaks it; <c>null</c> when it concerns the whole ledger or outbox, or
/// for the line that counts violations not listed.
/// </param>
/// <param name="Detail">Human-readable evidence (amounts, counts).</param>
public sealed record ReconciliationViolation(ReconciliationCheck Check, long? Subject, string Detail);

/// <summary>
/// Something a run says that breaks no invariant and must not go unsaid: a game left closed by its switch
/// (<see cref="LedgerReconciler.ClosedSwitchNotice"/>). Logged at Warning, every run; it does not make a run unclean.
/// </summary>
/// <param name="Subject">The game.</param>
/// <param name="Detail">Human-readable: who, since when, what to do.</param>
public sealed record ReconciliationNotice(long? Subject, string Detail);

/// <summary>Result of one reconciliation run, taken from one database snapshot.</summary>
/// <param name="AccountsExamined">Rows of <c>ledger.account</c> in the snapshot.</param>
/// <param name="TransactionsExamined">Rows of <c>ledger.transaction</c> in the snapshot.</param>
/// <param name="EntriesExamined">Rows of <c>ledger.entry</c> in the snapshot.</param>
/// <param name="Outbox">Outbox backlog when the run finished.</param>
/// <param name="Violations">
/// Every violation found; at most <see cref="LedgerReconciler.MaxListedPerCheck"/> per check are listed, followed by
/// one line counting the rest.
/// </param>
public sealed record ReconciliationReport(
    long AccountsExamined,
    long TransactionsExamined,
    long EntriesExamined,
    OutboxBacklog Outbox,
    IReadOnlyList<ReconciliationViolation> Violations)
{
    /// <summary>
    /// No violation. Never true for a run that saw no ledger: that is reported as a <see cref="ReconciliationCheck.LedgerVisible"/> violation.
    /// </summary>
    public bool IsClean => Violations.Count == 0;

    /// <summary>What the run says beside its verdict (<see cref="ReconciliationNotice"/>); a clean run may carry some.</summary>
    public IReadOnlyList<ReconciliationNotice> Notices { get; init; } = [];
}
