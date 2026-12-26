using System.Collections.Concurrent;
using System.Data;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Operations;

/// <summary>
/// Migrations applied beside the running game (review P5.6 round 2, M2-2 and D2-S3; docs/VAN-HANH.md): the migrator
/// waits for no lock longer than <see cref="LiveMigration.LockTimeout"/>, gives way to whoever holds it, and tries the
/// migration again — on real PostgreSQL, against sessions that hold what a migration needs. The pause between two
/// attempts is on a clock the test holds: nothing here waits for a real second but the server's own lock timeout.
/// </summary>
public sealed class LiveMigrationTests(PostgresFixture fixture)
{
    /// <summary>V008, the last migration before V009 (the position guards) and V010 (the lease's acquired_at).</summary>
    private const string BeforeTheGuards = "20261009200000_TaiXiuRanking";

    private const string Guards = "20261009220000_TaiXiuPositionGuards";
    private const string AcquiredAt = "20261009230000_TaiXiuLeaseAcquiredAt";

    /// <summary>V011, after them: applied with them by a migrator that goes to the end (it alters identity.player alone).</summary>
    private const string TestAccount = "20261010120000_PlayerTestAccount";

    /// <summary>V012, after it: the operator's switch (a new table: it asks for no lock on anything the game uses).</summary>
    private const string Switch = "20261011000000_GameSwitch";

    /// <summary>
    /// V013, after it: the card tables. New tables and rows of reference data — and four foreign keys to identity.player,
    /// whose lock waits for whoever is WRITING that table and keeps the next writer waiting for V013's own commit (a
    /// sign-up, for the time of one transaction). Nothing a statement of the running game holds.
    /// </summary>
    private const string CardTables = "20261011120000_CardTables";

    /// <summary>
    /// V014, after it: Sicbo. New tables, two foreign keys to identity.player (as V013's), and a row each in
    /// ledger.account_kind, game.lease and game.game_switch — new rows, no lock on a row the running game holds.
    /// </summary>
    private const string Sicbo = "20261012000000_Sicbo";

    /// <summary>
    /// V015, after it: the outbox's pruning. A role, a function, and grants on outbox.message — which the relay writes; a
    /// grant waits for no row, and a lock it cannot have it gives way to, as any migration here.
    /// </summary>
    private const string OutboxPrune = "20261013000000_OutboxPrune";

    /// <summary>
    /// V016, after it: ledger compaction. New tables, functions and a role; one foreign key to identity.player and one to
    /// ledger.account (the lock of a new constraint, not a row); and an index on each table of rounds — game.round,
    /// game.sicbo_round, game.card_round — whose SHARE lock waits for whoever is writing a round and gives way like any.
    /// </summary>
    private const string Compaction = "20261013120000_LedgerCompaction";

    /// <summary>
    /// V017, after it: bot names. A role, column grants on identity.player — a grant waits for no row, and a lock it cannot
    /// have it gives way to, as any migration here — and a function the runtime role may execute (identity.rename_bot).
    /// </summary>
    private const string BotRename = "20261013180000_BotRename";

    /// <summary>
    /// V018, after it: bot logins kept alive. A role, column grants on identity.player and identity.login — a grant waits for
    /// no row, and a lock it cannot have it gives way to, as any migration here — and a function the runtime role may execute
    /// (identity.keep_bot_logins).
    /// </summary>
    private const string BotLoginKeeping = "20261013200000_BotLoginKeeping";

    /// <summary>
    /// V019, after it: the crowd tier. A row in identity.player_kind and one in game.crowd_settings, three new tables whose
    /// foreign keys reference game.game_switch, identity.player and game.round (the lock of a new constraint — it waits for
    /// whoever writes those tables and gives way like any), a trigger, grants, and a function replaced.
    /// </summary>
    private const string Crowd = "20261013220000_Crowd";

    /// <summary>V020, after it: ledger.compact_rounds replaced (it also counts and deletes a round's crowd chunks) and a grant.</summary>
    private const string CrowdCompaction = "20261013230000_CrowdCompaction";

    /// <summary>
    /// V021, after it: Bau Cua (gid 16). New tables, two foreign keys to identity.player (as Sicbo's V014), and a row each
    /// in ledger.account_kind, game.lease and game.game_switch - new rows, no lock on a row the running game holds.
    /// </summary>
    private const string BauCua = "20261015000000_BauCua";

    /// <summary>V022, after it: the ledger compaction and the statistics take Bầu Cua - a CHECK widened, an index, grants, functions replaced.</summary>
    private const string BauCuaCompaction = "20261015010000_BauCuaCompaction";

    /// <summary>
    /// V023, after it: Xóc Đĩa. New tables, two foreign keys to identity.player (as V014's), and a row each in
    /// ledger.account_kind, game.lease and game.game_switch — new rows, no lock on a row the running game holds.
    /// </summary>
    private const string XocDia = "20261015063437_XocDia";

    /// <summary>V024, after it: the ledger compaction and the statistics take Xóc Đĩa - a CHECK widened, an index, grants, functions replaced.</summary>
    private const string XocDiaCompaction = "20261015070000_XocDiaCompaction";

    /// <summary>V025, after it: Xóc Đĩa's chat - a new table, a foreign key to identity.player, grants. No lock on a row the running game holds.</summary>
    private const string XocDiaChat = "20261015080000_XocDiaChat";

    /// <summary>V026, after it: the big entries of Tài Xỉu's crowd - columns with constant defaults on game.crowd_settings and game.crowd_chunk, CHECKs, a partial index, grants. The crowd's writer inserts chunks: the index is built in moments, and the migration gives way like every other.</summary>
    private const string CrowdBigEntries = "20261016090000_CrowdBigEntries";

    /// <summary>
    /// V027, after it: the classic Xóc Đĩa (gid 9) in the family's tables. A row each in game.lease and game.game_switch (new
    /// rows), a column with a constant default, a CHECK and an index on game.xocdia_chat, a grant, and the room CHECK of
    /// game.xocdia_round replaced last — the table's lock, which a round's statement of the running game waits for while the
    /// CHECK reads the table once, and gives way to like every other.
    /// </summary>
    private const string XocDiaClassic = "20261016150000_XocDiaClassic";

    /// <summary>V028, after it: Bau Cua Classic (gid 12) - a row each in game.lease and game.game_switch - new rows, no lock on a row the running game holds.</summary>
    private const string BauCuaClassic = "20261016160000_BauCuaClassic";

    /// <summary>V029, after it: game.xocdia_chat.game_id loses its DEFAULT 14 - metadata only, no row rewritten, the table's lock for a moment and given way like every other.</summary>
    private const string XocDiaChatGameNamed = "20261017120000_XocDiaChatGameNamed";
    private const string BackofficeAuthFoundation = "20261018120000_BackofficeAuthFoundation";

    /// <summary>V034, after it: the player_label lookup and a nullable identity.player.label column (no rewrite), plus the admin role's grants.</summary>
    private const string PlayerLabel = "20261018140000_PlayerLabel";

    /// <summary>V031, after it: the jackpot core - three new tables, indexes, grants; no lock on anything the running game holds.</summary>
    private const string Jackpot = "20261018200000_Jackpot";

    /// <summary>
    /// V032, after it: Bầu Cua's jackpot - two pool rows (new rows), two NULL columns on game.baucua_round (metadata only) and their
    /// CHECK added NOT VALID then validated, the round trigger's function replaced, grants: the table's lock for moments, and given
    /// way to like every other. Their stamps sort before V035/V036's, which a live database may have applied already: the
    /// migrator applies the pending set.
    /// </summary>
    private const string BauCuaJackpot = "20261018200100_BauCuaJackpot";

    /// <summary>V033, after it: Tứ Linh's jackpot - its pool row in game.jackpot_pool and the guard of its pops on
    /// game.jackpot_pop (a trigger): a new row and a trigger on the jackpot's own table, no lock on anything the running game
    /// holds.</summary>
    private const string XocDiaJackpot = "20261018200200_XocDiaJackpot";

    /// <summary>V035, after it: the lobby schema (history settings, mail, news) - new tables and grants, no running table rewritten.</summary>
    private const string LobbyAccount = "20261018210000_LobbyAccount";

    /// <summary>V036, after it: grant-only — backoffice_app gets game.game_switch (toggle) and read on game.lease / game.card_game.</summary>
    private const string GameSwitchAdmin = "20261018220000_GameSwitchAdmin";

    /// <summary>
    /// V037, after it: set-result (chỉnh cầu). A new table game.taixiu_result_override and a SECURITY DEFINER function
    /// game.live_round_has_real_bettor, with grants: no lock on anything the running game holds.
    /// </summary>
    private const string TaiXiuResultOverride = "20261022120000_TaiXiuResultOverride";

    /// <summary>V038, after it: the admin board read — a SECURITY DEFINER function game.taixiu_admin_table; grant-only, no table touched.</summary>
    private const string TaiXiuAdminTable = "20261022130000_TaiXiuAdminTable";

    /// <summary>V040, after it: that board read replaced (CREATE OR REPLACE) — more bettor columns and the real+marketing filter; function-only.</summary>
    private const string TaiXiuAdminBoard = "20261022140000_TaiXiuAdminBoard";

    /// <summary>V041, after it: the set-result gate exempts the owner's TEST accounts — two functions replaced; function-only.</summary>
    private const string SetResultTestExemption = "20261022150000_SetResultTestExemption";

    /// <summary>V042, after it: the 'marketing' player label (code 4) removed — a guarded DELETE from the player_label
    /// lookup and a CREATE OR REPLACE of the read-only admin board read dropping its marketing branch; function + lookup
    /// only, no lock a running round holds.</summary>
    private const string DropMarketingLabel = "20261026120000_DropMarketingLabel";

    /// <summary>V043, after it: the set-result real-bettor block retired for the lab — game.round_has_blocking_stake
    /// becomes constant false (one function replaced, its grant restated); function-only, no lock a running round holds.</summary>
    private const string RelaxSetResultBlock = "20261026130000_RelaxSetResultBlock";

    /// <summary>V044, after it: the per-game auto-lose toggle — a new table game.result_control and grants; no lock a
    /// running round holds.</summary>
    private const string ResultControl = "20261026140000_ResultControl";

    /// <summary>V045, after it: auto-lose becomes a 0–100 dial — game.result_control.auto_lose_percent (new column +
    /// CHECK + grants); no lock a running round holds.</summary>
    private const string ResultControlPercent = "20261026150000_ResultControlPercent";

    /// <summary>V046, after it: Bầu Cua's result-immutability trigger relaxed to allow an admin result override at the
    /// close — a CREATE OR REPLACE of one assert function; no lock a running round holds.</summary>
    private const string BauCuaResultOverride = "20261026160000_BauCuaResultOverride";

    /// <summary>V047, after it: Bầu Cua admin set-result table + the jackpot-ask SECURITY DEFINER function; new objects +
    /// grants, no lock a running round holds.</summary>
    private const string BauCuaSetResultJackpotAdmin = "20261026170000_BauCuaSetResultJackpotAdmin";

    /// <summary>V048, after it: the read-only Bầu Cua admin board function; function + grant only, no lock a running round holds.</summary>
    private const string BauCuaAdminTable = "20261026180000_BauCuaAdminTable";

    /// <summary>V049, after it: the Bầu Cua jackpot pool seeds/caps set to the owner's values — a data UPDATE only.</summary>
    private const string BauCuaJackpotConfig = "20261026190000_BauCuaJackpotConfig";

    /// <summary>V090, after it: Xóc Đĩa's result-immutability trigger relaxed for an admin result override (set-cầu / auto-thua) per room, plus platform_app UPDATE of the coin columns. CREATE OR REPLACE + grant only, no lock a running round holds.</summary>
    private const string XocDiaResultOverride = "20261026200000_XocDiaResultOverride";

    /// <summary>V091, after it: the Xóc Đĩa admin set-cầu table (per game + room) and the nổ hũ SECURITY DEFINER function; new objects + grants, no lock a running round holds.</summary>
    private const string XocDiaSetResultJackpotAdmin = "20261026201000_XocDiaSetResultJackpotAdmin";

    /// <summary>V092, after it: the read-only Xóc Đĩa admin board function (per game + room); function + grant only, no lock a running round holds.</summary>
    private const string XocDiaAdminTable = "20261026202000_XocDiaAdminTable";

    /// <summary>V050, after it: the card tables' table-stack money model (mua chip vào bàn) — columns with a constant default or none (no rewrite) and their checks NOT VALID (no scan), a small new table, two transaction kinds, grants, trigger functions and three report functions replaced; no lock a running round holds.</summary>
    private const string CardTableStack = "20261027000000_CardTableStack";

    /// <summary>V059, after it: V050's checks validated (SHARE UPDATE EXCLUSIVE: the round tables' writers go on) and the index of a player's sittings built (SHARE on card_seat: a seat taken or ended waits for one pass).</summary>
    private const string CardTableStackValidate = "20261027000100_CardTableStackValidate";

    /// <summary>V051, after it by its stamp (the lane's number; V090–V092 and the card tables' stack steps are stamped earlier): Sâm Lốc's switch, inserted closed, and its row of
    /// game.card_game — two data INSERTs, no lock a running round holds.</summary>
    private const string SamLoc = "20261027010000_SamLoc";
    /// <summary>V060, after it: Liêng (gid 5) — a row in game.game_switch (closed) and one in game.card_game (money model 2); new rows of reference data, no lock a running round holds.</summary>
    private const string Lieng = "20261027020000_Lieng";
    /// <summary>V070, after it: Phỏm (gid 8), its switch closed and its row of game.card_game; two rows, no lock a running round holds.</summary>
    private const string Phom = "20261027030000_Phom";
    /// <summary>V080, after it: Mậu Binh's switch, inserted closed, and its row of game.card_game; two inserts, no lock a running round holds.</summary>
    private const string MauBinh = "20261027040000_MauBinh";
    /// <summary>V093, after it: the card-game intervention (deal bias by label, one-round set hand, journal of steered rounds) — three new tables and grants, no lock a running round holds.</summary>
    private const string CardDealLevers = "20261028000000_CardDealLevers";
    /// <summary>V094, after it: the card-game bots' settings — a new table, a row per card game and grants, no lock a running round holds.</summary>
    private const string CardBotSettings = "20261028010000_CardBotSettings";
    /// <summary>V095, after it: how many players a card game's table list shows besides those seated — one column with its CHECK, and a grant.</summary>
    private const string CardBotListPeak = "20261028020000_CardBotListPeak";
    /// <summary>V100, after it: Rồng Hổ's tables, escrow kind 25, its lease and its switch (closed) — new tables and rows only.</summary>
    private const string RongHo = "20261028100000_RongHo";
    /// <summary>V101, after it: P7b takes Rồng Hổ's rounds — a CHECK widened, an index on its new table, functions replaced.</summary>
    private const string RongHoCompaction = "20261028101000_RongHoCompaction";
    /// <summary>V120, after it (the lane's stamp sorts before V096's, which production ran first — the migrator applies every
    /// missing id): Xì Tố (gid 7) — a row in game.game_switch (closed) and one in game.card_game (money model 2); new rows of
    /// reference data, no lock a running round holds.</summary>
    private const string XiTo = "20261029000000_XiTo";
    /// <summary>V096, after it: a bot's recovery in the deal levers' journal — the CHECKs of a small table replaced, no lock a running round holds.</summary>
    private const string CardBotRecovery = "20261029020000_CardBotRecovery";
    /// <summary>V140, after it: the admin pages' six SECURITY DEFINER functions get NOLOGIN owners of their own — two roles, grants and owners, no lock a running round holds.</summary>
    private const string AdminDefinerOwners = "20261029030000_AdminDefinerOwners";
    /// <summary>V130, after it (the lane's number, stamped after V140): Lô Đề (gid 302, 303) — three new tables, a row of
    /// ledger.account_kind, two lease rows and two closed switches; no lock a running round holds.</summary>
    private const string LoDe = "20261029100000_LoDe";
    /// <summary>V131, after it: P7b takes Lô Đề's draws — a CHECK widened, an index on its new table, grants, functions replaced.</summary>
    private const string LoDeCompaction = "20261029101000_LoDeCompaction";
    /// <summary>V102, after it: Rồng Hổ's admin set result (a new table and its grants) and its read-only board function, owned by admin_board_reader; no lock a running round holds.</summary>
    private const string RongHoResultOverride = "20261029110000_RongHoResultOverride";
    /// <summary>V103, after it: Rồng Hổ's jackpot pool row (model A) and the admin's ask function, owned by jackpot_asker; one row, a function and grants, no lock a running round holds.</summary>
    private const string RongHoJackpot = "20261029111000_RongHoJackpot";
    /// <summary>V150, after it: Baccarat's tables, escrow kind 24, its lease and its switch (closed) — new tables and rows only.</summary>
    private const string Baccarat = "20261029120000_Baccarat";
    /// <summary>V151, after it: P7b takes Baccarat's rounds — a CHECK widened, an index on its new table, grants, functions replaced.</summary>
    private const string BaccaratCompaction = "20261029121000_BaccaratCompaction";
    /// <summary>V097, after it: the rank of each label under a card game's bias — four columns with defaults on a small table — and read-only grants for the bots' page.</summary>
    private const string CardBotAdminPage = "20261029130000_CardBotAdminPage";
    /// <summary>V110, after it (the lane's number, stamped after V097's CardBotAdminPage): Poker (gid 6), its switch closed and its row of game.card_game (money model 2); two rows, no lock a running round holds.</summary>
    private const string Poker = "20261029140000_Poker";
    /// <summary>V152, after it: Baccarat's admin board — one read-only definer function, its grants and its owner; no lock a running round holds.</summary>
    private const string BaccaratAdminTable = "20261029150000_BaccaratAdminTable";
    /// <summary>V104, after it (the lane's number, stamped after Baccarat's V152): Rồng Hổ's levers for the round running — two columns and
    /// CHECKs on a small table, a role (result_setter), functions, an assert-only trigger and grants; no lock a running round holds.</summary>
    private const string RongHoRunningRound = "20261029160000_RongHoRunningRound";
    /// <summary>V132, after it: Lô Đề (302) — three new tables (stations seeded, kept sheets, the sources' readings), 302's catalog
    /// rows, grants, and an assert-only trigger on game.lode_draw (a lock 303's writes wait out briefly); no lock a running round holds.</summary>
    private const string LoDeClassic = "20261029163000_LoDeClassic";
    /// <summary>V133, after it: Lô Đề's admin — a new table (303's set result) with its assert-only trigger, two definer functions,
    /// their owners' grants; no lock a running draw holds.</summary>
    private const string LoDeAdmin = "20261029180000_LoDeAdmin";
    /// <summary>V134, after it: Lô Đề's admin pages — the board replaced, one definer function more and its grants; no table touched.</summary>
    private const string LoDeAdminPages = "20261030090000_LoDeAdminPages";
    /// <summary>V170, after it: the mini slot family — new tables and rows only, an account kind, three closed switches; no lock a running round holds.</summary>
    private const string MiniSlot = "20261101020000_MiniSlot";
    /// <summary>V171, after it: P7b takes the spins — a CHECK widened on a table of a few rows, an index on the new table, grants, functions replaced.</summary>
    private const string MiniSlotCompaction = "20261101021000_MiniSlotCompaction";
    /// <summary>V172, after it: the mini slots' admin page — functions and grants; no table is rewritten.</summary>
    private const string MiniSlotAdmin = "20261101022000_MiniSlotAdmin";
    /// <summary>V098, after it: how much of a card game's rounds its bots give away — three columns with defaults and a CHECK on a small table, the journal's CHECKs replaced; no lock a running round holds.</summary>
    private const string CardBotGive = "20261031000000_CardBotGive";
    /// <summary>V160, after it: Blackjack — new tables, an escrow kind, its lease and its switch (closed); no lock a running game holds.</summary>
    private const string Blackjack = "20261101010000_Blackjack";
    /// <summary>V161, after it: P7b takes Blackjack's rounds — a CHECK widened, an index on its new table, grants, functions replaced.</summary>
    private const string BlackjackCompaction = "20261101011000_BlackjackCompaction";
    /// <summary>V180, after it: Trên Dưới — new tables, its escrow kind and its switch (closed), new rows only; no lock a running round holds.</summary>
    private const string TrenDuoi = "20261101030000_TrenDuoi";
    /// <summary>V182, after it: Trên Dưới's levers — two new tables, functions, grants; no lock a running session holds.</summary>
    private const string TrenDuoiAdmin = "20261101031000_TrenDuoiAdmin";
    /// <summary>V181, after it: P7b takes Trên Dưới's sessions — a CHECK widened, an index on its new table, grants, functions replaced.</summary>
    private const string TrenDuoiCompaction = "20261101032000_TrenDuoiCompaction";
    /// <summary>V190, after it: Roulette's tables, escrow kind 60, its lease and its switch (closed) — new tables and rows only.</summary>
    private const string Roulette = "20261101040000_Roulette";
    /// <summary>V191, after it: P7b takes Roulette's rounds — a CHECK widened, an index on its new table, grants, functions replaced.</summary>
    private const string RouletteCompaction = "20261101040100_RouletteCompaction";
    /// <summary>V192, after it: Roulette's admin board — one function, its grants and its owner.</summary>
    private const string RouletteAdminTable = "20261101040200_RouletteAdminTable";
    /// <summary>V193, after it: Roulette's jackpot — a pool row, a CHECK widened on a table of a few rows, a function, grants.</summary>
    private const string RouletteJackpot = "20261101040300_RouletteJackpot";
    /// <summary>V200, after it: Aviator's tables, escrow kind 61, its lease and its switch (closed) — new tables and reference rows; no lock a running round holds.</summary>
    private const string Aviator = "20261101050000_Aviator";
    /// <summary>V201, after it: P7b takes Aviator's rounds — a CHECK widened, an index on its new table, grants, functions replaced; no lock a running round holds.</summary>
    private const string AviatorCompaction = "20261101051000_AviatorCompaction";
    /// <summary>V202, after it: Aviator's levers on the crash point: a new table of a few rows, the round's guard replaced, two definer functions and their grants; no lock a running round holds.</summary>
    private const string AviatorLevers = "20261101052000_AviatorLevers";
    /// <summary>V121, after it (the lane's stamp, before V210's): Xì Tố's row among the card bots' settings, off — one row of a small table, no lock a running round holds.</summary>
    private const string XiToBots = "20261102120000_XiToBots";
    /// <summary>V210, after it: the admin's card games section reads the card tables — column grants alone; no lock a running round holds.</summary>
    private const string CardAdminRead = "20261105000000_CardAdminRead";
    /// <summary>V211, after it: the card games section's actions — three new tables without a foreign key, a NOLOGIN role, three definer functions and their grants; no lock a running round holds.</summary>
    private const string CardAdminActions = "20261105010000_CardAdminActions";
    /// <summary>V212, after it: the reconciliation's runs kept for the admin — a new table and grants; no lock a running round holds.</summary>
    private const string ReconcileRuns = "20261105020000_ReconcileRuns";
    /// <summary>V111, after it: Poker's row of bot settings, off — one row of a small table, no lock a running round holds.</summary>
    private const string PokerBots = "20261105100000_PokerBots";
    /// <summary>V270, after it: the jackpot's real players' shares — a column with a constant default, two functions replaced; no lock a running round holds.</summary>
    private const string JackpotWalletShares = "20261105120000_JackpotWalletShares";
    /// <summary>V173, after it: the mini slots' bots — a new table, functions and grants, the board replaced; no table a spin reads is altered.</summary>
    private const string MiniSlotBots = "20261105130000_MiniSlotBots";
    /// <summary>V203, after it: Aviator's jackpot — the pool's row, two columns with constant defaults, a CHECK validated apart, guards and functions replaced.</summary>
    private const string AviatorJackpot = "20261105160000_AviatorJackpot";
    /// <summary>V105, after it: Rồng Hổ's admin board shows who plays — a read-only definer function replaced and three column grants; no lock a running round holds.</summary>
    private const string RongHoAdminPlayers = "20261105180000_RongHoAdminPlayers";
    /// <summary>V204, after it: Aviator's admin page, version 2 — its board replaced, two read functions, grants; no table touched.</summary>
    private const string AviatorAdminBoard = "20261105200000_AviatorAdminBoard";
    /// <summary>V174, after it: the mini slots' watch for the admin page — three reading functions and grants; nothing a spin reads is altered.</summary>
    private const string MiniSlotWatch = "20261105230000_MiniSlotWatch";
    /// <summary>V175, after it: a bot never pops — the operator's order function replaced, a column grant, the few orders waiting for a bot cancelled.</summary>
    private const string MiniSlotBotsNeverPop = "20261105233000_MiniSlotBotsNeverPop";
    /// <summary>V183, after it: Trên Dưới's bots — two new tables, a nullable column with a composite key to one of them, guards, functions and grants.</summary>
    private const string TrenDuoiBots = "20261106000000_TrenDuoiBots";
    /// <summary>V184, after it: Trên Dưới's admin board and its span of days — read-only definer functions replaced and added, grants; no lock a running session holds.</summary>
    private const string TrenDuoiAdminBoard = "20261106010000_TrenDuoiAdminBoard";
    /// <summary>V250, after it: Xèng's tables, escrow kind 65, its lease and its switch (closed) — new tables and reference rows; no lock a running round holds.</summary>
    private const string Xeng = "20261106040000_Xeng";
    /// <summary>V251, after it: P7b takes Xèng's rounds — a CHECK widened, an index on its new table, grants, functions replaced; no lock a running round holds.</summary>
    private const string XengCompaction = "20261106041000_XengCompaction";
    /// <summary>V252, after it: Xèng's admin board — one read-only function, its grants and its owner; nothing a running round holds a lock on.</summary>
    private const string XengAdminTable = "20261106042000_XengAdminTable";
    /// <summary>V243 (stamped after every migration production had applied, the lead's rule of 2026-11-06), after it: Keno's jackpots — two pool rows, two small tables, a trigger on a table of a few rows, functions, grants.</summary>
    private const string KenoJackpot = "20261106070000_KenoJackpot";
    /// <summary>V260, after it: Xì Dách's tables, seats, rounds, hands, bets, escrow kind 66, its sequence, lease and switch (closed) — new tables and rows only; no lock a running round holds.</summary>
    private const string XiHoangGia = "20261106124000_XiHoangGia";
    /// <summary>V261, after it: P7b takes Xì Dách's rounds — a CHECK widened, an index on its new table, grants, functions replaced; no lock a running round holds.</summary>
    private const string XiHoangGiaCompaction = "20261106125000_XiHoangGiaCompaction";
    /// <summary>V262, after it: Xì Dách's levers on the dealer's cards — the round's trigger function replaced (steered only false → true), a new table with its trigger, a set function, grants; the compaction untouched.</summary>
    private const string XiHoangGiaSteering = "20261106160000_XiHoangGiaSteering";
    /// <summary>V263, after it: Xì Dách's admin board — one reading function, its grants and its owner; no table touched.</summary>
    private const string XiHoangGiaAdminBoard = "20261106161000_XiHoangGiaAdminBoard";
    /// <summary>V310, after it: Poker AOF's levels, tables, sittings and hands, stack kind 69, its lease and its switch (closed) — new tables and rows only; no lock a running round holds.</summary>
    private const string PokerAof = "20261107100000_PokerAof";
    private const string PokerAofBots = "20261107101000_PokerAofBots";
    private const string PokerAofLevers = "20261107102000_PokerAofLevers";
    /// <summary>V320, after it: Chắn's lobby, tables, seats, rounds and moves, escrow kind 70, its sequences, lease and switch (closed) — new tables and rows only; no lock a running round holds.</summary>
    private const string Chan = "20261107110000_Chan";
    private const string ChanCompaction = "20261107111000_ChanCompaction";

    /// <summary>V322, after it: Chắn's levers — its settings, the players' orders, a round's steer: new tables and rows, triggers, grants; no lock a running round holds.</summary>
    private const string ChanLevers = "20261107112000_ChanLevers";

    /// <summary>V323, after it: Chắn's admin board — two SECURITY DEFINER reads owned by admin_board_reader, grants; no lock a running round holds.</summary>
    private const string ChanAdminBoard = "20261107113000_ChanAdminBoard";
    /// <summary>V340, after it: Bắn Cá's rooms, desks, sessions, batches, bullets and catches, escrow kind 72, its switch (closed) — new tables and rows only; no lock a running round holds.</summary>
    private const string BanCa = "20261107180000_BanCa";
    /// <summary>V341, after it: P7b takes Bắn Cá's closed sessions (kind 30, escrow 72) — a CHECK widened on a table of a few rows, grants, functions replaced.</summary>
    private const string BanCaCompaction = "20261107181000_BanCaCompaction";
    /// <summary>V342, after it: Bắn Cá's lasers and catches that take fish along — a new table, on game.banca_kill a column made nullable, two new ones and constraints (a short scan: the game is closed), grants.</summary>
    private const string BanCaFeatures = "20261107182000_BanCaFeatures";
    /// <summary>V343, after it: Bắn Cá's rooms 3 and 4 — new tables; a CHECK widened on game.banca_bullet; on game.banca_kill a column with a default, constraints and a trigger (a short scan: the game is closed); grants.</summary>
    private const string BanCaBosses = "20261107183000_BanCaBosses";
    /// <summary>V344, after it: P7b takes a Bắn Cá session's awards and pops — one function replaced, grants.</summary>
    private const string BanCaBossesCompaction = "20261107184000_BanCaBossesCompaction";
    /// <summary>V345, after it: Bắn Cá's frog gun — new tables; on game.banca_pop a unique constraint, on game.banca_kill two columns with defaults and constraints (a short scan: the game is closed); one function replaced; grants.</summary>
    private const string BanCaCannon = "20261107185000_BanCaCannon";
    /// <summary>V346, after it: Bắn Cá's levers and admin page — a new table; on game.banca_pop a nullable column and a foreign key to the new, empty table; functions and grants.</summary>
    private const string BanCaAdmin = "20261107186000_BanCaAdmin";
    /// <summary>V234, after it: Sun Rồng's admin page, version 2 — the board replaced, the business day and one round (admin_board_reader), one column grant; no table touched.</summary>
    private const string SunRongAdminBoard = "20261108010000_SunRongAdminBoard";
    /// <summary>V235, after it: Sun Rồng's pool numbers (the owner's of 2026-11-08) — one row of game.jackpot_pool updated; no lock a running round holds for long.</summary>
    private const string SunRongPool = "20261108011000_SunRongPool";
    /// <summary>V350, after it: the slots' virtual boards (docs/THIET-KE-SLOT-LON.md §19) — a new table and its rows, a function and grants; nothing a spin reads.</summary>
    private const string SlotVirtualBoard = "20261108200000_SlotVirtualBoard";
    /// <summary>V294, after it: Kỳ Lân's admin page, version 2 — the board replaced, the business day and one round (admin_board_reader); no table touched, no new grant.</summary>
    private const string QilinAdminBoard = "20261110120000_QilinAdminBoard";
    /// <summary>V266, after it: Xì Hoàng Gia's admin page, version 2 — the board replaced, the business day and one round (admin_board_reader), column grants to it; no table touched.</summary>
    private const string XiHoangGiaAdminVersion2 = "20261111090000_XiHoangGiaAdminVersion2";
    private const string PokerAofAdminDay = "20261111100000_PokerAofAdminDay";
    /// <summary>V324, after it: Chắn's admin page, version 2 — reads only: two functions added, two replaced; no lock a running round holds.</summary>
    private const string ChanAdminBoardV2 = "20261111101000_ChanAdminBoardV2";
    private const string SicboAdminBoardV2 = "20261111130000_SicboAdminBoardV2";
    /// <summary>V347, after it: Bắn Cá's virtual pops (docs/THIET-KE-BAN-CA.md §12.3) — a new table and its two rows, two functions and grants; nothing a shot reads.</summary>
    private const string BanCaVirtualBoard = "20261111140000_BanCaVirtualBoard";
    /// <summary>V348, after it: Bắn Cá's admin section, its reads — three SECURITY DEFINER reads owned by admin_board_reader, column grants; no table touched.</summary>
    private const string BanCaAdminSection = "20261111141000_BanCaAdminSection";
    /// <summary>V349, after it: Bắn Cá's statistics, players and guests' switch — a new table of one row, four functions, grants; nothing a shot reads or holds.</summary>
    private const string BanCaAdminStats = "20261111142000_BanCaAdminStats";
    /// <summary>V337, after it: Cờ Úp's admin page, version 2 — reads only: two functions added, two replaced; no lock a running round holds.</summary>
    private const string CoUpAdminBoardV2 = "20261111150000_CoUpAdminBoardV2";
    /// <summary>V351 (Live lane), after it: the live games' token vault — two new tables (game.live_token_vault, game.live_video_token) and their grants; no lock anything holds, no ledger kind.</summary>
    private const string LiveTokenVault = "20261112160000_LiveTokenVault";
    /// <summary>V352 (Live lane), after it: the live games' upstream round mirror — the new table game.live_round and its grants; no lock anything holds, no ledger kind.</summary>
    private const string LiveRound = "20261112161000_LiveRound";
    /// <summary>V353 (Live core lane), after it: the round mirror takes the nine live games — a CHECK widened, two columns, a write-once trigger, a new conflict table and its grants; nothing a running round holds, no ledger kind.</summary>
    private const string LiveFeedNineGames = "20261112170000_LiveFeedNineGames";
    /// <summary>V354 (Live core lane), after it: Rồng Hổ C5's results in one form — rows rewritten and conflicts dropped, its write-once trigger off for that one UPDATE inside the migration; a short lock on the mirror, no ledger kind.</summary>
    private const string LiveRongHoResultForm = "20261112170100_LiveRongHoResultForm";
    /// <summary>V355 (Live core lane), after it: the live monitor's read-only login role — a role, its settings and one grant; no lock anything holds, no ledger kind.</summary>
    private const string LiveMonitorReader = "20261112170200_LiveMonitorReader";
    /// <summary>V356 (Live core lane), after it: the live games' money layer — three new tables, their triggers, escrow kind 73, nine lease rows and nine closed switches, grants; no table a running round of another game holds.</summary>
    private const string LiveMoney = "20261112171000_LiveMoney";
    /// <summary>V357 (Live core lane), after it: P7b for the live rounds — the batch kind check widened on a table of a few rows, an index on a table the closed games keep empty, grants, functions replaced.</summary>
    private const string LiveCompaction = "20261112172000_LiveCompaction";
    /// <summary>V358 (Live core lane), after it: the operator's void reason — a CHECK replaced on a table the closed games keep empty.</summary>
    private const string LiveOperatorVoid = "20261112173000_LiveOperatorVoid";
    /// <summary>V359 (Live core lane), after it: the C5 pages' agent tickets — a new table, grants.</summary>
    private const string LiveAgentTicket = "20261112174000_LiveAgentTicket";

    /// <summary>V385 (Live core lane, live-core-3), after it: the live games' tips — a new table, the account kind 74 and its one account.</summary>
    private const string LiveTips = "20261113180000_LiveTips";

    /// <summary>V386 (Live core lane, live-core-3), after it: the live tables' own chat — a new table.</summary>
    private const string LiveChat = "20261113181000_LiveChat";

    /// <summary>V387 (Live core lane, C3a.2), after it: each video ticket keeps its operator page and its JWT expiry.</summary>
    private const string LiveVideoPages = "20261113190000_LiveVideoPages";

    /// <summary>V388 (Live core lane, live-core-4), after it: the Sunwin feed keeps each round's jackpot, written once.</summary>
    private const string LiveJackpotFeed = "20261113200000_LiveJackpotFeed";

    /// <summary>V389 (Live core lane, live-core-4), after it: the guests shown at close, a pop and its shares — new tables.</summary>
    private const string LiveJackpot = "20261113201000_LiveJackpot";

    /// <summary>V430 (Live core lane, live-core-7), after it: every Sunwin jackpot pop of 305 and 306, written once — a new table.</summary>
    private const string LiveSunwinPop = "20261113202000_LiveSunwinPop";

    /// <summary>V431 (Live core lane, live-core-8), after it: the pops on rounds Sunwin did not pop removed (stops if one paid) — data only.</summary>
    private const string LiveJackpotSunwinsWord = "20261113203000_LiveJackpotSunwinsWord";

    /// <summary>V432 (Live 3-game polish, 2026-11-16), after it: identity.player.avatar_id — a nullable column, a check and a grant.</summary>
    private const string PlayerAvatar = "20261116120000_PlayerAvatar";

    /// <summary>V433 (Live core lane, C5 jackpot step A, 2026-11-17), after it: the round mirror's second jackpot meter (jackpot_amount_minor) and the upstream-pop history opened to the C5 jackpot games 324, 327, 329 — a nullable column with its CHECK, the write-once trigger replaced, a CHECK widened; no lock a running round holds.</summary>
    private const string LiveC5Jackpot = "20261117100000_LiveC5Jackpot";

    /// <summary>V440 (Bot Management lane, 2026-11-18), after it: the versioned bot settings — new tables, their assert-only triggers and grants.</summary>
    private const string BotSettings = "20261118100000_BotSettings";

    /// <summary>V441, after it: the bot settings' first version — rows only.</summary>
    private const string BotSettingsSeed = "20261118100100_BotSettingsSeed";

    /// <summary>V442, after it: the admin page's readers of the bots' stock — functions, their grants and their owner.</summary>
    private const string BotAdminReaders = "20261118100200_BotAdminReaders";

    /// <summary>V443, after it: the bot chat rooms' last lines kept across a deploy — a new table and its grants.</summary>
    private const string BotChatTail = "20261118100300_BotChatTail";

    /// <summary>V444, after it: the admin page sets Tài Xỉu's crowd numbers — one function, its grants and its owner.</summary>
    private const string AdminCrowdSettings = "20261118100400_AdminCrowdSettings";

    /// <summary>V450 (Live core lane, live-core-10, Đợt Live 2), after it: 313, 325, 328, 435 join the live games — four CHECKs widened (short scans) and the four games' lease rows and closed switches; no jackpot check widens.</summary>
    private const string LiveFourMoreGames = "20261119100000_LiveFourMoreGames";

    /// <summary>V451 (Live core lane, live-core-11), after it: a C5 round's lock and lightning on the mirror — two nullable columns, two CHECKs (short scans), the write-once and the bet-insert assertions replaced; no lock a running round holds beyond its lock timeout.</summary>
    private const string LiveLightning = "20261119101000_LiveLightning";
    /// <summary>V453 (Baccarat Long Bảo lane, Đợt Live 2), after it: a new bot settings version on the newest with game 328's row — rows only, no lock a running game holds.</summary>
    private const string BaccaratLongBaoBotSettings = "20261119110000_BaccaratLongBaoBotSettings";

    /// <summary>V455 (Roulette C5 lane, Đợt Live 2), after it: a new version of the bot settings with game 435's row — rows only, every
    /// game of the newest version kept; no lock a running round holds.</summary>
    private const string RouletteLiveBotSettings = "20261119120000_RouletteLiveBotSettings";
    private const string VoltaMatch = "20261119130000_VoltaMatch";
    private const string VoltaClassicBots = "20261119140000_VoltaClassicBots";
    private const string VoltaBalanceBots = "20261119150000_VoltaBalanceBots";

    /// <summary>V434 (Live core lane, C5 jackpot step B1, 2026-11-17; re-stamped at the merge of origin/main 2026-11-18, after every stamp of main and of Volta's lane, 20261119140000 the newest), after it: the money tables' game checks (ck_live_jackpot_pop_game, ck_live_guest_close_game) widened to the single-tier C5 jackpot games 324 and 327; two CHECKs dropped and re-added, no lock a running round holds.</summary>
    private const string LiveC5JackpotMoney = "20261120100000_LiveC5JackpotMoney";

    /// <summary>V435 (Live core lane, C5 jackpot step B2, 2026-11-18), after it: the money tables' game checks widened to the two-tier C5 jackpot game 329 as well; two CHECKs dropped and re-added, no lock a running round holds.</summary>
    private const string LiveC5JackpotTwoTier = "20261120101000_LiveC5JackpotTwoTier";

    /// <summary>V390 (cc30 respin lane, L2, 2026-11-18), after it: the cc30 slot family's tenth bet level — three CHECKs widened (pool, session, carry); no lock a running session holds.</summary>
    private const string Cc30SlotTenLevels = "20261120110000_Cc30SlotTenLevels";

    /// <summary>V391 (cc30 respin lane, L1, 2026-11-18), after it: the respin (command 5) a session may wait for and a step may be — two CHECKs widened; no lock a running session holds.</summary>
    private const string Cc30SlotRespin = "20261120111000_Cc30SlotRespin";

    /// <summary>V392 (cc30 respin lane, Bí Ngô, 2026-11-19), after it: Bí Ngô Ma Quái (429) — its 10 jackpots, its closed switch and its session game, rows only; no lock a running session holds.</summary>
    private const string Cc30SlotBiNgo = "20261120112000_Cc30SlotBiNgo";

    /// <summary>V410 (cc30 cascade lane, Tứ Thần Thú, 2026-11-19), after it: Tứ Thần Thú (411) — its 8 jackpots, its closed switch and its session game, rows only; no lock a running session holds.</summary>
    private const string Cc30SlotTuThanThu = "20261120120000_Cc30SlotTuThanThu";
    /// <summary>V400 (cc30 ways lane, Lân Sinh, 2026-11-19), after it: Lân Sinh Phú Quý (330) — its 40 jackpots, its closed switch and its session game, rows only; no lock a running session holds.</summary>
    private const string Cc30SlotLanSinh = "20261120130000_Cc30SlotLanSinh";

    /// <summary>V393 (cc30 respin lane, Frankenstein, 2026-11-19; stamped after V400), after it: Frankenstein (433) — its 10 jackpots, its closed switch and its session game, rows only; no lock a running session holds.</summary>
    private const string Cc30SlotFrankenstein = "20261120140000_Cc30SlotFrankenstein";
    /// <summary>V401 (cc30 ways lane, Tây Du, 2026-11-19; stamped after V393), after it: Tây Du (412) — its 18 jackpots, its closed switch and its session game, rows only; no lock a running session holds.</summary>
    private const string Cc30SlotTayDu = "20261120150000_Cc30SlotTayDu";
    /// <summary>V411 (cc30 cascade lane, Santa, 2026-11-19), after it: Santa Hậu Đậu (431) — its 10 jackpots, its closed switch and its session game, rows only; no lock a running session holds.</summary>
    private const string Cc30SlotSanta = "20261120160000_Cc30SlotSanta";

    /// <summary>V394 (cc30 respin lane, Momotaro, 2026-11-19), after it: Momotaro (432) — its 10 jackpots, its closed switch and its session game, rows only; no lock a running session holds.</summary>
    private const string Cc30SlotMomotaro = "20261120170000_Cc30SlotMomotaro";

    /// <summary>V420 (Lộc Mã Như Ý lane, 2026-11-21), after it: Lộc Mã Như Ý (333) — its 10 jackpots, its closed switch and its session game, rows only; no lock a running session holds.</summary>
    private const string Cc30SlotLocMaNhuY = "20261121100000_Cc30SlotLocMaNhuY";

    /// <summary>V470 (admin Slot lane, 2026-11-21), after it: the admin's Slot section, part one — the overview and who is playing now, three functions and column grants to admin_board_reader; no table touched.</summary>
    private const string SlotAdminOverview = "20261122000000_SlotAdminOverview";

    /// <summary>V471 (admin Slot lane, 2026-11-21), after it: the admin's Slot section, part two — the history of spins and sessions, one replayed: three functions and column grants to admin_board_reader; no table touched.</summary>
    private const string SlotAdminHistory = "20261122001000_SlotAdminHistory";

    /// <summary>V472 (admin Slot lane, 2026-11-21), after it: the slot games' daily summary — three new report tables, their row functions and builder owned by ledger_compactor, grants; no table a spin or a session holds is locked.</summary>
    private const string SlotDay = "20261122002000_SlotDay";

    /// <summary>V473 (admin Slot lane, 2026-11-21), after it: the admin's Slot section, part three — statistics and players, three functions owned by admin_board_reader; no table touched.</summary>
    private const string SlotAdminStats = "20261122003000_SlotAdminStats";

    /// <summary>V474 (admin Slot lane, 2026-11-21), after it: the admin's Slot section, part four — jackpots, operations and what an open cc30 session drew ahead: three functions owned by admin_board_reader, column grants (a session's state among them); no table touched.</summary>
    private const string SlotAdminOperations = "20261122004000_SlotAdminOperations";

    /// <summary>V475 (Nap Rut lane, 2026-11-22), after it: the admin's money adjustments, phase 1 — a NOLOGIN role, a new table, two functions and grants; nothing a running round holds is locked.</summary>
    private const string AdminMoneyAdjust = "20261123000000_AdminMoneyAdjust";

    /// <summary>V476 (Nap Rut lane, 2026-11-22), after it: a player's money requests, phase 2 — an account kind, five nullable columns and their CHECKs on a table of a few rows, one table, three functions and grants; nothing a running round holds is locked.</summary>
    private const string MoneyRequests = "20261123001000_MoneyRequests";

    /// <summary>V477 (Nap Rut lane, 2026-11-23), after it: the bank the deposit screen shows — five display columns on game.money_request_settings, a table of one row; nothing a running round holds is locked.</summary>
    private const string MoneyRequestBank = "20261123002000_MoneyRequestBank";

    /// <summary>V478 (Nap Rut lane, 2026-11-23), after it: many banks — a table of the banks, the chosen bank's column and its CHECK on game.admin_money_adjust (a few rows), functions and grants; nothing a running round holds is locked.</summary>
    private const string MoneyRequestBanks = "20261123003000_MoneyRequestBanks";

    /// <summary>V479 (Nap Rut lane, 2026-11-23), after it: data only — a bank note never changed by the admin emptied, on a few rows.</summary>
    private const string MoneyRequestBankNote = "20261123004000_MoneyRequestBankNote";

    /// <summary>V480 (News &amp; Mail lane, 2026-11-23), after it: the admin's news and mail as orders — a NOLOGIN role, four tables, SECURITY DEFINER functions and grants; no lobby table altered.</summary>
    private const string LobbyNewsMail = "20261123100000_LobbyNewsMail";

    /// <summary>V481 (News &amp; Mail lane, 2026-11-23), after it: automatic news — a counter on game.lobby_post_order and a column on lobby.news (tables of a few rows), three tables, functions and grants.</summary>
    private const string LobbyNewsAuto = "20261123110000_LobbyNewsAuto";

    /// <summary>V482 (News &amp; Mail lane, 2026-11-23), after it: virtual jackpot news — lobby.news's source column with a constant default and its CHECKs, a marker table, functions.</summary>
    private const string LobbyNewsVirtualJackpot = "20261123120000_LobbyNewsVirtualJackpot";

    /// <summary>V483 (News &amp; Mail lane, 2026-11-23), after it: the lobby ticker's lines — a table of at most ten rows and the admin's functions.</summary>
    private const string LobbyNotify = "20261123130000_LobbyNotify";

    /// <summary>V484 (News &amp; Mail lane, 2026-11-23), after it: the mail of a finished money request — two marker tables, functions and grants; game.admin_money_adjust is only read.</summary>
    private const string LobbyMoneyResultMail = "20261123140000_LobbyMoneyResultMail";

    /// <summary>V485 (News &amp; Mail lane, 2026-11-23), after it: the daily golden board — lobby.news's source CHECK widened, functions replaced.</summary>
    private const string LobbyNewsGoldenBoard = "20261123150000_LobbyNewsGoldenBoard";

    /// <summary>V486 (News &amp; Mail lane, 2026-11-23), after it: one column grant to news_mail_writer; no table touched.</summary>
    private const string AutoNewsSettingsGrant = "20261123160000_AutoNewsSettingsGrant";

    /// <summary>V487 (News &amp; Mail lane, 2026-11-23), after it: the automatic mails — a settings table and three marker tables, functions and grants.</summary>
    private const string LobbyAutoMail = "20261123170000_LobbyAutoMail";

    /// <summary>V490 (phone lane, 2026-11-24), after it: phone verification — seven identity tables, a NOLOGIN role, functions and grants; no money, no table a round holds.</summary>
    private const string PhoneVerification = "20261124100000_PhoneVerification";

    /// <summary>V491 (phone lane, 2026-11-25), after it: the admin's view of the phones — a NOLOGIN role, identity.phone_event's kind CHECK widened and its columns, definer functions.</summary>
    private const string PhoneAdmin = "20261124110000_PhoneAdmin";

    /// <summary>V492 (phone lane, 2026-11-25), after it: the bot's start link of a phone request — two nullable columns, their CHECKs and indexes on identity.phone_request (a small table) — and the new identity.player_email; no money, no table a round holds.</summary>
    private const string PhoneStartAndEmail = "20261124120000_PhoneStartAndEmail";

    /// <summary>V500 (data lifecycle lane, 2026-11-25), after it: a Blackjack room remembers its newest round — a nullable column on game.blackjack_room (twelve rows, metadata only, though the look at the rooms reads the table several times a second so the ALTER may give way), its backfill, a column grant.</summary>
    private const string BlackjackRoomLatestRound = "20261125100000_BlackjackRoomLatestRound";

    /// <summary>V501 (data lifecycle lane, 2026-11-25), after it: a Xì Dách table remembers its newest round — a nullable column on game.xidach_table (six rows, metadata only, though the driver's look reads the table five times a second so the ALTER may give way), its backfill moving seq as the table's trigger asks, a column grant.</summary>
    private const string XiDachTableLatestRound = "20261125101000_XiDachTableLatestRound";

    /// <summary>V502 (data lifecycle lane, 2026-11-25), after it: a Poker AOF table remembers its newest hand — a nullable column on game.poker_table (a few rows, metadata only), its backfill on open tables only (a closed table changes no more), a column grant.</summary>
    private const string PokerTableLatestHand = "20261125102000_PokerTableLatestHand";

    /// <summary>V503 (data lifecycle lane, 2026-11-25), after it: statement statistics — CREATE EXTENSION pg_stat_statements (its views and functions); no table touched. The server loads its library (deploy/compose.yml), which a test cluster need not.</summary>
    private const string StatementStatistics = "20261125103000_StatementStatistics";

    /// <summary>V504 (data lifecycle lane, 2026-11-25), after it: data retention — the NOLOGIN role retention_pruner, report.retention_run, and the SECURITY DEFINER prune functions of game.chat_message, game.live_round and game.lode_sheet_fetch; no column, no index, no row of a table that holds money touched.</summary>
    private const string DataRetention = "20261125104000_DataRetention";

    /// <summary>V505 (data lifecycle lane, 2026-11-25), after it: the table stack's rounds in the statistics — report.rollup_supplement (created empty), report.supplement_day (SECURITY DEFINER of ledger_compactor) and the readers' functions, report.player_lifetime replaced (an INVOKER read), grants; no statistics written, no function the running worker calls changed.</summary>
    private const string TableStackStatistics = "20261125105000_TableStackStatistics";
    private const string CardTableCompaction = "20261125106000_CardTableCompaction";
    private const string CardSeatTableIndex = "20261125107000_CardSeatTableIndex";
    private const string CardRoundTableIndex = "20261125108000_CardRoundTableIndex";

    /// <summary>V509 (data lifecycle lane, 2026-11-26), after it: the kept jackpot pops — the compactor's advisory lock taken first (it gives way to a compaction run), game.slot_pop_kept, game.cc30_slot_pop_kept and game.banca_pop_kept created empty (six foreign keys: SHARE ROW EXCLUSIVE on identity.player and ledger.compaction_batch while it applies), their grants, and ledger.compact_rounds replaced (V357's, with the block that keeps a batch's pops); no row of a table that holds money touched.</summary>
    private const string KeptJackpotPops = "20261125109000_KeptJackpotPops";

    /// <summary>V510 (data lifecycle lane, 2026-11-26), after it: the Chắn and Cờ Úp admin pages' lifetime — game.chan_admin_players and game.coup_admin_players replaced, same signatures (report.player_lifetime by the game); no table touched.</summary>
    private const string ChanCoUpAdminLifetime = "20261125110000_ChanCoUpAdminLifetime";

    /// <summary>V511 (data lifecycle lane, 2026-11-26), after it: autovacuum_vacuum_scale_factor 0.02 on nine of the tables P7b deletes from every night (the lead's list) — SHARE UPDATE EXCLUSIVE on each, which no reader or writer waits for (an autovacuum at work on one of them does make it wait); no row touched.</summary>
    private const string AutovacuumDailyDeletes = "20261125111000_AutovacuumDailyDeletes";

    /// <summary>V512 (data lifecycle lane, 2026-11-26), after it: report.host_check, what the VPS's nightly maintenance saw, written only through
    /// report.record_host_check (a NOLOGIN host_reporter of its own; EXECUTE for the runtime role) — a new role, table and function; no lock
    /// a running round holds.</summary>
    private const string HostCheck = "20261125112000_HostCheck";

    /// <summary>V513 (data lifecycle lane, 2026-11-26), after it: the admin's page "Bảo trì" — backoffice_app reads ledger.compaction_run and
    /// report.retention_run; grants only.</summary>
    private const string MaintenancePage = "20261125113000_MaintenancePage";

    /// <summary>V514 (data lifecycle lane, 2026-11-26), after it: report.compaction_attempt, one row for every attempt of the ledger's compaction,
    /// written only through report.record_compaction_attempt (a NOLOGIN compaction_reporter of its own; EXECUTE for the runtime role) — a new
    /// role, table and function; no lock a running round holds (its foreign key waits a moment for a compaction opening or finishing a run:
    /// deployed outside 04:30–05:00).</summary>
    private const string CompactionAttempt = "20261125114000_CompactionAttempt";

    /// <summary>V515 (data lifecycle lane, 2026-11-27), after it: report.host_sample, the machine's samples a minute, written only through
    /// report.record_host_sample (a NOLOGIN host_sampler of its own; EXECUTE for the runtime role), kept seven days by
    /// report.prune_host_sample (retention_pruner) — a new role, table and functions, and report.retention_run's family CHECK widened (a
    /// moment's lock on that table of a few rows); no lock a running round holds.</summary>
    private const string HostSample = "20261125115000_HostSample";

    /// <summary>V516 (data lifecycle lane, 2026-11-29), after it: the statement statistics the owner's alone — PUBLIC's SELECT on
    /// pg_stat_statements and pg_stat_statements_info and its EXECUTE on the extension's functions revoked, nothing granted; grants only, no
    /// table touched, no lock a running round holds.</summary>
    private const string StatementStatisticsPrivate = "20261125116000_StatementStatisticsPrivate";

    /// <summary>V520 (money lane, giftcodes, 2026-11-27), after it: game.giftcode_campaign / _code / _redemption / _miss, their CHECKs and
    /// assert-only triggers, a NOLOGIN giftcode_admin of its own and grants — new role and tables only. The foreign keys of three new tables to
    /// identity.player take a SHARE ROW EXCLUSIVE on it for a moment (writers of identity.player — a sign-up, a label, a password — wait that
    /// moment; the money's FOR KEY SHARE checks do not); no lock on ledger.*, lobby.mail or any table a running round holds.</summary>
    private const string Giftcodes = "20261127100000_Giftcodes";

    /// <summary>V521 (money lane, giftcodes, 2026-11-27), after it: the admin's giftcode functions (giftcode_admin, admin_board_reader) and
    /// grants on V520's tables — functions and grants only; no lock a running round holds.</summary>
    private const string GiftcodeAdmin = "20261127101000_GiftcodeAdmin";

    /// <summary>V522 (money lane, giftcodes, 2026-11-27), after it: the admin's list of a campaign's codes says who took each code — one read
    /// function replaced (same signature, owner and grants); no table touched, no lock a running round holds.</summary>
    private const string GiftcodeCodesTakenBy = "20261127102000_GiftcodeCodesTakenBy";

    /// <summary>V530 (News &amp; Mail lane, banners, 2026-11-27), after it: game.lobby_banner (the picture in the row, its sha256 a generated
    /// column), seven functions (news_mail_writer, admin_board_reader) and grants — a new table and functions only; no lock on any table a
    /// running round holds.</summary>
    private const string LobbyBanner = "20261127110000_LobbyBanner";

    /// <summary>V531 (News &amp; Mail lane, customer-care links, 2026-11-27), after it: game.lobby_support (one row), two functions and grants — a
    /// new table only; no lock a running round holds.</summary>
    private const string LobbySupport = "20261127111000_LobbySupport";

    /// <summary>V540 (player detail lane, 2026-11-27), after it: the admin's player detail page reads — admin_board_reader's functions,
    /// column grants, and an index on audit.event (target); no lock a running round holds.</summary>
    private const string PlayerDetail = "20261127120000_PlayerDetail";

    /// <summary>V541 (player detail lane, 2026-11-27), after it: identity.player_restriction and player_admin's functions; two CHECKs on
    /// identity.player and identity.login replaced (ACCESS EXCLUSIVE on each until the commit; small tables, millisecond scans).</summary>
    private const string PlayerRestriction = "20261127121000_PlayerRestriction";

    /// <summary>V542 (player detail lane, 2026-11-28), after it: player_admin's two functions of a person's game bans; nothing locked but
    /// the catalog.</summary>
    private const string PlayerGameBan = "20261127122000_PlayerGameBan";
    private const string PlayerChatBan = "20261127123000_PlayerChatBan";
    private const string LiveRelayWrittenXid = "20261128100000_LiveRelayWrittenXid";
    private const string LiveRelayRoundIndex = "20261128101000_LiveRelayRoundIndex";
    private const string LiveRelayConsumer = "20261128102000_LiveRelayConsumer";
    private const string LiveRelayReceiver = "20261128103000_LiveRelayReceiver";
    private const string SicboNonBindingCommit = "20261208120000_SicboNonBindingCommit";
    /// <summary>V555, after it: P7b takes Lô Đề Nhanh's set results with their draws — a grant and ledger.compact_rounds replaced, under the compactor's lock.</summary>
    private const string CompactionLoDeSetResults = "20261209100000_CompactionLoDeSetResults";
    /// <summary>V556, after it: the operations alerts — a NOLOGIN role, three new report tables, their definer functions and grants; no lock any game or money path holds.</summary>
    private const string OpsAlerts = "20261211100000_OpsAlerts";
    /// <summary>V557, after it: a compaction run may end partly or be marked abandoned — three nullable columns and a CHECK on ledger.compaction_run, two definer functions, report.build_slot_day replaced, under the compactor's lock; no lock any game or money path holds.</summary>
    private const string CompactionPartialRuns = "20261211110000_CompactionPartialRuns";
    /// <summary>V558, after it: one index on ledger.compaction_batch (a few hundred rows, written once a night), under the compactor's lock; no lock any game or money path holds — a slot spin only reads the table.</summary>
    private const string CompactionBatchReach = "20261211120000_CompactionBatchReach";
    /// <summary>V559, after it: one nullable column on backoffice.session and its column grant — catalog only, no rewrite; the admin host alone touches the table, never a game or money path.</summary>
    private const string SessionStepUp = "20261211130000_SessionStepUp";
    /// <summary>V560, after it: the background tasks — a NOLOGIN role, two new report tables (two task rows seeded), one definer function and its grants; no lock any game or money path holds.</summary>
    private const string BackgroundTasks = "20261212100000_BackgroundTasks";
    /// <summary>V561, after it: the maintenance schedule — a NOLOGIN role, two new game tables (the owner's accounts seeded onto the pass list),
    /// definer functions and grants; identity.login's revoke_reason CHECK replaced (ACCESS EXCLUSIVE on it until the commit; a millisecond scan, as V541's).</summary>
    private const string MaintenanceWindows = "20261212110000_MaintenanceWindows";
    /// <summary>V570, after it: the database's portal, stamped by the migrator (a new schema and table nobody uses yet).</summary>
    private const string DatabasePortal = "20261212200000_DatabasePortal";
    /// <summary>V571, after it: Kim Cuong AnyTwo under the canonical id 2202, its switch (closed) and three jackpot pools: new rows only.</summary>
    private const string KimCuongAnyTwo = "20261212201000_KimCuongAnyTwo";
    /// <summary>V572, after it: Sam Loc PairStraights under the canonical id 2002, its row of game.card_game and its switch (closed): new rows only.</summary>
    private const string SamLocPairStraights = "20261212202000_SamLocPairStraights";
    /// <summary>V575, after it: identity.captcha, the gen-B portals' image captcha (a new table nobody uses yet).</summary>
    private const string IdentityCaptcha = "20261212220000_IdentityCaptcha";
    /// <summary>V576, after it: Tai Xiu's virtual jackpot pool row (100) in game.jackpot_pool, a state row and no ledger account: one new row only.</summary>
    private const string TaiXiuJackpotPool = "20261212221000_TaiXiuJackpotPool";

    /// <summary>V577, after it: Tai Xiu's jackpot ask (jackpot_asker) and the board's pool read (admin_board_reader): two functions and column grants, no table altered.</summary>
    private const string TaiXiuJackpotAsk = "20261212222000_TaiXiuJackpotAsk";
    /// <summary>V573, after it: Aviator Classic under the canonical id 2506, its lease row and its switch (closed): new rows only.</summary>
    private const string AviatorClassic = "20261214001000_AviatorClassic";
    /// <summary>
    /// V587, after it: Live Tài Xỉu 2305 and Live Xóc Đĩa 2306 of the gen-B portals join the live games — the four live CHECKs widened
    /// NOT VALID (no scan) and the two games' lease rows and closed switches; no row updated.
    /// </summary>
    private const string LiveGenBGames = "20261214040000_LiveGenBGames";
    /// <summary>V588, after it: V587's four CHECKs validated in a transaction of their own (SHARE UPDATE EXCLUSIVE: writes go on).</summary>
    private const string LiveGenBGamesValidate = "20261214041000_LiveGenBGamesValidate";

    /// <summary>V579, after it: Phỏm RisingEats under the canonical id 2008, its row of game.card_game and its switch (closed): new rows only.</summary>
    private const string PhomRisingEats = "20261214055000_PhomRisingEats";

    /// <summary>V580, after it: Mậu Binh ScaledScoops under the canonical id 2004, its row of game.card_game and its switch (closed): new rows only.</summary>
    private const string MauBinhScaledScoops = "20261214002000_MauBinhScaledScoops";

    /// <summary>V581, after it: Tài Xỉu MD5 (2100), its lease and switch (closed), account kind 75 and 2100's fund, three new tables: new rows and tables only; its foreign keys into game.round, game.game_switch and ledger.account take those tables' SHARE ROW EXCLUSIVE locks until it commits (rounds and balances wait for its short rest), each asked under the migrator's lock timeout.</summary>
    private const string TaiXiuMd5 = "20261214053000_TaiXiuMd5";

    /// <summary>V590, after it: Bắn Cá's room-keyed tables keyed by game too, Hải Thần (2400) as copies of Thiềm Thừ's (400) rows, its switch (closed): its ALTERs take the Bắn Cá tables' ACCESS EXCLUSIVE locks until it commits (batches of open sessions wait for its short rest; the tables are small), each asked under the migrator's lock timeout; old hosts read the copies (step B2a's window).</summary>
    private const string BanCaHaiThan = "20261214060000_BanCaHaiThan";

    /// <summary>V591, after it (deployed on its own, after V590): banca_pop.game_id loses its DEFAULT and banca_bot_settings its column id — catalog only, each table's ACCESS EXCLUSIVE lock until it commits (a pop's batch and the hosts' read of the guests' switch wait for its short rest), each asked under the migrator's lock timeout; the admin's thirteen Bắn Cá functions dropped and created again with the version first (the admin before it answers 500 on its Bắn Cá page until the new admin is up).</summary>
    private const string BanCaAdminVersions = "20261214061000_BanCaAdminVersions";

    /// <summary>V600, after it (deployed after V590 and V591): Hải Thần's (2400) rooms 1 and 3 take seven levels, room 3's jackpot seed 5 000 000, a CHECK of the levels by version on game.banca_room — two rows and one row updated, then the room table's ACCESS EXCLUSIVE lock until it commits (the hosts' reads of the rooms and levers wait for its short rest), asked under the migrator's lock timeout; refused whole while a 2400 desk exists or 2400's jackpot account holds an entry.</summary>
    private const string BanCaHaiThanLevels = "20261215080000_BanCaHaiThanLevels";

    /// <summary>V582, after it (Tài Xỉu MD5's M4): game.house_fund_move takes the admin's key request_id (a drawn default rewrites the small table no round writes, under its ACCESS EXCLUSIVE lock, then the default goes) and a UNIQUE on it built under the same lock; grants and a new SECURITY DEFINER function touch no table — the lock asked under the migrator's lock timeout, the worker's pass waits for it briefly.</summary>
    private const string HouseFundAdmin = "20261215090000_HouseFundAdmin";

    /// <summary>V601, after it (deployed after V600 and V582): Hải Thần's mini boss and lucky fish — a new table game.banca_miniboss; game.banca_kill takes a column lucky with a constant default (kept in the catalog: no rewrite) and a CHECK added NOT VALID; game.banca_award's kind CHECK dropped and added again NOT VALID with kind 4 — no row read or changed, each table's ACCESS EXCLUSIVE lock for its catalog change until it commits (a batch's write waits for its short rest), each asked under the migrator's lock timeout.</summary>
    private const string BanCaMiniBoss = "20261215092000_BanCaMiniBoss";

    /// <summary>V602, after it: V601's two CHECKs validated (SHARE UPDATE EXCLUSIVE: writes go on); a unique index of the boss's pieces and a partial index of the lucky kills built CONCURRENTLY, each statement outside a transaction — an index a failed build left INVALID dropped CONCURRENTLY first, so the migration runs again whole.</summary>
    private const string BanCaMiniBossValidate = "20261215093000_BanCaMiniBossValidate";

    /// <summary>V603, after it (Tài Xỉu MD5's M5): two assert-only triggers on game.taixiu_md5_round, a function replaced, V009's reused — no row read or written; CREATE TRIGGER takes the table's SHARE ROW EXCLUSIVE until it commits (a bet batch's write of the book waits for its short rest; 2100's switch is closed), asked under the migrator's lock timeout.</summary>
    private const string TaiXiuMd5BookLock = "20261215094000_TaiXiuMd5BookLock";

    /// <summary>V583, after it: Tiến Lên HeavyBombs (Đếm Lá) under the canonical id 2001, its row of game.card_game and its switch (closed): new rows only.</summary>
    private const string TienLenHeavyBombs = "20261215100000_TienLenHeavyBombs";

    /// <summary>V584, after it: Tiến Lên StakeMultiples (Miền Nam) under the canonical id 3001, its row of game.card_game and its switch (closed): new rows only.</summary>
    private const string TienLenStakeMultiples = "20261215101000_TienLenStakeMultiples";

    /// <summary>V604, after it: Liêng ThreeBettingRounds under the canonical id 2005, its row of game.card_game (money model 2) and its switch (closed): new rows only.</summary>
    private const string LiengThreeBettingRounds = "20261215105000_LiengThreeBettingRounds";

    /// <summary>V605, after it: Bắn Cá's gods' jackpots of Hải Thần's room 4 — a pot on what names a jackpot (constant default), keys and foreign keys of three columns, a CHECK NOT VALID, the room's rows, the admin's functions.</summary>
    private const string BanCaGods = "20261215106000_BanCaGods";

    /// <summary>V606, after it: V605's award CHECK validated, the golden god's items' index built CONCURRENTLY — outside a transaction.</summary>
    private const string BanCaGodsValidate = "20261215107000_BanCaGodsValidate";

    /// <summary>V607, after it: Xì Tố UncappedThreeStreets under the canonical id 2007, its row of game.card_game (money model 2) and its switch (closed): new rows only.</summary>
    private const string XiToUncappedThreeStreets = "20261215108000_XiToUncappedThreeStreets";

    /// <summary>V608, after it: Thần Tài WildPops under the canonical id 2204, its three pools and its switch (closed): new rows only.</summary>
    private const string ThanTaiWildPops = "20261215109000_ThanTaiWildPops";

    /// <summary>V585, after it: Xóc Đĩa SevenGates under the canonical id 2009, its lease row and its switch (closed), the two room CHECKs added back NOT VALID: new rows, no scan.</summary>
    private const string XocDiaSevenGates = "20261215110000_XocDiaSevenGates";

    /// <summary>V609, after it: V585's two room CHECKs validated under SHARE UPDATE EXCLUSIVE — the hosts' writes go on.</summary>
    private const string XocDiaSevenGatesValidate = "20261215111000_XocDiaSevenGatesValidate";
    private const string LoDeMd5 = "20261220070000_LoDeMd5";
    private const string LoDeMd5Validate = "20261220070100_LoDeMd5Validate";
    /// <summary>V720, after it: Xì Dách's "chống non" setting keyed by player and version — a column with a constant default, its keys and CHECK on a table of a row a player.</summary>
    private const string XiDachSettingPerVersion = "20261220100000_XiDachSettingPerVersion";

    /// <summary>V690, after it: Keno 2415's own tables, escrow kind 76, its lease and its switch (closed) — new tables and rows only; one foreign key into identity.player.</summary>
    private const string KenoTwentyOfEighty = "20261220080000_KenoTwentyOfEighty";

    /// <summary>V691, after it: Keno 2415's admin board — one function, its grants and its owner.</summary>
    private const string KenoTwentyOfEightyAdminTable = "20261220080100_KenoTwentyOfEightyAdminTable";

    /// <summary>
    /// V670, after it: Aviator Classic's numbers and jackpot — game.aviator_version (a new table of two rows), Classic's pool row, the three
    /// rate CHECKs of the round, the bet and the order dropped and added back NOT VALID (ACCESS EXCLUSIVE on each table for the swap, no
    /// scan), three functions replaced; no row updated.
    /// </summary>
    private const string AviatorClassicJackpot = "20261220060000_AviatorClassicJackpot";

    /// <summary>V671, after it: V670's three rate CHECKs validated under SHARE UPDATE EXCLUSIVE — the hosts' writes go on.</summary>
    private const string AviatorClassicJackpotValidate = "20261220061000_AviatorClassicJackpotValidate";

    /// <summary>V640, after it: Bầu Cua FourReels under the canonical id 2012, its lease row, its switch (closed) and its pool; two NULL columns on game.baucua_round with two CHECKs NOT VALID: no scan; the round's trigger and the board's function replaced.</summary>
    private const string BauCuaFourReels = "20261220030000_BauCuaFourReels";

    /// <summary>V641, after it: V640's two CHECKs validated under SHARE UPDATE EXCLUSIVE — the hosts' writes go on.</summary>
    private const string BauCuaFourReelsValidate = "20261220031000_BauCuaFourReelsValidate";

    /// <summary>V672, after it: the bet's guard replaced with one clause more (a bet whose automatic rate the bird reached is never lost) — CREATE OR REPLACE, no lock a running round holds.</summary>
    private const string AviatorAutoRateGuard = "20261220062000_AviatorAutoRateGuard";

    /// <summary>V673, after it: the bet's guard replaced again, its automatic rate fixed once it leaves open — CREATE OR REPLACE, no lock beyond the function's.</summary>
    private const string AviatorAutoRateKept = "20261220063000_AviatorAutoRateKept";

    /// <summary>V710: Bầu Cua Bonus (3012) — its lease and switch, closed; a round's bonus cells, their CHECKs NOT VALID and their trigger.</summary>
    private const string BauCuaBonus = "20261220090000_BauCuaBonus";

    /// <summary>V711: V710's two CHECKs validated in a transaction of their own.</summary>
    private const string BauCuaBonusValidate = "20261220090100_BauCuaBonusValidate";
    /// <summary>V721, after it: Xì Dách AutoDrawTo21 (2422) — its switch (closed), lease and public tables; an index on xidach_bet built under SHARE; V720's window default and key dropped; a column grant.</summary>
    private const string XiDachAutoDrawTo21 = "20261220101000_XiDachAutoDrawTo21";

    /// <summary>V730, after it: Sun Rồng, Kỳ Lân and Xèng leave — their switches, the rows that point at them and their lease rows deleted; no lock a running round of another game holds.</summary>
    private const string RemoveSunRongQilinXeng = "20261221010000_RemoveSunRongQilinXeng";

    /// <summary>V731, after it: Chắn, Cờ Úp and Blackjack leave — their switches, the rows that point at them and their lease rows deleted; no lock a running round of another game holds.</summary>
    private const string RemoveChanCoUpBlackjack = "20261221020000_RemoveChanCoUpBlackjack";
    /// <summary>V732, after it: sixteen slot games leave — their switches, the rows that point at them and their lease rows deleted; no lock a running round of another game holds.</summary>
    private const string RemoveSlotGames = "20261221030000_RemoveSlotGames";

    /// <summary>V733: Keno (415), Xì Dách Hoàng Gia (422) and Poker AOF (426) removed — their switches, lease rows and the rows naming their switches.</summary>
    private const string RemoveGames426And415And422 = "20261221040000_RemoveGames426And415And422";

    /// <summary>V734: Roulette 3D (427) and Rồng Hổ (507) removed — their switches, lease rows and the rows naming their switches.</summary>
    private const string RemoveGames427And507 = "20261221050000_RemoveGames427And507";

    /// <summary>V735: Sunwin's versions — Bầu Cua 16 and 12, Xóc Đĩa 14 and 9, Lô Đề 303, Aviator 506 — removed: their switches, lease rows and the rows naming their switches.</summary>
    private const string RemoveSunwinVersions = "20261221060000_RemoveSunwinVersions";

    /// <summary>V736, after it: Tài Xỉu Live, Xóc Đĩa Live, Volta S and Xóc Đĩa Jackpot leave — their switches, the rows that point at them and their lease rows deleted; the Live tables, which the relay writes, untouched.</summary>
    private const string RemoveLiveGames305306325329 = "20261221070000_RemoveLiveGames305306325329";

    /// <summary>V737: Xì Dách plays public tables alone — no change; refused while a solo table, a solo round or a hand, bet or move on another hand than 0 is there.</summary>
    private const string XiDachPublicTablesOnly = "20261221080000_XiDachPublicTablesOnly";

    /// <summary>V750: Bát Môn's tables, its round escrow (account kind 77), its switch closed.</summary>
    private const string BatMon = "20261222010000_BatMon";

    /// <summary>V752: Bát Môn's admin board and jackpot ask — two definer functions, their grants and owners; no lock a running round holds.</summary>
    private const string BatMonAdmin = "20261222020000_BatMonAdmin";

    /// <summary>V760, after it: Catte (603) — its switch (closed) and its row of game.card_game: new rows only, no table altered.</summary>
    private const string CatteTable = "20261222100000_CatteTable";
    /// <summary>V770, after it: Tài Xỉu MD5 pays out of the house's capital — game.house_fund_move locked against writes while it runs, an INSERT revoked, a precondition that reads, a function and grants: no table altered.</summary>
    private const string TaiXiuMd5HouseCapital = "20261222200000_TaiXiuMd5HouseCapital";
    /// <summary>V771, after it: Tài Xỉu MD5's virtual table — a new bot settings version with its row: new rows only, no table altered.</summary>
    private const string TaiXiuMd5BotSettings = "20261222210000_TaiXiuMd5BotSettings";

    /// <summary>
    /// V761, after it: the house-paid leg of a card round — a column with a constant default on game.card_game and on game.card_round
    /// (no rewrite), the round's check added NOT VALID, an assert-only trigger: no scan under the lock.
    /// </summary>
    private const string CardRoundHousePaid = "20261222110000_CardRoundHousePaid";

    /// <summary>V762, after it: V761's check validated in a transaction of its own (SHARE UPDATE EXCLUSIVE: the writers go on).</summary>
    private const string CardRoundHousePaidValidate = "20261222120000_CardRoundHousePaidValidate";

    /// <summary>V763, after it: Cào Rùa (604) — its switch (closed) and its row of game.card_game (house_bonus_stakes 3): new rows only, no table altered.</summary>
    private const string CaoRuaTable = "20261222130000_CaoRuaTable";
    /// <summary>V790, after it: Tam Hoa's tables, its round escrow (account kind 78), its switch closed and its jackpot pool — new tables and rows only; no lock a running round holds.</summary>
    private const string TamHoa = "20261223100000_TamHoa";

    /// <summary>
    /// V772: Tài Xỉu 100's jackpot pops by the round's own result — game.jackpot_pop.origin (a constant default: the catalogue alone) with
    /// two CHECKs scanning a few rows under the ALTER's short lock, an assert-only BEFORE INSERT trigger, column grants and the admin board
    /// replaced in place.
    /// </summary>
    private const string TaiXiuJackpotByRule = "20261222220000_TaiXiuJackpotByRule";

    /// <summary>
    /// V773, after it: Tài Xỉu MD5's virtual table at Tài Xỉu's size and its virtual top — a new bot settings version with every game's row:
    /// new rows only, no table altered.
    /// </summary>
    private const string TaiXiuMd5BotSettingsPeak = "20261222230000_TaiXiuMd5BotSettingsPeak";

    /// <summary>V792: Tam Hoa's admin board and jackpot ask — two definer functions, their grants and owners; no lock a running round holds.</summary>
    private const string TamHoaAdmin = "20261223120000_TamHoaAdmin";

    /// <summary>
    /// V774: a pop by the game's rule is Tài Xỉu's alone — one CHECK on game.jackpot_pop, validated as it is added: a scan of a few rows
    /// under the ALTER's short lock.
    /// </summary>
    private const string JackpotPopRuleGame = "20261224100000_JackpotPopRuleGame";

    /// <summary>
    /// V775: the generation-B quests with a reward — five new tables in lobby, the catalog's eight rows, assert-only triggers and grants; the
    /// foreign keys to identity.player take its lock for a moment, nothing a running round holds.
    /// </summary>
    private const string Quests = "20261224100100_Quests";

    /// <summary>
    /// V764: the generation-B card games' bots on — seven new rows of game.card_bot_settings and one row's flag: a small table with no
    /// trigger, read by the game host every two seconds; nothing a running round holds.
    /// </summary>
    private const string CardBotsGenerationB = "20261226100000_CardBotsGenerationB";

    /// <summary>
    /// V800: 2009's ten rooms, its four house rooms 6 to 9 beside its six tables — the three room CHECKs of Xóc Đĩa's round, chat and
    /// set-cầu dropped and added again NOT VALID: no scan under the lock.
    /// </summary>
    private const string XocDiaSevenGatesHouseRooms = "20261225100000_XocDiaSevenGatesHouseRooms";

    /// <summary>V801: V800's three CHECKs validated in a transaction of their own.</summary>
    private const string XocDiaSevenGatesHouseRoomsValidate = "20261225100100_XocDiaSevenGatesHouseRoomsValidate";

    /// <summary>
    /// V802: Xóc Đĩa 2009's guests in its house rooms — a new bot settings version with every game's row, 9's and 14's emptied: new rows
    /// only, no table altered.
    /// </summary>
    private const string XocDiaSevenGatesBotSettings = "20261225100200_XocDiaSevenGatesBotSettings";

    /// <summary>
    /// V765, after V764: Tiến Lên 2001's and 3001's bots on — two new rows of game.card_bot_settings: a small table with no trigger, read by
    /// the game host every two seconds; nothing a running round holds.
    /// </summary>
    private const string CardBotsTienLen = "20261226101000_CardBotsTienLen";

    /// <summary>
    /// V810, after V765: Live Tài Xỉu 2305's and Live Xóc Đĩa 2306's guests — a new bot settings version with every game's row, 305's and 306's
    /// emptied: new rows only, no table altered.
    /// </summary>
    private const string LiveGenBBotSettings = "20261227040000_LiveGenBBotSettings";

    /// <summary>
    /// V811, after V810: the jackpots of 2305 and 2306 — two pool rows, an ask function and a read-only one, column grants on the live rounds and
    /// bets (catalog rows; no lock on the tables a running round waits on); no table altered.
    /// </summary>
    private const string LiveGenBJackpot = "20261227040100_LiveGenBJackpot";

    /// <summary>V850: Lô Đề Siêu Tốc MD5's admin page — two reading functions, their grants and their owner; no table touched.</summary>
    private const string LoDeMd5Admin = "20261227050000_LoDeMd5Admin";

    /// <summary>V970: Tài Xỉu's lever page — read-only functions and their grants; no table altered, no lock a running round waits on.</summary>
    private const string TaiXiuAdminRounds = "20261227180000_TaiXiuAdminRounds";

    /// <summary>V975: what each room's virtual table shows, a new table, and Xóc Đĩa's admin board replaced to read it; no table altered.</summary>
    private const string VirtualTablesShown = "20261227190000_VirtualTablesShown";

    /// <summary>V971: Tài Xỉu MD5's lever page — a view over closed rounds, a read-only function and their grants; no table altered.</summary>
    private const string TaiXiuMd5AdminStrings = "20261227232000_TaiXiuMd5AdminStrings";

    /// <summary>
    /// V980: Bầu Cua 2012's jackpot seed and pool raised to 50,000,000 — one row of game.jackpot_pool, by its key: at most the wait of one
    /// round's close, which holds the row while it adds the round's share.
    /// </summary>
    private const string BauCuaFourReelsJackpotSeed = "20261227200000_BauCuaFourReelsJackpotSeed";

    /// <summary>
    /// V981: Bầu Cua 2012's row of the bot settings, in a new version, and games 12, 16, 422 and 427 emptied — rows added to
    /// game.bot_settings_version and game.bot_game_settings, which only the admin's save writes and nobody waits for.
    /// </summary>
    private const string BauCuaFourReelsBotSettings = "20261227200100_BauCuaFourReelsBotSettings";

    /// <summary>V982: Bầu Cua's admin functions, one replaced and two made, and the reader's grant on game.baucua_bet: no row read or written.</summary>
    private const string BauCuaAdminBoard = "20261227200200_BauCuaAdminBoard";

    /// <summary>V985: Bát Môn 601's guests — a new version of the bot settings, rows added to two small tables; nothing a round writes is held.</summary>
    private const string BatMonBotSettings = "20261227210000_BatMonBotSettings";

    /// <summary>V986: a column with a constant default on game.batmon_round and its CHECK, which reads that table once.</summary>
    private const string BatMonRulesVersion = "20261227210100_BatMonRulesVersion";

    /// <summary>V987: Bát Môn's admin board, one function replaced: no row read or written.</summary>
    private const string BatMonAdminVirtual = "20261227210200_BatMonAdminVirtual";

    /// <summary>
    /// V990: Aviator Classic 2506's virtual table — a new bot settings version with every game's row, 303's, 506's, 507's and 508's emptied:
    /// new rows only, no table altered.
    /// </summary>
    private const string AviatorClassicBotSettings = "20261227220000_AviatorClassicBotSettings";

    /// <summary>
    /// V845: Siêu Tốc MD5 2303's virtual table — a new bot settings version, every game's row and 2303's: new rows only, no table altered.
    /// </summary>
    private const string LoDeMd5BotSettings = "20261227234000_LoDeMd5BotSettings";

    /// <summary>V830: the lobby's season and support links — a new table of one row, three functions and grants.</summary>
    private const string LobbyLook = "20261228000000_LobbyLook";

    /// <summary>
    /// V831: what a tap on a lobby banner does on the generation-B wire — two columns with a constant default and one CHECK on a table of at
    /// most ten rows, one function made and one replaced, grants; no lock a running round holds.
    /// </summary>
    private const string LobbyBannerTap = "20261228000100_LobbyBannerTap";

    /// <summary>V995: the rankings' virtual people — a new version of the bot settings, its rows inserted beside the standing one's: nothing a host holds.</summary>
    private const string CrowdRankingRacers = "20261227230000_CrowdRankingRacers";

    /// <summary>V996: 2202's and 2204's virtual pops on — two rows of game.slot_virtual_board, a small table read every 30 s.</summary>
    private const string SlotVirtualBoardGenB = "20261227231000_SlotVirtualBoardGenB";

    /// <summary>
    /// V803: Xóc Đĩa 2009's Phoenix jackpot — a pool row, four nullable columns and a CHECK added NOT VALID on game.xocdia_round (no scan
    /// under the lock), two CHECKs on game.jackpot_pop scanning a few rows, triggers, functions new or replaced, grants.
    /// </summary>
    private const string XocDiaSevenGatesJackpot = "20261225100300_XocDiaSevenGatesJackpot";

    /// <summary>V804: V803's slot CHECK validated in a transaction of its own.</summary>
    private const string XocDiaSevenGatesJackpotValidate = "20261225100400_XocDiaSevenGatesJackpotValidate";

    /// <summary>V712: a bonus cell's profit 2 at least, a CHECK of its own added NOT VALID — no scan under the lock.</summary>
    private const string BauCuaBonusProfit = "20261220090200_BauCuaBonusProfit";

    /// <summary>V713: V712's CHECK validated in a transaction of its own.</summary>
    private const string BauCuaBonusProfitValidate = "20261220090300_BauCuaBonusProfitValidate";

    /// <summary>V240, after it: Keno's tables, escrow kind 64, its lease and its switch (closed) — new tables and rows only; no lock a running round holds.</summary>
    private const string Keno = "20261106030000_Keno";
    /// <summary>V241, after it: P7b takes Keno's rounds — a CHECK widened, an index on its new table, grants, functions replaced; no lock a running round holds.</summary>
    private const string KenoCompaction = "20261106030100_KenoCompaction";
    /// <summary>V242, after it: Keno's admin board — one function, its grants and its owner.</summary>
    private const string KenoAdminTable = "20261106030200_KenoAdminTable";
    /// <summary>V220, after it: the big slots — Than Tai's pools and closed switch, six columns with constant defaults and two CHECKs on game.slot_spin (one short scan), new tables, grants; a spin waits no longer than its lock timeout.</summary>
    private const string BigSlot = "20261106010500_BigSlot";
    /// <summary>V221, after it: P7b takes X2's gambles — a CHECK widened on a table of a few rows, an index on game.slot_gamble, grants, functions replaced.</summary>
    private const string BigSlotCompaction = "20261106011000_BigSlotCompaction";
    /// <summary>V222, after it: the big slots on the admin page — the X2 lever's setter, the page's readers replaced, column grants; no table touched.</summary>
    private const string BigSlotAdmin = "20261106012000_BigSlotAdmin";
    /// <summary>V223, after it (stamped after Xèng's V252, which production had applied first): Thuy Cung - its pools and closed switch, and its ranking's index on game.slot_spin (one short build); a spin waits no longer than its lock timeout.</summary>
    private const string BigSlotThuyCung = "20261106080000_BigSlotThuyCung";
    /// <summary>V230, after it: Sun Rồng's tables, escrow kind 63, its lease, its jackpot's pool and its switch (closed) — new tables and reference rows; no lock a running round holds.</summary>
    private const string SunRong = "20261106090000_SunRong";
    /// <summary>V231, after it: P7b takes Sun Rồng's rounds, rebuilt on V251 — a CHECK widened, an index on its new table, grants, functions replaced; no lock a running round holds.</summary>
    private const string SunRongCompaction = "20261106091000_SunRongCompaction";
    /// <summary>V232, after it: Sun Rồng's admin levers — a new table of a few rows, the set function (result_setter) and the board (admin_board_reader); no lock a running round holds.</summary>
    private const string SunRongLevers = "20261106092000_SunRongLevers";
    /// <summary>V233, after it: Sun Rồng's jackpot — the ask (jackpot_asker), the guard of a pop of 501, the round's guard and the board replaced; no lock a running round holds for long.</summary>
    private const string SunRongJackpot = "20261106093000_SunRongJackpot";
    /// <summary>V290, after it: Kỳ Lân's tables, escrow kind 68, its lease and its switch (closed) — new tables and reference rows; no lock a running round holds.</summary>
    private const string Qilin = "20261106120000_Qilin";
    /// <summary>V291, after it: P7b takes Kỳ Lân's rounds, rebuilt on V231 — a CHECK widened, an index on its new table, grants, functions replaced; no lock a running round holds.</summary>
    private const string QilinCompaction = "20261106121000_QilinCompaction";
    /// <summary>V292, after it: Kỳ Lân's admin levers — a new table of a few rows, the set function (result_setter) and the board (admin_board_reader); no lock a running round holds.</summary>
    private const string QilinLevers = "20261106122000_QilinLevers";
    /// <summary>V293, after it: Kỳ Lân's jackpot — its pool row, the ask (jackpot_asker), the guard of a pop of 508, the round's guard and the board replaced; no lock a running round holds for long.</summary>
    private const string QilinJackpot = "20261106123000_QilinJackpot";
    /// <summary>V300, after it: Sicbo's levers at the close — columns with a constant default or none, CHECKs re-laid, the round's trigger function replaced, a new table, a set function, grants; the ALTERs take the round table for an instant.</summary>
    private const string SicboSteering = "20261106130000_SicboSteering";
    /// <summary>V301, after it: Sicbo's admin board — two reading functions, their grants and their owner; no table touched.</summary>
    private const string SicboAdminBoard = "20261106131000_SicboAdminBoard";
    /// <summary>V280, after it: the cc30 slot family's tables, jackpot kind 67, Na Tra's pools, switch (closed) and session game — new tables and reference rows; no lock a running round holds.</summary>
    private const string Cc30Slot = "20261106150000_Cc30Slot";
    /// <summary>V281, after it: P7b takes the cc30 slot family's sessions, rebuilt on V261 at the merge of origin/main — a CHECK widened, an index on its new table, column grants, functions replaced; no lock a running round holds.</summary>
    private const string Cc30SlotCompaction = "20261106151000_Cc30SlotCompaction";
    /// <summary>V282, after it: the cc30 slot family's admin — its setters (result_setter), its board (admin_board_reader), column grants; no lock a running round holds.</summary>
    private const string Cc30SlotAdmin = "20261106152000_Cc30SlotAdmin";
    /// <summary>V224, after it (stamped after every stamp production had applied, 20261106161000 the newest): Avenger - its pools and closed switch, rows of two reference tables; no lock a running round holds.</summary>
    private const string BigSlotAvenger = "20261106170000_BigSlotAvenger";
    /// <summary>V264, after it: Xì Dách's guests — two new tables with their triggers, statement triggers added to the seat, position, bet and hand tables (each locks its table for a moment), the admin board replaced, grants.</summary>
    private const string XiHoangGiaGuests = "20261106171000_XiHoangGiaGuests";
    /// <summary>V265, after it: P7b counts and deletes the guests' shown bets — compact_rounds replaced (rebuilt on V281), a grant; no table touched.</summary>
    private const string XiHoangGiaGuestCompaction = "20261106172000_XiHoangGiaGuestCompaction";
    /// <summary>V283, after Poker AOF's V313 (re-stamped at the merge of origin/main: written after 20261106172000, its first stamp sorted before main's 20261107100000-102000): Ông Đồ - its pools, closed switch and session game, a new table (the carry), a CHECK widened on game.cc30_slot_session, an assert-only trigger on game.cc30_slot_force; no lock a running round holds.</summary>
    private const string Cc30SlotOngDo = "20261107140000_Cc30SlotOngDo";
    /// <summary>V330, after it: Cờ Úp's tables, escrow kind 71, its lease and its switch (closed) — new tables and rows only; no lock a running round holds.</summary>
    private const string CoUp = "20261107150000_CoUp";
    /// <summary>V331, after it: P7b takes Cờ Úp's rounds — a CHECK widened, an index on its new table, grants, functions replaced; no lock a running round holds.</summary>
    private const string CoUpCompaction = "20261107151000_CoUpCompaction";
    /// <summary>V332, after it: Cờ Úp's bot settings — a new table and its one row (off); no lock a running round holds.</summary>
    private const string CoUpBots = "20261107152000_CoUpBots";
    /// <summary>V333, after BigSlotHaiTacAdmin: Cờ Úp's levers — three new tables and their one row, grants; no lock a running round holds.</summary>
    private const string CoUpLevers = "20261107170000_CoUpLevers";
    /// <summary>V334, after it: Cờ Úp's bots under the levers — skill 4 and a give percent on the one-row settings table; no lock a running round holds.</summary>
    private const string CoUpBotLevers = "20261107171000_CoUpBotLevers";
    /// <summary>V335, after it: Cờ Úp's admin reads — three functions and grants; no lock a running round holds.</summary>
    private const string CoUpAdminBoard = "20261107172000_CoUpAdminBoard";
    /// <summary>V336, after it: Cờ Úp's admin writes — a new table, a column with a constant default on a one-row table, grants; no lock a running round holds.</summary>
    private const string CoUpAdminActions = "20261107173000_CoUpAdminActions";
    /// <summary>V225, after it (the lane's range 2026110716xxxx, after every stamp production had applied, 20261107152000 the newest): Hải Tặc - its pools and closed switch, rows of two reference tables; no lock a running round holds.</summary>
    private const string BigSlotHaiTac = "20261107160000_BigSlotHaiTac";
    /// <summary>V226, after it: Hải Tặc's chain on the live slot tables — columns with a constant default (no rewrite) and CHECKs NOT VALID (no scan) on game.slot_free_spin and game.slot_spin, grants, the free spins' guard replaced and its trigger made to fire on INSERT too; each table locked for an instant, in a spin's order.</summary>
    private const string BigSlotHaiTacChain = "20261107161000_BigSlotHaiTacChain";
    /// <summary>V227, after it: V226's checks validated (SHARE UPDATE EXCLUSIVE: the slots' writers go on).</summary>
    private const string BigSlotHaiTacChainValidate = "20261107162000_BigSlotHaiTacChainValidate";
    /// <summary>V228, after it: the slots' admin board replaced (Hải Tặc's chains, from V222); a function and its owner, no table touched.</summary>
    private const string BigSlotHaiTacAdmin = "20261107163000_BigSlotHaiTacAdmin";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// A session holds the lease table (any reader in a transaction does; a backup holds every table): V010, which
    /// alters it, cannot have its lock. It gives way within the lock timeout instead of queueing the game's statements
    /// behind it, and is applied at the next attempt, once the table is free. V009, before it, was applied by the first
    /// attempt and stays applied: EF Core commits each migration by itself, so a retry repeats only the one that gave way.
    /// </summary>
    [Fact]
    public async Task A_migration_gives_way_to_a_session_that_holds_its_table_and_is_applied_once_the_table_is_free()
    {
        await fixture.WithMigrationsPendingAfterAsync(BeforeTheGuards, async owner =>
        {
            await using var holder = await owner.OpenConnectionAsync(Ct);
            await using var held = await holder.BeginTransactionAsync(Ct);
            await ExecuteAsync(holder, held, "LOCK TABLE game.lease IN ACCESS SHARE MODE");
            var clock = new HeldClock();
            var log = new Lines();
            await using var services = Migrator(owner);

            var applying = LiveMigration.ApplyAsync(services.GetRequiredService<IServiceScopeFactory>(), clock, log, Ct);
            var pause = await clock.NextAsync();

            Assert.Equal(LiveMigration.Pause, pause.DueTime);
            var gaveWay = Assert.Single(log.Written);
            Assert.Equal(LogLevel.Warning, gaveWay.Level);
            Assert.Contains("attempt 1 of 60", gaveWay.Message, StringComparison.Ordinal);
            Assert.Contains(PostgresErrorCodes.LockNotAvailable, gaveWay.Message, StringComparison.Ordinal);
            Assert.Equal([Guards], await AppliedAfterAsync(owner, BeforeTheGuards));
            Assert.False(await LeaseHasAcquiredAtAsync(owner));

            await held.CommitAsync(Ct);
            pause.Fire();

            Assert.Equal(2, await applying.WaitAsync(Patience, Ct));
            Assert.Equal([Guards, AcquiredAt, TestAccount, Switch, CardTables, Sicbo, OutboxPrune, Compaction, BotRename, BotLoginKeeping, Crowd, CrowdCompaction, BauCua, BauCuaCompaction, XocDia, XocDiaCompaction, XocDiaChat, CrowdBigEntries, XocDiaClassic, BauCuaClassic, XocDiaChatGameNamed, BackofficeAuthFoundation, PlayerLabel, Jackpot, BauCuaJackpot, XocDiaJackpot, LobbyAccount, GameSwitchAdmin, TaiXiuResultOverride, TaiXiuAdminTable, TaiXiuAdminBoard, SetResultTestExemption, DropMarketingLabel, RelaxSetResultBlock, ResultControl, ResultControlPercent, BauCuaResultOverride, BauCuaSetResultJackpotAdmin, BauCuaAdminTable, BauCuaJackpotConfig, XocDiaResultOverride, XocDiaSetResultJackpotAdmin, XocDiaAdminTable, CardTableStack, CardTableStackValidate, SamLoc, Lieng, Phom, MauBinh, CardDealLevers, CardBotSettings, CardBotListPeak, RongHo, RongHoCompaction, XiTo, CardBotRecovery, AdminDefinerOwners, LoDe, LoDeCompaction, RongHoResultOverride, RongHoJackpot, Baccarat, BaccaratCompaction, CardBotAdminPage, Poker, BaccaratAdminTable, RongHoRunningRound, LoDeClassic, LoDeAdmin, LoDeAdminPages, CardBotGive, Blackjack, BlackjackCompaction, MiniSlot, MiniSlotCompaction, MiniSlotAdmin, TrenDuoi, TrenDuoiAdmin, TrenDuoiCompaction, Roulette, RouletteCompaction, RouletteAdminTable, RouletteJackpot, Aviator, AviatorCompaction, AviatorLevers, XiToBots, CardAdminRead, CardAdminActions, ReconcileRuns, PokerBots, JackpotWalletShares, MiniSlotBots, AviatorJackpot, RongHoAdminPlayers, AviatorAdminBoard, MiniSlotWatch, MiniSlotBotsNeverPop, TrenDuoiBots, TrenDuoiAdminBoard, BigSlot, BigSlotCompaction, BigSlotAdmin, Keno, KenoCompaction, KenoAdminTable, Xeng, XengCompaction, XengAdminTable, KenoJackpot, BigSlotThuyCung, SunRong, SunRongCompaction, SunRongLevers, SunRongJackpot, Qilin, QilinCompaction, QilinLevers, QilinJackpot, XiHoangGia, XiHoangGiaCompaction, SicboSteering, SicboAdminBoard, Cc30Slot, Cc30SlotCompaction, Cc30SlotAdmin, XiHoangGiaSteering, XiHoangGiaAdminBoard, BigSlotAvenger, XiHoangGiaGuests, XiHoangGiaGuestCompaction, PokerAof, PokerAofBots, PokerAofLevers, Chan, ChanCompaction, ChanLevers, ChanAdminBoard, Cc30SlotOngDo, CoUp, CoUpCompaction, CoUpBots, BigSlotHaiTac, BigSlotHaiTacChain, BigSlotHaiTacChainValidate, BigSlotHaiTacAdmin, CoUpLevers, CoUpBotLevers, CoUpAdminBoard, CoUpAdminActions, BanCa, BanCaCompaction, BanCaFeatures, BanCaBosses, BanCaBossesCompaction, BanCaCannon, BanCaAdmin, SunRongAdminBoard, SunRongPool, SlotVirtualBoard, QilinAdminBoard, XiHoangGiaAdminVersion2, PokerAofAdminDay, ChanAdminBoardV2, SicboAdminBoardV2, BanCaVirtualBoard, BanCaAdminSection, BanCaAdminStats, CoUpAdminBoardV2, LiveTokenVault, LiveRound, LiveFeedNineGames, LiveRongHoResultForm, LiveMonitorReader, LiveMoney, LiveCompaction, LiveOperatorVoid, LiveAgentTicket, LiveTips, LiveChat, LiveVideoPages, LiveJackpotFeed, LiveJackpot, LiveSunwinPop, LiveJackpotSunwinsWord, PlayerAvatar, LiveC5Jackpot, BotSettings, BotSettingsSeed, BotAdminReaders, BotChatTail, AdminCrowdSettings, LiveFourMoreGames, LiveLightning, BaccaratLongBaoBotSettings, RouletteLiveBotSettings, VoltaMatch, VoltaClassicBots, VoltaBalanceBots, LiveC5JackpotMoney, LiveC5JackpotTwoTier, Cc30SlotTenLevels, Cc30SlotRespin, Cc30SlotBiNgo, Cc30SlotTuThanThu, Cc30SlotLanSinh, Cc30SlotFrankenstein, Cc30SlotTayDu, Cc30SlotSanta, Cc30SlotMomotaro, Cc30SlotLocMaNhuY, SlotAdminOverview, SlotAdminHistory, SlotDay, SlotAdminStats, SlotAdminOperations, AdminMoneyAdjust, MoneyRequests, MoneyRequestBank, MoneyRequestBanks, MoneyRequestBankNote, LobbyNewsMail, LobbyNewsAuto, LobbyNewsVirtualJackpot, LobbyNotify, LobbyMoneyResultMail, LobbyNewsGoldenBoard, AutoNewsSettingsGrant, LobbyAutoMail, PhoneVerification, PhoneAdmin, PhoneStartAndEmail, BlackjackRoomLatestRound, XiDachTableLatestRound, PokerTableLatestHand, StatementStatistics, DataRetention, TableStackStatistics, CardTableCompaction, CardSeatTableIndex, CardRoundTableIndex, KeptJackpotPops, ChanCoUpAdminLifetime, AutovacuumDailyDeletes, HostCheck, MaintenancePage, CompactionAttempt, HostSample, StatementStatisticsPrivate, Giftcodes, GiftcodeAdmin, GiftcodeCodesTakenBy, LobbyBanner, LobbySupport, PlayerDetail, PlayerRestriction, PlayerGameBan, PlayerChatBan, LiveRelayWrittenXid, LiveRelayRoundIndex, LiveRelayConsumer, LiveRelayReceiver, SicboNonBindingCommit, CompactionLoDeSetResults, OpsAlerts, CompactionPartialRuns, CompactionBatchReach, SessionStepUp, BackgroundTasks, MaintenanceWindows, DatabasePortal, KimCuongAnyTwo, SamLocPairStraights, IdentityCaptcha, TaiXiuJackpotPool, TaiXiuJackpotAsk, AviatorClassic, MauBinhScaledScoops, LiveGenBGames, LiveGenBGamesValidate, TaiXiuMd5, PhomRisingEats, BanCaHaiThan, BanCaAdminVersions, BanCaHaiThanLevels, HouseFundAdmin, BanCaMiniBoss, BanCaMiniBossValidate, TaiXiuMd5BookLock, TienLenHeavyBombs, TienLenStakeMultiples, LiengThreeBettingRounds, BanCaGods, BanCaGodsValidate, XiToUncappedThreeStreets, ThanTaiWildPops, XocDiaSevenGates, XocDiaSevenGatesValidate, BauCuaFourReels, BauCuaFourReelsValidate, AviatorClassicJackpot, AviatorClassicJackpotValidate, AviatorAutoRateGuard, AviatorAutoRateKept, LoDeMd5, LoDeMd5Validate, KenoTwentyOfEighty, KenoTwentyOfEightyAdminTable, BauCuaBonus, BauCuaBonusValidate, BauCuaBonusProfit, BauCuaBonusProfitValidate, XiDachSettingPerVersion, XiDachAutoDrawTo21, RemoveSunRongQilinXeng, RemoveChanCoUpBlackjack, RemoveSlotGames, RemoveGames426And415And422, RemoveGames427And507, RemoveSunwinVersions, RemoveLiveGames305306325329, XiDachPublicTablesOnly, BatMon, BatMonAdmin, CatteTable, CardRoundHousePaid, CardRoundHousePaidValidate, CaoRuaTable, TaiXiuMd5HouseCapital, TaiXiuMd5BotSettings, TaiXiuJackpotByRule, TaiXiuMd5BotSettingsPeak, TamHoa, TamHoaAdmin, JackpotPopRuleGame, Quests, XocDiaSevenGatesHouseRooms, XocDiaSevenGatesHouseRoomsValidate, XocDiaSevenGatesBotSettings, XocDiaSevenGatesJackpot, XocDiaSevenGatesJackpotValidate, CardBotsGenerationB, CardBotsTienLen, LiveGenBBotSettings, LiveGenBJackpot, LoDeMd5Admin, TaiXiuAdminRounds, VirtualTablesShown, BauCuaFourReelsJackpotSeed, BauCuaFourReelsBotSettings, BauCuaAdminBoard, BatMonBotSettings, BatMonRulesVersion, BatMonAdminVirtual, AviatorClassicBotSettings, CrowdRankingRacers, SlotVirtualBoardGenB, TaiXiuMd5AdminStrings, LoDeMd5BotSettings, LobbyLook, LobbyBannerTap], await AppliedAfterAsync(owner, BeforeTheGuards));
            Assert.True(await LeaseHasAcquiredAtAsync(owner));
            Assert.Single(log.Written);
        });
    }

    /// <summary>
    /// The review's sketch (M2-2): a close in flight has written its bets and is about to write its positions; V009
    /// guards the two tables in the other order — it holds game.round_player and waits for game.bet. Without a lock
    /// timeout the two wait for each other until PostgreSQL ends one of them (40P01). With it the migration has given
    /// way before any deadlock check runs: the close goes through whole, nobody is the victim of a deadlock, and the
    /// migration is applied at its next attempt.
    /// </summary>
    /// <remarks>
    /// Whether the close's second statement arrives while the migration still waits (half a second) is the machine's to
    /// say; what is asserted holds either way. Without the timeout it always arrives in time (the mutation).
    /// </remarks>
    [Fact]
    public async Task A_migration_that_meets_a_close_in_flight_gives_way_and_no_one_is_the_victim_of_a_deadlock()
    {
        await fixture.WithMigrationsPendingAfterAsync(BeforeTheGuards, async owner =>
        {
            await ExecuteAsync(
                owner,
                """
                INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
                VALUES (1, 1, 'bettor0001', 'bettorshow01', repeat('h', 20), 'wxyzab23', '1');
                INSERT INTO game.round (game_id, sid, bet_ms, pay_ms, rake_bp, min_stake, opens_at, closes_at)
                VALUES (100, 1, 50000, 15000, 200, 1000, now() - interval '1 minute', now() - interval '10 seconds');
                INSERT INTO game.round_player (round_id, player_id, side, stake, bets) VALUES (1, 1, 1, 5000, 1);
                INSERT INTO game.bet (request_id, round_id, player_id, login_id, side, amount) VALUES (gen_random_uuid(), 1, 1, 1, 1, 5000)
                """);
            await using var closing = await owner.OpenConnectionAsync(Ct);
            await using var close = await closing.BeginTransactionAsync(Ct);
            await ExecuteAsync(closing, close, "UPDATE game.bet SET refund = 5000 WHERE round_id = 1");
            var clock = new HeldClock();
            var log = new Lines();
            await using var services = Migrator(owner);

            var applying = LiveMigration.ApplyAsync(services.GetRequiredService<IServiceScopeFactory>(), clock, log, Ct);
            // Until the migration waits for game.bet — holding game.round_player by then — or has already given way.
            await WaitUntilAsync(async () => log.Written.Count > 0 || await SomeoneWaitsForAsync(owner, "game.bet"));
            await ExecuteAsync(closing, close, "UPDATE game.round_player SET refund = 5000, payout = 0, rake = 0 WHERE round_id = 1");
            await close.CommitAsync(Ct);
            (await clock.NextAsync()).Fire();

            Assert.Equal(2, await applying.WaitAsync(Patience, Ct));
            var gaveWay = Assert.Single(log.Written);
            Assert.Contains(PostgresErrorCodes.LockNotAvailable, gaveWay.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(PostgresErrorCodes.DeadlockDetected, gaveWay.Message, StringComparison.Ordinal);
            Assert.Equal([Guards, AcquiredAt, TestAccount, Switch, CardTables, Sicbo, OutboxPrune, Compaction, BotRename, BotLoginKeeping, Crowd, CrowdCompaction, BauCua, BauCuaCompaction, XocDia, XocDiaCompaction, XocDiaChat, CrowdBigEntries, XocDiaClassic, BauCuaClassic, XocDiaChatGameNamed, BackofficeAuthFoundation, PlayerLabel, Jackpot, BauCuaJackpot, XocDiaJackpot, LobbyAccount, GameSwitchAdmin, TaiXiuResultOverride, TaiXiuAdminTable, TaiXiuAdminBoard, SetResultTestExemption, DropMarketingLabel, RelaxSetResultBlock, ResultControl, ResultControlPercent, BauCuaResultOverride, BauCuaSetResultJackpotAdmin, BauCuaAdminTable, BauCuaJackpotConfig, XocDiaResultOverride, XocDiaSetResultJackpotAdmin, XocDiaAdminTable, CardTableStack, CardTableStackValidate, SamLoc, Lieng, Phom, MauBinh, CardDealLevers, CardBotSettings, CardBotListPeak, RongHo, RongHoCompaction, XiTo, CardBotRecovery, AdminDefinerOwners, LoDe, LoDeCompaction, RongHoResultOverride, RongHoJackpot, Baccarat, BaccaratCompaction, CardBotAdminPage, Poker, BaccaratAdminTable, RongHoRunningRound, LoDeClassic, LoDeAdmin, LoDeAdminPages, CardBotGive, Blackjack, BlackjackCompaction, MiniSlot, MiniSlotCompaction, MiniSlotAdmin, TrenDuoi, TrenDuoiAdmin, TrenDuoiCompaction, Roulette, RouletteCompaction, RouletteAdminTable, RouletteJackpot, Aviator, AviatorCompaction, AviatorLevers, XiToBots, CardAdminRead, CardAdminActions, ReconcileRuns, PokerBots, JackpotWalletShares, MiniSlotBots, AviatorJackpot, RongHoAdminPlayers, AviatorAdminBoard, MiniSlotWatch, MiniSlotBotsNeverPop, TrenDuoiBots, TrenDuoiAdminBoard, BigSlot, BigSlotCompaction, BigSlotAdmin, Keno, KenoCompaction, KenoAdminTable, Xeng, XengCompaction, XengAdminTable, KenoJackpot, BigSlotThuyCung, SunRong, SunRongCompaction, SunRongLevers, SunRongJackpot, Qilin, QilinCompaction, QilinLevers, QilinJackpot, XiHoangGia, XiHoangGiaCompaction, SicboSteering, SicboAdminBoard, Cc30Slot, Cc30SlotCompaction, Cc30SlotAdmin, XiHoangGiaSteering, XiHoangGiaAdminBoard, BigSlotAvenger, XiHoangGiaGuests, XiHoangGiaGuestCompaction, PokerAof, PokerAofBots, PokerAofLevers, Chan, ChanCompaction, ChanLevers, ChanAdminBoard, Cc30SlotOngDo, CoUp, CoUpCompaction, CoUpBots, BigSlotHaiTac, BigSlotHaiTacChain, BigSlotHaiTacChainValidate, BigSlotHaiTacAdmin, CoUpLevers, CoUpBotLevers, CoUpAdminBoard, CoUpAdminActions, BanCa, BanCaCompaction, BanCaFeatures, BanCaBosses, BanCaBossesCompaction, BanCaCannon, BanCaAdmin, SunRongAdminBoard, SunRongPool, SlotVirtualBoard, QilinAdminBoard, XiHoangGiaAdminVersion2, PokerAofAdminDay, ChanAdminBoardV2, SicboAdminBoardV2, BanCaVirtualBoard, BanCaAdminSection, BanCaAdminStats, CoUpAdminBoardV2, LiveTokenVault, LiveRound, LiveFeedNineGames, LiveRongHoResultForm, LiveMonitorReader, LiveMoney, LiveCompaction, LiveOperatorVoid, LiveAgentTicket, LiveTips, LiveChat, LiveVideoPages, LiveJackpotFeed, LiveJackpot, LiveSunwinPop, LiveJackpotSunwinsWord, PlayerAvatar, LiveC5Jackpot, BotSettings, BotSettingsSeed, BotAdminReaders, BotChatTail, AdminCrowdSettings, LiveFourMoreGames, LiveLightning, BaccaratLongBaoBotSettings, RouletteLiveBotSettings, VoltaMatch, VoltaClassicBots, VoltaBalanceBots, LiveC5JackpotMoney, LiveC5JackpotTwoTier, Cc30SlotTenLevels, Cc30SlotRespin, Cc30SlotBiNgo, Cc30SlotTuThanThu, Cc30SlotLanSinh, Cc30SlotFrankenstein, Cc30SlotTayDu, Cc30SlotSanta, Cc30SlotMomotaro, Cc30SlotLocMaNhuY, SlotAdminOverview, SlotAdminHistory, SlotDay, SlotAdminStats, SlotAdminOperations, AdminMoneyAdjust, MoneyRequests, MoneyRequestBank, MoneyRequestBanks, MoneyRequestBankNote, LobbyNewsMail, LobbyNewsAuto, LobbyNewsVirtualJackpot, LobbyNotify, LobbyMoneyResultMail, LobbyNewsGoldenBoard, AutoNewsSettingsGrant, LobbyAutoMail, PhoneVerification, PhoneAdmin, PhoneStartAndEmail, BlackjackRoomLatestRound, XiDachTableLatestRound, PokerTableLatestHand, StatementStatistics, DataRetention, TableStackStatistics, CardTableCompaction, CardSeatTableIndex, CardRoundTableIndex, KeptJackpotPops, ChanCoUpAdminLifetime, AutovacuumDailyDeletes, HostCheck, MaintenancePage, CompactionAttempt, HostSample, StatementStatisticsPrivate, Giftcodes, GiftcodeAdmin, GiftcodeCodesTakenBy, LobbyBanner, LobbySupport, PlayerDetail, PlayerRestriction, PlayerGameBan, PlayerChatBan, LiveRelayWrittenXid, LiveRelayRoundIndex, LiveRelayConsumer, LiveRelayReceiver, SicboNonBindingCommit, CompactionLoDeSetResults, OpsAlerts, CompactionPartialRuns, CompactionBatchReach, SessionStepUp, BackgroundTasks, MaintenanceWindows, DatabasePortal, KimCuongAnyTwo, SamLocPairStraights, IdentityCaptcha, TaiXiuJackpotPool, TaiXiuJackpotAsk, AviatorClassic, MauBinhScaledScoops, LiveGenBGames, LiveGenBGamesValidate, TaiXiuMd5, PhomRisingEats, BanCaHaiThan, BanCaAdminVersions, BanCaHaiThanLevels, HouseFundAdmin, BanCaMiniBoss, BanCaMiniBossValidate, TaiXiuMd5BookLock, TienLenHeavyBombs, TienLenStakeMultiples, LiengThreeBettingRounds, BanCaGods, BanCaGodsValidate, XiToUncappedThreeStreets, ThanTaiWildPops, XocDiaSevenGates, XocDiaSevenGatesValidate, BauCuaFourReels, BauCuaFourReelsValidate, AviatorClassicJackpot, AviatorClassicJackpotValidate, AviatorAutoRateGuard, AviatorAutoRateKept, LoDeMd5, LoDeMd5Validate, KenoTwentyOfEighty, KenoTwentyOfEightyAdminTable, BauCuaBonus, BauCuaBonusValidate, BauCuaBonusProfit, BauCuaBonusProfitValidate, XiDachSettingPerVersion, XiDachAutoDrawTo21, RemoveSunRongQilinXeng, RemoveChanCoUpBlackjack, RemoveSlotGames, RemoveGames426And415And422, RemoveGames427And507, RemoveSunwinVersions, RemoveLiveGames305306325329, XiDachPublicTablesOnly, BatMon, BatMonAdmin, CatteTable, CardRoundHousePaid, CardRoundHousePaidValidate, CaoRuaTable, TaiXiuMd5HouseCapital, TaiXiuMd5BotSettings, TaiXiuJackpotByRule, TaiXiuMd5BotSettingsPeak, TamHoa, TamHoaAdmin, JackpotPopRuleGame, Quests, XocDiaSevenGatesHouseRooms, XocDiaSevenGatesHouseRoomsValidate, XocDiaSevenGatesBotSettings, XocDiaSevenGatesJackpot, XocDiaSevenGatesJackpotValidate, CardBotsGenerationB, CardBotsTienLen, LiveGenBBotSettings, LiveGenBJackpot, LoDeMd5Admin, TaiXiuAdminRounds, VirtualTablesShown, BauCuaFourReelsJackpotSeed, BauCuaFourReelsBotSettings, BauCuaAdminBoard, BatMonBotSettings, BatMonRulesVersion, BatMonAdminVirtual, AviatorClassicBotSettings, CrowdRankingRacers, SlotVirtualBoardGenB, TaiXiuMd5AdminStrings, LoDeMd5BotSettings, LobbyLook, LobbyBannerTap], await AppliedAfterAsync(owner, BeforeTheGuards));
            Assert.Equal(5_000L, await ScalarAsync<long>(owner, "SELECT refund FROM game.round_player WHERE round_id = 1"));
            Assert.Equal(5_000L, await ScalarAsync<long>(owner, "SELECT refund FROM game.bet WHERE round_id = 1"));
        });
    }

    /// <summary>
    /// Most deploys bring no migration. Such a run asks for no lock at all — not even the history table's, which EF Core
    /// takes before it looks for work: here a session holds that table as a backup does, and the migrator is done at
    /// once, with nothing to give way to.
    /// </summary>
    [Fact]
    public async Task With_nothing_to_apply_the_migrator_asks_for_no_lock_and_a_backup_does_not_hold_it_up()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backup = await db.Admin.OpenConnectionAsync(Ct);
        await using var held = await backup.BeginTransactionAsync(Ct);
        await ExecuteAsync(backup, held, """LOCK TABLE "__EFMigrationsHistory" IN ACCESS SHARE MODE""");
        var clock = new HeldClock();
        var log = new Lines();
        await using var services = Migrator(db.Admin);

        var applying = LiveMigration.ApplyAsync(services.GetRequiredService<IServiceScopeFactory>(), clock, log, Ct);
        var pausing = clock.NextAsync();

        Assert.Same(applying, await Task.WhenAny(applying, pausing));
        Assert.Equal(0, await applying);
        Assert.Empty(log.Written);
    }

    /// <summary>
    /// What holds a lock for minutes — a backup, a session somebody left open — is not waited for: after its attempts
    /// the migrator fails, and its message says what happened, how to find the session, and what to do. Here the history
    /// table is held, as by a backup: every attempt gives way there, before any table of the game is asked for, and
    /// nothing is applied.
    /// </summary>
    [Fact]
    public async Task A_migration_that_keeps_giving_way_fails_after_its_attempts_and_says_what_to_do()
    {
        await fixture.WithMigrationsPendingAfterAsync(BeforeTheGuards, async owner =>
        {
            await using var backup = await owner.OpenConnectionAsync(Ct);
            await using var held = await backup.BeginTransactionAsync(Ct);
            await ExecuteAsync(backup, held, """LOCK TABLE "__EFMigrationsHistory" IN ACCESS SHARE MODE""");
            var clock = new HeldClock();
            var log = new Lines();
            await using var services = Migrator(owner);

            var applying = LiveMigration.ApplyAsync(services.GetRequiredService<IServiceScopeFactory>(), clock, log, attempts: 3, Ct);
            (await clock.NextAsync()).Fire();
            (await clock.NextAsync()).Fire();
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => applying.WaitAsync(Patience, Ct));

            Assert.Contains("gave way 3 times", failure.Message, StringComparison.Ordinal);
            Assert.Contains("pg_dump", failure.Message, StringComparison.Ordinal);
            Assert.Contains("pg_stat_activity", failure.Message, StringComparison.Ordinal);
            Assert.Contains("deploy again", failure.Message, StringComparison.Ordinal);
            // True since the rollout runs the migrator alone, before any service is recreated (deploy/scripts/rollout.sh;
            // review P5.6 round 3, M3-1): the operator is told that nothing is down. This line pins the WORDS. That they
            // are true is the rollout's order: tools/test_rollout.py holds the order of its commands, and the staging
            // drill showed it on real Compose (tools/vps.sh migrator-drill, main 20e5709: 7 of 7; --old-order failing
            // exactly its three checks) — review P5.6 round 4, M4-9.
            Assert.EndsWith("The services that were running go on running on the schema they know.", failure.Message, StringComparison.Ordinal);
            Assert.Equal(PostgresErrorCodes.LockNotAvailable, LiveMigration.GaveWay(failure)?.SqlState);
            Assert.Equal(2, log.Written.Count);
            Assert.Empty(await AppliedAfterAsync(owner, BeforeTheGuards));
        });
    }

    /// <summary>
    /// V507 and V508 build their indexes CONCURRENTLY — the platform's first migrations outside a transaction: EF Core commits what came
    /// before, sends each statement as a command of its own, then writes the history row. A build waits for every transaction older than
    /// it — a reconciliation's snapshot lives about a minute — and gives way under the lock timeout, its index left INVALID; the attempts
    /// given up, nothing is recorded. The snapshot gone, the next run takes the INVALID index away (DROP INDEX CONCURRENTLY IF EXISTS) and
    /// builds it: one index of its name, valid and ready, and both migrations recorded.
    /// </summary>
    [Fact]
    public async Task An_index_built_concurrently_gives_way_to_an_old_snapshot_and_the_next_run_builds_it()
    {
        await fixture.WithMigrationsPendingAfterAsync(CardTableCompaction, async owner =>
        {
            await using var reconciliation = await owner.OpenConnectionAsync(Ct);
            await using var snapshot = await reconciliation.BeginTransactionAsync(IsolationLevel.RepeatableRead, Ct);
            await ExecuteAsync(reconciliation, snapshot, "SELECT count(*) FROM game.card_game");
            var clock = new HeldClock();
            var log = new Lines();
            await using var services = Migrator(owner);

            var applying = LiveMigration.ApplyAsync(services.GetRequiredService<IServiceScopeFactory>(), clock, log, attempts: 2, Ct);
            (await clock.NextAsync()).Fire();
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => applying.WaitAsync(Patience, Ct));

            Assert.Equal(PostgresErrorCodes.LockNotAvailable, LiveMigration.GaveWay(failure)?.SqlState);
            Assert.Contains("gave way 2 times", failure.Message, StringComparison.Ordinal);
            Assert.Empty(await AppliedAfterAsync(owner, CardTableCompaction));
            Assert.Equal("ix_card_seat_table valid false", await IndexesAsync(owner));

            await snapshot.CommitAsync(Ct);

            Assert.Equal(1, await LiveMigration.ApplyAsync(services.GetRequiredService<IServiceScopeFactory>(), new HeldClock(), new Lines(), Ct).WaitAsync(Patience, Ct));
            Assert.Equal([CardSeatTableIndex, CardRoundTableIndex, KeptJackpotPops, ChanCoUpAdminLifetime, AutovacuumDailyDeletes, HostCheck, MaintenancePage, CompactionAttempt, HostSample, StatementStatisticsPrivate, Giftcodes, GiftcodeAdmin, GiftcodeCodesTakenBy, LobbyBanner, LobbySupport, PlayerDetail, PlayerRestriction, PlayerGameBan, PlayerChatBan, LiveRelayWrittenXid, LiveRelayRoundIndex, LiveRelayConsumer, LiveRelayReceiver, SicboNonBindingCommit, CompactionLoDeSetResults, OpsAlerts, CompactionPartialRuns, CompactionBatchReach, SessionStepUp, BackgroundTasks, MaintenanceWindows, DatabasePortal, KimCuongAnyTwo, SamLocPairStraights, IdentityCaptcha, TaiXiuJackpotPool, TaiXiuJackpotAsk, AviatorClassic, MauBinhScaledScoops, LiveGenBGames, LiveGenBGamesValidate, TaiXiuMd5, PhomRisingEats, BanCaHaiThan, BanCaAdminVersions, BanCaHaiThanLevels, HouseFundAdmin, BanCaMiniBoss, BanCaMiniBossValidate, TaiXiuMd5BookLock, TienLenHeavyBombs, TienLenStakeMultiples, LiengThreeBettingRounds, BanCaGods, BanCaGodsValidate, XiToUncappedThreeStreets, ThanTaiWildPops, XocDiaSevenGates, XocDiaSevenGatesValidate, BauCuaFourReels, BauCuaFourReelsValidate, AviatorClassicJackpot, AviatorClassicJackpotValidate, AviatorAutoRateGuard, AviatorAutoRateKept, LoDeMd5, LoDeMd5Validate, KenoTwentyOfEighty, KenoTwentyOfEightyAdminTable, BauCuaBonus, BauCuaBonusValidate, BauCuaBonusProfit, BauCuaBonusProfitValidate, XiDachSettingPerVersion, XiDachAutoDrawTo21, RemoveSunRongQilinXeng, RemoveChanCoUpBlackjack, RemoveSlotGames, RemoveGames426And415And422, RemoveGames427And507, RemoveSunwinVersions, RemoveLiveGames305306325329, XiDachPublicTablesOnly, BatMon, BatMonAdmin, CatteTable, CardRoundHousePaid, CardRoundHousePaidValidate, CaoRuaTable, TaiXiuMd5HouseCapital, TaiXiuMd5BotSettings, TaiXiuJackpotByRule, TaiXiuMd5BotSettingsPeak, TamHoa, TamHoaAdmin, JackpotPopRuleGame, Quests, XocDiaSevenGatesHouseRooms, XocDiaSevenGatesHouseRoomsValidate, XocDiaSevenGatesBotSettings, XocDiaSevenGatesJackpot, XocDiaSevenGatesJackpotValidate, CardBotsGenerationB, CardBotsTienLen, LiveGenBBotSettings, LiveGenBJackpot, LoDeMd5Admin, TaiXiuAdminRounds, VirtualTablesShown, BauCuaFourReelsJackpotSeed, BauCuaFourReelsBotSettings, BauCuaAdminBoard, BatMonBotSettings, BatMonRulesVersion, BatMonAdminVirtual, AviatorClassicBotSettings, CrowdRankingRacers, SlotVirtualBoardGenB, TaiXiuMd5AdminStrings, LoDeMd5BotSettings, LobbyLook, LobbyBannerTap], await AppliedAfterAsync(owner, CardTableCompaction));
            Assert.Equal("ix_card_round_table valid true ready true, ix_card_seat_table valid true ready true", await IndexesAsync(owner));
        });
    }

    /// <summary>
    /// V509 replaces ledger.compact_rounds, and a call of it that began before the replacement commits runs on to its end on the old body:
    /// a batch that would delete its pops uncopied. So V509 first takes the compactor's advisory lock (LedgerCompactor.LockKey), which a
    /// run holds from before its first batch to after its last: while one runs, the migration gives way under its lock timeout, nothing
    /// created and nothing recorded; the run over, the next run of the migrator applies it.
    /// </summary>
    [Fact]
    public async Task The_kept_pops_migration_gives_way_to_a_compaction_run_then_applies()
    {
        await fixture.WithMigrationsPendingAfterAsync(CardRoundTableIndex, async owner =>
        {
            await using var run = await owner.OpenConnectionAsync(Ct);
            await using (var hold = new NpgsqlCommand($"SELECT pg_advisory_lock({LedgerCompactor.LockKey})", run))
            {
                await hold.ExecuteNonQueryAsync(Ct);
            }

            var clock = new HeldClock();
            await using var services = Migrator(owner);
            var applying = LiveMigration.ApplyAsync(services.GetRequiredService<IServiceScopeFactory>(), clock, new Lines(), attempts: 2, Ct);

            // The migrator pauses after its first attempt gave way — unless that attempt applied V509 under the run's nose.
            var pause = clock.NextAsync();
            Assert.True(
                await Task.WhenAny(applying, pause).WaitAsync(Patience, Ct) == pause,
                "V509 applied while a compaction run held the compactor's lock (COMPACT1): it must give way to the run.");
            (await pause).Fire();
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => applying.WaitAsync(Patience, Ct));

            Assert.Equal(PostgresErrorCodes.LockNotAvailable, LiveMigration.GaveWay(failure)?.SqlState);
            Assert.Contains("gave way 2 times", failure.Message, StringComparison.Ordinal);
            Assert.Empty(await AppliedAfterAsync(owner, CardRoundTableIndex));
            Assert.True(await ScalarAsync<bool>(owner, "SELECT to_regclass('game.slot_pop_kept') IS NULL"));

            await using (var release = new NpgsqlCommand($"SELECT pg_advisory_unlock({LedgerCompactor.LockKey})", run))
            {
                Assert.True((bool)(await release.ExecuteScalarAsync(Ct))!);
            }

            Assert.Equal(1, await LiveMigration.ApplyAsync(services.GetRequiredService<IServiceScopeFactory>(), new HeldClock(), new Lines(), Ct).WaitAsync(Patience, Ct));
            Assert.Equal([KeptJackpotPops, ChanCoUpAdminLifetime, AutovacuumDailyDeletes, HostCheck, MaintenancePage, CompactionAttempt, HostSample, StatementStatisticsPrivate, Giftcodes, GiftcodeAdmin, GiftcodeCodesTakenBy, LobbyBanner, LobbySupport, PlayerDetail, PlayerRestriction, PlayerGameBan, PlayerChatBan, LiveRelayWrittenXid, LiveRelayRoundIndex, LiveRelayConsumer, LiveRelayReceiver, SicboNonBindingCommit, CompactionLoDeSetResults, OpsAlerts, CompactionPartialRuns, CompactionBatchReach, SessionStepUp, BackgroundTasks, MaintenanceWindows, DatabasePortal, KimCuongAnyTwo, SamLocPairStraights, IdentityCaptcha, TaiXiuJackpotPool, TaiXiuJackpotAsk, AviatorClassic, MauBinhScaledScoops, LiveGenBGames, LiveGenBGamesValidate, TaiXiuMd5, PhomRisingEats, BanCaHaiThan, BanCaAdminVersions, BanCaHaiThanLevels, HouseFundAdmin, BanCaMiniBoss, BanCaMiniBossValidate, TaiXiuMd5BookLock, TienLenHeavyBombs, TienLenStakeMultiples, LiengThreeBettingRounds, BanCaGods, BanCaGodsValidate, XiToUncappedThreeStreets, ThanTaiWildPops, XocDiaSevenGates, XocDiaSevenGatesValidate, BauCuaFourReels, BauCuaFourReelsValidate, AviatorClassicJackpot, AviatorClassicJackpotValidate, AviatorAutoRateGuard, AviatorAutoRateKept, LoDeMd5, LoDeMd5Validate, KenoTwentyOfEighty, KenoTwentyOfEightyAdminTable, BauCuaBonus, BauCuaBonusValidate, BauCuaBonusProfit, BauCuaBonusProfitValidate, XiDachSettingPerVersion, XiDachAutoDrawTo21, RemoveSunRongQilinXeng, RemoveChanCoUpBlackjack, RemoveSlotGames, RemoveGames426And415And422, RemoveGames427And507, RemoveSunwinVersions, RemoveLiveGames305306325329, XiDachPublicTablesOnly, BatMon, BatMonAdmin, CatteTable, CardRoundHousePaid, CardRoundHousePaidValidate, CaoRuaTable, TaiXiuMd5HouseCapital, TaiXiuMd5BotSettings, TaiXiuJackpotByRule, TaiXiuMd5BotSettingsPeak, TamHoa, TamHoaAdmin, JackpotPopRuleGame, Quests, XocDiaSevenGatesHouseRooms, XocDiaSevenGatesHouseRoomsValidate, XocDiaSevenGatesBotSettings, XocDiaSevenGatesJackpot, XocDiaSevenGatesJackpotValidate, CardBotsGenerationB, CardBotsTienLen, LiveGenBBotSettings, LiveGenBJackpot, LoDeMd5Admin, TaiXiuAdminRounds, VirtualTablesShown, BauCuaFourReelsJackpotSeed, BauCuaFourReelsBotSettings, BauCuaAdminBoard, BatMonBotSettings, BatMonRulesVersion, BatMonAdminVirtual, AviatorClassicBotSettings, CrowdRankingRacers, SlotVirtualBoardGenB, TaiXiuMd5AdminStrings, LoDeMd5BotSettings, LobbyLook, LobbyBannerTap], await AppliedAfterAsync(owner, CardRoundTableIndex));
            Assert.False(await ScalarAsync<bool>(owner, "SELECT to_regclass('game.slot_pop_kept') IS NULL"));
        });
    }

    /// <summary>Every index of the two names, as "name valid … ready …" — what a build that gave way left, and how many.</summary>
    private static Task<string> IndexesAsync(NpgsqlDataSource owner) => ScalarAsync<string>(
        owner,
        """
        SELECT coalesce(string_agg(c.relname || ' valid ' || i.indisvalid || CASE WHEN i.indisvalid THEN ' ready ' || i.indisready ELSE '' END,
                                   ', ' ORDER BY c.relname), '')
          FROM pg_index AS i
          JOIN pg_class AS c ON c.oid = i.indexrelid
         WHERE c.relname IN ('ix_card_seat_table', 'ix_card_round_table')
        """);

    /// <summary>
    /// Both index migrations are the same two statements, each a command of its own: what a build that gave way left taken away,
    /// then the build (the test above runs V507's through the migrator).
    /// </summary>
    [Theory]
    [InlineData("V507_card_seat_table_index.sql", "ix_card_seat_table", "game.card_seat")]
    [InlineData("V508_card_round_table_index.sql", "ix_card_round_table", "game.card_round")]
    public void An_index_migration_takes_away_what_a_build_that_gave_way_left_then_builds(string file, string index, string table) =>
        Assert.Equal(
            new[] { $"DROP INDEX CONCURRENTLY IF EXISTS game.{index};", $"CREATE INDEX CONCURRENTLY {index} ON {table} (table_id);" },
            EmbeddedSql.ReadStatements(file).Select(statement => string.Join(
                ' ', statement.Split('\n').Where(line => !line.TrimStart().StartsWith("--", StringComparison.Ordinal)).Select(line => line.Trim()).Where(line => line.Length > 0))));

    /// <summary>
    /// What is tried again: a lock that could not be had and a deadlock lost, wherever in what was thrown — and nothing
    /// else: a migration that fails for its own reasons fails at once.
    /// </summary>
    [Theory]
    [InlineData(PostgresErrorCodes.LockNotAvailable, true)]
    [InlineData(PostgresErrorCodes.DeadlockDetected, true)]
    [InlineData(PostgresErrorCodes.QueryCanceled, false)]
    [InlineData(PostgresErrorCodes.UndefinedTable, false)]
    [InlineData(PostgresErrorCodes.InsufficientPrivilege, false)]
    public void Only_a_lock_not_had_and_a_deadlock_lost_are_tried_again(string sqlState, bool again)
    {
        var raised = new PostgresException("as the server says it", "ERROR", "ERROR", sqlState);

        Assert.Equal(again ? raised : null, LiveMigration.GaveWay(raised));
        Assert.Equal(again ? raised : null, LiveMigration.GaveWay(new InvalidOperationException("around it", new DbUpdateException("and again", raised))));
        Assert.Null(LiveMigration.GaveWay(new TimeoutException("no PostgreSQL answer at all")));
    }

    /// <summary>
    /// A migration that fails for another reason is not tried again: the failure reaches the caller as it is, at the
    /// first attempt.
    /// </summary>
    [Fact]
    public async Task A_migration_that_fails_for_another_reason_fails_at_once()
    {
        await fixture.WithMigrationsPendingAfterAsync(BeforeTheGuards, async owner =>
        {
            // V010 adds a column that is there already.
            await ExecuteAsync(owner, "ALTER TABLE game.lease ADD COLUMN acquired_at timestamptz");
            var clock = new HeldClock();
            var log = new Lines();
            await using var services = Migrator(owner);

            var failure = await Assert.ThrowsAsync<PostgresException>(
                () => LiveMigration.ApplyAsync(services.GetRequiredService<IServiceScopeFactory>(), clock, log, Ct).WaitAsync(Patience, Ct));

            Assert.Equal(PostgresErrorCodes.DuplicateColumn, failure.SqlState);
            Assert.Empty(log.Written);
            Assert.Equal([Guards], await AppliedAfterAsync(owner, BeforeTheGuards));
        });
    }

    /// <summary>
    /// A migration stamped BEFORE one production has already applied is pending all the same, and applied: V035 (the lobby,
    /// 20261018210000) reached main after V036 (20261018220000) was live. EF Core's pending list is every migration of the
    /// assembly the history table lacks — not those after the newest applied — and MigrateAsync applies them in stamp order.
    /// Shown on the state production was in: every migration applied but V035.
    /// </summary>
    [Fact]
    public async Task A_migration_stamped_before_one_already_applied_is_still_pending_and_applied()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await ExecuteAsync(db.Admin, $"""DROP SCHEMA lobby CASCADE; DELETE FROM "__EFMigrationsHistory" WHERE "MigrationId" = '{LobbyAccount}'""");
        Assert.False(await ScalarAsync<bool>(db.Admin, "SELECT EXISTS (SELECT 1 FROM pg_namespace WHERE nspname = 'lobby')"));
        Assert.Equal([Jackpot, BauCuaJackpot, XocDiaJackpot, GameSwitchAdmin, TaiXiuResultOverride, TaiXiuAdminTable, TaiXiuAdminBoard, SetResultTestExemption, DropMarketingLabel, RelaxSetResultBlock, ResultControl, ResultControlPercent, BauCuaResultOverride, BauCuaSetResultJackpotAdmin, BauCuaAdminTable, BauCuaJackpotConfig, XocDiaResultOverride, XocDiaSetResultJackpotAdmin, XocDiaAdminTable, CardTableStack, CardTableStackValidate, SamLoc, Lieng, Phom, MauBinh, CardDealLevers, CardBotSettings, CardBotListPeak, RongHo, RongHoCompaction, XiTo, CardBotRecovery, AdminDefinerOwners, LoDe, LoDeCompaction, RongHoResultOverride, RongHoJackpot, Baccarat, BaccaratCompaction, CardBotAdminPage, Poker, BaccaratAdminTable, RongHoRunningRound, LoDeClassic, LoDeAdmin, LoDeAdminPages, CardBotGive, Blackjack, BlackjackCompaction, MiniSlot, MiniSlotCompaction, MiniSlotAdmin, TrenDuoi, TrenDuoiAdmin, TrenDuoiCompaction, Roulette, RouletteCompaction, RouletteAdminTable, RouletteJackpot, Aviator, AviatorCompaction, AviatorLevers, XiToBots, CardAdminRead, CardAdminActions, ReconcileRuns, PokerBots, JackpotWalletShares, MiniSlotBots, AviatorJackpot, RongHoAdminPlayers, AviatorAdminBoard, MiniSlotWatch, MiniSlotBotsNeverPop, TrenDuoiBots, TrenDuoiAdminBoard, BigSlot, BigSlotCompaction, BigSlotAdmin, Keno, KenoCompaction, KenoAdminTable, Xeng, XengCompaction, XengAdminTable, KenoJackpot, BigSlotThuyCung, SunRong, SunRongCompaction, SunRongLevers, SunRongJackpot, Qilin, QilinCompaction, QilinLevers, QilinJackpot, XiHoangGia, XiHoangGiaCompaction, SicboSteering, SicboAdminBoard, Cc30Slot, Cc30SlotCompaction, Cc30SlotAdmin, XiHoangGiaSteering, XiHoangGiaAdminBoard, BigSlotAvenger, XiHoangGiaGuests, XiHoangGiaGuestCompaction, PokerAof, PokerAofBots, PokerAofLevers, Chan, ChanCompaction, ChanLevers, ChanAdminBoard, Cc30SlotOngDo, CoUp, CoUpCompaction, CoUpBots, BigSlotHaiTac, BigSlotHaiTacChain, BigSlotHaiTacChainValidate, BigSlotHaiTacAdmin, CoUpLevers, CoUpBotLevers, CoUpAdminBoard, CoUpAdminActions, BanCa, BanCaCompaction, BanCaFeatures, BanCaBosses, BanCaBossesCompaction, BanCaCannon, BanCaAdmin, SunRongAdminBoard, SunRongPool, SlotVirtualBoard, QilinAdminBoard, XiHoangGiaAdminVersion2, PokerAofAdminDay, ChanAdminBoardV2, SicboAdminBoardV2, BanCaVirtualBoard, BanCaAdminSection, BanCaAdminStats, CoUpAdminBoardV2, LiveTokenVault, LiveRound, LiveFeedNineGames, LiveRongHoResultForm, LiveMonitorReader, LiveMoney, LiveCompaction, LiveOperatorVoid, LiveAgentTicket, LiveTips, LiveChat, LiveVideoPages, LiveJackpotFeed, LiveJackpot, LiveSunwinPop, LiveJackpotSunwinsWord, PlayerAvatar, LiveC5Jackpot, BotSettings, BotSettingsSeed, BotAdminReaders, BotChatTail, AdminCrowdSettings, LiveFourMoreGames, LiveLightning, BaccaratLongBaoBotSettings, RouletteLiveBotSettings, VoltaMatch, VoltaClassicBots, VoltaBalanceBots, LiveC5JackpotMoney, LiveC5JackpotTwoTier, Cc30SlotTenLevels, Cc30SlotRespin, Cc30SlotBiNgo, Cc30SlotTuThanThu, Cc30SlotLanSinh, Cc30SlotFrankenstein, Cc30SlotTayDu, Cc30SlotSanta, Cc30SlotMomotaro, Cc30SlotLocMaNhuY, SlotAdminOverview, SlotAdminHistory, SlotDay, SlotAdminStats, SlotAdminOperations, AdminMoneyAdjust, MoneyRequests, MoneyRequestBank, MoneyRequestBanks, MoneyRequestBankNote, LobbyNewsMail, LobbyNewsAuto, LobbyNewsVirtualJackpot, LobbyNotify, LobbyMoneyResultMail, LobbyNewsGoldenBoard, AutoNewsSettingsGrant, LobbyAutoMail, PhoneVerification, PhoneAdmin, PhoneStartAndEmail, BlackjackRoomLatestRound, XiDachTableLatestRound, PokerTableLatestHand, StatementStatistics, DataRetention, TableStackStatistics, CardTableCompaction, CardSeatTableIndex, CardRoundTableIndex, KeptJackpotPops, ChanCoUpAdminLifetime, AutovacuumDailyDeletes, HostCheck, MaintenancePage, CompactionAttempt, HostSample, StatementStatisticsPrivate, Giftcodes, GiftcodeAdmin, GiftcodeCodesTakenBy, LobbyBanner, LobbySupport, PlayerDetail, PlayerRestriction, PlayerGameBan, PlayerChatBan, LiveRelayWrittenXid, LiveRelayRoundIndex, LiveRelayConsumer, LiveRelayReceiver, SicboNonBindingCommit, CompactionLoDeSetResults, OpsAlerts, CompactionPartialRuns, CompactionBatchReach, SessionStepUp, BackgroundTasks, MaintenanceWindows, DatabasePortal, KimCuongAnyTwo, SamLocPairStraights, IdentityCaptcha, TaiXiuJackpotPool, TaiXiuJackpotAsk, AviatorClassic, MauBinhScaledScoops, LiveGenBGames, LiveGenBGamesValidate, TaiXiuMd5, PhomRisingEats, BanCaHaiThan, BanCaAdminVersions, BanCaHaiThanLevels, HouseFundAdmin, BanCaMiniBoss, BanCaMiniBossValidate, TaiXiuMd5BookLock, TienLenHeavyBombs, TienLenStakeMultiples, LiengThreeBettingRounds, BanCaGods, BanCaGodsValidate, XiToUncappedThreeStreets, ThanTaiWildPops, XocDiaSevenGates, XocDiaSevenGatesValidate, BauCuaFourReels, BauCuaFourReelsValidate, AviatorClassicJackpot, AviatorClassicJackpotValidate, AviatorAutoRateGuard, AviatorAutoRateKept, LoDeMd5, LoDeMd5Validate, KenoTwentyOfEighty, KenoTwentyOfEightyAdminTable, BauCuaBonus, BauCuaBonusValidate, BauCuaBonusProfit, BauCuaBonusProfitValidate, XiDachSettingPerVersion, XiDachAutoDrawTo21, RemoveSunRongQilinXeng, RemoveChanCoUpBlackjack, RemoveSlotGames, RemoveGames426And415And422, RemoveGames427And507, RemoveSunwinVersions, RemoveLiveGames305306325329, XiDachPublicTablesOnly, BatMon, BatMonAdmin, CatteTable, CardRoundHousePaid, CardRoundHousePaidValidate, CaoRuaTable, TaiXiuMd5HouseCapital, TaiXiuMd5BotSettings, TaiXiuJackpotByRule, TaiXiuMd5BotSettingsPeak, TamHoa, TamHoaAdmin, JackpotPopRuleGame, Quests, XocDiaSevenGatesHouseRooms, XocDiaSevenGatesHouseRoomsValidate, XocDiaSevenGatesBotSettings, XocDiaSevenGatesJackpot, XocDiaSevenGatesJackpotValidate, CardBotsGenerationB, CardBotsTienLen, LiveGenBBotSettings, LiveGenBJackpot, LoDeMd5Admin, TaiXiuAdminRounds, VirtualTablesShown, BauCuaFourReelsJackpotSeed, BauCuaFourReelsBotSettings, BauCuaAdminBoard, BatMonBotSettings, BatMonRulesVersion, BatMonAdminVirtual, AviatorClassicBotSettings, CrowdRankingRacers, SlotVirtualBoardGenB, TaiXiuMd5AdminStrings, LoDeMd5BotSettings, LobbyLook, LobbyBannerTap], await AppliedAfterAsync(db.Admin, PlayerLabel));
        var clock = new HeldClock();
        var log = new Lines();
        await using var services = Migrator(db.Admin);
        await using (var scope = services.CreateAsyncScope())
        {
            Assert.Equal([LobbyAccount], await scope.ServiceProvider.GetRequiredService<PlatformDbContext>().Database.GetPendingMigrationsAsync(Ct));
        }

        Assert.Equal(1, await LiveMigration.ApplyAsync(services.GetRequiredService<IServiceScopeFactory>(), clock, log, Ct).WaitAsync(Patience, Ct));

        Assert.Equal([Jackpot, BauCuaJackpot, XocDiaJackpot, LobbyAccount, GameSwitchAdmin, TaiXiuResultOverride, TaiXiuAdminTable, TaiXiuAdminBoard, SetResultTestExemption, DropMarketingLabel, RelaxSetResultBlock, ResultControl, ResultControlPercent, BauCuaResultOverride, BauCuaSetResultJackpotAdmin, BauCuaAdminTable, BauCuaJackpotConfig, XocDiaResultOverride, XocDiaSetResultJackpotAdmin, XocDiaAdminTable, CardTableStack, CardTableStackValidate, SamLoc, Lieng, Phom, MauBinh, CardDealLevers, CardBotSettings, CardBotListPeak, RongHo, RongHoCompaction, XiTo, CardBotRecovery, AdminDefinerOwners, LoDe, LoDeCompaction, RongHoResultOverride, RongHoJackpot, Baccarat, BaccaratCompaction, CardBotAdminPage, Poker, BaccaratAdminTable, RongHoRunningRound, LoDeClassic, LoDeAdmin, LoDeAdminPages, CardBotGive, Blackjack, BlackjackCompaction, MiniSlot, MiniSlotCompaction, MiniSlotAdmin, TrenDuoi, TrenDuoiAdmin, TrenDuoiCompaction, Roulette, RouletteCompaction, RouletteAdminTable, RouletteJackpot, Aviator, AviatorCompaction, AviatorLevers, XiToBots, CardAdminRead, CardAdminActions, ReconcileRuns, PokerBots, JackpotWalletShares, MiniSlotBots, AviatorJackpot, RongHoAdminPlayers, AviatorAdminBoard, MiniSlotWatch, MiniSlotBotsNeverPop, TrenDuoiBots, TrenDuoiAdminBoard, BigSlot, BigSlotCompaction, BigSlotAdmin, Keno, KenoCompaction, KenoAdminTable, Xeng, XengCompaction, XengAdminTable, KenoJackpot, BigSlotThuyCung, SunRong, SunRongCompaction, SunRongLevers, SunRongJackpot, Qilin, QilinCompaction, QilinLevers, QilinJackpot, XiHoangGia, XiHoangGiaCompaction, SicboSteering, SicboAdminBoard, Cc30Slot, Cc30SlotCompaction, Cc30SlotAdmin, XiHoangGiaSteering, XiHoangGiaAdminBoard, BigSlotAvenger, XiHoangGiaGuests, XiHoangGiaGuestCompaction, PokerAof, PokerAofBots, PokerAofLevers, Chan, ChanCompaction, ChanLevers, ChanAdminBoard, Cc30SlotOngDo, CoUp, CoUpCompaction, CoUpBots, BigSlotHaiTac, BigSlotHaiTacChain, BigSlotHaiTacChainValidate, BigSlotHaiTacAdmin, CoUpLevers, CoUpBotLevers, CoUpAdminBoard, CoUpAdminActions, BanCa, BanCaCompaction, BanCaFeatures, BanCaBosses, BanCaBossesCompaction, BanCaCannon, BanCaAdmin, SunRongAdminBoard, SunRongPool, SlotVirtualBoard, QilinAdminBoard, XiHoangGiaAdminVersion2, PokerAofAdminDay, ChanAdminBoardV2, SicboAdminBoardV2, BanCaVirtualBoard, BanCaAdminSection, BanCaAdminStats, CoUpAdminBoardV2, LiveTokenVault, LiveRound, LiveFeedNineGames, LiveRongHoResultForm, LiveMonitorReader, LiveMoney, LiveCompaction, LiveOperatorVoid, LiveAgentTicket, LiveTips, LiveChat, LiveVideoPages, LiveJackpotFeed, LiveJackpot, LiveSunwinPop, LiveJackpotSunwinsWord, PlayerAvatar, LiveC5Jackpot, BotSettings, BotSettingsSeed, BotAdminReaders, BotChatTail, AdminCrowdSettings, LiveFourMoreGames, LiveLightning, BaccaratLongBaoBotSettings, RouletteLiveBotSettings, VoltaMatch, VoltaClassicBots, VoltaBalanceBots, LiveC5JackpotMoney, LiveC5JackpotTwoTier, Cc30SlotTenLevels, Cc30SlotRespin, Cc30SlotBiNgo, Cc30SlotTuThanThu, Cc30SlotLanSinh, Cc30SlotFrankenstein, Cc30SlotTayDu, Cc30SlotSanta, Cc30SlotMomotaro, Cc30SlotLocMaNhuY, SlotAdminOverview, SlotAdminHistory, SlotDay, SlotAdminStats, SlotAdminOperations, AdminMoneyAdjust, MoneyRequests, MoneyRequestBank, MoneyRequestBanks, MoneyRequestBankNote, LobbyNewsMail, LobbyNewsAuto, LobbyNewsVirtualJackpot, LobbyNotify, LobbyMoneyResultMail, LobbyNewsGoldenBoard, AutoNewsSettingsGrant, LobbyAutoMail, PhoneVerification, PhoneAdmin, PhoneStartAndEmail, BlackjackRoomLatestRound, XiDachTableLatestRound, PokerTableLatestHand, StatementStatistics, DataRetention, TableStackStatistics, CardTableCompaction, CardSeatTableIndex, CardRoundTableIndex, KeptJackpotPops, ChanCoUpAdminLifetime, AutovacuumDailyDeletes, HostCheck, MaintenancePage, CompactionAttempt, HostSample, StatementStatisticsPrivate, Giftcodes, GiftcodeAdmin, GiftcodeCodesTakenBy, LobbyBanner, LobbySupport, PlayerDetail, PlayerRestriction, PlayerGameBan, PlayerChatBan, LiveRelayWrittenXid, LiveRelayRoundIndex, LiveRelayConsumer, LiveRelayReceiver, SicboNonBindingCommit, CompactionLoDeSetResults, OpsAlerts, CompactionPartialRuns, CompactionBatchReach, SessionStepUp, BackgroundTasks, MaintenanceWindows, DatabasePortal, KimCuongAnyTwo, SamLocPairStraights, IdentityCaptcha, TaiXiuJackpotPool, TaiXiuJackpotAsk, AviatorClassic, MauBinhScaledScoops, LiveGenBGames, LiveGenBGamesValidate, TaiXiuMd5, PhomRisingEats, BanCaHaiThan, BanCaAdminVersions, BanCaHaiThanLevels, HouseFundAdmin, BanCaMiniBoss, BanCaMiniBossValidate, TaiXiuMd5BookLock, TienLenHeavyBombs, TienLenStakeMultiples, LiengThreeBettingRounds, BanCaGods, BanCaGodsValidate, XiToUncappedThreeStreets, ThanTaiWildPops, XocDiaSevenGates, XocDiaSevenGatesValidate, BauCuaFourReels, BauCuaFourReelsValidate, AviatorClassicJackpot, AviatorClassicJackpotValidate, AviatorAutoRateGuard, AviatorAutoRateKept, LoDeMd5, LoDeMd5Validate, KenoTwentyOfEighty, KenoTwentyOfEightyAdminTable, BauCuaBonus, BauCuaBonusValidate, BauCuaBonusProfit, BauCuaBonusProfitValidate, XiDachSettingPerVersion, XiDachAutoDrawTo21, RemoveSunRongQilinXeng, RemoveChanCoUpBlackjack, RemoveSlotGames, RemoveGames426And415And422, RemoveGames427And507, RemoveSunwinVersions, RemoveLiveGames305306325329, XiDachPublicTablesOnly, BatMon, BatMonAdmin, CatteTable, CardRoundHousePaid, CardRoundHousePaidValidate, CaoRuaTable, TaiXiuMd5HouseCapital, TaiXiuMd5BotSettings, TaiXiuJackpotByRule, TaiXiuMd5BotSettingsPeak, TamHoa, TamHoaAdmin, JackpotPopRuleGame, Quests, XocDiaSevenGatesHouseRooms, XocDiaSevenGatesHouseRoomsValidate, XocDiaSevenGatesBotSettings, XocDiaSevenGatesJackpot, XocDiaSevenGatesJackpotValidate, CardBotsGenerationB, CardBotsTienLen, LiveGenBBotSettings, LiveGenBJackpot, LoDeMd5Admin, TaiXiuAdminRounds, VirtualTablesShown, BauCuaFourReelsJackpotSeed, BauCuaFourReelsBotSettings, BauCuaAdminBoard, BatMonBotSettings, BatMonRulesVersion, BatMonAdminVirtual, AviatorClassicBotSettings, CrowdRankingRacers, SlotVirtualBoardGenB, TaiXiuMd5AdminStrings, LoDeMd5BotSettings, LobbyLook, LobbyBannerTap], await AppliedAfterAsync(db.Admin, PlayerLabel));
        Assert.True(await ScalarAsync<bool>(db.Admin, "SELECT has_table_privilege('platform_app', 'lobby.mail', 'SELECT')"));
        Assert.Empty(log.Written);
    }

    /// <summary>
    /// Hải Tặc's chain joins the two tables every slot writes all day (V226, V227; lead 2026-11-07). A column added with a constant
    /// default and a CHECK added NOT VALID rewrite nothing: each table keeps the file it had. V227 then validates both checks in a
    /// transaction of its own, so its scan holds SHARE UPDATE EXCLUSIVE alone (V059 is the same half of V050).
    /// </summary>
    [Fact]
    public async Task Hai_tacs_chain_joins_the_live_slot_tables_without_rewriting_them()
    {
        await fixture.WithMigrationsPendingAfterAsync(BigSlotHaiTac, async owner =>
        {
            const string Files = "SELECT pg_relation_filenode('game.slot_spin')::bigint || ':' || pg_relation_filenode('game.slot_free_spin')::bigint";
            var before = await ScalarAsync<string>(owner, Files);
            var clock = new HeldClock();
            var log = new Lines();
            await using var services = Migrator(owner);

            Assert.Equal(1, await LiveMigration.ApplyAsync(services.GetRequiredService<IServiceScopeFactory>(), clock, log, Ct).WaitAsync(Patience, Ct));

            Assert.Equal([BigSlotHaiTacChain, BigSlotHaiTacChainValidate], (await AppliedAfterAsync(owner, BigSlotHaiTac)).Take(2));
            Assert.Equal(before, await ScalarAsync<string>(owner, Files));
            Assert.Equal(
                "ck_slot_free_spin_chain:t,ck_slot_spin_chain:t",
                await ScalarAsync<string>(
                    owner,
                    "SELECT string_agg(conname || ':' || CASE WHEN convalidated THEN 't' ELSE 'f' END, ',' ORDER BY conname) FROM pg_constraint WHERE conname IN ('ck_slot_free_spin_chain', 'ck_slot_spin_chain')"));
            Assert.Empty(log.Written);
        });
    }

    /// <summary>The migrator's services, as its host builds them: one context per scope, over the owner's connections.</summary>
    private static ServiceProvider Migrator(NpgsqlDataSource owner) =>
        new ServiceCollection().AddDbContext<PlatformDbContext>(options => options.UseNpgsql(owner)).BuildServiceProvider();

    private static async Task<List<string>> AppliedAfterAsync(NpgsqlDataSource owner, string migration)
    {
        await using var command = owner.CreateCommand("""SELECT "MigrationId" FROM "__EFMigrationsHistory" WHERE "MigrationId" > $1 ORDER BY 1""");
        command.Parameters.Add(new NpgsqlParameter { Value = migration });
        var applied = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            applied.Add(reader.GetString(0));
        }

        return applied;
    }

    private static Task<bool> LeaseHasAcquiredAtAsync(NpgsqlDataSource owner) => ScalarAsync<bool>(
        owner,
        "SELECT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'game' AND table_name = 'lease' AND column_name = 'acquired_at')");

    /// <summary>Whether a session of this database waits for a lock on <paramref name="table"/>.</summary>
    private static Task<bool> SomeoneWaitsForAsync(NpgsqlDataSource owner, string table) => ScalarAsync<bool>(
        owner,
        $"""
        SELECT EXISTS (SELECT 1 FROM pg_locks AS l
                        WHERE NOT l.granted AND l.relation = '{table}'::regclass
                          AND l.database = (SELECT d.oid FROM pg_database AS d WHERE d.datname = current_database()))
        """);

    private static async Task<T> ScalarAsync<T>(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task ExecuteAsync(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> there)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(Patience);
        while (!await there())
        {
            await Task.Delay(5, timeout.Token);
        }
    }

    /// <summary>The migrator's lines.</summary>
    private sealed class Lines : ILogger
    {
        private readonly ConcurrentQueue<(LogLevel Level, string Message)> _written = new();

        public IReadOnlyList<(LogLevel Level, string Message)> Written => [.. _written];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            _written.Enqueue((logLevel, formatter(state, exception)));
        }
    }

    /// <summary>
    /// A clock whose waits end when the test ends them: every timer set on it — the migrator's pause between two attempts
    /// is the only one — is handed to the test, with the time it was set for.
    /// </summary>
    private sealed class HeldClock : TimeProvider
    {
        private readonly Channel<HeldTimer> _timers = Channel.CreateUnbounded<HeldTimer>();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new HeldTimer(callback, state, dueTime);
            _timers.Writer.TryWrite(timer);
            return timer;
        }

        /// <summary>The next wait asked of this clock, once it is asked.</summary>
        public async Task<HeldTimer> NextAsync()
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(Patience);
            return await _timers.Reader.ReadAsync(timeout.Token);
        }
    }

    private sealed class HeldTimer(TimerCallback callback, object? state, TimeSpan dueTime) : ITimer
    {
        public TimeSpan DueTime => dueTime;

        /// <summary>The wait is over.</summary>
        public void Fire() => callback(state);

        public bool Change(TimeSpan dueTime, TimeSpan period) => true;

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
