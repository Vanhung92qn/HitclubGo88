namespace Platform.Core.Ledger;

/// <summary>Identifier of a row in <c>ledger.account</c>.</summary>
public readonly record struct AccountId(long Value)
{
    public override string ToString() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>
/// Account kinds. The numeric values ARE the codes in <c>ledger.account_kind</c>; an integration test
/// compares this enum with the database, so the two cannot drift apart silently.
/// </summary>
public enum AccountKind : short
{
    PlayerMain = 1,
    PlayerSafe = 2,
    PlayerTableStack = 3,
    BotMain = 10,
    BotTreasury = 11,
    RoundEscrow = 20,

    /// <summary>A Sicbo round's escrow (gid 407): owned by its <c>game.sicbo_round.id</c> (V014).</summary>
    SicboRoundEscrow = 21,

    /// <summary>A Xóc Đĩa round's escrow (gid 14): owned by its <c>game.xocdia_round.id</c> (V023).</summary>
    XocDiaRoundEscrow = 22,

    /// <summary>A Bau Cua round's escrow (gid 16): owned by its <c>game.baucua_round.id</c> (V021). (22 is Xoc Dia's.)</summary>
    BauCuaRoundEscrow = 23,

    /// <summary>A Baccarat round's escrow (gid 420, Kim Tài): owned by its <c>game.baccarat_round.id</c> (V150).</summary>
    BaccaratRoundEscrow = 24,

    /// <summary>A Rong Ho round's escrow (gid 507): owned by its <c>game.rongho_round.id</c> (V100). (24 is Baccarat's.)</summary>
    RongHoRoundEscrow = 25,

    /// <summary>
    /// A Lô Đề draw's escrow (gid 302, 303): owned by its <c>game.lode_draw.id</c> (V130). (24 and 25 are other lanes':
    /// Baccarat's and Rồng Hổ's.)
    /// </summary>
    LoDeDrawEscrow = 26,

    /// <summary>
    /// A mini slot's jackpot, one for each game and stake: owned by its <c>game.slot_pool.id</c> (V170). Real money, never
    /// below zero: a spin pays into it and a pop out of it, in the spin's own transaction. (27 is another lane's.)
    /// </summary>
    SlotJackpot = 28,
    /// <summary>A Trên Dưới session's escrow (gid 206): owned by its <c>game.trenduoi_session.id</c>; holds exactly its credit (V180).</summary>
    TrenDuoiSessionEscrow = 29,
    /// <summary>A Roulette round's escrow (gid 427, 3D): owned by its <c>game.roulette_round.id</c> (V190). (27–29 are other lanes'.)</summary>
    RouletteRoundEscrow = 60,
    /// <summary>An Aviator round's escrow (gid 506): owned by its <c>game.aviator_round.id</c> (V200). Holds the stakes of its open bets.</summary>
    AviatorRoundEscrow = 61,
    /// <summary>A Xèng round's escrow (gid 404): owned by its <c>game.xeng_round.id</c> (V250). (62–64 and 66 are other lanes'.)</summary>
    XengRoundEscrow = 65,
    /// <summary>A big slot's X2 gamble (gid 204, 217): owned by its <c>game.slot_gamble.id</c> (V220); holds exactly its credit while it plays.</summary>
    SlotGambleEscrow = 62,
    /// <summary>A Sun Rồng round's escrow (gid 501): owned by its <c>game.sunrong_round.id</c> (V230). Holds the stakes of the round until it settles or is voided. (62, 64–66 are other lanes'.)</summary>
    SunRongRoundEscrow = 63,
    /// <summary>A Blackjack round's escrow (gid 13): owned by its <c>game.blackjack_round.id</c> (V160).</summary>
    BlackjackRoundEscrow = 27,
    /// <summary>A Keno 415 round's escrow: owned by its <c>game.keno_round.id</c> (V240). Keno 415 is no game of this line; the kind stays for its accounts in the ledger. (62, 63, 65, 66 are the sixth batch's other lanes'.)</summary>
    KenoRoundEscrow = 64,
    /// <summary>A Kỳ Lân round's escrow (gid 508): owned by its <c>game.qilin_round.id</c> (V290). Holds the stakes of the round until it settles or is voided. (66, 67 are the seventh batch's other lanes'.)</summary>
    QilinRoundEscrow = 68,
    /// <summary>A Cờ Úp round's escrow (gid 402): owned by its <c>game.coup_round.id</c> (V330). Holds ten stakes of each player while the round is played. (69, 70, 72 are the eighth batch's other lanes'.)</summary>
    CoUpRoundEscrow = 71,
    /// <summary>A Xì Dách round's escrow (every version of the family): owned by its <c>game.xidach_round.id</c> (V260). Holds every stake of its round until the settlement. (62–65 are other lanes'.)</summary>
    XiDachRoundEscrow = 66,
    /// <summary>A jackpot of the cc30 slot family (Na Tra, gid 421, and the versions after it): owned by its <c>game.cc30_slot_pool.id</c> (V280), one per game, bet level and tier. Never below zero. (66 is the seventh batch's other lane's.)</summary>
    Cc30SlotJackpot = 67,
    /// <summary>A player's table stack at Poker AOF's tables (gid 426): owned by its <c>identity.player.id</c> (V310). Poker AOF is no game of this line; the kind stays for its accounts in the ledger. (70–72 are the eighth batch's other lanes'.)</summary>
    PokerSeatStack = 69,
    /// <summary>A Chắn round's escrow (gid 408): owned by its <c>game.chan_round.id</c> (V320). Holds every seat's hold from the deal until the settlement or the void. (69, 71, 72 are the eighth batch's other lanes'.)</summary>
    ChanRoundEscrow = 70,
    /// <summary>A Bắn Cá session's escrow (gid 400): owned by its <c>game.banca_session.id</c> (V340). Holds the player's whole buy-in, less what its batches staked, plus what they paid and refunded. (69–71 are the eighth batch's other lanes'.)</summary>
    BanCaSessionEscrow = 72,
    /// <summary>(Live) A live game's round escrow — the nine livestream games' ONE money layer (docs/THIET-KE-LIVE.md §5): owned by its <c>game.live_bet_round.id</c> (V356). Holds the stakes of its round from the first bet until the settlement on the Dealer's result, or the void. (75 is kept for the Live lane.)</summary>
    LiveRoundEscrow = 73,
    /// <summary>(Live) The live games' tips — the house's, one account for the nine games (V385, singleton, never below zero): a player's tip to a table's dealer moves the tip from the player's main account here, in one transfer referenced as <see cref="LedgerReferenceKind.LiveTip"/> (docs/THIET-KE-LIVE.md §5.13; the owner, 2026-11-13).</summary>
    LiveTips = 74,
    /// <summary>A house-banked game's fund (the first: Tài Xỉu MD5, 2100; V581): owned by the game's canonical id, never below zero. Since V770 the game's rounds move it no more: the house pays them out of <see cref="HouseCapital"/> (the owner, 2026-12-17: MD5 has no fund), and the fund stays, untouched, until step 4 drops it — <c>game.house_fund</c> still marks a game house-banked for the reconciliation. It is filled and emptied only from <see cref="HouseCapital"/>, by a move referenced <see cref="LedgerReferenceKind.HouseFundMove"/>.</summary>
    HouseFund = 75,
    /// <summary>A Keno 2415 round's escrow (version TwentyOfEighty, the gen-B portals' Keno): owned by its <c>game.keno_twenty_of_eighty_round.id</c> (V690). Holds the round's bets until it settles or is voided. Its own kind, never Keno 415's (64): the version reads nothing of 415's (the lead, 2026-12-16; 77 on are other lanes').</summary>
    KenoTwentyOfEightyRoundEscrow = 76,
    /// <summary>A Bát Môn round's escrow (gid 601, a family of its own: the Hitclub and Go88 vgmn_99): owned by its <c>game.batmon_round.id</c> (V750). Holds the round's bets until it settles or is voided (the lead, 2026-12-17).</summary>
    BatMonRoundEscrow = 77,
    /// <summary>A Tam Hoa round's escrow (gid 602, a family of its own: the Hitclub and Go88 vgmn_89): owned by its <c>game.tamhoa_round.id</c> (V790). Holds the round's bets until it settles or is voided (the lead, 2026-12-17).</summary>
    TamHoaRoundEscrow = 78,
    /// <summary>A Hắc Hồng round's escrow (gid 610, a family of its own: the Hitclub and Go88 vgmn_88): owned by its <c>game.hachong_round.id</c> (V920). Holds the round's bets until it settles or is voided (the lead, 2026-12-27; 79–81 are batch four's other lanes').</summary>
    HacHongRoundEscrow = 82,
    /// <summary>A Number Game round's escrow (gid 609, a family of its own: the Hitclub and Go88 vgnb_1002): owned by its <c>game.number_game_round.id</c> (V900). Holds the round's bets until they settle or are voided — one a round, not one a segment, because a segment's settlement pays its own positions and leaves the rest of the round's stakes where they are (the lead, 2026-12-27; 79 and 80 are other lanes').</summary>
    NumberGameRoundEscrow = 81,
    /// <summary>A Russian Roulette round's escrow (gid 611, a family of its own: the Hitclub and Go88 vgmn_98): owned by its <c>game.russianroulette_round.id</c> (V930). Holds the round's bets until it settles or is voided (the ticket's number, the lead confirmed it free on 2026-12-27; 79-82 are other lanes').</summary>
    RussianRouletteRoundEscrow = 83,
    /// <summary>A Long Tu round's escrow (gid 612, a family of its own: the Hitclub and Go88 vgmn_203): owned by its <c>game.longtu_round.id</c> (V940). Holds the round's bets until it settles or is voided (the lead, ticket 25 of đợt 4, 2026-12-27).</summary>
    LongTuRoundEscrow = 84,
    /// <summary>
    /// A Plinko jackpot (gid 608, a family of its own: the Hitclub and Go88 vgs_270): owned by its <c>game.plinko_pool.id</c>
    /// (V890), one pool per bet level, as the client shows one for each (<c>Js[{b,J}]</c>). A pop pays all of it and the house
    /// brings it back to its seed in the same transaction.
    /// </summary>
    PlinkoJackpot = 80,
    /// <summary>A Đào Vàng session's escrow (gid 607, a family of its own: the Hitclub and Go88 vgmn_230): owned by its <c>game.daovang_session.id</c> (V880). Holds the session's stake while the player is breaking rocks, until the player takes the money, hits a bomb or the session is auto-taken (the lead, 2026-12-27).</summary>
    DaoVangSessionEscrow = 79,
    HouseRake = 30,
    HouseCapital = 31,

    /// <summary>
    /// The rake of card rounds on its way to <see cref="HouseRake"/>: sixteen accounts (the owner is the shard, 0…15), one
    /// of them credited by each settlement — the one its round id names — so that the settlements of every table do not
    /// queue on one row (measurement M1 of P6, docs/soat/p6/m1-quyet-toan.md). The house's.
    /// </summary>
    HouseRakePending = 32,
    JackpotReal = 40,
    JackpotPromo = 41,
    PromoBudget = 50,
    CoinIssuance = 90,

    /// <summary>
    /// A player's withdrawal request held until an admin decides (V476; docs/THIET-KE-NAP-RUT.md §4): owned by its
    /// <c>game.admin_money_adjust.id</c>, never below zero. It takes the requested coins from the player's main account when the request
    /// is written, and gives them up once: out of circulation into <see cref="CoinIssuance"/> (approved) or back to the main account
    /// (refused) — every move referenced <see cref="LedgerReferenceKind.AdminAdjustment"/>.
    /// </summary>
    MoneyRequestHold = 91,
}

/// <summary>Transaction kinds; values are the codes in <c>ledger.transaction_kind</c>.</summary>
public enum TransactionKind : short
{
    Transfer = 1,
    CoinIssue = 10,
    Bet = 20,
    Settle = 21,
    VoidRefund = 22,

    /// <summary>A card round's hold at the deal: each seat's main account pays the round's hold into the SAME player's table stack.</summary>
    TableHold = 23,

    /// <summary>A buy-in of a sitting at a table of the table-stack model: the player's main account pays its table stack (V050).</summary>
    TableBuyIn = 24,

    /// <summary>A sitting's end at a table of the table-stack model: the WHOLE table stack back to the player's main account (V050).</summary>
    TableCashOut = 25,
}

/// <summary>One leg of a ledger transaction: negative debits the account, positive credits it.</summary>
public readonly record struct Posting(AccountId Account, long Amount);

/// <summary>
/// A player's two balances — main (gold) and safe — as ONE read saw them, each with its account's position in its history
/// (<c>entry_seq</c>: the entries applied so far). One read is one snapshot: of two reads, the later is behind in neither
/// account. So a receiver shown balances from several sources (a login, a refresh, an event arriving late) can always
/// keep the newest (docs/THIET-KE-P4.md §4.6).
/// </summary>
public readonly record struct PlayerBalances(long PlayerId, long Gold, long GoldSeq, long Safe, long SafeSeq)
{
    /// <summary>Later than <paramref name="other"/> in at least one account and behind it in neither.</summary>
    public bool IsNewerThan(PlayerBalances other) =>
        GoldSeq >= other.GoldSeq && SafeSeq >= other.SafeSeq && (GoldSeq > other.GoldSeq || SafeSeq > other.SafeSeq);
}

/// <summary>What a ledger transaction is about (for example a game round), for reports and reconciliation.</summary>
public readonly record struct LedgerReference(short Kind, long Id);

/// <summary>Values of <see cref="LedgerReference.Kind"/>. Never reused for another meaning once money referenced them.</summary>
public static class LedgerReferenceKind
{
    /// <summary>A player (<c>identity.player.id</c>): its sign-up grant.</summary>
    public const short Player = 1;

    /// <summary>A game round (<c>game.round.id</c>): its bets, its settlement or its void.</summary>
    public const short GameRound = 2;

    /// <summary>A round at a card table (<c>game.card_round.id</c>): its hold, and its settlement or its void.</summary>
    public const short TableRound = 3;

    /// <summary>
    /// A collection of the pending card rake into the house's rake account (a transfer; the id is the sum of the pending
    /// accounts' positions it was asked at — <c>tables-collect-rake</c>).
    /// </summary>
    public const short CardRakeCollection = 4;

    /// <summary>A Sicbo round (<c>game.sicbo_round.id</c>): its bets, its settlement or its void.</summary>
    public const short SicboRound = 5;

    /// <summary>A Xóc Đĩa round (<c>game.xocdia_round.id</c>): its bets, its settlement or its void.</summary>
    public const short XocDiaRound = 6;

    /// <summary>A Bau Cua round (<c>game.baucua_round.id</c>): its bets, its settlement or its void. (6 is Xoc Dia's.)</summary>
    public const short BauCuaRound = 7;

    /// <summary>
    /// A move between a player's main account and its safe — the lobby's cattienvaoket and withdraw; the id is the
    /// player's (<c>identity.player.id</c>). It refers to no round, so it is never compacted (docs/THIET-KE-P7B.md §2).
    /// </summary>
    public const short SafeTransfer = 8;

    /// <summary>
    /// A round at a card table of the TABLE-STACK model (<c>game.card_round.id</c>, money model 2): its settlement, between
    /// the table stacks of its seats (docs/THIET-KE-VI-BAN.md). Never <see cref="TableRound"/>: what the hold model's
    /// compaction, reconciliation and history read of a card round is a hold and its return on the main accounts.
    /// </summary>
    public const short TableStackRound = 9;

    /// <summary>A sitting at a card table of the table-stack model (<c>game.card_seat.id</c>): its buy-ins and its cash-out.</summary>
    public const short CardSeat = 10;

    /// <summary>A Baccarat round (<c>game.baccarat_round.id</c>, every version of the family): its bets, its settlement or its void.</summary>
    public const short BaccaratRound = 11;

    /// <summary>A Rong Ho round (<c>game.rongho_round.id</c>): its bets, its settlement or its void. (11 is Baccarat's.)</summary>
    public const short RongHoRound = 12;

    /// <summary>
    /// A Lô Đề draw (<c>game.lode_draw.id</c>, gid 302 or 303): its tickets, its settlement or its void. (11 and 12 are other
    /// lanes': Baccarat's and Rồng Hổ's.)
    /// </summary>
    public const short LoDeDraw = 13;

    /// <summary>A spin of a mini slot (<c>game.slot_spin.id</c>): its one transaction. (14 is another lane's.)</summary>
    public const short SlotSpin = 15;
    /// <summary>A Trên Dưới session (<c>game.trenduoi_session.id</c>): its bet, its guesses that moved money, its loss or its stop. (14, 15: other lanes'.)</summary>
    public const short TrenDuoiSession = 16;
    /// <summary>A Roulette round (<c>game.roulette_round.id</c>, every version of the family): its bets, its cancels, its settlement or its void. (14–16 are other lanes'.)</summary>
    public const short RouletteRound = 17;
    /// <summary>An Aviator round (<c>game.aviator_round.id</c>): its bets, its cash-outs and its crash, or its void. (14 to 17 are other lanes'.)</summary>
    public const short AviatorRound = 18;
    /// <summary>A Sun Rồng round (<c>game.sunrong_round.id</c>): its bets, its settlement or its void. (19, 21–23 are other lanes'.)</summary>
    public const short SunRongRound = 20;
    /// <summary>A Blackjack round (<c>game.blackjack_round.id</c>): each of its money's moves — bets, pair bets, doubles, splits, insurance, surrenders, even money — its deal's pair bets, its settlement or its void.</summary>
    public const short BlackjackRound = 14;
    /// <summary>A Xèng round (<c>game.xeng_round.id</c>, every version of the family): its bets, its settlement or its void. (19–21 and 23 are other lanes'.)</summary>
    public const short XengRound = 22;

    /// <summary>A Keno 415 round (<c>game.keno_round.id</c>): its side bet batches, its ticket orders, its settlement or its void. Keno 415 is no game of this line; the kind stays for its transactions in the ledger. (19, 20, 22, 23 are the sixth batch's other lanes'.)</summary>
    public const short KenoRound = 21;
    /// <summary>A big slot's X2 gamble (<c>game.slot_gamble.id</c>, V220): each pick that moved money, and its collect. (15–18 are other lanes'.)</summary>
    public const short SlotGamble = 19;

    /// <summary>A Kỳ Lân round (<c>game.qilin_round.id</c>): its bets, its settlement or its void. (23, 25 are the seventh batch's other lanes'.)</summary>
    public const short QilinRound = 26;

    /// <summary>A play session of the cc30 slot family (<c>game.cc30_slot_session.id</c>, V280): each of its steps that moves money - the paid spin, a free spin's win, a pop - one transaction keyed by the session and the step's version. (23 is the seventh batch's other lane's.)</summary>
    public const short Cc30SlotSession = 25;

    /// <summary>
    /// A popped jackpot (<c>game.jackpot_pop.id</c>, docs/THIET-KE-HU.md §6): its one transfer, the house paying the real
    /// players' shares into their main accounts just before the round's settlement. It refers to no round, so it is never
    /// compacted. (19–23 are the sixth batch of lanes'.)
    /// </summary>
    public const short JackpotPop = 24;

    /// <summary>A Xì Dách round (<c>game.xidach_round.id</c>, every version of the family): its bet batches, its settlement or its void. (19–22 and 24 are other lanes'.)</summary>
    public const short XiDachRound = 23;

    /// <summary>A Poker AOF hand (<c>game.poker_hand.id</c>, V310): its one settlement between the table stacks of its seats and the house's rake. Poker AOF is no game of this line; the kind stays for its transactions in the ledger. (28–30 are the eighth batch's other lanes'; 31 is the AOF lane's sittings.)</summary>
    public const short PokerHand = 27;

    /// <summary>A Poker AOF sitting (<c>game.poker_seat.id</c>, V310): its buy-in, its top-ups, its cash-outs and the stack paid back when it ends. Poker AOF is no game of this line; the kind stays for its transactions in the ledger. Granted to the AOF lane beside 27.</summary>
    public const short PokerSeat = 31;
    /// <summary>A Chắn round (<c>game.chan_round.id</c>, every version of the family): its hold, its settlement or its void. (27, 29, 30 are the eighth batch's other lanes'.)</summary>
    public const short ChanRound = 28;
    /// <summary>A Cờ Úp round (<c>game.coup_round.id</c>): its opening escrow, its settlement or its void. (27, 28, 30 are the eighth batch's other lanes'.)</summary>
    public const short CoUpRound = 29;

    /// <summary>A Bắn Cá session (<c>game.banca_session.id</c>, V340): its buy-in, its top-ups, each batch whose money does not net to nothing, and its close. (27–29 are the eighth batch's other lanes'.)</summary>
    public const short BanCaSession = 30;

    /// <summary>(Live) A live game's round (<c>game.live_bet_round.id</c>, V356, any of the nine livestream games): its bet batches, its settlement on the Dealer's result, or its void.</summary>
    public const short LiveRound = 32;

    /// <summary>(Live) A player's tip to a live table's dealer (<c>game.live_tip.id</c>, V385): one transfer of the tip from the player's main account to <see cref="AccountKind.LiveTips"/>. A standalone transaction, like a safe move: never compacted.</summary>
    public const short LiveTip = 33;

    /// <summary>(Live) An upstream jackpot pop on one of our rounds of a live game with a jackpot (<c>game.live_jackpot_pop.round_id</c>, V389): one transfer from <see cref="AccountKind.HouseCapital"/> of exactly the players' shares into their main accounts, before the round's settlement (docs/THIET-KE-LIVE.md §5.14; the owner's F1, 2026-11-13). A standalone transaction: never compacted.</summary>
    public const short LiveJackpotPop = 34;

    /// <summary>
    /// A money adjustment of a player's main account (<c>game.admin_money_adjust.id</c>, V475; docs/THIET-KE-NAP-RUT.md): its one
    /// <see cref="TransactionKind.CoinIssue"/> between <see cref="AccountKind.CoinIssuance"/> and the player's main account — coins
    /// added, or taken back out of circulation. A standalone transaction, like a safe move: never compacted.
    /// </summary>
    public const short AdminAdjustment = 35;

    /// <summary>
    /// A giftcode taken by a player (<c>game.giftcode_code.id</c>, V520; docs/THIET-KE-GIFTCODE.md §4): its one
    /// <see cref="TransactionKind.CoinIssue"/> from <see cref="AccountKind.CoinIssuance"/> into the player's main account, keyed
    /// <c>giftcode:&lt;code id&gt;:&lt;player id&gt;</c> (the player of a use is in the key: a shared code has many). A standalone
    /// transaction, like a safe move: never compacted.
    /// </summary>
    public const short Giftcode = 36;

    /// <summary>
    /// A move between <see cref="AccountKind.HouseCapital"/> and a house-banked game's <see cref="AccountKind.HouseFund"/>
    /// (<c>game.house_fund_move.id</c>, V581): its one <see cref="TransactionKind.Transfer"/>, keyed <c>tx:house-fund-move:&lt;id&gt;</c>. A
    /// standalone transaction, like a safe move: never compacted.
    /// </summary>
    public const short HouseFundMove = 37;

    /// <summary>A Keno 2415 round (<c>game.keno_twenty_of_eighty_round.id</c>, V690): each of its bets, its settlement or its void. Its own kind, never Keno 415's (21): the version reads nothing of 415's (the lead, 2026-12-16; 39 on are other lanes').</summary>
    public const short KenoTwentyOfEightyRound = 38;

    /// <summary>A Bát Môn round (<c>game.batmon_round.id</c>, V750): each of its bet requests, its settlement or its void (the lead, 2026-12-17).</summary>
    public const short BatMonRound = 39;

    /// <summary>A Tam Hoa round (<c>game.tamhoa_round.id</c>, V790): each of its bet requests, its settlement or its void (the lead, 2026-12-17).</summary>
    public const short TamHoaRound = 40;

    /// <summary>A Hắc Hồng round (<c>game.hachong_round.id</c>, V920): each of its bet requests, its settlement or its void (the lead, 2026-12-27; 43–49 are batch four's other lanes').</summary>
    public const short HacHongRound = 50;
    /// <summary>A Long Tu round (<c>game.longtu_round.id</c>, V940): each of its bet requests, its settlement or its void (the lead, ticket 25 of đợt 4, 2026-12-27).</summary>
    public const short LongTuRound = 52;

    /// <summary>
    /// A generation-B quest's reward paid to a player (<c>lobby.quest.id</c>, V775; docs/cong/go88/HOP-DONG-DANG-NHAP.md §4.8): its one
    /// <see cref="TransactionKind.Transfer"/> from <see cref="AccountKind.PromoBudget"/> into the player's main account, keyed
    /// <c>quest:&lt;player id&gt;:&lt;code&gt;:&lt;period&gt;</c> (the player and the period are in the key: a quest has many claims). A
    /// standalone transaction, like a safe move: never compacted.
    /// </summary>
    public const short QuestReward = 41;

    /// <summary>
    /// A move between <see cref="AccountKind.CoinIssuance"/> and <see cref="AccountKind.PromoBudget"/> (<c>lobby.promo_budget_move.id</c>,
    /// V775; the worker's <c>promo-budget-fund</c>): its one <see cref="TransactionKind.CoinIssue"/>, keyed <c>promo-budget-move:&lt;id&gt;</c>.
    /// A standalone transaction, like a safe move: never compacted.
    /// </summary>
    public const short PromoBudgetMove = 42;

    /// <summary>A Number Game round (<c>game.number_game_round.id</c>, V900): each of its bet requests, each of its three segments' settlements, or its void. The round, not the segment, so a round's money is all under one reference (the lead, 2026-12-27; 43–48 are other lanes').</summary>
    public const short NumberGameRound = 49;
    /// <summary>A Russian Roulette round (<c>game.russianroulette_round.id</c>, V930): each of its bet requests, its settlement or its void (the ticket's number, the lead confirmed it free on 2026-12-27; 43-50 are other lanes').</summary>
    public const short RussianRouletteRound = 51;
    /// <summary>
    /// One Plinko payout (<c>game.plinko_spin.id</c>, V890): a paid spin with its balls, its lucky wheel and the mini game that
    /// wheel opened, or the mini game a won "Thử Vận May" opened, which bets nothing. One <see cref="TransactionKind.Settle"/>,
    /// keyed <c>pk:spin:&lt;request&gt;</c> or <c>pk:try:&lt;request&gt;</c>.
    /// </summary>
    public const short PlinkoSpin = 48;
    /// <summary>
    /// A Đào Vàng session (<c>game.daovang_session.id</c>, V880): its opening (the stake into escrow) and its ending — the money taken, the
    /// bomb, or the auto-take (the lead, 2026-12-27). One reference for the whole session: breaking a rock moves no money.
    /// </summary>
    public const short DaoVangSession = 47;
}

public static class MoneyLimits
{
    /// <summary>
    /// The client is JavaScript: every amount it sees must be exactly representable as a double.
    /// Mirrors <c>ck_entry_amount</c> and <c>ck_account_balance_js_safe</c>.
    /// </summary>
    public const long MaxAbsoluteAmount = 9_007_199_254_740_991;
}
