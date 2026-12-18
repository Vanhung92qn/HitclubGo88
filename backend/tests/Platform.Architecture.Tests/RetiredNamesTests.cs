using System.Text.RegularExpressions;

namespace Platform.Architecture.Tests;

/// <summary>
/// What the code has retired stays retired (docs/KE-HOACH-DON-SUNWIN.md step 0.5, §9 item 6): no retired type, folder or phrase is found
/// in <c>backend/src</c>. A package that removes something appends its names to the lists below, one line each, with why.
/// <list type="bullet">
/// <item>A type: as a whole word in any file (code and comments alike), or as the name of a file (<c>Name.cs</c>, <c>Name.Part.cs</c>).</item>
/// <item>A folder, from the repository's root: no file under it.</item>
/// <item>A phrase: anywhere in any file, whatever the case.</item>
/// </list>
/// The migration history (<see cref="History"/>) is not read: every new database replays it, and it keeps the names it was written with.
/// </summary>
public sealed class RetiredNamesTests
{
    /// <summary>Retired types, and the files named after them.</summary>
    private static readonly (string Name, string Why)[] Types =
    [
        ("SunwinFeed", "the Sunwin feed's relogin-seed client, replaced by the nine live games' data path (d7ba6dc3, V353)"),
        ("SicboSockets", "the cc30 socket split out of Sicbo into its own seam (1f55a128)"),
        ("AviatorServiceCollectionExtensions", "Aviator's registrations moved to its versions' hosting (5c4190b9)"),
        ("LiveMaintenanceSnapshot", "gen-B Live: one narrator and one set of commands for both games (4fd9abdd)"),
        ("TaiXiuLiveBigSmallCommands", "gen-B Live: one narrator and one set of commands for both games (4fd9abdd)"),
        ("TaiXiuLiveBigSmallNarration", "gen-B Live: one narrator and one set of commands for both games (4fd9abdd)"),
        ("XocDiaLiveSevenGatesCommands", "gen-B Live: one narrator and one set of commands for both games (4fd9abdd)"),
        ("ThanTaiMachine", "Than Tai split into its family grid and its Classic version (5186076c)"),
        ("XiDachClock", "a Xi Dach version's values come from XiDachVariants (dc15c809)"),
        ("XiDachModule", "the Xi Dach family's host parts keyed by gid (682f5822)"),
        ("SunRong", "Sun Rong (501) leaves the Hitclub + Go88 line (cleanup 2A, V730): its admin page, and the last part of its namespaces"),
        ("SunRongModule", "Sun Rong (501) leaves the Hitclub + Go88 line (cleanup 2A, V730)"),
        ("SunRongHistoryStore", "Sun Rong (501) leaves the Hitclub + Go88 line (cleanup 2A, V730)"),
        ("SunRongResultAdmin", "Sun Rong (501) leaves the Hitclub + Go88 line (cleanup 2A, V730)"),
        ("SunRongReconciliation", "Sun Rong (501) leaves the Hitclub + Go88 line (cleanup 2A, V730)"),
        ("ISunRongRoundStore", "Sun Rong (501) leaves the Hitclub + Go88 line (cleanup 2A, V730)"),
        ("Qilin", "Ky Lan (508) leaves the Hitclub + Go88 line (cleanup 2A, V730): its admin page, and the last part of its namespaces"),
        ("QilinModule", "Ky Lan (508) leaves the Hitclub + Go88 line (cleanup 2A, V730)"),
        ("QilinHistoryStore", "Ky Lan (508) leaves the Hitclub + Go88 line (cleanup 2A, V730)"),
        ("QilinResultAdmin", "Ky Lan (508) leaves the Hitclub + Go88 line (cleanup 2A, V730)"),
        ("QilinReconciliation", "Ky Lan (508) leaves the Hitclub + Go88 line (cleanup 2A, V730)"),
        ("IQilinRoundStore", "Ky Lan (508) leaves the Hitclub + Go88 line (cleanup 2A, V730)"),
        ("Xeng", "Xeng (404) leaves the Hitclub + Go88 line (cleanup 2A, V730): its admin page, and the last part of its namespaces"),
        ("XengModule", "Xeng (404) leaves the Hitclub + Go88 line (cleanup 2A, V730)"),
        ("XengHistoryStore", "Xeng (404) leaves the Hitclub + Go88 line (cleanup 2A, V730)"),
        ("XengResultAdmin", "Xeng (404) leaves the Hitclub + Go88 line (cleanup 2A, V730)"),
        ("XengReconciliation", "Xeng (404) leaves the Hitclub + Go88 line (cleanup 2A, V730)"),
        ("IXengRoundStore", "Xeng (404) leaves the Hitclub + Go88 line (cleanup 2A, V730)"),
        ("XengSession", "Xeng (404) leaves the Hitclub + Go88 line (cleanup 2A, V730)"),
        ("ChanModule", "Chan (408) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("ChanAdmin", "Chan (408) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("ChanAdminModule", "Chan (408) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("AdminChanEndpoints", "Chan (408) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("ChanReconciliation", "Chan (408) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("ChanRoundStore", "Chan (408) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("ChanGame", "Chan (408) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("ChanWire", "Chan (408) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("ChanSession", "Chan (408) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("ChanVoidCommand", "Chan (408) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("ChanWorkerModule", "Chan (408) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("CoUp", "Co Up (402) leaves the Hitclub + Go88 line (cleanup 2B, V731): its admin page, and the last part of its namespaces"),
        ("CoUpModule", "Co Up (402) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("CoUpAdmin", "Co Up (402) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("CoUpAdminModule", "Co Up (402) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("AdminCoUpEndpoints", "Co Up (402) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("CoUpReconciliation", "Co Up (402) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("CoUpStore", "Co Up (402) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("CoUpGame", "Co Up (402) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("CoUpWire", "Co Up (402) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("CoUpSession", "Co Up (402) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("CoUpTiming", "Co Up (402) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("BlackjackModule", "Blackjack (13) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("BlackjackReconciliation", "Blackjack (13) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("BlackjackRoundStore", "Blackjack (13) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("BlackjackGame", "Blackjack (13) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("BlackjackWire", "Blackjack (13) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("BlackjackDriver", "Blackjack (13) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("Cc30SlotsModule", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("Cc30SlotWire", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("Cc30SlotSessionStore", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("Cc30SlotReconciliation", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("Cc30SlotAdmin", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732): its admin service"),
        ("AdminCc30SlotEndpoints", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732): its admin endpoints"),
        ("Cc30SlotHosting", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("Cc30SlotRest", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("Cc30SlotGame", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("Cc30SlotTrial", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("Cc30SlotHistoryStore", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("Cc30SlotRecords", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("ICc30SlotFrames", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("Cc30Slots", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732): the registry of the family's games"),
        ("NaTraFrames", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732): Na Tra's wire (its rules stay)"),
        ("OngDoGame", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("TayDuGame", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("TuThanThuGame", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("LanSinhGame", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("FrankensteinGame", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("SantaGame", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("MomotaroGame", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("BiNgoGame", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("LocMaNhuYGame", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("BigSlotWires", "Sunwin's six Simms slot versions leave the Hitclub + Go88 line (cleanup 2C, V732): the wires' registry"),
        ("AvengerWire", "Sunwin's six Simms slot versions leave the Hitclub + Go88 line (cleanup 2C, V732): Avenger's wire (its rules stay)"),
        ("KimCuongClassicMachine", "Sunwin's six Simms slot versions leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("KimCuongClassicWire", "Sunwin's six Simms slot versions leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("ThanTaiClassicMachine", "Sunwin's six Simms slot versions leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("ThanTaiClassicWire", "Sunwin's six Simms slot versions leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("ThuyCungMachine", "Sunwin's six Simms slot versions leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("ThuyCungWire", "Sunwin's six Simms slot versions leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("TreasureBonus", "Sunwin's six Simms slot versions leave the Hitclub + Go88 line (cleanup 2C, V732): Thuy Cung's bonus"),
        ("HaiTacMachine", "Sunwin's six Simms slot versions leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("HaiTacWire", "Sunwin's six Simms slot versions leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("DragonBallMachine", "Sunwin's six Simms slot versions leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("DragonBallWire", "Sunwin's six Simms slot versions leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("KenoModule", "Keno (415) leaves the Hitclub + Go88 line (cleanup 2D, V733)"),
        ("KenoHosting", "Keno (415) leaves the Hitclub + Go88 line (cleanup 2D, V733)"),
        ("KenoDriver", "Keno (415) leaves the Hitclub + Go88 line (cleanup 2D, V733)"),
        ("KenoNarrator", "Keno (415) leaves the Hitclub + Go88 line (cleanup 2D, V733)"),
        ("KenoSession", "Keno (415) leaves the Hitclub + Go88 line (cleanup 2D, V733)"),
        ("KenoRoundStore", "Keno (415) leaves the Hitclub + Go88 line (cleanup 2D, V733)"),
        ("IKenoRoundStore", "Keno (415) leaves the Hitclub + Go88 line (cleanup 2D, V733)"),
        ("KenoReconciliation", "Keno (415) leaves the Hitclub + Go88 line (cleanup 2D, V733)"),
        ("KenoResultAdmin", "Keno (415) leaves the Hitclub + Go88 line (cleanup 2D, V733)"),
        ("KenoFrames", "Keno (415) leaves the Hitclub + Go88 line (cleanup 2D, V733)"),
        ("PokerAofModule", "Poker AOF (426) leaves the Hitclub + Go88 line (cleanup 2D, V733)"),
        ("PokerAofHosting", "Poker AOF (426) leaves the Hitclub + Go88 line (cleanup 2D, V733)"),
        ("PokerAofDriver", "Poker AOF (426) leaves the Hitclub + Go88 line (cleanup 2D, V733)"),
        ("PokerAofSession", "Poker AOF (426) leaves the Hitclub + Go88 line (cleanup 2D, V733)"),
        ("PokerTableStore", "Poker AOF (426) leaves the Hitclub + Go88 line (cleanup 2D, V733)"),
        ("PokerAofReconciliation", "Poker AOF (426) leaves the Hitclub + Go88 line (cleanup 2D, V733)"),
        ("PokerAofAdmin", "Poker AOF (426) leaves the Hitclub + Go88 line (cleanup 2D, V733)"),
        ("AdminPokerAofEndpoints", "Poker AOF (426) leaves the Hitclub + Go88 line (cleanup 2D, V733)"),
        ("PokerAofWire", "Poker AOF (426) leaves the Hitclub + Go88 line (cleanup 2D, V733)"),
        ("XiDachHoangGiaModule", "Xi Dach Hoang Gia (422) leaves the Hitclub + Go88 line (cleanup 2D, V733)"),
        ("XiDachHoangGiaHosting", "Xi Dach Hoang Gia (422) leaves the Hitclub + Go88 line (cleanup 2D, V733)"),
        ("XiDachHoangGiaNarrator", "Xi Dach Hoang Gia (422) leaves the Hitclub + Go88 line (cleanup 2D, V733)"),
        ("XiDachHoangGiaSession", "Xi Dach Hoang Gia (422) leaves the Hitclub + Go88 line (cleanup 2D, V733)"),
        ("XiDachHoangGiaFrames", "Xi Dach Hoang Gia (422) leaves the Hitclub + Go88 line (cleanup 2D, V733)"),
        ("SunwinFeedClient", "the Live source side: Hitclub/Go88 receive Live through the relay and read no upstream (cleanup 2G)"),
        ("SunwinLiveProvider", "the Live source side: Hitclub/Go88 receive Live through the relay and read no upstream (cleanup 2G)"),
        ("SunwinAuthClient", "the Live source side: Hitclub/Go88 receive Live through the relay and read no upstream (cleanup 2G)"),
        ("SunwinResultParser", "the Live source side: Hitclub/Go88 receive Live through the relay and read no upstream (cleanup 2G)"),
        ("LiveTokenBroker", "the Live source side: Hitclub/Go88 receive Live through the relay and read no upstream (cleanup 2G)"),
        ("LiveIngestionEngine", "the Live source side: Hitclub/Go88 receive Live through the relay and read no upstream (cleanup 2G)"),
        ("LiveIngestionService", "the Live source side: Hitclub/Go88 receive Live through the relay and read no upstream (cleanup 2G)"),
        ("LiveSeedFile", "the Live source side: Hitclub/Go88 receive Live through the relay and read no upstream (cleanup 2G)"),
        ("LiveSeedReloader", "the Live source side: Hitclub/Go88 receive Live through the relay and read no upstream (cleanup 2G)"),
        ("LiveConfigResolver", "the Live source side: Hitclub/Go88 receive Live through the relay and read no upstream (cleanup 2G)"),
        ("LiveConfigRefresher", "the Live source side: Hitclub/Go88 receive Live through the relay and read no upstream (cleanup 2G)"),
        ("LiveVideoTickets", "the Live source side: Hitclub/Go88 receive Live through the relay and read no upstream (cleanup 2G)"),
        ("LiveRoundSnapshotReader", "the Live source side: Hitclub/Go88 receive Live through the relay and read no upstream (cleanup 2G)"),
        ("GameSilence", "the Live source side: Hitclub/Go88 receive Live through the relay and read no upstream (cleanup 2G)"),
        ("IAccessTokenSource", "the Live source side: Hitclub/Go88 receive Live through the relay and read no upstream (cleanup 2G)"),
        ("StaticFeedSeedSource", "the Live source side: Hitclub/Go88 receive Live through the relay and read no upstream (cleanup 2G)"),
        ("C5FeedClient", "the Live source side: Hitclub/Go88 receive Live through the relay and read no upstream (cleanup 2G)"),
        ("C5AuthClient", "the Live source side: Hitclub/Go88 receive Live through the relay and read no upstream (cleanup 2G)"),
        ("C5VideoClient", "the Live source side: Hitclub/Go88 receive Live through the relay and read no upstream (cleanup 2G)"),
        ("C5RoundTracker", "the Live source side: Hitclub/Go88 receive Live through the relay and read no upstream (cleanup 2G)"),
        ("C5LiveProvider", "the Live source side: Hitclub/Go88 receive Live through the relay and read no upstream (cleanup 2G)"),
        ("C5ResultParser", "the Live source side: Hitclub/Go88 receive Live through the relay and read no upstream (cleanup 2G)"),
        ("C5Results", "the Live source side: Hitclub/Go88 receive Live through the relay and read no upstream (cleanup 2G)"),
        ("VoltaFeedClient", "the Live source side: Hitclub/Go88 receive Live through the relay and read no upstream (cleanup 2G)"),
        ("VoltaFeedCourse", "the Live source side: Hitclub/Go88 receive Live through the relay and read no upstream (cleanup 2G)"),
        ("VoltaLiveProvider", "the Live source side: Hitclub/Go88 receive Live through the relay and read no upstream (cleanup 2G)"),
        ("VoltaFeedWebSocket", "the Live source side: Hitclub/Go88 receive Live through the relay and read no upstream (cleanup 2G)"),
        ("VoltaLiveState", "the Live source side: Hitclub/Go88 receive Live through the relay and read no upstream (cleanup 2G)"),
        ("IVoltaMatchSink", "the Live source side: Hitclub/Go88 receive Live through the relay and read no upstream (cleanup 2G)"),
        ("LiveRelaySource", "the relay's emitter: Hitclub/Go88 only receive, the Sunwin stack serves (cleanup 2G)"),
        ("LiveRelayConsumers", "the relay's emitter: Hitclub/Go88 only receive, the Sunwin stack serves (cleanup 2G)"),
        ("LiveRelayEndpoints", "the relay's emitter: Hitclub/Go88 only receive, the Sunwin stack serves (cleanup 2G)"),
        ("LiveRelayApiModule", "the relay's emitter: Hitclub/Go88 only receive, the Sunwin stack serves (cleanup 2G)"),
        ("LiveRelayKeyCommand", "the relay's emitter: Hitclub/Go88 only receive, the Sunwin stack serves (cleanup 2G)"),
        ("LiveRelayCursor", "the relay's emitter: Hitclub/Go88 only receive, the Sunwin stack serves (cleanup 2G)"),
        ("LiveRelayTimings", "the relay's emitter: Hitclub/Go88 only receive, the Sunwin stack serves (cleanup 2G)"),
        ("LiveRelayGate", "the relay's emitter: Hitclub/Go88 only receive, the Sunwin stack serves (cleanup 2G)"),
        ("VoltaBalanceRules", "Volta S (325), a Sunwin-only Live game (cleanup 2G)"),
        ("XocDiaC5JackpotRules", "Xoc Dia Jackpot (329), a Sunwin-only Live game; the C5 lane keeps 321 (cleanup 2G)"),
        ("XocDiaC5JackpotSlot", "Xoc Dia Jackpot (329), a Sunwin-only Live game; the C5 lane keeps 321 (cleanup 2G)"),
        ("XocDiaC5JackpotConfig", "Xoc Dia Jackpot (329), a Sunwin-only Live game; the C5 lane keeps 321 (cleanup 2G)"),
        ("XocDiaC5GuestFollower", "Xoc Dia Jackpot (329)'s guests on the jackpot pot, gone with 329 (cleanup 2G)"),
        ("C5JackpotShape", "Xoc Dia Jackpot (329)'s jackpot slots, gone with 329 (cleanup 2G)"),
        ("LivePlayerPaths", "the Sunwin source's self-hosted player pages, gone with the source side (cleanup 2G)"),
        ("RouletteModule", "Roulette 3D (427) leaves the Hitclub + Go88 line (cleanup 2E, V734)"),
        ("RouletteHosting", "Roulette 3D (427) leaves the Hitclub + Go88 line (cleanup 2E, V734)"),
        ("RouletteDriver", "Roulette 3D (427) leaves the Hitclub + Go88 line (cleanup 2E, V734)"),
        ("RouletteNarrator", "Roulette 3D (427) leaves the Hitclub + Go88 line (cleanup 2E, V734)"),
        ("RouletteSession", "Roulette 3D (427) leaves the Hitclub + Go88 line (cleanup 2E, V734)"),
        ("RouletteRoom", "Roulette 3D (427) leaves the Hitclub + Go88 line (cleanup 2E, V734)"),
        ("RouletteRest", "Roulette 3D (427) leaves the Hitclub + Go88 line (cleanup 2E, V734)"),
        ("RouletteRoundStore", "Roulette 3D (427) leaves the Hitclub + Go88 line (cleanup 2E, V734)"),
        ("IRouletteRoundStore", "Roulette 3D (427) leaves the Hitclub + Go88 line (cleanup 2E, V734)"),
        ("RouletteReconciliation", "Roulette 3D (427) leaves the Hitclub + Go88 line (cleanup 2E, V734)"),
        ("RouletteResultAdmin", "Roulette 3D (427) leaves the Hitclub + Go88 line (cleanup 2E, V734)"),
        ("RouletteAdminModule", "Roulette 3D (427) leaves the Hitclub + Go88 line (cleanup 2E, V734)"),
        ("RouletteJackpotAsker", "Roulette 3D (427) leaves the Hitclub + Go88 line (cleanup 2E, V734)"),
        ("RouletteFrames", "Roulette 3D (427) leaves the Hitclub + Go88 line (cleanup 2E, V734)"),
        ("RouletteVirtualTable", "Roulette 3D (427) leaves the Hitclub + Go88 line (cleanup 2E, V734)"),
        ("RouletteChatComposer", "Roulette 3D (427) leaves the Hitclub + Go88 line (cleanup 2E, V734): the family's words are RouletteChatWords"),
        ("Cc30SharedRoutes", "the cc30 REST paths of Keno 415 and Roulette 427, left without a game (cleanup 2E, V734)"),
        ("RongHoModule", "Rong Ho's host (507) leaves the Hitclub + Go88 line (cleanup 2E, V734): its rules, store and ledger stay"),
        ("RongHoHosting", "Rong Ho's host (507) leaves the Hitclub + Go88 line (cleanup 2E, V734): its rules, store and ledger stay"),
        ("RongHoGame", "Rong Ho's host (507) leaves the Hitclub + Go88 line (cleanup 2E, V734): its rules, store and ledger stay"),
        ("RongHoDriver", "Rong Ho's host (507) leaves the Hitclub + Go88 line (cleanup 2E, V734): its rules, store and ledger stay"),
        ("RongHoNarrator", "Rong Ho's host (507) leaves the Hitclub + Go88 line (cleanup 2E, V734): its rules, store and ledger stay"),
        ("RongHoResultAdmin", "Rong Ho's host (507) leaves the Hitclub + Go88 line (cleanup 2E, V734): its rules, store and ledger stay"),
        ("RongHoAdminModule", "Rong Ho's host (507) leaves the Hitclub + Go88 line (cleanup 2E, V734): its rules, store and ledger stay"),
        ("RongHoFrames", "Rong Ho's host (507) leaves the Hitclub + Go88 line (cleanup 2E, V734): its rules, store and ledger stay"),
        ("RongHoWire", "Rong Ho's host (507) leaves the Hitclub + Go88 line (cleanup 2E, V734): its rules, store and ledger stay"),
        ("RongHoVirtualTable", "Rong Ho's host (507) leaves the Hitclub + Go88 line (cleanup 2E, V734): its rules, store and ledger stay"),
        ("RongHoVirtualTop", "Rong Ho's host (507) leaves the Hitclub + Go88 line (cleanup 2E, V734): its rules, store and ledger stay"),
        ("RongHoBotChatter", "Rong Ho's host (507) leaves the Hitclub + Go88 line (cleanup 2E, V734): its rules, store and ledger stay"),
        ("RongHoBotOptions", "Rong Ho's host (507) leaves the Hitclub + Go88 line (cleanup 2E, V734): its rules, store and ledger stay"),
        ("RongHoCrowd", "Rong Ho's host (507) leaves the Hitclub + Go88 line (cleanup 2E, V734): its rules, store and ledger stay"),
        ("BauCuaLocThuModule", "Bau Cua Loc Thu (16) and Bau Cua Classic (12) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("BauCuaLocThuCommands", "Bau Cua Loc Thu (16) and Bau Cua Classic (12) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("BauCuaLocThuNarrator", "Bau Cua Loc Thu (16) and Bau Cua Classic (12) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("BauCuaLocThuWire", "Bau Cua Loc Thu (16) and Bau Cua Classic (12) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("BauCuaLocThuFrames", "Bau Cua Loc Thu (16) and Bau Cua Classic (12) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("BauCuaClassicModule", "Bau Cua Loc Thu (16) and Bau Cua Classic (12) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("BauCuaClassicGame", "Bau Cua Loc Thu (16) and Bau Cua Classic (12) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("BauCuaClassicNarrator", "Bau Cua Loc Thu (16) and Bau Cua Classic (12) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("BauCuaClassicWire", "Bau Cua Loc Thu (16) and Bau Cua Classic (12) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("BauCuaClassicFrames", "Bau Cua Loc Thu (16) and Bau Cua Classic (12) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("XocDiaTuLinhModule", "Xoc Dia Tu Linh (14) and Xoc Dia Classic (9) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("XocDiaTuLinhHosting", "Xoc Dia Tu Linh (14) and Xoc Dia Classic (9) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("XocDiaTuLinhOptions", "Xoc Dia Tu Linh (14) and Xoc Dia Classic (9) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("XocDiaTuLinhNarrator", "Xoc Dia Tu Linh (14) and Xoc Dia Classic (9) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("XocDiaTuLinhDriver", "Xoc Dia Tu Linh (14) and Xoc Dia Classic (9) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("XocDiaTuLinhWire", "Xoc Dia Tu Linh (14) and Xoc Dia Classic (9) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("XocDiaTuLinhFrames", "Xoc Dia Tu Linh (14) and Xoc Dia Classic (9) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("XocDiaTuLinhJackpot", "Xoc Dia Tu Linh (14) and Xoc Dia Classic (9) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("XocDiaClassicModule", "Xoc Dia Tu Linh (14) and Xoc Dia Classic (9) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("XocDiaClassicHosting", "Xoc Dia Tu Linh (14) and Xoc Dia Classic (9) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("XocDiaClassicGame", "Xoc Dia Tu Linh (14) and Xoc Dia Classic (9) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("XocDiaClassicNarrator", "Xoc Dia Tu Linh (14) and Xoc Dia Classic (9) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("XocDiaClassicWire", "Xoc Dia Tu Linh (14) and Xoc Dia Classic (9) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("XocDiaClassicFrames", "Xoc Dia Tu Linh (14) and Xoc Dia Classic (9) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("XocDiaJackpotAsker", "Xoc Dia Tu Linh (14) and Xoc Dia Classic (9) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("XocDiaJackpotNames", "Xoc Dia Tu Linh (14) and Xoc Dia Classic (9) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("SixGateLayout", "Xoc Dia Tu Linh (14) and Xoc Dia Classic (9) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("LoDeSieuTocModule", "Lo De Sieu Toc (303) leaves the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("LoDeSieuTocHosting", "Lo De Sieu Toc (303) leaves the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("LoDeSieuTocOptions", "Lo De Sieu Toc (303) leaves the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("LoDeSieuTocDriver", "Lo De Sieu Toc (303) leaves the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("LoDeSieuTocRest", "Lo De Sieu Toc (303) leaves the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("SunPhungRules", "Aviator Sun Phung (506) leaves the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("SunPhungFlightScript", "Aviator Sun Phung (506) leaves the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("SunPhungJackpotFlight", "Aviator Sun Phung (506) leaves the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("AviatorSunPhungHosting", "Aviator Sun Phung (506) leaves the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("AviatorSunPhungNarrator", "Aviator Sun Phung (506) leaves the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("AviatorSunPhungJackpot", "Aviator Sun Phung (506) leaves the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("AviatorSunPhungWire", "Aviator Sun Phung (506) leaves the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("AviatorSunPhungFrames", "Aviator Sun Phung (506) leaves the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("AviatorJackpotAsker", "Aviator Sun Phung (506) leaves the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("HandKey", "Xi Dach plays public tables alone: a player has one hand, keyed by its id (cleanup 2D-solo, V737)"),
        ("XiDachTableKind", "Xi Dach plays public tables alone: no solo table (cleanup 2D-solo, V737)"),
        ("BrainRules", "every Tien Len brain plays the rules of its table, handed by TienLenBotGame (bots for Tien Len 2001 and 3001)"),
    ];

    /// <summary>Retired folders, from the repository's root.</summary>
    private static readonly (string Folder, string Why)[] Folders =
    [
        ("backend/src/Games.Slots/KimCuongAnyTwo", "Kim Cuong split into its versions' folders, KimCuong/Classic and KimCuong/AnyTwo (e498be95)"),
        ("backend/src/Games.SunRong", "Sun Rong (501) leaves the Hitclub + Go88 line (cleanup 2A, V730)"),
        ("backend/src/Platform.Protocol/SunRong", "Sun Rong (501) leaves the Hitclub + Go88 line (cleanup 2A, V730)"),
        ("backend/src/Platform.Infrastructure/Games/SunRong", "Sun Rong (501) leaves the Hitclub + Go88 line (cleanup 2A, V730)"),
        ("backend/src/Platform.GameHost/Games/SunRong", "Sun Rong (501) leaves the Hitclub + Go88 line (cleanup 2A, V730)"),
        ("backend/src/Platform.Admin/web/public/sunrong", "Sun Rong (501) leaves the Hitclub + Go88 line (cleanup 2A, V730)"),
        ("backend/src/Games.Qilin", "Ky Lan (508) leaves the Hitclub + Go88 line (cleanup 2A, V730)"),
        ("backend/src/Platform.Protocol/Qilin", "Ky Lan (508) leaves the Hitclub + Go88 line (cleanup 2A, V730)"),
        ("backend/src/Platform.Infrastructure/Games/Qilin", "Ky Lan (508) leaves the Hitclub + Go88 line (cleanup 2A, V730)"),
        ("backend/src/Platform.GameHost/Games/Qilin", "Ky Lan (508) leaves the Hitclub + Go88 line (cleanup 2A, V730)"),
        ("backend/src/Platform.Admin/web/public/qilin", "Ky Lan (508) leaves the Hitclub + Go88 line (cleanup 2A, V730)"),
        ("backend/src/Games.Xeng", "Xeng (404) leaves the Hitclub + Go88 line (cleanup 2A, V730)"),
        ("backend/src/Platform.Protocol/Xeng", "Xeng (404) leaves the Hitclub + Go88 line (cleanup 2A, V730)"),
        ("backend/src/Platform.Infrastructure/Games/Xeng", "Xeng (404) leaves the Hitclub + Go88 line (cleanup 2A, V730)"),
        ("backend/src/Platform.GameHost/Games/Xeng", "Xeng (404) leaves the Hitclub + Go88 line (cleanup 2A, V730)"),
        ("backend/src/Platform.Admin/web/public/xeng", "Xeng (404) leaves the Hitclub + Go88 line (cleanup 2A, V730)"),
        ("backend/src/Games.Chan", "Chan (408) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("backend/src/Platform.Protocol/Chan", "Chan (408) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("backend/src/Platform.Infrastructure/Games/Chan", "Chan (408) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("backend/src/Platform.GameHost/Games/Chan", "Chan (408) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("backend/src/Platform.Admin/web/public/chan", "Chan (408) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("backend/src/Games.CoUp", "Co Up (402) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("backend/src/Platform.Protocol/CoUp", "Co Up (402) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("backend/src/Platform.Infrastructure/Games/CoUp", "Co Up (402) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("backend/src/Platform.GameHost/Games/CoUp", "Co Up (402) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("backend/src/Platform.Admin/web/public/coup", "Co Up (402) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("backend/src/Games.Blackjack", "Blackjack (13) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("backend/src/Platform.Protocol/Blackjack", "Blackjack (13) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("backend/src/Platform.Infrastructure/Games/Blackjack", "Blackjack (13) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("backend/src/Platform.GameHost/Games/Blackjack", "Blackjack (13) leaves the Hitclub + Go88 line (cleanup 2B, V731)"),
        ("backend/src/Games.Slots/BiNgo", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Games.Slots/DragonBall", "Sunwin's six Simms slot versions leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Games.Slots/Frankenstein", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Games.Slots/HaiTac", "Sunwin's six Simms slot versions leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Games.Slots/KimCuong/Classic", "Sunwin's six Simms slot versions leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Games.Slots/LanSinh", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Games.Slots/LocMaNhuY", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Games.Slots/Momotaro", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Games.Slots/OngDo", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Games.Slots/Santa", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Games.Slots/TayDu", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Games.Slots/ThanTai/Classic", "Sunwin's six Simms slot versions leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Games.Slots/ThuyCung", "Sunwin's six Simms slot versions leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Games.Slots/TuThanThu", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.GameHost/Games/Slots/Avenger", "Sunwin's six Simms slot versions leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.GameHost/Games/Slots/BiNgo", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.GameHost/Games/Slots/Cc30", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.GameHost/Games/Slots/DragonBall", "Sunwin's six Simms slot versions leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.GameHost/Games/Slots/Frankenstein", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.GameHost/Games/Slots/HaiTac", "Sunwin's six Simms slot versions leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.GameHost/Games/Slots/KimCuong/Classic", "Sunwin's six Simms slot versions leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.GameHost/Games/Slots/LanSinh", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.GameHost/Games/Slots/LocMaNhuY", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.GameHost/Games/Slots/Momotaro", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.GameHost/Games/Slots/NaTra", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.GameHost/Games/Slots/OngDo", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.GameHost/Games/Slots/Santa", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.GameHost/Games/Slots/TayDu", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.GameHost/Games/Slots/ThanTai/Classic", "Sunwin's six Simms slot versions leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.GameHost/Games/Slots/ThuyCung", "Sunwin's six Simms slot versions leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.GameHost/Games/Slots/TuThanThu", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.Admin/web/public/bingo", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.Admin/web/public/frankenstein", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.Admin/web/public/lansinh", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.Admin/web/public/locmanhuy", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.Admin/web/public/momotaro", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.Admin/web/public/natra", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.Admin/web/public/ongdo", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.Admin/web/public/santa", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.Admin/web/public/taydu", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.Admin/web/public/tuthanthu", "the ten cc30 slots leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.Admin/web/public/minislot/avenger", "Sunwin's six Simms slot versions leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.Admin/web/public/minislot/dragonball", "Sunwin's six Simms slot versions leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.Admin/web/public/minislot/haitac", "Sunwin's six Simms slot versions leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.Admin/web/public/minislot/kimcuong", "Sunwin's six Simms slot versions leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Platform.Admin/web/public/minislot/thuycung", "Sunwin's six Simms slot versions leave the Hitclub + Go88 line (cleanup 2C, V732)"),
        ("backend/src/Games.Poker/Aof", "Poker AOF (426) leaves the Hitclub + Go88 line (cleanup 2D, V733)"),
        ("backend/src/Platform.GameHost/Games/Poker/Aof", "Poker AOF (426) leaves the Hitclub + Go88 line (cleanup 2D, V733)"),
        ("backend/src/Platform.Protocol/Poker/Aof", "Poker AOF (426) leaves the Hitclub + Go88 line (cleanup 2D, V733)"),
        ("backend/src/Platform.Infrastructure/Games/Poker", "Poker AOF (426) leaves the Hitclub + Go88 line (cleanup 2D, V733)"),
        ("backend/src/Platform.Protocol/Keno", "Keno (415) leaves the Hitclub + Go88 line (cleanup 2D, V733)"),
        ("backend/src/Platform.GameHost/Games/XiDach/HoangGia", "Xi Dach Hoang Gia (422) leaves the Hitclub + Go88 line (cleanup 2D, V733)"),
        ("backend/src/Platform.Protocol/XiDach/HoangGia", "Xi Dach Hoang Gia (422) leaves the Hitclub + Go88 line (cleanup 2D, V733)"),
        ("backend/src/Games.TaiXiu/Live", "Tai Xiu Live (305), a Sunwin-only Live game (cleanup 2G)"),
        ("backend/src/Platform.GameHost/Games/TaiXiu/Live", "Tai Xiu Live (305), a Sunwin-only Live game (cleanup 2G)"),
        ("backend/src/Platform.Infrastructure/Games/TaiXiu/Live", "Tai Xiu Live (305), a Sunwin-only Live game (cleanup 2G)"),
        ("backend/src/Platform.Protocol/TaiXiu/Live", "Tai Xiu Live (305), a Sunwin-only Live game (cleanup 2G)"),
        ("backend/src/Games.XocDia/Live", "Xoc Dia Live (306), a Sunwin-only Live game (cleanup 2G)"),
        ("backend/src/Platform.GameHost/Games/XocDia/Live", "Xoc Dia Live (306), a Sunwin-only Live game (cleanup 2G)"),
        ("backend/src/Platform.Infrastructure/Games/XocDia/Live", "Xoc Dia Live (306), a Sunwin-only Live game (cleanup 2G)"),
        ("backend/src/Platform.Protocol/XocDia/Live", "Xoc Dia Live (306), a Sunwin-only Live game (cleanup 2G)"),
        ("backend/src/Games.Volta/Balance", "Volta S (325), a Sunwin-only Live game (cleanup 2G)"),
        ("backend/src/Platform.GameHost/Games/Volta/Balance", "Volta S (325), a Sunwin-only Live game (cleanup 2G)"),
        ("backend/src/Games.XocDia/C5Jackpot", "Xoc Dia Jackpot (329), a Sunwin-only Live game (cleanup 2G)"),
        ("backend/src/Platform.GameHost/Games/XocDia/C5Jackpot", "Xoc Dia Jackpot (329), a Sunwin-only Live game (cleanup 2G)"),
        ("backend/src/Platform.Infrastructure/Games/XocDia/C5Jackpot", "Xoc Dia Jackpot (329), a Sunwin-only Live game (cleanup 2G)"),
        ("backend/src/Platform.Infrastructure/Games/Live/Volta", "the Volta feed, a part of the Live source side (cleanup 2G)"),
        ("backend/src/Platform.Protocol/Roulette", "Roulette 3D (427) leaves the Hitclub + Go88 line (cleanup 2E, V734)"),
        ("backend/src/Platform.Protocol/RongHo", "Rong Ho's host (507) leaves the Hitclub + Go88 line (cleanup 2E, V734): its rules, store and ledger stay"),
        ("backend/src/Platform.Admin/web/public/rongho", "Rong Ho's admin page (507) leaves with its host (cleanup 2E, V734): Tren Duoi reads Mini Poker's card faces"),
        ("backend/src/Platform.GameHost/Games/BauCua/LocThu", "Bau Cua Loc Thu (16) and Bau Cua Classic (12) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("backend/src/Platform.GameHost/Games/BauCua/Classic", "Bau Cua Loc Thu (16) and Bau Cua Classic (12) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("backend/src/Platform.Protocol/BauCua/LocThu", "Bau Cua Loc Thu (16) and Bau Cua Classic (12) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("backend/src/Platform.Protocol/BauCua/Classic", "Bau Cua Loc Thu (16) and Bau Cua Classic (12) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("backend/src/Platform.Admin/web/public/baucua/locthu", "Bau Cua Loc Thu (16) and Bau Cua Classic (12) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("backend/src/Platform.GameHost/Games/XocDia/TuLinh", "Xoc Dia Tu Linh (14) and Xoc Dia Classic (9) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("backend/src/Platform.GameHost/Games/XocDia/Classic", "Xoc Dia Tu Linh (14) and Xoc Dia Classic (9) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("backend/src/Platform.Protocol/XocDia/TuLinh", "Xoc Dia Tu Linh (14) and Xoc Dia Classic (9) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("backend/src/Platform.Protocol/XocDia/Classic", "Xoc Dia Tu Linh (14) and Xoc Dia Classic (9) leave the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("backend/src/Platform.GameHost/Games/LoDe/SieuToc", "Lo De Sieu Toc (303) leaves the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("backend/src/Platform.Admin/web/public/lodesieutoc", "Lo De Sieu Toc (303) leaves the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("backend/src/Games.Aviator/SunPhung", "Aviator Sun Phung (506) leaves the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("backend/src/Platform.GameHost/Games/Aviator/SunPhung", "Aviator Sun Phung (506) leaves the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("backend/src/Platform.Protocol/Aviator/SunPhung", "Aviator Sun Phung (506) leaves the Hitclub + Go88 line (cleanup 2F, V735)"),
        ("backend/src/Platform.Admin/web/public/aviator", "Aviator Sun Phung (506) leaves the Hitclub + Go88 line (cleanup 2F, V735)"),
    ];

    /// <summary>Retired phrases.</summary>
    private static readonly (string Phrase, string Why)[] Phrases =
    [
        ("live gen-B snapshots", "the request budget of the gen-B Live snapshot under maintenance, retired with it (4fd9abdd)"),
        ("PlayedOutRules", "the Tien Len brains play rounds out under their own rules, BrainRules.PlayedOut (cleanup step 1.4)"),
        ("BanCaVersions.ThiemThuGameId", "a Ban Ca version's id is its rules' own, BanCaThiemThuRules.GameId (cleanup step 1.5)"),
        ("BanCaVersions.HaiThanGameId", "a Ban Ca version's id is its rules' own, BanCaHaiThanRules.GameId (cleanup step 1.5)"),
        ("AviatorVersions.SunPhungGameId", "an Aviator version's id is its rules' own, SunPhungRules.GameId (cleanup step 1.5)"),
        ("AviatorVersions.ClassicGameId", "an Aviator version's id is its rules' own, ClassicRules.GameId (cleanup step 1.5)"),
        ("auth-stream", "the Sunwin upstream's video token call, gone with the Live source side (cleanup 2G)"),
        ("FlagIsNotAPop", "the jackpot reconciler's Volta S (325) arm, gone with 325 (cleanup 2G)"),
    ];

    /// <summary>Folders not read: the migration history, replayed on every new database as it was written.</summary>
    private static readonly string[] History =
    [
        "backend/src/Platform.Infrastructure/Persistence/Migrations/",
        "backend/src/Platform.Infrastructure/Persistence/Sql/",
    ];

    private static readonly HashSet<string> Skipped = new(["bin", "obj", "node_modules", "dist"], StringComparer.Ordinal);

    private static readonly HashSet<string> TextExtensions = new(
        [".cs", ".csproj", ".props", ".targets", ".json", ".ts", ".tsx", ".js", ".mjs", ".css", ".html", ".sql", ".md", ".txt", ".xml",
         ".yml", ".yaml", ".sh", ".py"],
        StringComparer.OrdinalIgnoreCase);

    /// <summary>A file of <c>backend/src</c> that every scan must have read: the ledger's primitives.</summary>
    private const string KnownFile = "backend/src/Platform.Core/Ledger/LedgerPrimitives.cs";

    private static readonly Lazy<IReadOnlyList<SourceFile>> Sources = new(ReadSources);

    [Fact]
    public void No_retired_type_folder_or_phrase_is_in_backend_src()
    {
        var sources = Sources.Value;

        // The scan saw the code: the whole of backend/src but its history, a known file's text among it.
        Assert.True(sources.Count > 1000, $"Only {sources.Count} files of backend/src were read.");
        Assert.True(sources.Count(source => source.Text is not null) > 1000, "Too few text files were read.");
        Assert.Contains(sources, source => source.Path == KnownFile && source.Text!.Contains("enum AccountKind", StringComparison.Ordinal));
        Assert.DoesNotContain(sources, source => History.Any(folder => source.Path.StartsWith(folder, StringComparison.Ordinal)));

        var hits = Hits(sources, Types, Folders, Phrases);
        Assert.True(hits.Count == 0, "Retired names are back in backend/src (docs/KE-HOACH-DON-SUNWIN.md step 0.5):\n" + string.Join('\n', hits));
    }

    [Fact]
    public void The_scan_finds_a_type_a_folder_and_a_phrase_that_are_there()
    {
        // The matchers themselves: names known to be there are found, each by its own rule.
        var hits = Hits(
            Sources.Value,
            [("AccountKind", "a type"), ("LedgerPrimitives", "a file's name")],
            [("backend/src/Platform.Core/Ledger", "a folder")],
            [("ENUM ACCOUNTKIND", "a phrase, in another case")]);

        Assert.Contains(hits, hit => hit.StartsWith(KnownFile + ": type AccountKind", StringComparison.Ordinal));
        Assert.Contains(hits, hit => hit.StartsWith(KnownFile + ": file named LedgerPrimitives", StringComparison.Ordinal));
        Assert.Contains(hits, hit => hit.StartsWith(KnownFile + ": folder backend/src/Platform.Core/Ledger", StringComparison.Ordinal));
        Assert.Contains(hits, hit => hit.StartsWith(KnownFile + ": phrase \"ENUM ACCOUNTKIND\"", StringComparison.Ordinal));

        // A type is a whole word: a longer name that starts with it is another type.
        Assert.DoesNotContain(Hits(Sources.Value, [("AccountKin", "a prefix")], [], []), hit => hit.StartsWith(KnownFile, StringComparison.Ordinal));
    }

    [Fact]
    public void Every_retired_name_is_listed_once()
    {
        var names = Types.Select(entry => entry.Name).Concat(Folders.Select(entry => entry.Folder)).Concat(Phrases.Select(entry => entry.Phrase)).ToList();
        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
        Assert.All(Folders, entry => Assert.StartsWith("backend/src/", entry.Folder, StringComparison.Ordinal));
        Assert.All(Types, entry => Assert.Matches("^[A-Za-z_][A-Za-z0-9_]*$", entry.Name));
    }

    /// <summary>Each file that names one of the retired entries, as "path: kind name (why)".</summary>
    private static List<string> Hits(
        IReadOnlyList<SourceFile> sources,
        IReadOnlyList<(string Name, string Why)> types,
        IReadOnlyList<(string Folder, string Why)> folders,
        IReadOnlyList<(string Phrase, string Why)> phrases)
    {
        var words = types.Select(type => (type.Name, type.Why, Word: new Regex($@"(?<![A-Za-z0-9_]){Regex.Escape(type.Name)}(?![A-Za-z0-9_])", RegexOptions.CultureInvariant)))
            .ToList();
        var hits = new List<string>();
        foreach (var source in sources)
        {
            var fileName = source.Path[(source.Path.LastIndexOf('/') + 1)..];
            foreach (var (name, why, word) in words)
            {
                if (source.Text is { } text && word.IsMatch(text))
                {
                    hits.Add($"{source.Path}: type {name} ({why})");
                }

                if (string.Equals(fileName.Split('.')[0], name, StringComparison.Ordinal))
                {
                    hits.Add($"{source.Path}: file named {name} ({why})");
                }
            }

            hits.AddRange(folders.Where(folder => source.Path.StartsWith(folder.Folder + "/", StringComparison.Ordinal))
                .Select(folder => $"{source.Path}: folder {folder.Folder} ({folder.Why})"));
            if (source.Text is { } content)
            {
                hits.AddRange(phrases.Where(phrase => content.Contains(phrase.Phrase, StringComparison.OrdinalIgnoreCase))
                    .Select(phrase => $"{source.Path}: phrase \"{phrase.Phrase}\" ({phrase.Why})"));
            }
        }

        return hits;
    }

    /// <summary>Every file of <c>backend/src</c> but the build's, the packages' and the migration history: its path, and its text when it is one.</summary>
    private static List<SourceFile> ReadSources()
    {
        var files = new List<SourceFile>();
        var pending = new Stack<DirectoryInfo>([new DirectoryInfo(Path.Combine(RepositoryLayout.BackendRoot, "src"))]);
        while (pending.TryPop(out var folder))
        {
            foreach (var child in folder.EnumerateDirectories())
            {
                if (!Skipped.Contains(child.Name))
                {
                    pending.Push(child);
                }
            }

            foreach (var file in folder.EnumerateFiles())
            {
                var path = RepositoryLayout.Relative(file.FullName);
                if (History.Any(history => path.StartsWith(history, StringComparison.Ordinal)))
                {
                    continue;
                }

                files.Add(new SourceFile(path, TextExtensions.Contains(file.Extension) ? File.ReadAllText(file.FullName) : null));
            }
        }

        return files;
    }

    private sealed record SourceFile(string Path, string? Text);
}
