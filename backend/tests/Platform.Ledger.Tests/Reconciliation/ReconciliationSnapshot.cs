namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// What one reconciliation run read on a new database (<see cref="ReconciliationSnapshotTests"/>): written by that test, not by hand.
/// </summary>
internal static class ReconciliationSnapshot
{
    public const string Text = """"
## checks: the run's timing lines, in the order the checks began
counts
BalancesSumToZeroPerAsset
BalanceEqualsSumOfEntries
TransactionSumsToZeroPerAsset
TransactionHasAtLeastTwoEntries
NegativeBalanceAllowedByKind
EndedRoundEscrowIsEmpty
LiveRoundEscrowHoldsItsBets
RoundOutcomeReturnsItsStakes
RoundRakeIsBooked
RoundOutcomeFollowsItsDice
RoundMatchedIsEachSidesStake
RoundPositionsEqualTheirBets
RoundPaidEachPlayerItsOutcome
HouseFundRoundEscrowHoldsItsReserve
Md5BookIsItsBets
Md5PayoutFollowsItsDice
Md5RoundHasItsCommitment
HouseFundRoundNetsItsOutcome
HouseFundMovesOnlyWithItsRoundsAndMoves
HouseFundCompactedUnderItsGame
GameKeepsItsSchedule
GameHasItsSwitch
CardTableStackHoldsItsLiveHolds
CardRoundPostsWhatItsRowsSay
CardStackIsExplained
CardSittingPaysBackItsChips
CardStackMovesOnlyAtTheTables
CardSittingMovesItsPlayersOwnChips
CardRoundRowsAddUp
CardRoundHasExactlyItsTransactions
CardRakeIsAccountedFor
NoQuarantinedCardRound
NoCardRoundLeftInDoubt
NoCardRoundOutlivesItsHost
SicboEndedRoundEscrowIsEmpty
SicboLiveRoundEscrowHoldsItsBets
SicboPositionsEqualTheirBets
SicboRoundPaidEachPlayerItsReturn
SicboGameKeepsItsSchedule
BauCuaEndedRoundEscrowIsEmpty
BauCuaLiveRoundEscrowHoldsItsBets
BauCuaPositionsEqualTheirBets
BauCuaRoundPaidEachPlayerItsReturn
BauCuaRoundReturnsFollowItsDiceAndCells
BauCuaPopSharedEveryWalletOnItsGate
BauCuaFourCellsAlikeExactlyWhenPopped
BauCuaGameKeepsItsSchedule
XocDiaEndedRoundEscrowIsEmpty
XocDiaLiveRoundEscrowHoldsItsBets
XocDiaPositionsEqualTheirBets
XocDiaRoundPaidEachPlayerItsReturn
XocDiaPopSharedEveryWalletOnItsGate
XocDiaSlotShowsItsPop
XocDiaGameKeepsItsSchedule
RongHoEndedRoundEscrowIsEmpty
RongHoLiveRoundEscrowHoldsItsBets
RongHoPositionsEqualTheirBets
RongHoRoundPaidEachPlayerItsReturn
RongHoGameKeepsItsSchedule
RongHoPopSharedEveryWalletOnItsGate
JackpotPopPaidItsRealPlayers
JackpotPopSharedAsItsAmountSays
JackpotRealPlayersPaidInTime
TaiXiuPopSharedEveryRealPlayerOnItsSide
TaiXiuRulePopMatchesItsRound
TrenDuoiOpenEscrowHoldsTheCredit
TrenDuoiEndedEscrowIsEmpty
TrenDuoiMainMovedAsTheSessionSays
TrenDuoiStepsLeadToTheSession
TrenDuoiJackpotHoldsItsSeed
TrenDuoiNoSessionIsLeftBehind
AviatorEndedRoundIsEmpty
AviatorLiveRoundEscrowHoldsItsOpenBets
AviatorRoundPaidEachPlayerItsBets
AviatorCashOutIsWithinTheFlight
AviatorGameKeepsItsSchedule
AviatorPopRoundIsItsPopAndLosesNoBet
AviatorPopSharedEveryWallet
AviatorAutoRateReachedIsNeverLost
Cc30SlotStepMovedAsItSays
Cc30SlotSessionHasOnlyItsSteps
Cc30SlotStepsLeadToTheSession
Cc30SlotPoolMovesOnlyWithItsSessions
Cc30SlotPoolHoldsItsSeed
Cc30SlotPoolMovedByItsTier
SlotDayMatchesItsRawRows
LoDeEndedDrawEscrowIsEmpty
LoDeLiveDrawEscrowHoldsItsTickets
LoDeDrawPaidEachBuyerItsReturn
LoDeGameKeepsItsSchedule
LoDeHouseTookWhatTheDrawLeft
LoDeTicketsGotWhatTheirSheetSays
BaccaratEndedRoundEscrowIsEmpty
BaccaratLiveRoundEscrowHoldsItsBets
BaccaratPositionsEqualTheirBets
BaccaratRoundPaidEachPlayerItsReturn
BaccaratGameKeepsItsSchedule
SlotSpinMovedWhatItSays
SlotJackpotHoldsWhatItsSpinsLeft
SlotJackpotMovesOnlyWithASpin
SlotJackpotHoldsItsSeed
SlotFreeSpinsFollowTheirSpins
SlotFreeSpinsAreWhatTheLastSpinLeft
SlotChainPlaysAsItsStateSays
SlotGambleOpenEscrowHoldsTheCredit
SlotGambleEndedEscrowIsEmpty
SlotGambleMainMovedAsTheGambleSays
SlotGamblePicksLeadToTheGamble
SlotGambleMovesOnlyItsOwn
SlotGambleNotLeftBehind
KenoTwentyOfEightyEndedRoundEscrowIsEmpty
KenoTwentyOfEightyLiveRoundEscrowHoldsItsBets
KenoTwentyOfEightyPositionsEqualTheirBets
KenoTwentyOfEightyRoundPaidEachPlayerItsReturn
KenoTwentyOfEightyGameKeepsItsSchedule
KenoTwentyOfEightyRoundGotWhatItsBallsSay
NumberGameEndedRoundEscrowIsEmpty
NumberGameLiveRoundEscrowHoldsItsBets
NumberGamePositionsEqualTheirBets
NumberGameRoundPaidEachPlayerItsReturn
NumberGameKeepsItsSchedule
NumberGameWindowGotWhatItsBallsSay
BatMonEndedRoundEscrowIsEmpty
BatMonLiveRoundEscrowHoldsItsBets
BatMonPositionsEqualTheirBets
BatMonRoundPaidEachPlayerItsReturn
BatMonPopSharedEveryWalletOnItsGate
BatMonGameKeepsItsSchedule
BatMonRoundGotWhatItsWheelsSay
TamHoaEndedRoundEscrowIsEmpty
TamHoaLiveRoundEscrowHoldsItsBets
TamHoaPositionsEqualTheirBets
TamHoaRoundPaidEachPlayerItsReturn
TamHoaPopSharedEveryWalletOnItsGate
TamHoaRoundOfTheDrawKeepsItsCommitment
TamHoaGameKeepsItsSchedule
TamHoaRoundGotWhatItsResultSays
HacHongEndedRoundEscrowIsEmpty
HacHongLiveRoundEscrowHoldsItsBets
HacHongPositionsEqualTheirBets
HacHongRoundPaidEachPlayerItsReturn
HacHongPopSharedEveryWalletOnItsEntry
HacHongPoppedRoundShowsItsSuitsStraightFlush
HacHongRoundOfTheDrawKeepsItsCommitment
HacHongGameKeepsItsSchedule
HacHongRoundGotWhatItsCardsSay
RussianRouletteEndedRoundEscrowIsEmpty
RussianRouletteLiveRoundEscrowHoldsItsBets
RussianRoulettePositionsEqualTheirBets
RussianRouletteRoundPaidEachPlayerItsReturn
RussianRoulettePopSharedEveryWalletOnItsChamber
RussianRouletteRoundOfTheDrawKeepsItsCommitment
RussianRouletteGameKeepsItsSchedule
RussianRouletteRoundGotWhatItsResultSays
LongTuEndedRoundEscrowIsEmpty
LongTuLiveRoundEscrowHoldsItsBets
LongTuPositionsEqualTheirBets
LongTuRoundPaidEachPlayerItsReturn
LongTuRoundOfTheDrawKeepsItsCommitment
LongTuRoundShowsTheCardsItWasDealt
LongTuGameKeepsItsSchedule
LongTuRoundGotWhatItsResultSays
LongTuCellsArePricedOffTheirBoard
PlinkoSpinMovedWhatItSays
PlinkoJackpotHoldsWhatItsSpinsLeft
PlinkoJackpotMovesOnlyWithASpin
PlinkoJackpotHoldsItsSeed
PlinkoTryOpenedWhatItWon
PlinkoSpinWonWhatItsBallsPay
DaoVangOpenEscrowHoldsTheStake
DaoVangEndedEscrowIsEmpty
DaoVangMainMovedAsTheSessionSays
DaoVangHeldIsTheTablesFactor
DaoVangNoSessionIsLeftBehind
LivestreamEndedRoundEscrowIsEmpty
LivestreamOpenRoundEscrowHoldsItsBets
LivestreamRoundPaidEachPlayerItsReturn
LivestreamRoundSettledOnTheDealersResult
LivestreamRoundRakeIsBooked
LivestreamRoundMovesOnlyItsOwn
LivestreamBetsTakenWhileOpen
LivestreamGameKeepsItsSchedule
LivestreamRoundPaidAsItsResultSays
LivestreamTipAccountMovesOnlyByTips
LivestreamTipMovedWhatItsTipSays
LivestreamJackpotPopPaidItsShares
LivestreamJackpotSharedAsItsAmountSays
LivestreamJackpotSharesAreItsRoundsBets
LivestreamJackpotOnSunwinsWord
LivestreamJackpotPoppedAsItsRulesSay
LivePortalPopSharedEveryWalletOnItsGate
XiDachEndedRoundEscrowIsEmpty
XiDachLiveRoundEscrowHoldsItsStakes
XiDachPositionsEqualTheirBets
XiDachRoundPaidEachPlayerItsNet
XiDachGameKeepsItsSchedule
XiDachRoundGotWhatItsCardsSay
XiDachShortDoubleLossLeftTheWalletEmpty
XiDachGuestsStakeNothing
BanCaEscrowHoldsWhatTheSessionSays
BanCaBatchMovedAsItSays
BanCaMainMovedAsTheSessionSays
BanCaSessionHasOnlyItsTransactions
BanCaBulletGoesOneWay
BanCaBatchesLeadToTheSession
BanCaLaserPaidWithinItsBudget
BanCaAlongComesWithItsFeature
BanCaPopPaidWhatItsJackpotHeld
BanCaJackpotMovesOnlyWithItsRoom
BanCaJackpotHoldsItsSeed
BanCaRoarKilledWithinItsWorth
BanCaCannonFiresWhatItWasGranted
BanCaCannonShotGoesOneWay
BanCaMiniBossBrokeInOrder
BanCaLuckyFishOfItsVersion
BanCaGodItemOfItsRoom
CrowdShownAsItBet
SafeMovesOnlyWithItsOwnMain
SafeTransferIsItsPlayersOwn
MoneyAdjustmentMovedAsItsOrderSays
MoneyRequestHoldHoldsItsRequest
GiftcodePaidAsItsRedemptionSays
GiftcodeCountersAreItsRedemptions
GiftcodeWithinItsLimits
QuestRewardPaidAsItsClaimSays
PromoBudgetMovedAsItsMoveSays
PromoBudgetMovesOnlyByQuestsAndMoves
CompactionBatchBalances
StatisticsMatchRoundRows
StatisticsMatchCompactedLedger
RolledUpDayHasItsTableStacks
CompactedTableStacksNetToZero
NoRoundTransactionOutlivesItsRound
CompactionHorizonHolds
ReferenceKindHasItsChecks
AccountKindHasItsChecks
ClosedSwitchSql
OrphanEscrowNoticeSql
Cc30SlotWaitingNoticeSql
SlotDayMissingNoticeSql
BanCaIdleNoticeSql
MoneyAdjustmentWaitingNoticeSql
WindowNoticeSql
LivestreamBetsAfterARefundedResultNoticeSql
LivestreamBetsAfterTheLockNoticeSql
CollectSunwinAndTheRulesApartAsync
CollectJackpotNotStartedAsync
OutboxLagWithinThreshold
## statements: what Npgsql sent, in order: SHA-256 of the text (12 hex), its first line
6c20e5345ee8 SET TRANSACTION READ ONLY
2acf1f28d8a5 SET LOCAL statement_timeout = 120000; SET LOCAL work_mem = '256MB'; SET LOCAL jit = off
5e4b3cf60865 SELECT (SELECT count(*) FROM ledger.account),
f8f65fb0734d SELECT a.asset::bigint,
601a403164d8 SELECT a.id,
27379b4a5cdf SELECT e.transaction_id,
5baac8bca056 SELECT t.id,
39f1886a3826 SELECT a.id,
035f93be87f0 SELECT r.id,
a606653a1305 SELECT r.id,
5abbd71c8d47 SELECT p.round_id,
7cf5380489e7 SELECT r.id,
38c055fba7b6 SELECT r.id,
14ce92e53c49 SELECT r.id,
370767c646d4 SELECT p.round_id,
273602be8485 SELECT r.id,
e6c02dfc2ba4 SELECT r.id,
479bcb3a3acd SELECT c.round_id,
1baaeadc173c SELECT r.id,
2025cf9d0fe4 SELECT v.subject, v.detail, count(*) OVER ()
4a53182e6c02 SELECT r.id,
d14ec71523aa SELECT v.subject, v.detail, count(*) OVER ()
91ea3443cf83 SELECT c.batch_id,
7c4a4ddb689b SELECT r.id,
82eea2a70326 SELECT r.id,
b4ee06bc7a4a SELECT l.game_id::bigint,
d84930e1f327 SELECT coalesce(a.owner_id, h.player_id),
23fae57f6611 WITH tx AS (
b2968bfdc436 WITH tx AS (
ce794bae4bbd WITH last AS (
3df58b15b402 -- NOT MATERIALIZED is a fence for the planner, not a slip (the comment above): computed o
b746c34499c1 SELECT t.id,
77fbe47a4e4c SELECT t.id,
e3a6cecccec1 SELECT r.id,
6037c1a3d90c SELECT v.subject, v.detail, count(*) OVER ()
3ebe343b1dd9 SELECT v.subject, v.detail, count(*) OVER ()
10c7c765c620 SELECT r.id,
5d724d219dee SELECT r.id,
6d6e2ae5472f SELECT r.id,
dcc5cee7aaf4 SELECT r.id,
efdf78cea8dc SELECT r.id,
2b8810583887 SELECT coalesce(p.round_id, b.round_id),
d4b78f6616d7 SELECT r.id,
5d4788258673 SELECT r.id,
04f92e469375 SELECT r.id,
fb4ebad819fb SELECT r.id,
836393773c52 SELECT coalesce(p.round_id, b.round_id),
12fbc6ab02b9 SELECT r.id,
5a58124a87df SELECT r.id,
19044c957e24 SELECT p.id,
a77e88652ed9 SELECT r.id,
c93b6eae1a63 SELECT r.id,
c0eb9028fe8e SELECT r.id,
89b4c4734beb SELECT r.id,
290e92f3e205 SELECT coalesce(p.round_id, b.round_id),
5635c50b33dd SELECT r.id,
b6ad08071325 SELECT p.id,
1adef434fa66 SELECT r.id,
5fd5bff40e0c SELECT r.id,
7563cbdd99e4 SELECT r.id,
bbf81d2d9dbf SELECT r.id,
4ea5bd447cf4 SELECT coalesce(p.round_id, b.round_id),
d4c547877bb1 SELECT r.id,
c9cbfe42e450 SELECT r.id,
a4939918e2fd SELECT p.id,
cf6b26cc5223 WITH paid AS (
03a768de73a8 SELECT p.id,
b3a2f21a8076 SELECT p.id,
87b806619e6a SELECT p.id,
15a5a4fbcd52 SELECT p.id, p.game_id, p.round_id, p.gate,
a6e1f6a215aa SELECT s.id,
3e78f606d331 SELECT s.id,
bdc4e523cb8a SELECT s.id,
fcb541dbc6fa SELECT s.id,
5aa2ca39304b SELECT j.stake,
f7e809b210ac SELECT s.id,
355b4c2d16fc SELECT r.id,
8ac88a856492 SELECT r.id,
7e9a260e778e SELECT s.round_id,
9b6d10b35443 SELECT b.id,
caeeb25301fa SELECT r.id,
0a493a805587 SELECT r.id,
4572025fe035 SELECT p.id,
5f53e6bc0a1c SELECT b.id,
e7331d50ab53 SELECT t.session_id,
121d31a4df05 SELECT x.reference_id,
5a8d2281ec85 SELECT s.id,
1591d4328385 SELECT a.owner_id,
b5bd5712ed5d SELECT p.id,
b3296c734549 SELECT t.session_id,
c660d8da1d02 WITH horizon AS (
96a7296c5960 SELECT d.id,
da7f6a1717ae SELECT d.id,
ad47d5e4430f SELECT d.id,
70a16faef3b5 SELECT d.id,
fd737f067225 SELECT d.id,
2c7e0caddd53 SELECT d.id, d.region, d.sheet, t.id, t.player_id, t.bet_kind, t.numbers, t.unit_stake, t.
55058f1db412 SELECT r.id,
880d7bbf85bc SELECT r.id,
49adc05946ec SELECT coalesce(p.round_id, b.round_id),
6692af4c0ff9 SELECT r.id,
d4e115efbfb2 SELECT r.id,
01e32866bc32 SELECT v.id,
ce4e03e86bd3 SELECT p.id,
23b9e068efdc SELECT a.owner_id,
aaa967a9160d SELECT v.subject, v.detail, count(*) OVER ()
88ffb0b959f1 SELECT s.id,
e602a0048d6d SELECT f.player_id,
2fefa38ca03b SELECT s.id, s.game_id, s.stake, s.lines, s.symbols, s.won, s.paid_lines, s.sticky_reels, 
8d79553d7080 SELECT f.player_id, f.game_id, f.stake, f.sticky_reels, f.multiplier, s.id, s.free_spin, s
adb899c59c8b SELECT s.id, f.id
487d57a891c7 SELECT g.id,
844cc9f77912 SELECT g.id,
7b40ad0b9fa4 SELECT g.id,
5f87f42d522b SELECT g.id,
99e6d5e33545 SELECT v.subject, v.detail, count(*) OVER ()
d7325151df2f SELECT g.id,
60017f564133 SELECT r.id,
af528a4b31e9 SELECT r.id,
800bf525a590 SELECT coalesce(p.round_id, s.round_id),
6fdda09b3960 SELECT v.subject, v.detail, count(*) OVER ()
cd10cba8299f SELECT r.id,
9d1c69dc0ef9 SELECT r.id, r.balls, p.player_id, coalesce(p.returned, -1)
bf2770861e92 SELECT r.id,
374dcc2f50bc SELECT r.id,
342817eaa49f SELECT coalesce(p.segment_id, s.settle_segment_id),
b7fe9d981a40 SELECT v.subject, v.detail, count(*) OVER ()
36d093f0c868 SELECT r.id,
2ac5c5429e2d SELECT s.id, s.table_id, s.segment, p.player_id, coalesce(p.returned, -1),
ad79fa874ad9 SELECT r.id,
67b71224117d SELECT r.id,
25fd124d4ce6 WITH recent AS (SELECT r.id
ad2e1c31550f WITH recent AS (SELECT r.id
88fa644a62e7 WITH recent AS (SELECT r.id
4df2cd242071 SELECT r.id,
eaa49548463a SELECT r.id, r.result, r.bonus, p.player_id, coalesce(p.returned, -1), r.rules_version
2d527adf0882 SELECT r.id,
47739690a4cd SELECT r.id,
7df22f2af1bf WITH recent AS (SELECT r.id
9e6e7a078b97 WITH recent AS (SELECT r.id
b7e6302b74fe WITH recent AS (SELECT r.id
9464228f5635 WITH recent AS (SELECT r.id
1ebc300539cd SELECT r.id,
9529871af18a SELECT r.id, coalesce(r.result, 0), p.player_id, coalesce(p.returned, -1)
c5aeec729059 SELECT r.id,
c5f9311e03c5 SELECT r.id,
ac60b4c5e27c WITH recent AS (SELECT r.id
89f4e025e1b9 WITH recent AS (SELECT r.id
820c347b52c9 WITH recent AS (SELECT r.id
a07921d6995d WITH recent AS (SELECT r.id
311bf64b08d8 WITH recent AS (SELECT r.id
e56f2eae4b15 SELECT r.id,
89b5d2e5ad70 SELECT r.id, r.result, p.player_id, coalesce(p.returned, -1)
c2a8187d29a0 SELECT r.id,
ad9fb6fd03bd SELECT r.id,
da3e4d8d235f WITH recent AS (SELECT r.id
7d65372b892d WITH recent AS (SELECT r.id
15997e2c2301 WITH recent AS (SELECT r.id
8c58a1443fc2 WITH recent AS (SELECT r.id
90ad41f920a8 SELECT r.id,
05e746d822ca SELECT r.id, coalesce(r.starter, 0), coalesce(r.chamber, 0), p.player_id, coalesce(p.retur
c8b04d6ef433 SELECT r.id,
acfe23150019 SELECT r.id,
83f10cad4b04 WITH recent AS (SELECT r.id
5dfeb0fb3f59 WITH recent AS (SELECT r.id
2e6e628ba07b WITH recent AS (SELECT r.id
7ad46da87dfc WITH recent AS (SELECT r.id
56433256fd0d SELECT r.id,
313100b07804 SELECT r.id, r.counter, coalesce(r.result, 0), r.shown_blue, r.shown_red, r.odds_blue, r.o
313100b07804 SELECT r.id, r.counter, coalesce(r.result, 0), r.shown_blue, r.shown_red, r.odds_blue, r.o
523315604c5d SELECT v.id,
de3a825e346d SELECT p.id,
66268d9eccdc SELECT a.owner_id,
5abcf9c3f656 SELECT v.subject, v.detail, count(*) OVER ()
22f02e127c8c SELECT v.subject, v.detail, count(*) OVER ()
b4bc1e05d9ce SELECT s.id, s.kind, s.stake, s.balls, s.steps, s.wheel_bp, s.mini, s.bins_won, s.wheel_wo
00b2cfebdac9 SELECT s.id,
4c9c5235ba9d SELECT s.id,
a2c3bddc2f7b SELECT s.id,
82ca25bc53b0 WITH paytable (mines, gold, factor) AS (VALUES (1::smallint, 1::smallint, 102::bigint), (1
90c81fc9fa16 SELECT s.id,
edef71e369c9 SELECT r.id,
dd191c325ea9 SELECT r.id,
807979fcf6a9 SELECT r.id,
21fea0018e4f SELECT r.id,
83435e961835 SELECT r.id,
7808133fef72 SELECT t.reference_id,
3f3a083ef495 SELECT r.id,
ae7bd11cbab4 SELECT r.id,
a53481f56591 SELECT r.id, r.game_id, r.result_raw, r.rake_bp, p.player_id, p.stake, coalesce(p.returned
5d1f9ed53e97 SELECT e.transaction_id,
9d127e855f4b SELECT v.tip, v.detail, count(*) OVER ()
c9f666fa0df4 WITH pops AS (SELECT p.round_id, p.paid, p.game_id, p.session_id FROM game.live_jackpot_po
2ab3dee750b2 WITH sums AS (
878a1ad60acb WITH shared AS (SELECT p.round_id, p.game_id, p.session_id, p.gates, p.paid
79d1f9020410 SELECT v.subject, v.detail, count(*) OVER ()
ff9e97b253e8 SELECT r.id, r.game_id, l.result_raw, l.jackpot_raw, p.gates, r.status, l.is_jackpot
3a1c23409150 WITH pops AS (
ad614b257929 SELECT r.id,
3bcc8d1b889f SELECT r.id,
0fadee5ec411 SELECT coalesce(p.round_id, b.round_id),
72ef81956535 SELECT r.id,
28fd114869e8 SELECT r.id,
ee9f52fd88bb SELECT r.id, r.gn, r.dealer_cards FROM game.xidach_round AS r
6ea8abf5b657 SELECT r.id,
78c1d860d814 SELECT x.round_id,
77d489164f9e SELECT s.id,
b6a4df5670c8 WITH capped AS MATERIALIZED (
0890766d2084 SELECT s.id,
7cc155f131f2 SELECT x.reference_id,
e880deaac5af SELECT b.session_id,
8519feadcac5 SELECT s.id,
fca8e12de3ce SELECT coalesce(l.fired_session_id, l.granted_session_id),
c02b932dca48 SELECT a.session_id,
c2f6b9988340 SELECT p.session_id,
91a10efb33c0 SELECT a.owner_id,
c898679ddcf0 SELECT a.owner_id,
7b85360b1119 SELECT w.session_id,
11b201e66c52 SELECT c.session_id,
9b9ff126579d SELECT x.session_id,
df1bee217922 SELECT b.desk_id,
e82d618c3ff8 SELECT k.session_id,
0b71b118cac9 SELECT w.session_id,
9e0ca6121a8d WITH recent AS (
18f29a2b6011 SELECT e.transaction_id,
bfcc4ac0813b SELECT t.id,
3c68b0bbff0b WITH moved AS (
04ebdae9d68d SELECT v.subject, v.detail, count(*) OVER ()
c1eba46d5f24 WITH moved AS (
a0fb60395866 SELECT v.subject, v.detail, count(*) OVER ()
fd71ce8e2f80 SELECT v.subject, v.detail, count(*) OVER ()
9285a2465de5 WITH paid AS (
8c40aba963d5 WITH moved AS (
3df76733f181 SELECT t.id,
042c22fe119d SELECT b.id,
ae095b34b215 WITH reach AS (SELECT coalesce(max(b.ended_until), '-infinity'::timestamptz) AS until FROM
aaf6d378ab11 WITH h AS (SELECT coalesce(x.rolled_up_until, '-infinity'::timestamptz) AS until FROM repo
e3e5a6a89097 SELECT NULL::bigint,
d417653ced3d SELECT a.owner_id,
63b84e03927e SELECT v.subject, v.detail, count(*) OVER ()
c91665f53797 SELECT v.subject, v.detail, count(*) OVER ()
5a8753914ce0 WITH RECURSIVE kinds (kind) AS (
7cae2eb7a957 SELECT k.code::bigint,
8d106b62f6ed SELECT s.game_id::bigint,
6beebf871e94 SELECT a.owner_id,
8d9720ffbe76 SELECT s.id,
4adc82e4231b WITH horizon AS (
4c1197473b5f SELECT s.id,
5dd10ddaaec3 SELECT a.id,
2c72b54d9f51 SELECT last.id,
78119921cfc4 SELECT r.id,
bdcdb355cf29 SELECT r.id,
a682192ae190 SELECT l.game_id, l.session_id, l.result_raw, l.jackpot_raw, l.is_jackpot
e0e99f74bcc7 SELECT r.game_id, count(*)
14b8dd56d3f9 SELECT count(*),
## names: every check, and whether it is about the running of the games (operational) or the books
AccountKindHasItsChecks books
AviatorAutoRateReachedIsNeverLost books
AviatorCashOutIsWithinTheFlight books
AviatorEndedRoundIsEmpty books
AviatorGameKeepsItsSchedule operational
AviatorLiveRoundEscrowHoldsItsOpenBets books
AviatorPopRoundIsItsPopAndLosesNoBet books
AviatorPopSharedEveryWallet books
AviatorRoundPaidEachPlayerItsBets books
BaccaratEndedRoundEscrowIsEmpty books
BaccaratGameKeepsItsSchedule operational
BaccaratLiveRoundEscrowHoldsItsBets books
BaccaratPositionsEqualTheirBets books
BaccaratRoundPaidEachPlayerItsReturn books
BalanceEqualsSumOfEntries books
BalancesSumToZeroPerAsset books
BanCaAlongComesWithItsFeature books
BanCaBatchMovedAsItSays books
BanCaBatchesLeadToTheSession books
BanCaBulletGoesOneWay books
BanCaCannonFiresWhatItWasGranted books
BanCaCannonShotGoesOneWay books
BanCaEscrowHoldsWhatTheSessionSays books
BanCaGodItemOfItsRoom books
BanCaJackpotHoldsItsSeed books
BanCaJackpotMovesOnlyWithItsRoom books
BanCaLaserPaidWithinItsBudget books
BanCaLuckyFishOfItsVersion books
BanCaMainMovedAsTheSessionSays books
BanCaMiniBossBrokeInOrder books
BanCaPopPaidWhatItsJackpotHeld books
BanCaRoarKilledWithinItsWorth books
BanCaSessionHasOnlyItsTransactions books
BatMonEndedRoundEscrowIsEmpty books
BatMonGameKeepsItsSchedule operational
BatMonLiveRoundEscrowHoldsItsBets books
BatMonPopSharedEveryWalletOnItsGate books
BatMonPositionsEqualTheirBets books
BatMonRoundGotWhatItsWheelsSay books
BatMonRoundPaidEachPlayerItsReturn books
BauCuaEndedRoundEscrowIsEmpty books
BauCuaFourCellsAlikeExactlyWhenPopped operational
BauCuaGameKeepsItsSchedule operational
BauCuaLiveRoundEscrowHoldsItsBets books
BauCuaPopSharedEveryWalletOnItsGate books
BauCuaPositionsEqualTheirBets books
BauCuaRoundPaidEachPlayerItsReturn books
BauCuaRoundReturnsFollowItsDiceAndCells books
CardRakeIsAccountedFor books
CardRoundHasExactlyItsTransactions books
CardRoundPostsWhatItsRowsSay books
CardRoundRowsAddUp books
CardSittingMovesItsPlayersOwnChips books
CardSittingPaysBackItsChips books
CardStackIsExplained books
CardStackMovesOnlyAtTheTables books
CardTableStackHoldsItsLiveHolds books
Cc30SlotPoolHoldsItsSeed books
Cc30SlotPoolMovedByItsTier books
Cc30SlotPoolMovesOnlyWithItsSessions books
Cc30SlotSessionHasOnlyItsSteps books
Cc30SlotStepMovedAsItSays books
Cc30SlotStepsLeadToTheSession books
CompactedTableStacksNetToZero books
CompactionBatchBalances books
CompactionHorizonHolds books
CrowdShownAsItBet operational
DaoVangEndedEscrowIsEmpty books
DaoVangHeldIsTheTablesFactor books
DaoVangMainMovedAsTheSessionSays books
DaoVangNoSessionIsLeftBehind operational
DaoVangOpenEscrowHoldsTheStake books
EndedRoundEscrowIsEmpty books
GameHasItsSwitch operational
GameKeepsItsSchedule operational
GiftcodeCountersAreItsRedemptions books
GiftcodePaidAsItsRedemptionSays books
GiftcodeWithinItsLimits books
HacHongEndedRoundEscrowIsEmpty books
HacHongGameKeepsItsSchedule operational
HacHongLiveRoundEscrowHoldsItsBets books
HacHongPopSharedEveryWalletOnItsEntry books
HacHongPoppedRoundShowsItsSuitsStraightFlush books
HacHongPositionsEqualTheirBets books
HacHongRoundGotWhatItsCardsSay books
HacHongRoundOfTheDrawKeepsItsCommitment books
HacHongRoundPaidEachPlayerItsReturn books
HouseFundCompactedUnderItsGame books
HouseFundMovesOnlyWithItsRoundsAndMoves books
HouseFundRoundEscrowHoldsItsReserve books
HouseFundRoundNetsItsOutcome books
JackpotPopPaidItsRealPlayers books
JackpotPopSharedAsItsAmountSays books
JackpotRealPlayersPaidInTime operational
KenoTwentyOfEightyEndedRoundEscrowIsEmpty books
KenoTwentyOfEightyGameKeepsItsSchedule operational
KenoTwentyOfEightyLiveRoundEscrowHoldsItsBets books
KenoTwentyOfEightyPositionsEqualTheirBets books
KenoTwentyOfEightyRoundGotWhatItsBallsSay books
KenoTwentyOfEightyRoundPaidEachPlayerItsReturn books
LedgerVisible books
LivePortalPopSharedEveryWalletOnItsGate books
LiveRoundEscrowHoldsItsBets books
LivestreamBetsTakenWhileOpen books
LivestreamEndedRoundEscrowIsEmpty books
LivestreamGameKeepsItsSchedule operational
LivestreamJackpotOnSunwinsWord books
LivestreamJackpotPopPaidItsShares books
LivestreamJackpotPoppedAsItsRulesSay books
LivestreamJackpotSharedAsItsAmountSays books
LivestreamJackpotSharesAreItsRoundsBets books
LivestreamOpenRoundEscrowHoldsItsBets books
LivestreamRoundMovesOnlyItsOwn books
LivestreamRoundPaidAsItsResultSays books
LivestreamRoundPaidEachPlayerItsReturn books
LivestreamRoundRakeIsBooked books
LivestreamRoundSettledOnTheDealersResult books
LivestreamTipAccountMovesOnlyByTips books
LivestreamTipMovedWhatItsTipSays books
LoDeDrawPaidEachBuyerItsReturn books
LoDeEndedDrawEscrowIsEmpty books
LoDeGameKeepsItsSchedule operational
LoDeHouseTookWhatTheDrawLeft books
LoDeLiveDrawEscrowHoldsItsTickets books
LoDeTicketsGotWhatTheirSheetSays books
LongTuCellsArePricedOffTheirBoard books
LongTuEndedRoundEscrowIsEmpty books
LongTuGameKeepsItsSchedule operational
LongTuLiveRoundEscrowHoldsItsBets books
LongTuPositionsEqualTheirBets books
LongTuRoundGotWhatItsResultSays books
LongTuRoundOfTheDrawKeepsItsCommitment books
LongTuRoundPaidEachPlayerItsReturn books
LongTuRoundShowsTheCardsItWasDealt books
Md5BookIsItsBets books
Md5PayoutFollowsItsDice books
Md5RoundHasItsCommitment books
MoneyAdjustmentMovedAsItsOrderSays books
MoneyRequestHoldHoldsItsRequest books
NegativeBalanceAllowedByKind books
NoCardRoundLeftInDoubt operational
NoCardRoundOutlivesItsHost operational
NoQuarantinedCardRound operational
NoRoundTransactionOutlivesItsRound books
NumberGameEndedRoundEscrowIsEmpty books
NumberGameKeepsItsSchedule operational
NumberGameLiveRoundEscrowHoldsItsBets books
NumberGamePositionsEqualTheirBets books
NumberGameRoundPaidEachPlayerItsReturn books
NumberGameWindowGotWhatItsBallsSay books
OutboxLagWithinThreshold operational
PlinkoJackpotHoldsItsSeed books
PlinkoJackpotHoldsWhatItsSpinsLeft books
PlinkoJackpotMovesOnlyWithASpin books
PlinkoSpinMovedWhatItSays books
PlinkoSpinWonWhatItsBallsPay books
PlinkoTryOpenedWhatItWon books
PromoBudgetMovedAsItsMoveSays books
PromoBudgetMovesOnlyByQuestsAndMoves books
QuestRewardPaidAsItsClaimSays books
ReferenceKindHasItsChecks books
RolledUpDayHasItsTableStacks books
RongHoEndedRoundEscrowIsEmpty books
RongHoGameKeepsItsSchedule operational
RongHoLiveRoundEscrowHoldsItsBets books
RongHoPopSharedEveryWalletOnItsGate books
RongHoPositionsEqualTheirBets books
RongHoRoundPaidEachPlayerItsReturn books
RoundMatchedIsEachSidesStake books
RoundOutcomeFollowsItsDice books
RoundOutcomeReturnsItsStakes books
RoundPaidEachPlayerItsOutcome books
RoundPositionsEqualTheirBets books
RoundRakeIsBooked books
RussianRouletteEndedRoundEscrowIsEmpty books
RussianRouletteGameKeepsItsSchedule operational
RussianRouletteLiveRoundEscrowHoldsItsBets books
RussianRoulettePopSharedEveryWalletOnItsChamber books
RussianRoulettePositionsEqualTheirBets books
RussianRouletteRoundGotWhatItsResultSays books
RussianRouletteRoundOfTheDrawKeepsItsCommitment books
RussianRouletteRoundPaidEachPlayerItsReturn books
SafeMovesOnlyWithItsOwnMain books
SafeTransferIsItsPlayersOwn books
SicboEndedRoundEscrowIsEmpty books
SicboGameKeepsItsSchedule operational
SicboLiveRoundEscrowHoldsItsBets books
SicboPositionsEqualTheirBets books
SicboRoundPaidEachPlayerItsReturn books
SlotChainPlaysAsItsStateSays books
SlotDayMatchesItsRawRows books
SlotFreeSpinsAreWhatTheLastSpinLeft books
SlotFreeSpinsFollowTheirSpins books
SlotGambleEndedEscrowIsEmpty books
SlotGambleMainMovedAsTheGambleSays books
SlotGambleMovesOnlyItsOwn books
SlotGambleNotLeftBehind operational
SlotGambleOpenEscrowHoldsTheCredit books
SlotGamblePicksLeadToTheGamble books
SlotJackpotHoldsItsSeed books
SlotJackpotHoldsWhatItsSpinsLeft books
SlotJackpotMovesOnlyWithASpin books
SlotSpinMovedWhatItSays books
StatisticsMatchCompactedLedger books
StatisticsMatchRoundRows books
TaiXiuPopSharedEveryRealPlayerOnItsSide books
TaiXiuRulePopMatchesItsRound books
TamHoaEndedRoundEscrowIsEmpty books
TamHoaGameKeepsItsSchedule operational
TamHoaLiveRoundEscrowHoldsItsBets books
TamHoaPopSharedEveryWalletOnItsGate books
TamHoaPositionsEqualTheirBets books
TamHoaRoundGotWhatItsResultSays books
TamHoaRoundOfTheDrawKeepsItsCommitment books
TamHoaRoundPaidEachPlayerItsReturn books
TransactionHasAtLeastTwoEntries books
TransactionSumsToZeroPerAsset books
TrenDuoiEndedEscrowIsEmpty books
TrenDuoiJackpotHoldsItsSeed books
TrenDuoiMainMovedAsTheSessionSays books
TrenDuoiNoSessionIsLeftBehind books
TrenDuoiOpenEscrowHoldsTheCredit books
TrenDuoiStepsLeadToTheSession books
XiDachEndedRoundEscrowIsEmpty books
XiDachGameKeepsItsSchedule operational
XiDachGuestsStakeNothing books
XiDachLiveRoundEscrowHoldsItsStakes books
XiDachPositionsEqualTheirBets books
XiDachRoundGotWhatItsCardsSay books
XiDachRoundPaidEachPlayerItsNet books
XiDachShortDoubleLossLeftTheWalletEmpty books
XocDiaEndedRoundEscrowIsEmpty books
XocDiaGameKeepsItsSchedule operational
XocDiaLiveRoundEscrowHoldsItsBets books
XocDiaPopSharedEveryWalletOnItsGate books
XocDiaPositionsEqualTheirBets books
XocDiaRoundPaidEachPlayerItsReturn books
XocDiaSlotShowsItsPop operational
"""";
}
