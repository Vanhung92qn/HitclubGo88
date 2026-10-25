# RN2-requests — adversarial review of the narrator's request side (P5.6 round 2 patches)

Chat (NR-1, NR-2, NR-5, NR-6), refund notices (NC-6, 3ec5f98, M4-4), ranking and budgets (NR-6, NR-4), the load verdict's
"late zones" check and `v16-lag`, and the documents against the code.

Tree: `C:\SourceCode-e`, patches `git diff 5050ecc 54e4820`, file contents read at HEAD `6ba0aab` (none of the files in my
part differs between `54e4820` and HEAD — checked with `git diff --stat 54e4820 HEAD -- <files>`). Client read in
`C:\SourceCode\Client` at `9d4f89c7`.

**Verdict**

1. Two things stand between this branch and "done": the chat policy can still be captured by a handful of accounts
   (N2R-1: fifteen accounts writing in unison every 3 s leave 0–9 % of everybody else's lines told live, and NR-2 hides it
   from the victims), and `Hand` ends a refund's debt for a notice that did NOT go out with the answer (N2R-2: a bettor
   never told — a narrow window, but the outcome the rule exists to prevent).
2. The ranking's day boundary, `PlayerBudgets`, the blank rule as far as it names, the M4-4 reconciliation, the new
   verdict check's arithmetic and `v16-lag` held against everything I built. The verdict check is unproven on a real
   host (no self-test mutation) and reads an absent counter as 0.
3. Five sentences of the contract and the design say more than the code does ("the sender ALWAYS gets its line back",
   "twice at the worst, never none", "every writer loses in the same proportion whenever it writes", "the debt ends when
   the send queue takes the answer — not earlier", V13's "no duplicate").

**How the statements below are marked.** READ = read in the source at the cited lines. COMPUTED = produced by my own
throw-away Python model, which I ran; what it models is said where it is used. INFERRED = reasoned from what was read, not
executed. Nothing of the project was built, run, edited or committed; no test of any repository was run. The model's
scripts are in `…\scratchpad\p56\sim\` (`chat_sim.py`, `unison.py`, `as_test.py`, `fewer.py`, `burst_sweep.py`,
`burst100.py`, `adaptive.py`, `blank.py`).

**Abbreviations.** N = `backend/src/Platform.GameHost/Games/TaiXiu/TaiXiuNarrator.cs`, W = `…/TaiXiuWatcher.cs`,
LC = `…/LiveChat.cs`, C = `…/TaiXiuCommands.cs`, CC = `…/TaiXiuChatCommand.cs`,
SS = `backend/src/Platform.GameHost/Realtime/SocketSession.cs`, PB = `…/Realtime/PlayerBudgets.cs`,
RK = `backend/src/Platform.Api/Lobby/MiniGameRanking.cs`, T = `backend/tests/Platform.GameHost.Tests`,
HD = `docs/HOP-DONG-TAI-XIU.md`, TK = `docs/THIET-KE-P5.md`, LV = `deploy/scripts/load-verdict.py`,
ST = `deploy/scripts/load-self-test.sh`. Client: TXCV = `assets/minigame/_restored_scripts/r001/TaiXiuChatView.ts`,
CIV = `…/r001/ChatItemView.ts`, MGNC = `…/r002/MiniGameNodeController.ts`, TXGV = `…/r001/TaiXiuGameView.ts`,
MGR = `…/r000/CCMiniGameRoot.ts`.

---

## Findings

| Id | Severity | Where | One line |
|---|---|---|---|
| N2R-1 | **HIGH** | LC:47-65; N:1065-1102 | Fifteen accounts, each inside its budget, writing in unison every 3 s: 0.8 % of the other players' lines are told live (9 % when the volley is spread over 150 ms); 0 of 300 on the author's own test shape. No knowledge of the narrator's read phase is needed. NR-2 shows each victim its own line as if sent |
| N2R-2 | **HIGH** by the rubric's outcome (a refund's bettor never told); reach narrow | C:143-182; N:284-353, 388-392, 974-1001; W:354-360, 380-391 | `Hand` strikes every notice the new watcher was HANDED, also one `TellVoid` handed it live while the 1005 was being read — which is not in the answer. A second 1005 of the socket queued behind replaces that watcher before its turn: notice gone, debt gone |
| N2R-3 | MEDIUM (told twice; V13 says "no duplicate") — cosmetic in effect | N:1088, 1093; W:102-109, 165-177; TXCV:128-153 | A line that waits is in `cH` at once and is told live later: every zone that took a snapshot in between shows it twice |
| N2R-4 | MEDIUM (contract sentences the code contradicts) | HD:109, 159, 297; TK:114, 860, 932, 937-938, 1288 | "always gets its line back"; "twice at the worst; never none"; "same proportion whenever written"; "not earlier"; "no duplicate" |
| N2R-5 | LOW | LV:794-801; ST:45-49, 262 | The late-zones check reads an absent counter as 0, has no self-test mutation (never seen above 0 on a host), is a sum over the hold although worded "a round", and does not count zones told a close late for "overflow" / "queue-full" |
| N2R-6 | LOW | CC:88-105 | NR-5's rule still lets lines that render as nothing through: 263 default-ignorable marks (U+FE0F, U+034F, U+17B4-5, …) and the unassigned default-ignorables; `50 × U+FE0F` is stored and told |
| N2R-7 | LOW | T/LiveChatTests.cs:22-45, 146-161, 167-180; T/TaiXiuNarratorTests.Refunds.cs; T/PlayerBudgetsTests.cs | The NR-1 tests hold the policy only for a flood at exactly the cap, one line a read; nothing holds `Told` after `Tell`; no test has a refund told during a 1005's read; negative assertions wait 900 ms of real time |

---

### N2R-1 [HIGH] Fifteen accounts in unison every 3 s keep everybody else's lines out of the live chat

**Where** (introduced by `d484894`, NR-1; unchanged since)
- LC:54 — `gone` = the waiting lines whose id is below `newest[0].Id`: decided FIRST. (READ)
- LC:64-65 — `live` = the oldest `free` of the lines that remain. (READ)
- N:1067 — a read sees the newest `ChatLength` = 15 lines and nothing older. (READ)
- C:49 — a player's chat budget: 2 at once, then one line every 3 s. (READ)
- No rule looks at who wrote (the commit says so: "No per-writer rule").

**The mechanism** (READ, then COMPUTED)
A volley of 15 lines written inside one read interval IS the newest 15 at the next read. Every line that still waited
is below `newest[0].Id`: `gone`. Oldest-first then gives the places of the next three seconds — four a second, twelve —
to the volley's own lines, all of which are older than anything written after it. Three seconds later the budgets have
refilled, the next volley arrives, and whatever was written in between and waited behind the volley is `gone` in its
turn. The cap tells 12 lines between two volleys; a volley is 15: the queue never empties, so no line written between
two volleys is ever at its head. What a volley needs is fifteen accounts and a shared clock — not the narrator's read
phase (the first policy's flood had to be timed 50 ms before each read to reach 19 %).

**Sequence** (10,000 zones, one honest player H)
1. t = 0.00 s — accounts A1…A15 each send one 1011 "x". Fifteen rows.
2. t ≤ 0.25 s — read: `written` = the 15; `live` = the first four; 11 wait.
3. t = 1.20 s — H writes "tài đi". Its box empties (TXCV:155-165).
4. t = 1.26, 2.27 s — the second frees four places twice: volley lines 5–8, 9–12. H's line is 12th, then 8th, in the queue.
5. t = 3.00 s — A1…A15 again (each has its token back).
6. t ≈ 3.02–3.27 s — read: `newest` = the new 15. H's line and volley lines 13–15 are below `newest[0]`: `Held`
   (N:1098-1101 counts them). H's zones alone get H's line (N:1111-1129); the room gets the new volley's first four.
7. For ever: H sees its own line, three seconds late, among the attackers'; nobody else ever sees it.

**How much** — COMPUTED. Model: `LiveChat.Next`/`Told` line for line; a read every 252 ms ± 4 ms; ids in commit order;
budgets as token buckets (2, +1 per 3 s); honest lines Poisson; 600 s; five seeds summed. Not modelled: the time of an
insert, the network, the wake pump. The model gives **298 of 300** on the flood of the author's own test (one flood
line before every read) — the number in the commit message and the journal.

| flood (each account inside its budget) | honest 0.5 lines/s: told live | handed to the writer only | never read | flood told |
|---|---|---|---|---|
| 12 accounts in unison every 3 s | 90.8 % | 129 of 1,454 | 0 | 87 % |
| 13 | 73.3 % | 383 | 0 | 82 % |
| 14 | 42.5 % | 827 | 4 | 80 % |
| **15** | **0.8 %** (11 of 1,454) | 1,377 | 62 | 78 % |
| 15, the volley spread over 150 ms | 9.0 % | 1,306 | 12 | 78 % |
| 16 / 20 (spread 0 ms) | 0.8 % / 0.8 % | 1,377 | 62 | 73 % / 59 % |
| 15, honest 2 lines/s | 1.2 % (8.3 % with 150 ms spread) | 5,645 of 5,975 | 252 | 78 % |
| 15, honest 5 lines/s (a busy room) | 14.1 % (16.4 %) — 78 % without the flood | 12,203 of 15,021 | 660 | 64 % |
| 12 / 13 / 14 accounts saving their two tokens for volleys of 15 (every 3.75 / 3.46 / 3.21 s) | 62.5 % / 36.1 % / 21.3 % | | | 89 / 84 / 81 % |

On the shape of `LiveChatTests.Twelve_accounts_…` (the Room, 2,400 reads, the honest player at `read % 8 == 4`), with the
flood changed to "fifteen accounts, one line each, before every 12th read": **0 of 300** told live — 199 handed back to
the writer, 101 never read at all (written in the volley's own read interval: N:1067 never sees them, so not even the
writer gets them, and `taixiu.chat.held` does not count them).

With 12 accounts saving tokens the supply is 3.8 lines a second — BELOW the cap — and 38 % of the honest lines are
still never told live.

**What it contradicts**
- LC:16-17 and TK:937-938: "every writer loses in proportion, whenever it wrote: no moment to write at wins a place".
  The volley's lines are told at 78 %, the others' at 0.8 %.
- The commit's answer to the lead's condition ("No per-writer rule … not unless the red test still shows honest lines
  starved; it does not"): the red test exists, with three more accounts.
- NR-2 makes it worse than the first policy in one respect: the victim is shown its own line (N:1111-1129), as an
  ordinary 1011 (TXCV:141-153 — the client has no other way to show it), so nobody silenced can tell. HD:298-300 says
  the line goes to the writer's sockets alone; it does not say the writer cannot tell the difference.
- What still shows it: `taixiu.chat.held` runs at ~0.46 a second in this run (it counts the handed-back lines) — in a
  log line nobody is alerted by, and judged by nothing (LV:833-835 is a note).

**Why the tests miss it** `Twelve_accounts_…` (T/LiveChatTests.cs:22-45) and `A_flood_of_twelve_accounts_…`
(T/TaiXiuNarratorTests.Chat.cs:58-85) have the flood at exactly the cap, one line per read: the queue never reaches the
window's edge, so `gone` never fires. `At_twice_the_cap_…` (LiveChatTests.cs:167-180) asserts how many lines were told
and their order — not whose.

**Red test (in words)** `LiveChatTests`, the existing `Room`: 2,400 reads; before every 12th read fifteen accounts
write one line each; another player writes one line at `read % 8 == 4`. Assert at least half of that player's 300 lines
are in `room.ToldLive`. By the model: 0.

**Fix direction** (the cap stays)
- A line must not stop waiting because fifteen newer ones exist — that is something fifteen writers can do at will.
  Let it wait by AGE (a few seconds, a bounded count), and read more than 15 lines per read so that a volley cannot hide
  a line from the narrator itself (a line told late is appended as the newest item by the client: it shows).
- Share the places among WRITERS: while more wait than the second holds, take each writer's oldest waiting line in turn.
  A volley of fifteen accounts then takes fifteen turns of a lap that every other writer is also in.
- Either alone is not enough: by age alone the volley's twelve still go first; by writer alone the window still wipes.

**Confidence** High on the mechanism (two lines of LC). The percentages are a model's; the model reproduces the
author's own number for the author's own scenario.

---

### N2R-2 [HIGH by outcome; narrow reach] `Hand` ends the debt for a notice the answer did not carry

**Where**
- C:145-149 — the client's 1005: a NEW watcher (`narrator.Watch`), then `SnapshotAsync(…, asked: true)` — a read by key
  on the request lane, awaited. Nothing takes what waits in the new watcher.
- N:293-297 — `owes = _refunds.Count > 0` is read BEFORE that await; N:352 — notices are added only when it was true.
- N:982-1001 — `TellVoid`: the new watcher is in `_telling` (N:202-206 put it there before the read); `TryNotice(sid)`
  true ⇒ the notice is offered `kept: true` and waits in the watcher; a turn is queued behind whatever the socket's
  work queue already holds.
- C:173-182 → N:388-392 → W:354-360 — `Hand`: the send queue took the answer ⇒ `NoticesAnswered(watcher)` strikes the
  player for EVERY session in `watcher.Noticed()` — everything the zone was handed, in the answer or not.
- SS:1019-1028 — the next 1005 of the socket replaces the watcher; W:380-391 — `Dispose` clears what waited, kept or not.
- SS:288 and SS:628 — a 1005 that arrives while another is being HANDLED is queued (the fold is released when the
  handler starts), so it stands in the work queue before the turn `TellVoid` queues.

**Sequence** (READ; not executed)
1. Player P bet in round 41. P's socket sends 1005 #1 (a tab return, a page start). Work loop: watcher W2 made and
   registered; `owes` = false; the read by key waits (a busy database gate: up to its 5 s budget).
2. The client's second 1005 arrives — the stock client sends two close together: after every minigame `[1,true]`
   (MGNC:839) and at the window's first show (TXGV:821-823); a tab return logs the minigame in again (MGR:60-63), and
   one hidden ≥ 2 s a second time through the lobby's re-login ("up to two 1005 a return": the claims table of
   `docs/soat/p5/rn-requests.md`, not re-read by me). It is queued: #1 is being handled.
3. The narrator sees round 41 refunded: `TellVoid` hands W2 the notice (kept, waiting); its turn is queued AFTER #2.
4. #1's read answers. The answer is the snapshot alone (`owes` was false; had it been true, `TryNotice` is already
   false for W2 and nothing is added either). `Hand`: queued ⇒ `Noticed()` = [41] ⇒ P is struck from round 41's `Owed`.
5. #2: watcher W3 replaces W2; W2 is disposed with the notice. W3's snapshot: P is no longer owed ⇒ no notice.
6. W2's turn: disposed ⇒ nothing. P's bet is gone from the table, its balance is back, and not a word — for good:
   every later 1005 of P's finds it struck.

The same hole on the late-bet door, one condition more: `AnswerByKeyAsync` returns the snapshot ALONE when the zone
went stale again during its read (W:274-279) — the kept notice still waits — and `Hand` strikes all the same (C:98,
173-182). A 1005 of the client queued behind the bet command (the loop stood in it for seconds) then replaces the
watcher.

**Reach** Both conditions must fall inside one read by key: milliseconds on a quiet host; up to 5 s when the request
lane is saturated — which is when rounds are refunded and players come back (NC-1's own scenario). The narrator reads on
the background lane and is not held up by it. I cannot put a number on it.

**Why it is not what the author believed** `658e7c8`'s message: "Not run: NoticesAnswered striking every refund owed …
equivalent by reading: a zone whose own 1005 was just accepted has been handed every notice its player is owed, with the
answer **or by TellVoid**". Handed by `TellVoid` is not "went out with the answer" — the journal's own pitfall 3
("handed / accepted by the send queue / read"). `3ec5f98` drew exactly this line for the TURN door ("only the notices
handed up to the answering turn", held by `A_notice_handed_to_the_zone_after_the_turn_that_answered_its_1005_stays_owed`);
the COMMAND door was left with "everything handed".

**Why the tests miss it** In every refund test the refund is told before the 1005 or after its answer; the harness
calls `NoticesAnswered(watcher)` itself (T/TaiXiuNarratorHarness.cs:71, 92). `ScriptedRounds.PositionHold` exists and no
refund test uses it. Replacing "all noticed" by "those in the answer" in `Hand` leaves every test green by my reading —
so does the current over-strike.

**Red test (in words)** `TaiXiuNarratorTests.Refunds`: round 41 open, player 7 has a position; set `PositionHold`; start
`new TaiXiuSubscribeCommand(narrator).HandleAsync(Subscription(zone, 7, connection))` without awaiting; wait for the read
by key; show round 41 `Voided` and wait until the void was narrated; release the hold; await the command. Then, as the
socket would for a 1005 queued before the zone's turn, `HandleAsync` again on the same zone; then take every turn of the
zone. Assert `Refunded41` appears exactly once in what the socket was handed. Today: never.

**Fix direction** `Hand` ends the debt of the notices that are IN the answer — `SnapshotAsync` knows which it added —
as the turn door does; or the command's answer takes the new watcher's kept frames along (what `AnswerByKeyAsync` does
through `TakeWaiting`).

**Confidence** High on each step (each read at the cited lines); the sequence was not run.

---

### N2R-3 [MEDIUM by the rubric; cosmetic] A waiting line is in `cH` and then told live: shown twice

**Where** N:1088 and N:1093 — the history a snapshot carries is `turn.History`, every line read, told or not (the
doc comment at N:49-50 and HD:297 say so; T/TaiXiuNarratorTests.Chat.cs:33 pins it). W:102-109 — a frame is dropped only
when its version is at or below the zone's snapshot; a line told later has a later version. TXCV:128-139 — `cH` replaces
the box; TXCV:141-153 — a 1011 appends, no dedup.

**Sequence** (READ) Fifteen lines in one read. Version V1: lines 1–4 told, history = 1–15. A zone subscribes (or is
pushed a snapshot): `cH` = 1–15, shown = V1. One second later, V2: lines 5–8 told — to that zone too. Its box: lines
1–15, then 5, 6, 7, 8 again. Up to 11 lines per zone; every zone of the room when the snapshot was a retell.

**Since when** Before NR-1 a line was told at the read that first saw it, or never: a snapshot at V held exactly what
had been told up to V (TK:834), and V13 (TK:1288) promises "không hở, không trùng". Lines now wait whenever more than
four arrive in a second — ordinary after a result.

**Why the tests miss it** Chat.cs:33 takes that very snapshot (a zone of player 1,000 that goes on watching) and never
looks at what the zone is told next.

**Red test (in words)** Same test: keep the zone `SnapshotOnceKeptAsync` made; advance 1 s; its next turn must not hold
lines 5–8. Today it does.

**Fix direction** Keep a waiting line out of `cH` until it is told; or offer each line with the version at which it
joined the history, so that the existing rule drops it for zones whose snapshot already shows it.

**Confidence** High.

---

### N2R-4 [MEDIUM] Sentences of the contract and the design the code contradicts

| Sentence | Where | What the code does |
|---|---|---|
| "**Người gửi luôn nhận lại dòng của mình**" — the sender ALWAYS gets its line back | HD:109; TK:114 (F16), TK:932 | Not a line outside the newest 15 at the read (N:1067; LC:47-50 know only `newest`) — HD:301-302 says so itself; not the lines found by the first good read after a failed start (N:1069-1081; HD:303). A volley of 15 lines or more in one read interval — eight accounts with both tokens — hides whatever was written before it in that interval. COMPUTED: 101 of 300 honest lines in N2R-1's test-shaped run reach nobody, the writer included |
| "Hai lần là tệ nhất; không bao giờ không lần nào" — twice at the worst, never none | HD:159 | None: N2R-2. Three (READ): told live; then a 1005 whose read fails, answered by a turn whose snapshot goes alone (W:274-279 sets no `_answeredWith`, and N:346-349 already called `OwnAnswered()`, so no later turn does) — the notice went out and the debt stands; then the next own 1005. Also three over two hosts: live and answered on one colour, answered again on the other (`_refunds` is each host's own, N:124-127) |
| "mọi người viết mất theo cùng tỉ lệ, viết lúc nào cũng vậy" — everyone loses in the same proportion, whenever written | TK:937-938; LC:16-17 | N2R-1: 78 % against 0.8 % |
| "món nợ hết khi hàng gửi của socket nhận câu trả lời — không sớm hơn" and the table's first row | TK:860-866 | N2R-2: for a notice handed live to the new watcher the debt ends when the queue takes an answer that does not hold it |
| V13 "không hở, không trùng"; "Dòng nào đọc được cũng vào `cH` … đã kể hay chưa" without its consequence | TK:1288; HD:297 | N2R-3 |
| "`1005` do socket tự gửi luôn đọc `b` theo khoá …, kể cả khi câu trả lời phải đẩy sau" | HD:91 | Not the 1005 that found nothing to tell yet (HD:77-79): C:161-162 marks nothing, so the snapshot the narrator's first telling pushes is `asked: false` — from the book `BeginAsync` read whole a moment earlier (W:253-257; N:302-305). Harmless (the book is milliseconds old); the sentence is too wide. That snapshot's notice ends no debt either (T/…Refunds.cs:64-66 pins it): such a client is told again at its next own 1005 |

`taixiu.chat.held` (TK §4.13) is "lines lost to the live chat": it does not count the lines never read.

---

### N2R-5 [LOW] The late-zones check: unproven on a host, silent when the counter is missing, a sum worded "a round"

**Where** LV:794-801; ST:45-49, 262-265; `backend/src/Platform.GameHost/Realtime/RealtimeMetricsLog.cs:193`.

- **Absent is 0.** A counter is printed only when it is not 0 (`RealtimeMetricsLog.cs:193`; the bus's counters are
  the exception, made for exactly this reason — review P4.6 round 3). LV:794-795 sums what is there. A host whose reason
  is no longer spelled `late`, or whose lines lack the counter, passes. The check beside it (17) demands its counter
  (`answered ≥ floor`). The two lag checks prove the TaiXiu meter is heard, not this tag.
- **Never seen above 0 on a real host.** The self-test has no mutation for it (ST's list ends at `v16-lag`, which is
  built to keep it at 0); V16 run 3 "measured 0" — also what a counter that is not there measures. By reading it CAN
  fail on the fault it names: W:248 and W:297 count `late`, the tag becomes the key `taixiu.watch.behind|late`
  (`RealtimeMetricsLog.cs:247-258`). A mutation is one line: a wait of 1.1 s in `SocketSession.SendWatchedAsync`.
- **A sum over the hold.** `allowed = int(1 % × zones × (whole + 1))`. One transition late for the whole room fails
  for any hold under 99 rounds (10,000 > 2,800 at 30 minutes of 65 s rounds) — as the author says. What passes: 28 % of
  the room late at one transition; or the same 50 zones late at every close and every opening of the run (the tail of
  the narrator's array is the same zones each time). The message says "no more than 1 % a round".
- **Not counted:** a zone that learns a close from a snapshot because it had overflowed or its work queue was full —
  later than "late" — is reason `overflow` / `queue-full`; tools/test_load_verdict.py:1553-1556 asserts 600 of them pass.
- The window is tested on its start only (test_load_verdict.py:1558); a line after the hold's end is tested by nothing.

**Checked and right** Both new checks are there, numbered once (16 and 17 of 19: I counted 19 `verdict.check` calls on
the passing path of `judge_v16`, with `game_checks` 2 and `bus_checks` 2); "19 checks" stands in
tools/test_load_verdict.py:1206, 1612, 1625, 1628 and tools/test_load_chaos.py:518, 543; `docs/VAN-HANH.md:1090-1100`
agrees. `<=`, `(whole + 1)` and `// 2` are each pinned by test_load_verdict.py:1546-1551.

---

### N2R-6 [LOW] NR-5: lines that render as nothing still pass

**Where** CC:88-105. Blank = every rune white space, category Cf, or one of five fillers.

COMPUTED (`blank.py`, Python's Unicode 15 tables standing in for .NET's; Default_Ignorable_Code_Point ranges typed from
the standard): of the code points a renderer shows as nothing, these are neither white space nor Cf nor a listed filler:
- 263 marks (Mn): U+034F, U+17B4–U+17B5, U+180B–U+180D, U+180F, U+FE00–U+FE0F, U+E0100–U+E01EF;
- the unassigned default-ignorables: U+2065, U+FFF0–U+FFF8, U+E0000, U+E0002–U+E001F, U+E0080–U+E00FF, U+E01F0–U+E0FFF;
- U+FFFC, U+1D159, non-characters (U+FFFF) and private-use code points pass too (a box or nothing, by font).

`"\uFE0F"` alone, or fifty of them, is stored, told to the room and kept in `cH` as a name followed by nothing — the
defect NR-5 names. U+FE0F is on every emoji keyboard; U+17B5 and U+034F are on the "invisible character" pages next to
U+3164 and U+2800, which the rule does list.

**Of what the author declared outside the rule** — "combining-mark-only lines, bidi overrides, zalgo" — the first holds
this class and is what an abuser reaches for next. The cost to the others' screens is one row of fifteen per line, no
more than a visible spam line costs. U+202E + text passes and reverses that row's text after the name (each row is its
own label, CIV:53-65). A letter with 49 marks passes (50 units); I could not tell from the client's source whether the
label clips it (INFERRED: a canvas label clips at its line height).

**Checked and right** A lone surrogate never reaches the command: `WireCodec.cs:39-40, 61` (strict UTF-8 for
MessagePack) and `:92-115` (the JSON prescan) turn it into a `WireFormatException` — the socket is closed. The tab
becomes a space BEFORE the line is judged and stored; the judged line is the stored line (CC:73-77, :54); its length
does not change, so the 50-unit limit sees the same number; the gateway test stores and tells "tài đi" from a tab
(T/SocketGatewayTests.TaiXiu.cs:246-251). Every listed filler and the astral Cf case have a theory row whose removal
turns red.

**Fix direction** Blank also when every rune is a default-ignorable or a non-spacing mark with no base before it.

---

### N2R-7 [LOW] Tests that prove less than their names

- **The NR-1 tests hold the policy for one flood only** (N2R-1). `At_twice_the_cap_half_the_lines_are_told_…`
  (LiveChatTests.cs:167-180) would pass with every told line one writer's.
- **"A turn counts only once it was told"** (LiveChatTests.cs:146-161) proves `Next` is pure. That the NARRATOR calls
  `Told` after `Tell` (N:1084-1097) is held by nothing: moving N:1097 above N:1085 leaves every test green by my
  reading — no test makes a chat `Tell` fail. (Nor can a chat `Tell` fail before its commit today; a fault AFTER the
  commit — in the offers — loses the turn's `written` lines for good: they are in the history and never in `_waiting`.
  The comment at N:1096 covers only the first case.)
- **No refund test has the refund told during a 1005's read** (N2R-2); the over-strike in `Hand` and its repair are
  both green.
- **Negative assertions on real time.** `QuietAsync` (T/TaiXiuNarratorHarness.cs:294) is 900 ms of real time against a
  view that polls on real timers: on a host too busy to read in 900 ms, "nothing more was told" (Chat.cs:35, Refunds.cs:63,
  281) passes without having looked. Green, never red.
- **Two gateway chat tests still race a refill on real time** — 3 s, not 250 ms: `A_chat_line_comes_back_…` and
  `The_chat_budget_is_the_players_…` (SocketGatewayTests.TaiXiu.cs:234-281) run on the host's own `PlayerBudgets`.
  Red, never green, and only past 3 s for three round trips.
- **`Sixteen_sockets_of_a_player_…`** (PlayerBudgetsTests.cs:44-69) catches the missing lock by chance: 17 of 500
  players in the author's run. On a host with one or two cores it may catch none.

**What the reversed tests held, and whether it was lost**
- The three NR-1 tests ("the newest four, the others never"): what they held beyond the choice of lines — no more than
  four in a second, the history keeps the newest 15, lines 1–5 of 20 are never read — is still held (Chat.cs:30-39,
  TaiXiuNarratorTests.cs:276-291, LiveChatTests.cs:107-121). One thing they held without saying so is gone: a line
  absent from the live frames was never told later, so `cH` and the frames never overlapped (N2R-3).
- NC-6's "told live ⇒ not told again": now "told again once, with the answer to the player's own 1005". The comment
  at N:386 ("a zone that stays connected sends no further 1005") is not the stock client: every tab return sends one or
  two (MGR:60-63, MGNC:839). So "twice" is the ordinary case for a bettor who switches tabs within ten minutes — the
  lead's accepted price, stated here so that it is not read as rare.

---

## The chat simulation

Model and limits as in N2R-1. One seed, 600 s, unless said; "told" = told live to the room; "held" = left the newest 15
untold, handed to the writer alone; "never read" = never among the newest 15 at a read: nobody, not even the writer.
"Worst delay" = of a told honest line, from its writing to the read that told it.

| Scenario (floods inside their budgets) | Flood lines/s | Honest lines | Told | Held | Never read | Worst delay |
|---|---|---|---|---|---|---|
| no flood, honest 0.5/s | 0 | 303 | 100 % | 0 | 0 | 0.25 s |
| one flooder at its budget | 0.3 | 303 | 100 % | 0 | 0 | 0.25 s |
| 12 accounts, evenly staggered | 4.0 | 303 | 84 % | 43 | 0 | 3.63 s |
| 12, random phases | 4.0 | 303 | 87 % | 36 | 0 | 3.67 s |
| 12, 50 ms before each read | 4.0 | 303 | 87 % | 34 | 0 | 3.58 s |
| 24, evenly staggered / random / before each read | 8.0 | 303 | 51 / 46 / 50 % | 144–160 | 0 | 1.87 / 2.10 / 1.81 s |
| 36, evenly staggered / random / before each read | 12.0 | 303 | 27 / 33 / 25 % | 199–225 | 0 | 1.23 / 1.75 / 1.06 s |
| **15 in unison every 3 s** (5 seeds) | 5.0 | 1,454 | **0.8 %** | 1,377 | 62 | 2.80 s |
| 15 in unison, volley spread over 150 ms (5 seeds) | 5.0 | 1,454 | 9.0 % | 1,306 | 12 | 2.95 s |
| 12 / 13 / 14 in unison every 3 s (5 seeds) | 4.0 / 4.3 / 4.7 | 1,454 | 90.8 / 73.3 / 42.5 % | 129 / 383 / 827 | 0 / 0 / 4 | 4.08 s |
| 12 / 13 / 14 saving tokens, volleys of 15 (5 seeds) | 3.3 / 4.0 / 4.5 | 1,454 | 62.5 / 36.1 / 21.3 % | 475 / 844 / 1,052 | 66 / 81 / 87 | 4.09 s |
| 12 / 14, greedy adaptive (hears 1011, reads `cH`, writes 40 ms before a read; 3 seeds) | 4.0 / 4.5 | 889 | 61.4 / 15.6 % | 338 / 745 | 0 | 3.87 s |
| the author's test shape, its own flood (one line before every read) | 4.0 | 300 | 298 | — | — | — |
| the author's test shape, 15 accounts before every 12th read | 5.0 | 300 | **0** | 199 | 101 | — |
| 100 lines inside one read interval, once (50 accounts) | — | 303 | 302 (290 of 290, 295 of 295 in two more seeds) | 0 | 1 | — |
| …the 100 lines themselves | | 100 | 14–15 | 0 | 85–86 | |
| 100 lines every 6 s (50 accounts) | 16.2 | 303 | 97 % (95–98 %) | 0 | 6–13 | 3.86 s |
| no flood, honest 4 lines/s | 0 | 2,388 | 96 % | 99 | 0 | 3.95 s (median 1.96 s) |
| no flood, honest 6 lines/s | 0 | 3,578 | 66 % | 1,210 | 0 | 3.99 s |
| no flood, honest 10 lines/s (round 1's busy room) | 0 | 5,975 | 39 % | 3,612 | 0 | 2.82 s |

What the table says:
- A blind flood gets the cap's share (4 / supply), as the author measured: 12 accounts ≈ 87 %, 24 ≈ 50 %, 36 ≈ 30 %.
- A volley of 15 does not: N2R-1. Fifty accounts firing 100 lines every 6 s do LESS harm than fifteen firing every 3 s.
- No told line waits longer than about 4.1 s in any run: 14 lines ahead at four a second, plus a read. Never 10 s.
- The lines waiting never exceed 15 (COMPUTED, and READ: a waiting line is in `newest`, LC:52-54); `_toldAt` holds at
  most 4 stamps; `ToWriters` encodes at most 15 held lines for at most 15 writers in two codecs. A read with held
  lines and no live line still walks every watcher once for a dictionary lookup (N:1200-1213): 40,000 lookups a second
  at 10,000 zones. Nothing unbounded.
- "Nothing is spent until told": what is spent is the cap's second and the waiting list (LC:69-76). The PLAYER's budget
  is spent at the request (SS:643), whatever becomes of the line — blank, too long, held, never read. A writer's later
  line waits behind its own earlier one; a volley wipes both.
- At exactly the cap (honest 4 lines/s, nobody flooding) the median told line is 2 s late.

---

## Door × event → how many times the bettor of a refunded round is told

Doors: **D1** the client's cmd 1005 (new watcher; `Hand`). **D2** the retry by key at a zone's turn (a 1005 whose read
failed or that was over its budget on a zone not watching; `_answeredWith`, reported at the zone's next turn). **D3** the
server's answer to a bet learnt after its round (the watcher the zone has; `Hand`). **D4** a 1005 before the narrator's
first read (answered by the first telling's push — not one of the three doors). All READ; none executed.

| Event | D1 client 1005 | D2 turn-carried | D3 late-bet answer | D4 before the first read |
|---|---|---|---|---|
| Bettor was not watching at the refund; comes back | 1 (with the answer); debt ends at `Hand` | 1 (snapshot + notice in the turn); debt ends at the zone's next turn | 1; debt ends at `Hand` | 1 (pushed); debt stands ⇒ 2 at its next own 1005 |
| Bettor's zone was told live and took it | 2 (live + answer) — by design | 2 when the retry follows a client's 1005 (its watcher is new); 1 when it follows D3 (the watcher the zone had) | 1: the zone has it, nothing is resent, `Hand` ends the debt | — |
| Told live into a socket nobody reads | 1, with the answer on the new socket (the dead one's copy reached nobody) | 1 | — | — |
| The send queue refuses the answer | 0 from it; socket closed; still owed ⇒ 1 at the next own 1005 | 0; the socket's last turn; still owed ⇒ 1 | 0; still owed ⇒ 1 | as D2 |
| A 1005 replaces the watcher that holds a live notice not yet taken | 1: the new answer carries it (T/…Refunds.cs:128-149) | 1 | — | — |
| **The refund is told while this door's answer is being read** | 1 if the watcher lives to its next turn; **0 for good** if a queued 1005 replaces it first (N2R-2) | 1: the kept notice goes along (W:281-290) | 1; **0 for good** when the zone went stale again during the read and a queued 1005 replaces the watcher | — |
| The snapshot goes alone (zone stale again during the read) | — | the notice went out, the debt stands ⇒ told again at the next own 1005 (2; 3 with live) | notice follows at the next turn; debt already ended | — |
| The zone never gets a next turn | — | debt stands ⇒ told again when the player comes back (2) | — | — |
| A notice handed between the answer and the next turn | not this door's (see the row above it) | stays owed ⇒ its own answer later (correct; test holds it) | — | — |
| Reconnect to the OTHER colour | +1: that host's memory is its own; it saw the refund itself, or rebuilt it at its start from `game.round` (`voided_at` within 10 minutes) joined to `game.round_player` (N:916-961; `TaiXiuRoundStore.cs:1059-1085`). No table of notices exists: who was told is known nowhere | +1 | +1 | +1 |
| 16 sockets of one player | each zone once live; the first that asks once more; then none | same | same | each zone once |
| The ten minutes end while the notice is owed | 0 after that (a bound; a kept notice already in a watcher still goes out) | 0 | 0 | 0 |
| Host restart within ten minutes of the refund | memory gone, rebuilt from the database as above ⇒ every bettor owed again ⇒ +1 | +1 | +1 | +1 |
| A round the player did not bet in | never: `Owed` is the round's `round_player` rows (N:963-967, 943-945, 951) | never | never | never |

Declared by the author and not closed: the proof that ends a debt is "the send queue took the answer to a request of
the client's own". For D1 the request is milliseconds old — or 5 s under a slow gate; for D2 as old as the outage (the
retry repeats every ~1 s while reads fail); for D3 up to the betting time. A socket the client left meanwhile takes the
answer into its queue: debt ended, nobody read it. The journal names D3 only.

---

## What I tried and could not break

**Chat**
- NR-2 reaching another player: the key is (player id, codec) (N:1118-1126, 1208); a watcher's player is fixed at `Watch`
  and a login as another session disposes it (SS:709); a disposed watcher takes no offer (W:106) and gives no turn
  (W:227-230); only minigame zones that sent 1005 have a watcher. Two players cannot share a key.
- `ChatLineRecord.PlayerId` reaching a frame: used at N:1119 only; frames and `cH` are built from the name and the body
  (N:602, 1087, 1121).
- A writer's zones missing the room's lines when they take a held one: their frames are the held lines THEN the live
  ones (N:1121).
- Unbounded work or memory: above.
- NR-6: a backlog first read late is history (N:1069-1081); it cannot stay unread for ever (`_chatRead` is set before
  the count is looked at); the lines written during a LATER outage are told as new, four a second — right, the zones
  never had them.
- A clock set back or forward: LC:59 forgets stamps "in the future"; forward frees four places at once.
- Two hosts: each paces its own zones from the same table.

**Refund notices**
- M4-4 in both orders, and the late bet of the NEXT round: one notice, with the answer
  (T/SocketProtocolTests.LateBets.cs:120-238 walk them).
- A zone told twice by its own snapshots: `TryNotice` is once per watcher (W:339-351).
- The turn door: the debt ends only after a turn the queue took (the work loop ends at its first close, SS:382-385),
  and only for the notices handed up to that turn (W:284-288). `TryNotice` and `Offer` are two locks: a turn between them
  can list a notice that goes out one turn later — lost only if that very enqueue is refused.
- A notice for a round not bet in; a refund missed at a restart (the gate at N:930-947 walked for a refund before the
  window, a young game, a refunded current round, two refunds in a row).

**Ranking**
- A caller of today handed yesterday's read: `reading.Day != day` ⇒ it asks again (RK:112-118); yesterday's `_last` and
  `_failed` are not today's (RK:89, 95). The test turns red without the `continue`.
- A read in flight when the day changes: it ends as yesterday's; today's starts a new `DayWinnings` (RK:134-137).
- A failed read cached: 5 s, same day only; the steps read before the failure are kept (RK:145-148).
- Clock back across the boundary: the loop asks again; no way to spin without a read ending each lap.

**Budgets**
- One player starving another: a bucket per (budget, player) (PB:20, 31); the sweep drops only full ones (PB:61-74).
- Memory: a bucket lives its refill time plus one sweep; the sweep is O(buckets) every 30 s on one caller.
- The sweep's race: up to a burst more, once a sweep, for sockets that hit that instant — as documented.

**The verdict and `v16-lag`**
- Failing a healthy run: "late" is counted on the socket's own turn (W:248, 297), not on the client's reading — a paused
  generator cannot cause it; no login falls in the hold; the ramp's tail can leak at most one 5 s line into the hold.
- `v16-lag` at 250 players: the `sed` matches exactly one line (N:677); the step waits until the transition is 0.55 s
  old on the database's clock, so the frames are told at ~0.56 s with ~0.44 s to their deadline; a fan-out of 250 zones
  is milliseconds ⇒ `late` = 0 against an allowance of 12 (1 % × 250 × 5). TOLD_CLOSE and TOLD_OPEN fail (lag > 500).
  Two margins, by arithmetic, not run: 150 ms between the mutation's 0.55 s and the retell at 0.7 s (a timer that
  oversleeps that much turns an opening into a snapshot, and "the bettors bet in every round the hold saw" fails beside
  the two); one stall of 0.45 s at one transition makes 250 zones late and fails check 16 beside the two. Staging shares
  the production host.
