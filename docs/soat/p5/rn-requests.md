# Review of the request patches — chat, budgets, 1007, 1009, ranking, contract

Tree `C:\SourceCode-e` at `e6081b8` (`p5/review-fixes-narrator`); client `C:\SourceCode\Client` at `9d4f89c7`.
Commits read: `622c02d`, `0fa51bd`, `3d78dee`, `b152d4b`, `0881415`, `5d86162`, `6237b20`.

Everything below is from reading. Nothing of the project was built or run. The percentages in NR-1 come from a small
Python model of `ChatAsync` that I wrote, ran once in the scratchpad and deleted; its rules are stated there.

Paths are relative to `backend/src` unless they start with `docs/`, `tests/` or name a client file.
Client abbreviations: TXGV = `minigame/_restored_scripts/r001/TaiXiuGameView.ts`, TXMH = `r002/TaiXiuMessageHandler.ts`,
TXCV = `r001/TaiXiuChatView.ts`, TXSAV = `r001/TaiXiuSessionAnalyticsView.ts`, TXBHV = `r001/TaiXiuBetHistoryView.ts`,
TXBRV = `r001/TaiXiuBetRankView.ts`, MGNC = `r002/MiniGameNodeController.ts`, MGR = `r000/CCMiniGameRoot.ts`,
LV = `base/_restored_scripts/r003/LoadingView.ts`, GHN = `base/_restored_scripts/r001/GameHTTPNetwork.ts`.

One finding is HIGH, one MEDIUM, four LOW. The budgets, the 1007 read, the refunded-session answer and the incremental
ranking held up against every scenario I could build.

---

## Findings

### NR-1 [HIGH] The chat cap tells "the newest four" and never retries a line it held: a dozen accounts inside their budgets push honest lines out of the live chat

**Where** `Platform.GameHost/Games/TaiXiu/TaiXiuNarrator.cs:903-946` (`ChatAsync`), introduced by `622c02d`.
- `:925` — `live` is the LAST `4 − told in the last second` of the lines first seen at this read, by `chat_message.id`.
- `:926`, `:934` — every line seen, told or not, joins `told.Chat`.
- `:910` — a line already in `told.Chat` is never in `written` again. A line held at the one read that first sees it
  is never told live.
- `Platform.GameHost/Games/TaiXiu/TaiXiuCommands.cs:49` — chat budget 2 at once, then one every 3 s, per player.

**What bounds one writer's share** Only its own budget: one line per 3 s is 1/12 of the cap per account. Nothing in the
choice of the four looks at who wrote, or at how long a line has waited.

**Scenario** Twelve accounts (round 1 counted 30 sign-ups an hour per address, `docs/soat/p5/r1-narrator.md:38`), one
minigame socket each, each writes one line every 3 s, staggered 250 ms: 4 lines a second, every one inside its budget.
The narrator reads every ~252 ms (`TaiXiuRoundView.cs:27` plus the read) and tells one of them per read, so one slot
frees per read.
1. t = 10.000 s — read; the flood's line of this interval is told; 4 stamps in `_chatTold`.
2. t = 10.100 s — an honest player types "tài đi", Enter. The client clears the box and shows nothing (TXCV:155-165).
3. t = 10.200 s — the flood's next line is written (higher id).
4. t = 10.252 s — read: `written = [honest, flood]`, one slot free, `live = [flood]`. The honest line goes to the history
   only; `taixiu.chat.held` + 1.
5. t = 10.504 s and after — the honest line is in `told.Chat`; it is never offered again.

Nobody sees the honest line live, its writer included (NR-2). It shows only to a zone that receives a snapshot later
(tab return, reconnect, a retell).

**How much** Model: reads every 252 ms; each flooding account one line per 3 s; honest lines at 0.5 a second at random
times; 600 s; told = the newest `4 − told in the last second` of the lines first seen at a read.

| flooding accounts | honest lines told live, flood at random times | flood timed 50 ms before each read |
|---|---|---|
| 0 | 100 % | 100 % |
| 6 | 91 % | 95 % |
| 12 | 58 % | 19 % |
| 24 | 38 % | 11 % |
| 36 | 28 % | 8 % |

The read phase is observable: a writer's own 1011 arrives right after each read. Before `622c02d` a line was hidden
only when more than 15 arrived between two reads (60 a second).

The cap of four a second is the lead's decision and is not questioned here. Which four, and what happens to the
rest, is the patch's choice.

**Why the patch's tests miss it** Every cap test writes one batch from scripted writers and asserts that the newest
four are told (`tests/Platform.GameHost.Tests/TaiXiuNarratorTests.Chat.cs:16-83`,
`TaiXiuNarratorTests.cs:275-291`). They pin the policy; none has two writers competing over several reads. The load
verdict only notes chat counts (`deploy/scripts/load-verdict.py:645`).

**Proof sketch** In `TaiXiuNarratorTests.Chat.cs`, with `ManualClock`:
- warm up: four reads 252 ms apart, one "flood" line each;
- then 40 reads 252 ms apart, each with `chat.WriteAll([("honest", $"h{i}"), ("flood", $"f{i}")])`;
- assert at least half of the 40 honest lines reach the zone as 1011.

By my reading it gets 0 of 40 today: one slot per read, taken by the higher id.

**Fix direction** Keep the cap, change what it does with the overflow.
- Keep the untold lines pending while they are still among the newest 15, and tell the OLDEST pending first as slots
  free. The cap then delays a line by up to a few seconds instead of dropping it, and under overload every writer
  loses in proportion (4 / supply) rather than the older line always.
- Optionally let no writer take more than one live slot a second while others wait.
- Count as "held" only what leaves the 15-line window untold.

**What I checked to refute it**
- The per-player budget does bound each account (`Platform.GameHost/Realtime/PlayerBudgets.cs:27-45`); the flood stays
  inside it.
- No second chance exists: `Tell(history)` sends no frame (`TaiXiuNarrator.cs:932-936`, `:997-1003`).
- One host tells every zone the same lines (`:938-939`); a second colour during a switch picks its own four.

**Confidence** High on the mechanism. Medium on the percentages: a model, not the host.

---

### NR-2 [MEDIUM] A held chat line is never shown to its own writer, and nothing tells them

**Where** Same code as NR-1 (`TaiXiuNarrator.cs:925-936`), `622c02d`.

**The client** It shows nothing of its own line until the server's 1011 comes back:
- TXCV:155-165 clears the box and sends; it appends nothing.
- TXMH:142-145 is the only path into `updateChat` (TXCV:141-153).
- The only other path into the chat box is a snapshot's `cH` (TXMH:80-81 → TXCV:128-139).

The design records this as a client fact the server must serve: `docs/THIET-KE-P5.md:114` (F16), `:504`, `:547`, and
the contract's command table, `docs/HOP-DONG-TAI-XIU.md:85` ("gồm người gửi").

**Scenario** It needs no attacker. Round 1's own "honest busy room" is 10 lines a second (1 % of 10,000 players, one
line every 10 s, `docs/soat/p5/r1-narrator.md:39-40`). With 4 told a second, 6 writers in 10 see this:
1. They type a line and press Enter; the box empties.
2. Their line never appears, and no toast says why.
3. They type it again; the second retry inside 3 s is answered "Bạn gửi tin quá nhanh." — for a message they never saw
   posted.
4. The lines do appear, retries included, at their next snapshot: a tab return, a reconnect, a retell.

**Why the tests miss it** `At_most_four_chat_lines…` asserts the opposite as the requirement: the zone is quiet
(`TaiXiuNarratorTests.Chat.cs:37`). The e2e writes one line into an empty room.

**Proof sketch** A cap test with a watcher of player 7; six writers write in one read, player 7 first; assert player 7's
zone receives its own line. Red today: only the newest four are told. It needs the writer's id on `ChatLineRecord`
(`Platform.Infrastructure/Games/TaiXiu/TaiXiuChatStore.cs:25` selects the name only).

**Fix direction** Tell a held line to its writer's own zones. `Tell` already takes frames per player
(`TaiXiuNarrator.cs:965-1005`, `own`); the cost is at most the writer's sockets, not the room. NR-1's "delay instead of
drop" removes most cases by itself.

**Confidence** High: both sides read, and the design states the invariant.

---

### NR-3 [LOW] The contract commit left three sentences wrong and the design's request tables stale

`6237b20` says it corrected "the server sentences this branch changed". Of its six corrected sentences, 1, 2, 4 and 5
match the client and the server (lines in "Claims" below). The rest:

- **`docs/HOP-DONG-TAI-XIU.md:85`** (row 1011): still "phát `1011` cho mọi người đăng ký, **gồm người gửi**". Line `:238`
  of the same file now says only four lines a second are told. The table contradicts §3.7.
- **`docs/HOP-DONG-TAI-XIU.md:62-63`** (sentence 6): "chưa có ván nào để kể … server đọc lại sau khoảng 1 s … và đẩy ảnh
  chụp". The 1 s retry exists only for a FAILED read (`Platform.GameHost/Games/TaiXiu/TaiXiuCommands.cs:140-146`).
  With no round yet the handler returns nothing and arms nothing (`:148-149`; `TaiXiuNarrator.cs:274-278`); the
  snapshot comes with the narrator's first retell (`:576-594`) — at once if the database has any round, not before
  one opens otherwise.
- **`docs/HOP-DONG-TAI-XIU.md:59-60`**: "trường hợp nào socket cũng nhận được ảnh chụp". An over-budget 1005 from a zone
  that already watches gets none (`TaiXiuCommands.cs:157-165`); that is the point of the budget.
- **`docs/HOP-DONG-TAI-XIU.md:171-173`** (sentence 3): "Tới `1004`, client vì thế đi nhánh 'không có cược'". True only when
  a 1008 arrived after the player's last accepted bet; a 1000 sets the own-bet copy back (TXGV:794). A bet in the last
  second before the close takes the other branch (TXGV:682). Both branches end with the right label; the sentence is
  over-general, not harmful.
- **`docs/THIET-KE-P5.md`** still states the behaviour before these patches:
  - `:557` — 1005 has no budget;
  - `:559` — 1007/1009 "5 lần liền, rồi 1/s";
  - `:560` — chat budget with no word of "per player";
  - `:531` — a voided session answers `{ended:false}`, a round with dice is served;
  - `:549` — "chỉ kể 15 dòng mới nhất".
- **Code comments** that the patches made untrue:
  - `Platform.GameHost/Games/TaiXiu/TaiXiuChatCommand.cs:9` and `Platform.Protocol/TaiXiu/TaiXiuFrames.cs:181` — "the
    writer's too";
  - `TaiXiuNarrator.cs:573` — "its lines are told once it can" (now four of them, see NR-6);
  - `Platform.GameHost/Realtime/PlayerBudgets.cs:49` — "one request more than its budget": up to `Burst` more when
    several sockets of the player race the sweep; still negligible;
  - `Platform.LoadGen/TaiXiuLoad.cs:71` — "budget of a socket's chat".

**Why it matters** `CLAUDE.md` §5: a document that contradicts the code is fixed at once. A fixer who reads §4.10 puts
the 1 s refill back; one who reads row 1011 assumes the writer always gets an echo.

**Confidence** High; each line read against the code.

---

### NR-4 [LOW] Tests: two gateway tests now race a 250 ms refill on real time, and three guarantees have no test

- **Real-time margin cut to a quarter by `5d86162`.** The gateway host's `ManualClock` overrides only `GetUtcNow`
  (`tests/Platform.GameHost.Tests/SocketGatewayTests.cs:489-496`). `PlayerBudgets` counts with `GetTimestamp`
  (`Platform.GameHost/Realtime/PlayerBudgets.cs:31-36`), so in these tests the budget refills in real time.
  - `tests/Platform.GameHost.Tests/SocketGatewayTests.TaiXiu.cs:204-217`: six pipelined 1007s, "the sixth is empty".
    That holds only while the first five handlers (two queries each) finish within 250 ms; it was 1 s.
  - `:345-369`: "the last of five 1009s on the second socket is empty". Red when the ten round trips cross 250 ms
    exactly at the last one.
  - Both fail red, never green, on a busy CI host — and CI runs on the production VPS. The commit body does not
    mention either test.
- **`PlayerBudgets.TryTake` says "Any thread"; no test has two threads.** Removing `lock (bucket.Gate)`
  (`PlayerBudgets.cs:32`) leaves every test green by my reading: all five in `PlayerBudgetsTests.cs` are
  single-threaded, and the gateway tests spend sequentially. The lock is right; nothing holds it.
- **The rewritten ranking store test has no voided round and no round settled after the window's end**
  (`tests/Platform.Ledger.Tests/TaiXiu/TaiXiuRankingStoreTests.cs:18-84`). `status = 3` is held by the closed round
  (`:42-46`). The upper bound `settled_at < $3` is held by nothing; the commit mutated "the window has no start"
  only. The old test did not hold it either.
- **`A_zone_that_does_not_watch_yet…`** (`SocketGatewayTests.TaiXiu.cs:316-335`) passes without reaching `Refuse` when
  the three subscribes before it take 2 s or more: the fourth 1005 is then simply served.

**Old guarantees, checked** The two changed chat tests still hold "all told, in order, to the writer too" at three
lines a second and "the newest fifteen kept, older ones not". What they no longer hold — more than four lines told
from one read — is the decision itself. "Winners only, best first, ten, ties to the older player" moved from the store
test to `tests/Platform.Api.Tests/Lobby/MiniGameRankingTests.cs:263-284` and is held there.

**The mutation reported GREEN** The removed line, clearing the remembered failure on a success, was dead. A read
starts only once the failure is at least 5 s old (`Platform.Api/Lobby/MiniGameRanking.cs:92-104`); after the success
the fresh ranking is checked first (`:87-90`), and by the time it is stale the failure is at least 65 s old.

**Fix direction** Give the gateway host a clock whose `GetTimestamp` the test moves, or assert "at least one of the
last two is empty"; add one `Parallel.For` test of 16 takers on one bucket (exactly `Burst` succeed).

**Confidence** High on the reading; the flakiness itself is not observed.

---

### NR-5 [LOW] N-8 still lets blank-looking lines through, and silently eats a pasted tab

**Where** `Platform.GameHost/Games/TaiXiu/TaiXiuChatCommand.cs:64-78` (`Showable`), `b152d4b`.

- **Blank-looking lines pass.** The commit's own defect was "a lone byte-order mark … showed as an empty line". A line
  of only U+200B, U+200C, U+200D, U+2060, U+00AD, U+3164, U+115F or U+2800 is neither `IsControl` nor `IsWhiteSpace`,
  and JavaScript's `trim()` leaves it too. It is stored, told to the room and kept in `cH` as "name: " followed by
  nothing.
- **A pasted tab is dropped without a word.** U+0009 is a control character (theory row `a\tb`,
  `tests/Platform.GameHost.Tests/TaiXiuRequestsTests.cs:39`). A single-line HTML input strips line breaks from pasted
  text but keeps tabs [my knowledge of the HTML input rules; not verified in the engine]. The player's box empties
  (TXCV:158), a budget token is spent (`Platform.GameHost/Realtime/SocketSession.cs:641`), nothing is said.

**Not a problem, checked**
- NBSP, ZWJ and variation selectors inside text, emoji and combining marks pass (`TaiXiuRequestsTests.cs:32-50`).
- .NET's white space plus U+FEFF covers everything `trim()` strips.
- The length rule counts UTF-16 units, as the box's `maxLength` does; the column's `char_length ≤ 50`
  (`Platform.Infrastructure/Persistence/Sql/V007_taixiu_chat.sql:23`) is never tighter.
- The client does not wait for an answer after a line.

**Fix direction** Call a line blank when every character of it is white space, a format character (category Cf) or
one of the known invisible fillers (U+115F, U+1160, U+3164, U+FFA0, U+2800); turn a tab into a space instead of
dropping the line.

**Confidence** High on the server side; medium on the tab reaching the server.

---

### NR-6 [LOW] Two edges at the borders of my share

- **After a chat read that failed at the narrator's start, only four lines of the backlog are told.**
  `TaiXiuNarrator.cs:581-590` starts with an empty chat when the read fails, so zones that subscribe get an empty box.
  At the first good read all 15 newest lines are "written"; `:925` tells 4 and holds 11. Before `622c02d` all 15 came.
  The comment at `:572-574` still promises them. The zones keep a 4-line box until their next snapshot.
- **A ranking read in flight at 00:00 Vietnam time answers the new day's first callers with yesterday's ranking.**
  `Platform.Api/Lobby/MiniGameRanking.cs:104` hands any caller the task in flight, whatever day it was started for
  (`:118`). At most `ReadBudget` (5 s) once a day; the next request reads the new day.

---

## Suspicions (unproven)

- **Ranking catch-up is bounded in rounds, not rows.** After an api restart late in the day the read runs up to 14
  queries of 100 rounds under one 5 s deadline (`MiniGameRanking.cs:127-137`). Progress is kept per query, so it
  converges unless ONE query cannot finish in 5 s; 100 rounds × tens of thousands of positions could approach that.
  The commit measured 480,000 rounds; it does not say with how many positions each.
- **Zalgo and bidi lines.** A line of one letter and 49 combining marks, or one starting with U+202E, passes
  `Showable`. I could not tell from the client's source whether the label clips or overflows; no layout break proven.
- **Rotation thrash.** Each orientation change rebuilds the minigame node and logs in again (MGR:91-104), one 1005
  each. Four within about 2 s leave the new Tài Xỉu view without a snapshot until the window is opened, which sends
  its own 1005 (TXGV:823). Self-healing; I do not think a person does this.
- **`cH` shorter than 15** leaves the box's older items above the history (TXCV:128-139), so lines told live show
  twice. Only while the game's chat table holds fewer than 15 lines; the client's behaviour, not these patches'.
- **Wall clock in the ranking.** `Freshness` and `FailureMemory` use `GetUtcNow`. An api clock set back by X keeps the
  cached ranking for X + 60 s. Same as before the patch for `Freshness`.

---

## Claims about the client I verified

| Claim | Where | Holds? |
|---|---|---|
| The client shows nothing of its own chat line until a 1011 comes back | TXCV:155-165; TXMH:142-145 | holds |
| A snapshot's `cH` overwrites the chat box: a ring of 15 items, the oldest `min(len, 15)` replaced; no dedup | TXCV:128-139; TXMH:80-81; `mini_game_node.prefab` and `_portrait` (`loaded_chat_items`: 15) | holds |
| The chat input is one line of 50, sent when editing ends; no wait for an answer | prefab `cc.EditBox`: `_inputMode` 6, `_maxLength` 50, `editingDidEnded → sendMes`; TXCV:155-165 | holds |
| The 1007 / 1009 overlay has no deadline (the 7 is a sibling index) | LV:130-145; TXGV:319, 807; hidden at TXMH:121, 138 | holds |
| "Thống kê" asks the GAME view's session − 1; the arrows ask the POPUP's session ± 1 and lock both until an answer | TXGV:317-326; TXSAV:136-161, 262-270 | holds |
| The popup takes its session from the answer | TXMH:125, 131 → TXGV:495-500 → TXSAV:267-270, 281 | holds |
| `{ended:false}`: overlay down, arrows unlocked, toast "Phiên chưa kết thúc" | TXMH:121, 130; TXGV:482-485, 503-505 | holds |
| An empty 1009 with `aid` 1 opens an EMPTY history window, no toast | TXMH:136-141; TXGV:487-493; TXBHV:91-120, 134-143 | holds |
| 1005 is sent after every minigame `[1,true]` and at the window's first show; nothing waits for its answer | MGNC:839; TXGV:821-823; TXMH:49-54 | holds |
| A tab return sends the minigame LogIn again on the same socket; after ≥ 2 s hidden the lobby re-logs too | MGR:60-63; `LobbyViewController.ts:827-841`; `GamePlayManager.ts:266-299, 885-893` | holds — up to two 1005 a return |
| The ranking reader: `data.topAssets[0].topUsers[]` of `displayName`, `total`; rank is the index | TXBRV:36-52; GHN:159-207 | holds; shape untouched by `0881415` |
| Contract 1: a 310 at every 1005 with `gS` 2 or 3 | TXGV:409 → 438-446; 414 → 623 → 605 → 561 | holds |
| Contract 2: `gS` 3 shows the dice at once, no shake | TXGV:414, 609, 623 | holds |
| Contract 3: every 1008 rebuilds the own-bet copy as 0, "so at 1004 the no-bet branch" | TXGV:507-518, 682-685, 794 | first half holds; second only if a 1008 followed the last 1000 |
| Contract 4: "+N" only above 0, at 1004 and at the reveal | TXGV:559-561, 605, 675 | holds |
| Contract 5: the last history page is unreachable for every multiple of 6 from 12 up | TXBHV:61-63, 81 | holds (12 → no page 2, 18 → no page 3; 7, 11, 13 fine) |
| Contract 6: not every 1005 has its own answer, every case ends with a snapshot | `TaiXiuCommands.cs:132-165` | holds in part — see NR-3 |

---

## Checked and found sound

**Budgets per player**
- The player is the zone's session at the request's turn on the work loop; the login check comes before the spend
  (`Platform.GameHost/Realtime/SocketSession.cs:629-647, 663-664`).
- A kicked zone has no session and is refused without spending (`:748-752`).
- Another player on the same socket spends its own bucket.
- The table refuses a per-player budget on a command without a login (`Platform.GameHost/Realtime/ZoneCommands.cs:158-163`).
- Two sockets cannot spend one token: refill and take are under the bucket's lock (`PlayerBudgets.cs:32-44`).
- The sweep reads under the same lock and removes by key AND value, so a bucket made meanwhile stays (`:60-73`).
- All times are `GetTimestamp` (`:21, 31, 34, 53`): a wall clock set back or forward changes nothing.
- Memory: one bucket per (budget, player) that spent within the refill time plus 30 s. A room where nobody asks any
  more stops sweeping and stops growing.
- The other colour during a switch has its own buckets: twice the budget for the seconds both serve, no worse. One
  colour runs otherwise (`deploy/compose.yml:7-8`).

**Budgets against the stock client**
- 1005 (3, then one per 2 s, per socket): a page start sends two or three. A tab return sends one or two, the first
  always served when the tab was hidden 2 s or more; under 2 s the view is at most 2 s stale. A re-login with a new
  signature leaves the zone not watching, and `Refuse` makes it watch and pushes its snapshot
  (`TaiXiuCommands.cs:157-165`). Every reconnect is a new socket with a new budget.
- 1007 / 1009 (5, then one per 250 ms, per player): one request per click behind the overlay. Only a run of clicks
  above 4 a second for more than about 2 s reaches the accepted "Phiên chưa kết thúc".
- I found no click path that lands a 1009 over the budget, whose answer would be an empty history window.
- Chat (2, then one per 3 s): one line per Enter or blur; over it, the toast.

**1007**
- Served only for status 3 (`Platform.Infrastructure/Games/TaiXiu/TaiXiuRoundStore.cs:933-942`).
- Settlement is no earlier than `closed_at + 9 s` on the database's clock (`:396-400`); the client reveals 6 s after
  the 1003 (TXGV:609-623); a close seen late is retold with dice at once. Nobody can act on a result in any case: the
  bets are frozen at the close.
- The bet history is settled-only too (`:989-998`).

**Refunded sessions, every position walked**
- "<" over one or two refunds lands on the newest settled session before them, labelled with its own number and date.
- "Thống kê" right after a refunded round opens the one before it.
- A refunded first session, a session being refunded (status 5), an open one, an unknown one: `{ended:false}`.
- ">" from the session before a refund re-serves the same session — the accepted wall.
- No loop: the client asks only on a click.
- Both lookups go by `uq_round_sid`; the "before" lookup is a backward scan that stops at the first settled row.

**Ranking**
- The premise holds in the schema: one live round a game (`Platform.Infrastructure/Persistence/Sql/V006_taixiu_rounds.sql:91`),
  3 and 4 final (`:100-105`), `settled_at` stamped by the database clock in the settling statement
  (`TaiXiuRoundStore.cs:398`). A statement that sees round N + 1 settled sees N ended.
- Attribution is by `settled_at`, as before the patch; a round opened before midnight and settled after counts whole
  in the new day, as before.
- A new day starts a new sum and asks above 0 (`MiniGameRanking.cs:122-125`).
- A query that fails adds nothing, the ones before it stay: the store returns a delta only when fully read
  (`Platform.Infrastructure/Games/TaiXiu/TaiXiuRankingStore.cs:42-60`), and `Add` is synchronous
  (`MiniGameRanking.cs:191-200`).
- One slow read costs at most 5 s plus 5 s of memory, never the day (`:92-101`).
- The shared task never faults before `_reading` is cleared (`:145-162`). A caller's cancellation ends only its own
  wait (`:108`). The deadline's source is scoped to the read and has no callback of its own (`:127`).
- One `api` container (`deploy/compose.yml:120`); a restart loses the day and catches up in at most 14 queries.
- The REST shape and status codes are unchanged (`Platform.Api/Lobby/LobbyEndpoints.cs:74-78, 109-112`).

**N-8** The check order (showable, then length), the three length units and the blank rule agree with the box and the
column (NR-5's "not a problem" list).

**Self-test anchors** The `sed` anchors of `deploy/scripts/load-self-test.sh` in `TaiXiuCommands.cs`,
`TaiXiuNarrator.cs` and `ZoneCommands.cs` still match their lines after these commits; `taixiu-server-self-test.sh`
anchors no file these commits touched.

---

## Verdict per commit

- `622c02d` (N-1) — the per-player budget is sound; the cap's choice of lines is not: NR-1 (HIGH), NR-2 (MEDIUM), NR-6.
- `0fa51bd` (N-7) — sound: no legitimate 1005, 1007 or 1009 sequence is dropped in a way a player keeps seeing.
- `3d78dee` (N-2) — sound.
- `b152d4b` (N-8) — sound for what it names; blank-looking lines and the pasted tab remain (NR-5, LOW).
- `0881415` (N-4) — sound: the incremental sum is correct on this schema; the removed line was dead; one midnight edge (NR-6).
- `5d86162` (C-12) — sound on the server and against the client's arrows; it quartered the real-time margin of two older tests (NR-4).
- `6237b20` (contract) — four of the six sentences exact, two partly wrong, row 1011 and `THIET-KE-P5` §4.9–§4.10 left stale (NR-3).
