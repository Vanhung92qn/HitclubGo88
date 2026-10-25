# R1 — client seams, harness honesty, deploy and rollback (Tài Xỉu, P5.6)

Reviewed read-only: server `main` = `ce31b0c`, client `9d4f89c7`. Nothing was built, run, modified or connected to; no `.env` was opened.

**The short version.** The server serves everything the classic Tài Xỉu window sends, and frame shapes match the client. Money is not at risk from the client seam. The weaknesses are around it:

1. The V16 load verdict cannot fail on bets, money or latency (C-1). V16 has not been run yet (`docs/NHAT-KY.md:8`), so no false PASS exists so far.
2. The P5 deploy cannot be rolled back, and there is no way to pause the game (C-2).
3. The end-to-end harness proves conservation, not correctness: a wrong winner or a wrong rake passes (C-3).
4. The number the owner approved ("+196.000") is not the number the code pays ("+198.000") (C-8).

**Method.** I read the client, the server's Tài Xỉu code, the e2e harness and the stage and deploy scripts myself. Two areas were first swept by read-only sub-reviews (the load generator; the deploy scripts). Every claim taken from them that appears below was re-read by me at the cited line.

**Abbreviations.**

| Abbrev. | File |
|---|---|
| TXGV, TXMH | `Client/assets/minigame/_restored_scripts/r001/TaiXiuGameView.ts`, `…/r002/TaiXiuMessageHandler.ts` |
| MGNC, MGNH | `…/minigame/_restored_scripts/r002/MiniGameNodeController.ts`, `…/r003/MiniGameNetworkHandler.ts` |
| TXCV, TXSAV, TXSHV | `…/r001/TaiXiuChatView.ts`, `…/r001/TaiXiuSessionAnalyticsView.ts`, `…/r001/TaiXiuSessionHistoryView.ts` |
| TXBHV, TXBHI, TXRV | `…/r001/TaiXiuBetHistoryView.ts`, `…/r001/TaiXiuBetHistoryItemView.ts`, `…/r001/TaiXiuBetRankView.ts` |
| RECON | `…/minigame/_restored_scripts/r003/MiniGameGameNetworkReconnectHandler.ts` |
| ICON, LVC, GPM | `Client/assets/lobby/_restored_scripts/r001/TaiXiuGameItemView.ts`, `…/r002/LobbyViewController.ts`, `…/r000/GamePlayManager.ts` |
| GHN | `Client/assets/base/_restored_scripts/r001/GameHTTPNetwork.ts` |
| CMD, QRY, CHT, MSG | `backend/src/Platform.GameHost/Games/TaiXiu/TaiXiuCommands.cs`, `TaiXiuQueries.cs`, `TaiXiuChatCommand.cs`, `TaiXiuMessages.cs` |
| NAR, WAT, VIEW, DRV | same folder: `TaiXiuNarrator.cs`, `TaiXiuWatcher.cs`, `TaiXiuRoundView.cs`, `RoundDriver.cs` |
| SS, ZC | `backend/src/Platform.GameHost/Realtime/SocketSession.cs`, `ZoneCommands.cs` |
| FRM, STORE | `backend/src/Platform.Protocol/TaiXiu/TaiXiuFrames.cs`, `backend/src/Platform.Infrastructure/Games/TaiXiu/TaiXiuRoundStore.cs` |
| API, RNK | `backend/src/Platform.Api/Lobby/LobbyEndpoints.cs`, `MiniGameRanking.cs` |
| SGT, NT, NTN, FT | `backend/tests/Platform.GameHost.Tests/SocketGatewayTests.TaiXiu.cs`, `TaiXiuNarratorTests.cs`, `TaiXiuNarrationTests.cs`, `TaiXiuFramesTests.cs` |
| e2e | `e2e/taixiu-flow.mjs` (step name, or line) |
| LG | `backend/src/Platform.LoadGen/` |

---

## Coverage map

Verdicts: **OK** served and tested · **GAP** served, but a flow or a check is missing · **RISK** behaves in a way that can mislead a player or an operator.

### A. Transport and subscription

| # | What the client does or expects | Client | Server | Test | Verdict |
|---|---|---|---|---|---|
| A1 | After every minigame `[1,true]`: sends 1005, and `lobbyPlugin` 10001 | MGNC:839, 223-230; TXMH:49-54 | 1005: CMD:108-127, NAR:91-103, 139-164. 10001: NOT SERVED (ignored, SS:610-615) | SGT:103 (both codecs); e2e "Tài Xỉu opens on the session its snapshot (1005) names" | OK. 10001 belongs to the slot minigames, outside P5 |
| A2 | First opening of the window sends a second 1005 | TXGV:823 | same; the zone's watcher is replaced | SGT:134 | OK. Side effect: row D8 |
| A3 | Snapshot fields read: `sid gS rmT tFB tFP htr gi cH`. Read and ignored: `ag ac fbn fba enableEvent eventMgs eventUrl J` | TXMH:59-85; TXGV:408-419 | FRM:20-58; NAR:189-245 | FT:37, 60; NT:25, 430 | OK |
| A4 | Joins while betting (`gS` 2): countdown from `rmT` | TXGV:409, 438-480 | NAR:195 | SGT:103; e2e arrival (session label only) | OK. The e2e never compares the countdown with `rmT` |
| A5 | Joins while a result shows, mid-shake or between rounds (`gS` 3) | TXGV:409-417, 572-624 | NAR:196-197, 216-226; STORE:770-784 | NT:430 (unit) | GAP. The client reveals at once, without the shake; "+N" shows only if this page already received the 1004. Never walked with the real client |
| A6 | Joins while nothing shows (`gS` 1: close pending, round being or already refunded) | TXGV:409 (empty branch) | NAR:198, 228-231 | NT:430 (unit) | RISK. A fresh page keeps its prefab labels, with no session number, until the next 1002. UNKNOWN what they read; a staging screenshot settles it |
| A7 | No unsubscribe: frames keep arriving with the window closed and drive the lobby icon and the floating minigame node | TXGV:444, 476, 547, 600-601; ICON:62-91; MGNC:923-941 | narrator to every watcher | none | GAP (low): untested |
| A8 | Tab hidden 2 s or more, then shown: lobby re-login, minigame LogIn again, 1005 again | LVC:547-560, 827-842; MGNC:839 | P4 sockets, then a new snapshot | `e2e/login-flow.mjs` (sockets only) | GAP. The Tài Xỉu window after a tab return is never checked. While hidden the engine is paused: tweens freeze, frames are still handled |
| A9 | Minigame socket drops: reconnect after 0.5–2.5 s, LogIn, 1005 | RECON:110-125 | same | login-flow "minigame drop" (P4) | GAP with a bet in flight (B10) |
| A10 | Sending on a socket that is not open is a silent no-op | MGNH:110-117 | cannot be served | none | RISK (client, pre-existing). A bet click is lost after the input was zeroed (TXGV:336-338); a 1007/1009 overlay stays until the next `[1,true]` hides it (MGNC:839) |

### B. Betting

| # | What the client does or expects | Client | Server | Test | Verdict |
|---|---|---|---|---|---|
| B1 | Side buttons, chips (cumulative), ALL-IN (the lobby's gold), HỦY (closes the panel) | TXGV:276-294, 348-358 | client only. No cancel-bet command exists (TXMH:19-30) | e2e uses side, chips, ĐẶT CƯỢC | OK. ALL-IN and HỦY untested. The rules image labels HỦY "Hủy lệnh đặt cược" |
| B2 | ĐẶT CƯỢC sends 1000 `{b, aid, sid, eid}`; the input is zeroed at once | TXGV:327-347 | CMD:51-100; `BetWriter.cs:77-87`; STORE:461 | SGT:23 (both codecs); e2e "… taken"; mutation `double-bet` | OK |
| B3 | Accepted (1000): own label, side total, toast, sound, 310 | TXMH:86-94; TXGV:792-794 | FRM:102-111 | SGT:23; e2e | OK |
| B4 | Second bet on the same side: cumulative `tB` | TXGV:792-794 | store | SGT:23 (30,000 + 20,000) | OK at socket level |
| B5 | Bet on the other side (the client does not block it): refusal c | TXGV:276-291 | MSG:19, 54 | SGT:40 | OK at socket level |
| B6 | More than the balance: refusal b. Under 1,000: refusal d | TXGV:351, 356 | MSG:16, 42-43 | SGT:40 | OK at socket level |
| B7 | Bet after "00" (the client never stops by itself) or with a stale `sid`: refusal a | TXGV:472-479, 577, 668 | VIEW:44-45; CMD:61-64; the batch | SGT:40 (wrong sid); `Platform.Ledger.Tests/TaiXiu/TaiXiuRaceTests.cs` | OK at socket level |
| B8 | Fast clicking: f. Zone not logged in: h. Malformed: "Bet không hợp lệ!" | — | CMD:24, 56-59, 77-78; SS:627-642 | SGT:40, 61, 84 | OK at socket level |
| B9 | Every refusal arrives as `cmd 1` and becomes a global toast | MGNC:892-897 | FRM:188-192 | FT only. The e2e demands zero `cmd 1` (e2e:597-598) | GAP. No test shows a refusal on a real client |
| B10 | The socket drops while a bet is in flight | MGNH:78-85 | the bet commits; its answer goes to a dead socket; the next snapshot carries `b` only if the commit came before its read (NAR:157-159) | none | GAP. The player's own bet may not show for that round. The money is right |

### C. Round frames

| # | What the client does or expects | Client | Server | Test | Verdict |
|---|---|---|---|---|---|
| C1 | 1002: toast, labels to 0, countdown `tFB` at 0.98 s a tick, 310 | TXMH:115-118; TXGV:438-480 | NAR:357-386 (1002 with a zero 1008) | NT; NTN:20; e2e "a new session opens on both devices" | OK |
| C2 | 1008: totals and player counts | TXMH:132-135; TXGV:507-553 | NAR:492-513 | SGT:103; e2e "both sides' totals and players shown"; mutation `drop-1008` | OK |
| C3 | 1004: betting stops; toast "Trả Tiền Cân Cửa." (always, to everyone); "+gR"; both totals become `gBB`; 310 | TXMH:100-114; TXGV:667-701 | NAR:392-422; FRM:79-92 | NT:48; e2e "betting closed…", "its balancing refund shown"; mutation `drop-1004` | OK |
| C4 | 1003: 3 s wait, 3 s animation, then the reveal: dice, winning side, "+(GX − gR)", win sound, 310 | TXMH:95-99; TXGV:572-624 | NAR:400-402; FRM:65-72 | wire order only (e2e "the money (1004), then the dice (1003)") | GAP. Nothing asserts the reveal: dice shown, side lit, win text, amount |
| C5 | "Nặn" (squeeze) toggle: a bowl covers the dice until dragged | TXGV:216-220, 622; `…/r001/BatCmp.ts:26-43` | client only | none | GAP: untested. Accepted risk P5-R7 |
| C6 | 310 at the reveal, against settlement at close + 6.5 s | TXGV:561, 605 | DRV:40, 359-373 | driver unit tests; e2e "no balance moved in the 5 s after the 1004" | RISK: C-3, C-7 |
| C7 | Round refunded: `cmd 1` notice to its bettors; nobody else is told; the window stays at "00" until the next 1002 | MGNC:892-897; TXGV:472-479 | NAR:428-470 | NT:107, 148, 167; NTN:65 | GAP: C-6 |
| C8 | A zone that fell behind gets a snapshot in place of frames | TXGV:408-419 | WAT:58-79, 116-155 | NT:187, 352-413 | OK at unit level; the client effect is A5 |

### D. Sub-views

| # | What the client does or expects | Client | Server | Test | Verdict |
|---|---|---|---|---|---|
| D1 | "Thống kê": 1007 for `sid − 1`; arrows for `sid ± 1`; overlay with no deadline | TXGV:317-326; TXSAV:136-161, 267-304; TXMH:119-131 | QRY:14-54; STORE:786-830 | SGT:167 (both codecs, over budget, not logged in); e2e "session detail (1007)" (row count); mutation `drop-1007` | OK on the happy path. RISK: C-12 |
| D2 | "Lịch sử": 1009 `{L 500, S 0}`, 6 rows a page | TXGV:805-815, 487-493; TXBHV:61-120; TXBHI:86-139 | QRY:61-120; STORE:832-866 | SGT:167; `TaiXiuRequestsTests.cs:20`; e2e "bet history (1009)" (count and order) | OK. Both prefabs (`base-popup/data/prefabs/popup/taixiu/*/bet_history_node.prefab`) have `is_txmini` true and no split-amount labels, so a numeric `b` renders. Client bug: the last page is unreachable when the item count is a multiple of 6 (TXBHV:61-63, 81) |
| D3 | "Xếp hạng": REST `fetch-mini-game-ranking` | TXGV:797-803; TXRV:36-52; GHN:159-207 | API:58-78, 82-120; RNK:28-67; `…/Games/TaiXiu/TaiXiuRankingStore.cs:9-40` | `Platform.Identity.Tests/LobbyEndpointContractTests.cs:57, 76`; `Platform.Api.Tests/Lobby/MiniGameRankingTests.cs:24-88`; `Platform.Ledger.Tests/TaiXiu/TaiXiuRankingStoreTests.cs:18`; e2e "ranking" (`>= 1`) | OK. The e2e check is weak (C-9). The day-long aggregate, read every 60 s per api process, is not load-tested |
| D4 | "Soi cầu" popup: 21-point chart, 20 × 5 streak board, 100-cell grid, lines per die | TXGV:301-307; TXSHV:208-352 | data is the snapshot's `htr` (NAR:34, 323; STORE:770-784) | none | RISK (low). With too few results the client returns early (TXSHV:254) and leaves boards and totals unfilled: every fresh database, production's first hour included |
| D5 | Trend strip of 13 dots with a hover tooltip | TXGV:359-377, 703-790 | `htr` | none | GAP (low): untested |
| D6 | "?" rules popup | TXGV:308-312; `Client/assets/base/_restored_scripts/r001/CommonInfoPopup.ts:40-48`; `Client/assets/base-popup/data/sprites/taixiu/tut_tx.png` | — | none | RISK. The image says "Tiền thắng = Tiền cược x 2"; the server pays 2m − ⌊2 % of m⌋ (`backend/src/Games.TaiXiu/RoundRules.cs:149-150`). Owner accepted (E2 = C); see C-8 |
| D7 | Chat: send on Enter or blur (50 characters at most), lines from 1011, history from `cH` | TXCV:128-165; TXMH:142-145; `…/r001/ChatItemView.ts:53-65` | CHT:12-52; NAR:520-539 | SGT:226; NT:239-287; `Platform.Ledger.Tests/TaiXiu/TaiXiuChatStoreTests.cs`; e2e "chat (1011)"; mutation `drop-1011` | OK. The own-name highlight needs `cmd 100` on the minigame socket (MGNC:879-891): NOT SERVED by decision E9 |
| D8 | Every snapshot re-applies the chat history | TXCV:128-139 (15 slots in `minigame/data/prefabs/mini_game_node.prefab`) | every 1005 carries `cH` (FRM:40-44) | none | RISK (low). While fewer than 15 lines exist, each re-subscribe repeats them on screen |
| D9 | Lobby icon: live totals and win animation; random totals of 0.5–2 billion while logged out | ICON:62-106; `Client/assets/base/_restored_scripts/r003/StringUtils.ts:185-188` | — | none | RISK (owner): C-13 |

### E. Traffic the client starts by itself

| # | What the client does | Client | Server | Test | Verdict |
|---|---|---|---|---|---|
| E1 | `cmd 310` on the lobby socket at every 1002, every 1004, every reveal and every accepted bet, window open or not | TXGV:446, 561 (called from :605 and :675); TXMH:94; GPM:465-473, 877 | ZC:107-116: 10 at once, then one a second, folded; over budget dropped. Each is a read through the 24-permit door (`Realtime/DatabaseGate.cs:13`) | P4 tests; login-flow V15 | RISK (C-5). At 10,000 players: about 30,000 reads a round, in three bursts. The load generator sends none. No budget is hit by a normal player, and a dropped 310 only leaves the label stale until the next push |
| E2 | Ping every 5 s on the minigame socket | RECON:70-85 | P4 | P4 | OK |

### F. Looks like Tài Xỉu, is not gid 100

| # | Thing | Client | Server | Test | Verdict |
|---|---|---|---|---|---|
| F1 | Jackpot: `J` in 1005, `TaiXiuNoHuView`, `TaiXiuJackpotHistoryView` (`fetchTXUJackpotHistory`) | TXMH:81-84; TXGV:644-655; `…/r001/TaiXiuJackpotHistoryView.ts:105` | not sent, not served | FT:60 | OK. Their class ids appear in no prefab or scene under `Client/assets` (searched) |
| F2 | The 2000 range, "Tài Xỉu không cân" | TXMH:32-44; MGNC:898 | not served | — | OK: an enum with no handler branch |
| F3 | Lobby icons "Tài Xỉu Livestream" (305) and "C5 Tài Xỉu Jackpot" (327) | `deploy/client/available-games.json` (`isEnable: true` on 68 of 73 games) | NOT SERVED | none | RISK (owner): C-13 |

Not present in the classic window at all: auto-bet, x2, repeat-bet, tips, events, MD5 or "fair" verification, ranking tabs, history tabs.

### The reveal, the win text and the balance (V12)

- **Win text.** `win_amount` is set by the 1004 (TXGV:674) and shown only inside the reveal (TXGV:604-606). The reveal runs at the end of the tween started by the 1003 (3 + 1.75 + 1.25 s, TXGV:609-623), at once for a `gS` 3 snapshot (TXGV:414, 623), or when the bowl is dragged.
- **Balance.** The client asks 310 at the 1004 and at the reveal; the server pushes 310 after the settlement at close + 6.5 s.
- **Frame order.** The reveal shows the dice and then the text in the same call, so no frame order puts "+N" before the dice. The "+gR" shown at the 1004 is the balancing refund and does not depend on the dice.
- **What can show the result early** is the lobby balance, whenever the reveal is later than the settlement: a narrator more than 0.5 s late (C-7), a page whose frames stall, a tab hidden for under 2 s, or the squeeze. The session detail also serves the current round's dice during the shake (C-12).

---

## Findings

### C-1 [CRITICAL] The V16 load verdict demands nothing: it passes with no bet taken, wrong money, or seconds of latency

**Where:** `LG/LoadRun.cs:681-725` (what counts as a problem), `:694` ("closed" exempt); `LG/LoadGenerator.cs:148-155` (exit code); `LG/TaiXiuLoad.cs:108-114`; `deploy/scripts/load.sh:403-413`; `deploy/scripts/load-verdict.py:41` (no V16 kind), `:131`.

**Scenario.** Each of these exits 0:
- **No bet sent.** No round opens, or the narrator never sends a 1002. The scheduler erases what it owes on every tick and sends nothing.
- **No bet taken.** Every bet is refused "Đã hết thời gian đặt cược." — the host knows no round, its view is stale, or the database stalled past the close. The refusals are counted `closed`, which is exempt, with no cap.
- **Wrong money.** Nothing compares `staked` with `game.bet`, nothing runs the reconciler, the generator ignores `tB` and `tEB`, and the one balance check exempts exactly the bettors. A bet booked twice passes.
- **Slow.** The design demands p99 confirm under 50 ms (`docs/THIET-KE-P5.md:664`). The number is printed and compared nowhere.

**Why nothing catches it.** A run passes when its list of bad events is empty; nothing positive is required. Two unit tests pin the passing behaviour (`backend/tests/Platform.GameHost.Tests/LoadGeneratorTests.TaiXiu.cs:81-95`, `:150-161`). The 21 recorded mutations change the generator; none shows that a broken server turns a V16 run red, and `deploy/scripts/load-self-test.sh` has no Tài Xỉu case.

**Proof sketch.** A fake server that never sends 1002, and one that refuses every bet with `TaiXiuMessages.BettingClosed`: `Problems()` is empty for both. On staging, make `TaiXiuRoundView.BettingRound` return null: the run exits 0.

**Suggested fix direction.** A `v16` verdict that always runs when bets were asked for:
- rounds seen at least hold ÷ 65 s, minus one; `taken > 0`; `sent` close to rate × window;
- `closed` under a small cap per round;
- p99 of taken bets present, with a sample floor, at most 50 ms;
- an end-of-run database step: count and sum of the seeded players' `game.bet` rows equal `taken` and `staked` (within `lost`), and one reconciler run clean with settled rounds above zero;
- server mutations in `load-self-test.sh` that must turn the run red.

**Confidence:** high.

### C-2 [HIGH] The P5 deploy is a one-way door: no rollback, no pause, no snapshot before it, no check of the game after it

**Where:**
- Rollback refused: `tools/vps.sh:192-196`, `deploy/scripts/stage-gate.sh:121-137`; `Down()` throws (`backend/src/Platform.Infrastructure/Persistence/Migrations/20261009120000_TaiXiuRounds.cs:17-20`).
- No switch: `Realtime/RealtimeEndpoints.cs:63` adds the game unconditionally; `TaiXiuOptions.cs:14-28` has four settings, none on/off; neither compose file sets a Tài Xỉu key.
- Live at once: the new colour's driver takes the lease and opens round #1 when it starts (DRV:231-246, 334-338), before health and verification (`deploy/scripts/gamehost.sh:115-127`).
- No backup call in `deploy/scripts/deploy.sh` or `rollout.sh`. `deploy/scripts/verify-revision.sh` checks image labels, health and the Caddyfile; it never looks at a round or the lease.
- `docs/VAN-HANH.md` mentions Tài Xỉu only in the load flags (`:751-757`).

**Scenario.**
- A defect shows after the deploy — for example the escrow brake refuses a settlement. The round stands at `closed`, its stakes stay in escrow, and no round opens (`docs/THIET-KE-P5.md:639`). Operators cannot roll back (production holds three migrations the old commit does not know), cannot pause the game, cannot void a closed round (trigger, `V006_taixiu_rounds.sql:95-123`), and have no runbook. The way out is a new commit through a full stage run and a deploy.
- The driver fails every turn while the container stays healthy: the deploy reports success with no round running.

**Why nothing catches it.** The refusal is by design, and the design's incident table (§6) has no "bad deploy" row.

**Proof sketch.** Run the gate with `APPLIED_MIGRATIONS_CMD` printing eight ids against the five the old commit knows: it refuses. Search for an enable key: none.

**Suggested fix direction.**
- An operator pause that makes the driver end the current round as `EndRoundAsync` does and open no new one; first production start paused, enabled after a probe.
- Refuse a deploy with pending migrations unless a fresh, drilled backup exists.
- A post-rollout probe: the lease is held by the serving container, a round opened after the deploy, one reconciler run is clean.
- A runbook page: stuck closed round, stopping the game, and that this deploy cannot be undone.

**Confidence:** high.

### C-3 [HIGH] The e2e's money verdict checks conservation only, and two of its checks can pass without looking

**Where:** `e2e/taixiu-flow.mjs:460-467`, `:475-489`; `e2e/run.sh:149-162` (`coalesce(…, 0)` at `:151`).

**Scenario.**
- **A wrong winner or a wrong rate passes.** The harness never reads the hook's `dice` or `side`, and never computes a payout. It accepts any stored numbers for which stakes = refunds + payouts + rake, then expects the lobby to show "before + refund + payout" as stored. Paying the losing side, a rake of 0 % or 20 %, or a valid-but-wrong `TaiXiu__RakeBasisPoints` in production are all green. It does not look at what the client reveals either (row C4).
- **"The escrow emptied"** is `coalesce(balance, 0) === 0`, read only after settlement. An escrow account that is not found reads as emptied.
- **V12** samples while `now < 1004 + 5 s`. With zero samples `[].every()` is true. And 5 s is shorter than the 6 s reveal: a settlement at +5.5 s passes.
- None of the five self-test mutations touches a money check, and the design's own V1 mutation ("the settlement skips a winner") was not run against this harness (`docs/NHAT-KY.md:93-120`).

**Why nothing catches it.** The rule and the winner are held by unit and store tests only (`backend/tests/Games.TaiXiu.Tests/RoundRulesTests.cs:20-31`; `backend/tests/Platform.Ledger.Tests/TaiXiu/TaiXiuRoundStoreTests.cs:275`). The e2e is what gates production.

**Proof sketch.** Three staging mutations, each expected to leave both codecs green today: the winner inverted where the close computes outcomes; `SettleDelay` at 5.5 s; the hook's `a.kind = 20` changed to 21.

**Suggested fix direction.**
- Compute the expected payout in the harness from the hook's dice and sides, and compare it with the database and with the "+N" the client shows at the reveal.
- Record the page's reveal instant and its first balance change, and require change ≥ reveal; require a minimum number of samples.
- Have the hook return whether the escrow account exists, and read "escrow = stakes" once while betting.
- Add server-side mutations to the Tài Xỉu self-test.

**Confidence:** high.

### C-4 [HIGH] Production is gated by one staged happy path: CI is not required, a PASS is permanent, the upgrade path is never staged

**Where:** `tools/vps.sh:197-214`; `deploy/scripts/deploy.sh:28-31`; `deploy/scripts/stage-gate.sh:85-104`; `deploy/scripts/stage.sh:82-93`, `:123`, `:146-160`, `:209-212`.

**Scenario.**
- A commit breaks recovery or a race test, or CI is never run. Stage plays two clean rounds per codec and records PASS; the deploy is allowed. One CI run on this work was red 1 of 1,092 and green on rerun (`docs/NHAT-KY.md:126`).
- The same pair is staged green, then red on an intermittent failure (one was estimated at 10–17 % of runs, `docs/NHAT-KY.md:109-113`). The old record stays, and the gate only greps commit and client.
- Staging always starts from an empty database and one colour. Production's real path — migrating a populated database under a serving old gamehost, then switching colours — runs for the first time in production.

**Why nothing catches it.** The gate asks "did this pair ever pass the staging e2e".

**Proof sketch.** Write a record, fail a stage run, run the gate: exit 0. Apply the V5 mutation to `RecoverAsync`: `tools/vps.sh test` is red, `stage` is green.

**Suggested fix direction.** CI writes a per-commit result with a test-count floor and the gate requires it. A stage run deletes its pair's record when it starts. Add an upgrade suite: restore the latest drilled backup into staging, roll production's current commit, then this one, with a player in a round.

**Confidence:** high on the mechanism. The first two points predate P5; P5 is the first time money moves behind this gate.

### C-5 [MEDIUM] The load generator leaves out what real clients do

**Where:** `LG/LoadRun.cs:363-364`, `:398-399`; `LG/TaiXiuLoad.cs:18`, `:21`, `:108-134`, `:181-197`; `LG/SimmsSocket.cs:50`, `:234-246`; `backend/src/Platform.Protocol/WireCodec.cs:33`. No `310` is sent anywhere in the project.

**Scenario.**
- **No `cmd 310`.** Real clients send three a round each, plus one per bet (row E1): about 30,000 reads per 65 s at 10,000 players, in three bursts through a 24-permit door shared with LogIn, snapshot reads, 1007/1009 and chat. The design assigned measuring this to P5.5 (`docs/THIET-KE-P5.md:584`, `:712`). A 310 that waits out its 5 s writes one unthrottled Warning (ZC:226).
- **Bets spread evenly over the first 45 s, none in the last 5 s.** The design expects them bunched in the last 15 s (`docs/THIET-KE-P5.md:582`). The bet-against-close race never runs under load.
- **"Lag" is the spread between sockets.** Every socket receiving a frame two seconds late is invisible. The server's own `taixiu.narrator.lag` is collected and neither printed nor gated.
- **Snapshots are invisible.** The generator decodes with the client-frame decoder, capped at 64 values, so a 1005 with about nine or more results is dropped into a counter nobody reads. A socket that fell behind leaves the measurements silently.
- **Late answers are not problems.** The 5 s rule is checked once, at the end (`LG/LoadRun.cs:152`); a bettor with three pending bets is skipped, so the generator sheds load when the server is slow.

**Why nothing catches it.** The generator's tests assert counts, never the load mix or a measured value.

**Proof sketch.** The list of frames the generator sends is exhaustive: LogIn, 1005, 10001, pings, bets.

**Suggested fix direction.** Send 310 at 1002, 1004, 6 s after 1003 and after each taken bet. Add an option to bunch bets late. Read `sid` from 1005 with a decoder sized for server frames. Count late answers and missing 1002/1003 per socket. Gate the server's lag metric.

**Confidence:** high on what is sent; the size of the effect is unmeasured.

### C-6 [MEDIUM] After a host crash — the main cause of a refund — the "round cancelled" notice (E8-i) reaches almost nobody

**Where:** DRV:231-246, 317-327, 337-338, 375-380; NAR:321-328, 357-376, 445-462; RECON:110-125.

**Scenario.** The gamehost dies across a round's close time. On restart the driver takes its lease back, freezes the round, refunds it and opens the next one, with no wait between turns. The sockets died with the process; clients reconnect 0.5–2.5 s later, or at the 10 s ping pace when their first attempt meets the restart. The narrator tells the notice once, to the zones subscribed at that instant. If its first read already shows the new round, it tells nothing. A bettor returns to a new round: bet label gone, balance restored, no word. The owner was promised the notice (E7-A, E8-i: `docs/THIET-KE-P5.md:438`, `:815`).

**Why nothing catches it.** Every narrator test subscribes the bettor before the refund (NT:107, 148, 167). V5 checks the money.

**Proof sketch.** On staging: two players bet, `kill -9` the serving gamehost 2 s before the close, and after the reconnect assert the toast on a bettor's page.

**Suggested fix direction.** Keep refunded rounds "not yet told" per player for a few minutes, and send the notice after that player's next snapshot.

**Confidence:** high on the code path; medium on how many fast reconnectors still receive it.

### C-7 [MEDIUM] A close told late still starts a 6-second shake, and V12 is only checked at idle

**Where:** NAR:331-337, 392-422 (no lateness test); DRV:40, 359-373; TXGV:443, 609-623; `Realtime/DatabaseGate.cs:16` with VIEW:82 and NAR:323-325, 396-397, 501, 522.

**Scenario.** The client reveals 6 s after it receives the 1003. The settlement runs at close + 6.5 s and its balance is pushed. The margin is 0.5 s, minus the narrator's lag, minus the network. The narrator's reads (the round four times a second, chat on every step, every position at the close) share a two-permit lane with P4's login sweep and lobby resync. If the close is told ℓ late:
- ℓ over 0.5 s: the lobby balance shows the result before the dice.
- ℓ over 9 s: the next 1002 cancels the pending reveal; the player never sees the dice or "+N".
- A narrator that finds the round already settled still sends 1004 and 1003.

**Why nothing catches it.** The only "unseen close" test covers a whole phase missed (NT:129). The e2e's V12 runs with two players on an idle staging. V16 records spread, not lag, and gates neither.

**Proof sketch.** In the narrator harness, show a round closed 3 s ago: today it tells 1004 and 1003.

**Suggested fix direction.** Past a bound (say 1 s), send the bettor's 1004 followed by a snapshot: the client reveals at once and still shows "+N" (TXGV:414, 604-606). Gate the p99 of `taixiu.narrator.lag{close}` in V16.

**Confidence:** high on the logic; likelihood depends on load not yet measured.

### C-8 [MEDIUM] The owner approved "+196.000"; the code pays "+198.000"

**Where:** `docs/THIET-KE-P5.md:778`, `:790` against `:213-216`; `docs/HOP-DONG-TAI-XIU.md:255`; `backend/src/Games.TaiXiu/RoundRules.cs:149-150`; `backend/tests/Games.TaiXiu.Tests/RoundRulesTests.cs:20-31`.

**Scenario.** The decision box says a matched win of 100,000 shows "+196.000" — a rake of 4,000, which is 2 % of the gross 200,000. The formula, the contract and the code take ⌊m × 200 ÷ 10,000⌋ = 2,000 and pay 198,000; the same document also says "house edge ≈ 1 % of matched money", which fits 198,000. One of the two is a slip. The house's income differs by a factor of two.

**Why nothing catches it.** Tests pin the code to the formula; nothing ties it to the sentence the owner approved, and the e2e computes no payout (C-3).

**Proof sketch.** The cited lines.

**Suggested fix direction.** Ask the owner (Q1); then correct the document or the rate.

**Confidence:** high that the two disagree.

### C-9 [MEDIUM] The e2e walks one happy path; most client flows and every refusal are untested with the real client

**Where:** `e2e/taixiu-flow.mjs:513-585`, `:538-579`, `:597-598`; `e2e/run.sh:303-307`.

**Scenario.**
- **Never walked:** joining in each phase (A5, A6), a tab return (A8), a reconnect with a bet in flight (B10), any refusal toast (B9), a second bet, the other side, ALL-IN, the reveal (C4), the squeeze (C5), a refund (C7), the statistics arrows, history paging, soi cầu, the rules popup, the lobby icon.
- **V14 promised** an e2e that the overlay always lifts when over budget, not logged in, or with the database failing (`docs/THIET-KE-P5.md:662`). The harness presses each button once, successfully.
- **Count-only checks.** 1007 is "two rows"; 1009 is "two session ids in order"; the ranking is `_rank.length >= 1`, which the JSON run satisfies with the MessagePack run's winner. Names, amounts, refunds, `po` and net are never compared.
- **Five mutations for about 29 distinct checks.**
- **Flaky by timing, not lying:** the 1007 step needs round 2's post-close checks to end before the next 1002, about 7 s of margin; the ranking fails across 00:00 Việt Nam time; a CPU-starved page can miss the 50 s betting time.

**Why nothing catches it.** The harness was built to prove the V1 path; its self-test proves five of its checks.

**Proof sketch.** Send 1007 with one wrong `dn` or `b` from a patched host: the step stays green.

**Suggested fix direction.** A second scripted scenario per codec: join mid-shake; hide and show through the browser's lifecycle controls; one refused bet with its toast asserted (the final check then counts expected refusals); six quick `<` presses to cross the budget; content compared with the hook's data.

**Confidence:** high.

### C-10 [MEDIUM] The post-deploy production run assumes it is alone, and leaves public traces

**Where:** `e2e/taixiu-flow.mjs:80`, `:382`, `:409-410`, `:429-432`, `:450-452`, `:476`, `:561-569`; `tools/vps.sh:272-275`; `e2e/run.sh:76`.

**Scenario.** One real bettor in either round changes the totals, the player counts and the expected refunds: the run is red with no defect, so it gets skipped exactly when it matters. Every run also leaves two accounts holding the 10,000,000 grant, the line "e2e: tài đi" in every player's chat history, and — when its player wins — an `e2ex…` name in the day's public top 10.

**Why nothing catches it.** Staging is always empty, so the assumption never fails there.

**Proof sketch.** On staging, run the e2e with a third bettor.

**Suggested fix direction.** Assert the run's own positions and the sides' changes only. Decide what its accounts may leave behind (Q6).

**Confidence:** high.

### C-11 [MEDIUM] Handing a live round between colours, and stopping with nobody to take it, have never run through the real deploy path

**Where:** `backend/tests/Platform.GameHost.Tests/RoundDriverTests.cs:179-250` (they call `DrainAsync` directly); SGT:253-258 (membership only); `deploy/scripts/load-verdict.py:131`; `deploy/scripts/stage.sh:123`; DRV:121-134, 403-421.

**Scenario.** The first real hand-over is production's second P5 deploy. One weak spot, by reading only: a SIGTERM inside the last 5 s of betting stops the lease's keep-alive, then waits for the close time and retries the close for up to 5 s more. The lease lasts 10 s from its last renewal, up to 2 s earlier. A slow close lets it lapse; the offer fails; the successor finds an open round past its close and refunds it. The money is safe, but "a deploy never voids a round" (V6) is broken and bettors are told of a server incident.

**Why nothing catches it.** Stage never switches colours, and the V9 and V13 verdicts hold no round or escrow check.

**Proof sketch.** On staging with two bettors: `gamehost.sh switch` mid-betting, 3 s before the close, and during the pay delay; assert no round in status 4 or 5 and escrow 0. Then stop the only colour with an open round holding a bet; assert it is refunded before the process exits.

**Suggested fix direction.** Make these drills a required suite, add round checks to the V9 and V13 verdicts, and keep renewing the lease through the drain's close.

**Confidence:** high that it is unexercised; medium that anything fails.

### C-12 [LOW] The statistics popup has four seams

**Where:** TXSAV:136-161, 314-320; TXMH:128-130; QRY:17, 38-41, 53; CMD:30; STORE:790.

**Scenario.**
- **A refunded session is a wall.** `<` from the session after it asks the refunded `sid`, gets `ended:false`, and stays; every further `<` asks the same one. Right after a refund, "Thống kê" does not open for a whole round and says "Phiên chưa kết thúc".
- **False "Phiên chưa kết thúc" under the budget.** The arrows re-enable on each answer; the budget is five at once, then one a second. Browsing back faster than one session a second for about ten seconds gets the message for finished sessions.
- **Peek.** 1007 serves a closed, unrevealed round, so `>` from the previous session shows the current dice during the shake. No money effect: bets are frozen in the same transaction as the dice.
- **Totals.** The footers sum only the newest 2,000 bets.

**Why nothing catches it.** The e2e opens the popup once and presses no arrow; no test has a refunded session in the history.

**Proof sketch.** In SGT, void a round, play the next, and ask 1007 for the voided `sid` twice: the same empty answer each time.

**Suggested fix direction.** Q4 for the wall; a faster refill for 1007 (the overlay already serialises requests); `ended:false` for a round closed less than 6 s ago.

**Confidence:** high.

### C-13 [LOW] The lobby shows invented totals to logged-out visitors, and two look-alike icons lead nowhere

**Where:** ICON:103-106; `Client/assets/base/_restored_scripts/r003/StringUtils.ts:185-188`; `deploy/client/available-games.json`; `docs/KE-HOACH-NEN-TANG.md:566`.

**Scenario.** Logged out, the Tài Xỉu icon shows a random 0.5–2 billion on each side; after login the real totals replace them. The contract lists "invented display numbers" among the old system's flaws not to carry over (`docs/HOP-DONG-TAI-XIU.md:301-307`); the client still does it. Beside the real game, "Tài Xỉu Livestream" and "C5 Tài Xỉu Jackpot" stay enabled with 65 other unserved games, although the plan says unbuilt games get `isEnable: false`.

**Why nothing catches it.** No test looks at the logged-out lobby's icon or at which icons are enabled.

**Proof sketch.** Load the page logged out twice: the two totals differ between loads.

**Suggested fix direction.** Owner's decision (Q5): a client patch for the icon, a client-release config change for the list.

**Confidence:** high.

### C-14 [LOW] Growth: the reconciler rescans all history every five minutes; two failure lines are unthrottled

**Where:** `backend/src/Platform.Infrastructure/Reconciliation/LedgerReconciler.cs:127-168`; `ReconciliationOptions.cs:9`; ZC:226; `BetWriter.cs:183`, `:191`; `deploy/scripts/bootstrap-vps.sh:29-35`.

**Scenario.** Two of the new round checks aggregate every position of every round ever played, on each run. P5 is the platform's first source of volume. Fine at lab scale; not measured at V16 rates. A failed 310 writes one Warning each, and Tài Xỉu now makes every client ask at the same instant. Container logs are capped at 5 × 50 MB, so a flood cannot fill the disk but does push the evidence out.

**Why nothing catches it.** No run has produced volume yet.

**Proof sketch.** After a V16 run, time one reconciler pass and count Warning lines per minute.

**Suggested fix direction.** Check rounds ended since the last clean run, with a periodic full pass; throttle the two lines.

**Confidence:** medium (reasoned, not measured).

### C-15 [LOW] Documents and comments that disagree with the code

- `TaiXiuOptions.cs:9-10` says staging shortens the round. No Tài Xỉu key exists in `deploy/compose.staging.yml`; `docs/VAN-HANH.md:753` says staging runs production's lengths.
- `docs/VAN-HANH.md:43-53` omits `e2e-taixiu`; §12 speaks of three suites where `stage.sh:156-160` runs five.
- `docs/THIET-KE-P5.md:286` names the dice columns `d1`–`d3`; `V006_taixiu_rounds.sql:66-68` has `die1`–`die3`.
- `docs/THIET-KE-P5.md:664` says a bet waiting over 5 s is a problem and speaks of "lag"; the generator checks once at the end and measures spread.
- `docs/HOP-DONG-TAI-XIU.md:288` says the paging bug needs "exactly 12 items"; it is any multiple of 6 from 12 up.

---

## Questions for the owner

**Q1. Which payout did you approve?** A matched win of 100,000:
- A. **+198,000** — what the code pays: rake 2 % of the matched stake, house edge about 1 % of matched money. Correct the design text.
- B. **+196,000** — what the decision box says: rake 2 % of the gross win. One setting changes (`RakeBasisPoints` 400).

**Q2. A brake for the game.** The first production deploy cannot be rolled back.
- A. Add an operator pause, start production paused, enable after a probe. (Recommended.)
- B. Deploy as built and accept that any defect is fixed forward while the game stays live.

**Q3. The "round cancelled" notice after a crash.**
- A. Keep it for each bettor and show it when they come back.
- B. Accept a silent refund in that case.

**Q4. The statistics popup at a refunded session.**
- A. Answer with the nearest earlier finished session, so `<` and the "Thống kê" button skip it. `>` cannot cross it.
- B. Keep "Phiên chưa kết thúc" and the dead end.

**Q5. The lobby.**
- Invented totals on the Tài Xỉu icon for logged-out visitors: patch the client to show 0, or keep.
- "Tài Xỉu Livestream" (305), "C5 Tài Xỉu Jackpot" (327) and the other unserved games: disable in the client release's game list, or keep them visible.

**Q6. The production run of the e2e.**
- A. Mark the harness's accounts and keep them out of the ranking and the chat history.
- B. Accept test names in the top 10 and a test line in the chat.
- C. Do not run it on production; rely on a post-deploy probe (C-2).

---

## Checked and found sound

**Client and protocol**
- **Answer order per socket.** One work loop handles a socket's requests in turn; the login check, the budget check and the handler all run there, and a bet's handler waits for its batch before replying (SS:343-381, 607-645; CMD:66-73). An over-budget "too fast" cannot overtake an earlier bet's answer.
- **Dead features stay dead.** Jackpot, NoHu and jackpot-history classes are in no prefab; the 2000 range has no handler.
- **Chat.** Lines render in a plain label, so no rich-text injection; 50 characters match the input box (`mini_game_node.prefab`, max length 50); a display name (`^[a-z0-9]{6,15}$`) can never start with "[TOP".
- **Snapshot in the result phase.** Its last `htr` entry is the closed round (STORE:772; NAR:405, 589-598), so the client's `gS` 3 branch has the entry it reads.
- **Ranking REST.** The shape, the empty answer, HTTP 503 on failure, and "Tài Xỉu" matching the client's encoded name (the e2e proves the match with a non-empty list).
- **No client patch is needed**, and staging runs production's round lengths.

**End-to-end harness**
- **No credential reaches the artifacts.** JSON LogIn frames have the signature masked, binary frames store no text, socket URLs are stored without their query, `info` holds only names, and passwords are random and never written (e2e:80, 276-289, 621-628).
- **Hooks fail closed.** A failed query answers `ok:false` and the step fails (`e2e/run.sh:100-105`, `:146-176`).
- **The gate runs both codecs** with no flag or variable to skip them (`deploy/scripts/stage.sh:157-158`), and a run that returns early fails its last step (e2e:618).
- **The checks the self-test covers are real:** the bet check waits for every sent bet's answer and requires one frame per click (e2e:398-404).

**Load generator**
- Bet timestamps are taken before encoding and sending, each bet is sent on its own, and receive times are taken on the receive loop.
- Refusal texts are matched exactly, pinned to the host's, and an unknown text is a problem.
- Socket and player counts are asserted at the end; `load.sh` reads `PIPESTATUS[0]` and requires a report unique to the run.

**Deploy**
- **Lease and colours.** The holder is the container's hostname; no compose file sets `hostname:`, so the colours differ and a restarted container keeps its own.
- **Image tags.** Inputs follow project references; `Games.TaiXiu` and the SQL reach every service; the Dockerfile restores the new project (`backend/Dockerfile:12`).
- **Migrations V006–V008** only add the `game` schema and its grants; nothing existing changes, so the old gamehost on the new schema is harmless, and new code never runs on the old schema.
- **Grants.** `platform_app` gets `SELECT`, column-level `INSERT` and `UPDATE`, no `DELETE` (`V006_taixiu_rounds.sql:195-210`; `V007_taixiu_chat.sql:29-30`).
- **Backups** dump the whole database, and the manifest counts every table and privilege of every non-system schema, so `game.*` is covered.
- **Stop timing.** The driver's drain takes seconds, inside the 60 s share, the 75 s shutdown and Docker's 90 s.
- **Logs.** There are no per-bet or per-frame information lines, and container logs are capped.

**Unknown from the repository**
- Whether Compose removes the old `api` and `worker` before the migrator succeeds, and whether EF applies V006–V008 in one transaction. A staging drill with a failing migration settles both.
- What production runs right now; the documents say `534bb28`.
