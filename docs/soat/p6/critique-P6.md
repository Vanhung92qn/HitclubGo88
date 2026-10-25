# Critique of THIET-KE-P6-draft — the card-table frame and Tiến Lên Miền Nam

Read-only review. Nothing was built, run or edited. Read: the draft in full (1,519 lines); both recon files; `C:\SourceCode` at main `02cf588` (CLAUDE.md, ledger, gateway, pure rules, migrations, deploy scripts, P4/P5 designs, journal); the client files cited; the P5 review record; the eight old-system notes. Line numbers "l.N" are lines of the draft. Code facts marked **(d)** come from a delegated reading pass that I did not re-open line by line; everything else I opened myself. Numbers marked *derived* are arithmetic on the rules' constants, not measurements.

## Verdict

1. **Approve after changes.** No BLOCKER: from the design as written I could not construct a coin created, lost or paid twice, nor a frame that carries a hidden card. One hold and one settlement per game, the status compare-and-set inside the ledger transaction, round ids from a sequence, and the client's own `servers[]` switch for deploys are sound and match the ledger and the client.
2. Eleven MAJOR points must be settled in the document before code. Three concern two money rules the owner has not actually decided (chop payments; what a seat with nobody behind it is charged). Four are "when it goes wrong" paths that end in a void anyone can trigger, a frozen table, an unseen notice or a leak at the last hop.
3. Three are seams the parallel streams of §9 would each fill differently (seat registry, the frame/game interfaces, operations); one is capacity arithmetic that does not add up.
4. Three beliefs about the client do not hold as written: the crash notice is not readable; a lobby tab cannot coexist with a seat; a late `[4]` throws the player to the main lobby.
5. The owner's list can shrink from 34 items to 10. Build order: freeze three seams and run ten client probes first; put a real client at a real table with a thin slice before the slot and retire machinery.

## Findings

### P6-1 [MAJOR] "An actor that throws ⇒ void and refund" makes every reachable exception a way out of a losing game

**Where:** §5.2 l.538-540 and l.541-544; §3.1 l.211; §7 l.1194-1195; V20.

**Facts.** `Round.Play(state, seat, IReadOnlyList<int>)` and `Round.Pass` never throw: refusals are values **(d)**. A wrapper can still reach four throws today:
- `RoundState.HandOf(seat)` for a seat not dealt in (`Round.cs:115`): a viewer or a mid-game joiner asking for a view.
- `TimeoutMove` after the round finished (`Round.cs:275-278`): a stale clock.
- `new Card`, `CardSet.Of`, `Move.Play` built from client data **(d)**.
- Converting `cs` from JSON (strings, floats, nested arrays, 2^40). The design hands the game a raw `JsonObject` (l.448) and states no contract for bad bodies; the gateway drops only what it cannot decode.

**Scenario.** Stake 10,000, four seats. X is 40 cards down. X's second account sits in the fourth seat as a viewer and sends a frame that reaches one of those paths. As designed: fault ⇒ void ⇒ four holds refunded ⇒ X's 400,000 bill is gone. The seat that triggers it need not be in the game.

**Same class.**
- A fault after the settlement committed (for example while building `252`, see P6-13) closes the table with the "cancelled, refunded" text although money moved.
- The mailbox is bounded (256) and only `RoomCommand`, `Join`, `Leave` have an overflow rule (l.528). A dropped `ClockDue`, `Detached`, `Retire` or `Stop` leaves a turn that never ends, a seat that is never absent, or a host that never finishes retiring.
- One exception in `TableClock` or the heartbeat stops the host by design: every game on it is voided at once.

**Fix direction.**
- `Handle` and `Elapsed` are total: a body is validated before the rules see it, and a refusal is the only failure.
- An exception raised while handling a seat's command is that command's failure: state untouched (the rules are immutable, so swap state only on success), `cmd 1` to the sender, counted and alarmed; the game goes on. Only faults with no player input behind them close a table.
- The closing text depends on the phase: after the settlement's COMMIT it is never "refunded".
- Internal messages never share the bounded lane.
- `TableClock` catches per table; the supervised stop is for the loop itself dying.

**Five things end a game without a result:** host death, retire limit, full stop, table fault, closed brake. Only table fault is reachable by a player. The design should list all five with who can cause each.

**Cost later:** every fix is a hot fix on a void path. **Checked:** no wrapper exists yet, so this is the policy plus four real throw sites, not an exploit in merged code.

### P6-2 [MAJOR] "Ready" outlives the connection: a seat with nobody behind it is dealt in and billed a full "cóng"

**Where:** §5.10 l.862-863, l.875 ("Chủ bàn + mọi ghế đang sẵn sàng"), l.924; §5.11 l.944 (flags are replayed after a reconnect, so they persist); §5.6 l.718 (the hold checks the login is alive, and it is).

**Scenario.** Two seats, stake 1,000, hold 100,000.
1. B presses SẴN SÀNG. B's phone loses the network. The server notices at once on a close, or up to 40 s later on a half-open socket (keep-alive 20 s + 20 s **(d)**).
2. Inside the 30 s grace, owner A presses BẮT ĐẦU. The hold commits: B −100,000.
3. Every turn of B is `TimeoutMove`: pass when following, lowest single when leading (`Round.cs:272-280`).
4. B is not first seat (p = 1/2), never plays, and pays 26 cards plus 6 or 3 per two held. A sees B never answer and keeps 3♠ for last, doubling the count.
5. B's bill: about 26,000-35,000, 52,000+ with the 3♠ finish, 100,000 at worst (*derived*), for a game whose cards B's client never drew. G24 removes B afterwards.

**Why undecided.** The owner's decision covers leaving or disconnecting "giữa ván" (`NHAT-KY.md:219-220`). Being dealt in while absent is another case. R8 accepts one such game for an idle but connected player; nothing covers a seat with no socket.

**Fix direction.** A seat is ready only if the socket bound now sent `cmd 5`; unbinding clears it; the deal takes only bound seats. Nothing visible is lost: the client re-sends `cmd 5` after every `202` with auto-ready on and shows the button otherwise (TLFS:1470-1477), and a tab return while waiting already leaves the table (TLFS:519-521). The replay rule of l.865-869 then no longer replays the receiver's own flag; check that in probe S1.

**Checked:** tried the lost-`250` route of R2 instead. The gap is only the 0.25 s fade (`TableViewController.ts:375`, `runSceneImmediate` on a preloaded scene), so that route is small. The absent-ready route does not depend on it.

### P6-3 [MAJOR] "Chặt tính cuối ván" was approved by the owner; the rules that settle the money contain no chop payment at all

**Where:** §0 l.70; §1 l.103 ("đã chốt: chỉ tính cuối ván"); §5.14 l.1016 ("không `mX` (chặt tính cuối ván)"); §5.10 l.906.

**Facts.**
- `NHAT-KY.md:221` records the owner accepting the lead's proposal for recon question Q12, whose options were "Settle only at the end / pay each chop at once" (`recon-tlmn-sources.md:194`).
- `Settlement.cs` has no chop line: nine `SettlementReason` values, none for a chop. `RoundOutcome` carries final hands and the finishing play only, so `Settle` could not compute one **(d)**. My grep finds "chop" only in `Combination.cs`.
- `NHAT-KY.md:28-31` says "Người thua chỉ trả người thắng".

**Scenario.** Stake 1,000, four seats. A plays 2♥; B chops it with four of a kind; C wins; A ends with 3 cards, B with 5. As built: A pays 3,000, B pays 5,000, C gets 8,000 − 160 rake. B's chop earned nothing, and losing the 2♥ saved A the 6-card penalty. A player reading "chặt tính cuối ván" expects A to pay B 6,000 at the end.

**Why it is a P6 matter.** If the owner meant "paid at the end":
- `Settle` needs the move history.
- A non-winner can have a positive net, so `252`'s shape (l.907-908), the rake base and "rake at the winner's seat" change.
- The proof that no bill exceeds 100 stakes prices final hands; chop chains are not in it, and the hold constant rests on it.

**Fix:** one plain question (Q1 below). Until answered, replace the phrase with what the code does: "a chop moves no money; only what is left in hand at the end is billed". The client can display either answer (`251.fP.mX`, recon §5.6).

**Cost later:** hold constant, settlement, `252` contract, the load generator's money model and the e2e oracle redone, plus another money-path review round.

### P6-4 [MAJOR] A brake that closes has no way to open; a stranded hold spreads to other tables; one round that cannot be voided keeps the whole slot closed

**Where:** §5.6 l.718 (settle brake and void brake "ví bàn = hold"; hold step 3 checks main ≥ hold and nothing about the stack); §5.16 l.1055-1058; §7 l.1193.

**Fact.** One `player_table_stack` per player for all tables and games (`uq_account_owner`, `V002_ledger_foundation.sql:150`). Nothing requires the stack to be 0 before a hold credits it.

**Scenario.** Stake 1,000, hold 100,000.
1. stack_A = 100,000 is left behind by anything: a defect in one of the three transactions, a manual correction, the race of P6-15.
2. A sits with C. The hold makes stack_A 200,000.
3. C wins 7 cards. Settle brake: 200,000 ≠ 100,000 ⇒ nothing moves; the table stays in `Settling`.
4. C, who did nothing, has 100,000 held and cannot leave: the refusal makes the client reconnect (TLFS:540), the re-join waits behind the settle, times out at 5 s, and C is left on a blank table (the join reply is ignored in the table scene, `BaseFullScreenGameView.ts:158-160`).
5. The host is restarted. Recovery tries to void the round; the void's brake fails the same way; the count never reaches 0; the door never opens. The slot serves nobody and the next deploy hangs on it.

**Fix direction.**
- The hold admits a seat only if its locked stack is 0; otherwise that seat is refused like one that cannot cover, with an alarm.
- What the money needs at settle and void is `stack ≥ hold`. Equality is the reconciler's job, not a gate that punishes the other seats.
- A round a void cannot process goes to an explicit quarantined state: seats released, table closed, players told, excluded from the recovery loop, reconciler Error, resolved by an operator command.
- Take the reason out of the void's intent: two honest voiders with different reasons end in `IdempotencyConflictException` instead of `AlreadyApplied`.

**Cost later:** frozen money of uninvolved players and a slot that cannot start. The first two fixes are two lines now.

### P6-5 [MAJOR] Hidden cards are protected "by type" up to the actor's edge; the last hop identifies the recipient by an object reference

**Where:** §5.4 l.568-570; §5.2 l.531-533; §5.9 l.829-833, l.849; V1, V2.

**Facts (gateway, main).**
- Watches exist only for zone `MiniGame`, keyed by plugin name (`ZoneWatches.cs:6-21`). A Simms LogOut or kick tears down none **(d)**.
- At delivery the work loop sends whatever `TakeAsync` returns on that socket, with no comparison to the socket's current session **(d)**.
- A login may hold 16 sockets per process, and 16 more on the other colour; a second socket of the same login is neither kicked nor told **(d)**.

So "new socket wins", the silence window, the 64-frame bound and "the right player" are all P6's to build on a mechanism with no notion of a binding. The design's check (l.568) is about the seat, not about who is logged in on the socket when the bytes leave.

**Paths to pin.**
- Socket S is bound to seat 1 as A. The page logs A out and B in on the same socket. `Detached` is still in the mailbox. The next `250` for seat 1 goes into the seat's watch and S, now B's, takes it. A per-seat watch owned by the actor is not disposed by the logout.
- Frames pending in a seat's watch when the binding moves must die with the old binding, or the new socket gets an old `251` after its snapshot (the old system's "played twice", §3.2).
- Nothing in the design forbids a log line or exception text carrying card codes of a live round.

**V1's oracle** ("every integer 0…51 in any array", l.1209) misses a hand leaked in any other encoding (`CardSet` is a 52-bit mask, one number) and trips on small `uid`s in `lpi`.

**Fix direction.**
- One watch per binding (socket × seat), disposed on the work loop at Simms LogOut, kick or close, and by the actor at rebind.
- The work loop compares the socket's current Simms player with the frame's addressee before a private frame is sent.
- A second oracle that reads no field shapes, **non-interference**: replay a game with the cards seat X never sees permuted among the other hands and the undealt pack, keeping every played card, and demand byte-identical frames to X up to `252`.

**Cost later:** a leak is the one defect that cannot be refunded.

### P6-6 [MAJOR] After a host crash the player does not see what §7 and G15 promise

**Where:** §5.8 l.818-820; §5.16 l.1055-1061; §7 l.1185; G30-p; V22.

**The notice is shown in a scene being torn down.**
- First login after the crash is on the slot URL with the table scene current. `cmd 100` without `lr` starts `backToTableList` (TLFS:608, 283-306).
- The `cmd 1` toast is drawn (TLFS:790-792) and removed by the fade-out **(d)**: visible for the bundle-load time plus at most 0.45 s under a darkening screen. It is then marked delivered.
- Channels the code does show for 2.5 s: `[4,true,0,0,≠3,"text"]` received while the table scene is current (TLFS:536-544, shown at the table list by `TableViewController.ts:98-104`), or `cmd 1` on the lobby-URL login that follows (`TableViewController.ts:445`).

**The order is wrong.**
- The client's first retry is 0.5-2.5 s after the drop **(d)**; the container is back in about 2 s; recovery then needs 5-10 s by the design's own estimate, door closed.
- That login reads notices before recovery has written this player's. He lands on the table list with his balance short by 100 × stake and no word.
- If he clicks a cell, `313` step 3 returns `ri` to the dead table: "hệ thống bận". The refund and the notice row arrive seconds later; the notice waits for the next card-socket login.

**The herd is unmeasured.** Every table socket drops at once, with no 10 s drain window.
- Measured earlier **(d)**: 2,000 sockets after a kill p50 4.0 s; 20,000 after a switch p50 14 s at about 1,200 openings/s; one extra read per login saturated the 24-permit gate at 200 logins/s.
- The design adds two reads to every card LogIn and each returning player logs in twice. The kill drill's verdict (l.1156) has no time in it.

**Fix direction.**
- While the door is closed, a slot-path login of a player with an open seat on this slot is closed 1012 instead of answered, so his first `cmd 100` comes after his refund.
- Deliver the text as `[4,true,0,0,0,text]` right behind that `cmd 100`, and keep the row until a lobby-URL login has carried it too.
- Fold seat and notices into reads LogIn already makes; pace recovery against the login gate.

**Cost later:** G15-A is acceptable only if the player is told. P5's C-6 was this. **Not run:** traced by reading; probe S7 must run it.

### P6-7 [MAJOR] The database is "the truth of who sits where", but nobody is assigned to write it

**Where:** §4.1 l.286; §0 l.50 and T3 (the actor awaits the database "ở đúng hai chỗ"); §5.2 l.502-503, 525-527; §5.9 l.837-838; §5.8 l.798-799, l.813-815; §5.12.

**Undecided:** which component runs the seat INSERT/UPDATE, before or after the actor changes its memory, and what happens when the statement fails or is slow. Each answer breaks a sentence of the design:
- **The actor awaits it:** "a game in progress never waits for the database" (l.329) is false for any table that gets a join (G28-A sends joiners to tables in play), a leave in `Showing`, an absent-seat removal, a `106`, a balance re-read.
- **The socket's work loop writes first:** the actor cannot choose the seat index, and a join the actor then refuses needs a second write that can fail.
- **Memory first, write behind:** a row can stay open for a seat the actor no longer has.

**Scenario of the last.** Database down 20 s. B leaves a waiting table: `[4,true]`, seat gone in memory, `left_at` not written. `313` step 3 returns `ri` to that table for ever; JoinRoom with the real rid is refused; the garbage rule (l.814) asks whether the table is in memory (it is), not the seat. B cannot sit anywhere until the host restarts.

**Also:** the hold never checks the registry. "One table per account" is enforced where people sit, not where money is held.

**Fix direction.**
- Additions database-first, under a reservation the actor hands out without waiting.
- Removals memory-first, through a per-host at-least-once writer.
- The garbage rule keyed on the seat, applied by the owning host at LogIn and at `313`.
- The hold asserts an open `card_seat` row for every dealt seat.
- `313` step 3 checks the slot is alive, as l.813 does.

**Cost later:** this seam is shared by streams A, B and C of §9; each will assume a different answer.

### P6-8 [MAJOR] What the machine plays for an absent player decides how much he loses, and the owner was never shown the price

**Where:** §5.10 l.903-904, l.925; G24; T15.

**Facts.**
- The owner decided "giữ ghế, máy đánh hộ tới hết ván" (`NHAT-KY.md:219-220`), not what it plays. The policy is `TimeoutMove`.
- A seat that never plays pays 26 + 6 per red two + 3 per black two + bombs: about 31 stakes on average, about 57 when the winner goes out on a lone 3♠, 100 at most (*derived*). A present loser typically pays single digits.
- At a two-seat table the present player cannot lose unless he chooses to.
- Going absent never lowers one's own bill, so nobody gains by disconnecting. The harm falls on honest players with bad connections, and opponents can maximise it.
- G24's "5 s from the second absent turn" tells the table in public that the seat is on the machine.

**Not wrong; undecided and unsaid.** Question Q2. Without the owner the lead can: mark machine moves in the round record; count timeouts per seat state; put the price in the help page (G33); decide whether the shortened clock is worth the signal.

**Cost later:** one function, until P7's bots share the type.

### P6-9 [MAJOR] §5.1: several abstractions are TLMN's, and the description of the other games is wrong

**Where:** §5.1 l.426-494; §5.5 l.640; §1 l.101. Table in "The frame against the next card games". All client facts here are **(d)**.

- **There is no `Alone*` view family.** All eight Simms card games extend `BaseFullScreenGameView`; six share `BaseBettingGame`. Their lifecycle is not TLMN's: ready prompt `204`, server countdown (`607/708/754/800 {T}`), and the owner's start is `698`. `698` and `699` are literals shared by several games, so they are frame commands.
- **`RoundStep.Clock : ClockRequest?`** cannot say "keep the running clock" as distinct from "none", and has no scope. §5.10's absent policy needs the frame to know whose clock runs, while l.428 says the frame must not know turns. Let the request name its seat (or none) and the step say "this was a default move for seat s".
- **`Narration = Public | Private(seat)`:** Phỏm's draw is one frame to the drawer and a censored one to everyone else. Add "everyone except seat".
- **`Rules.HoldFor(stake)`:** Sâm, Phỏm and Binh depend on how many are dealt. The pure rule already takes players (`Settlement.cs:181`).
- **Result phase as a rule constant:** false already for TLMN's instant win (hard-coded +4,500 ms, l.915). Return it with `Finished`.
- **`DealRequest`** carries TLMN's "first round of the table?". Poker needs the button, Phỏm the previous owner or winner: give the game an opaque per-table memory. Likewise `card_round.opening boolean NOT NULL` is a TLMN rule in a frame table.
- **"Leave refused during a game"** must be per seat as the game says, not per table phase.
- **Money:** `hold NOT NULL`, `net ≥ −hold`, `Σ net + rake = 0` and "no live round ⇒ stack = 0" are hold-per-round. Liêng, Poker and Xì Tố are buy-in with booking (`315/316`), top-up and return on leave. Blackjack has a house counterparty and bets before the deal: say plainly it is outside this money model.
- **Over-general for a first game:** only `ITableFrames` "per client family". The slot machinery is the client's own and is needed.
- **From game #1:** leaving driver, lease, bet writer and narrator with Tài Xỉu is right. "`IZoneWatch` (mở cho zone Simms)" (l.1311) is not: its contract is a public stream per plugin with overflow ⇒ snapshot; P6 needs another (P6-5). The pause switch is listed as shared code that exists; it does not (P6-10).

**Cost later:** each item is an interface or schema change after two streams have coded against it.

### P6-10 [MAJOR] Operations: the switch the plan waits for does not exist; nobody can end a stuck table; the deploy changes more than one script

**Where:** §2.3 l.176-177; §5.16 l.1090-1092; V28; §9 ("Chờ: nút tạm dừng" in P6.2, P6.6, P6.9); §4.4 l.377-385.

**Pause.** No code on any branch and no design **(d)**: `NHAT-KY.md:126, 224`; findings C-2 "queued". P6 names it a dependency four times. Either P6 designs it or "deploy paused" has nothing to stand on. Also undecided: with starts refused (pause, retire, database down) the owner-idle rule (l.929) rotates ownership every 15 s, sending `203`, `202` and replays to all.

**No operator action is designed:** list stuck tables, void a round by hand, close a table, drain one slot. §7 twice says "the operator looks".

**Deploy.** Today's tooling assumes seconds of overlap **(d)**: `docker stop -t 90`; `verify-revision.sh:50` fails while two colours run; locks are held until the old colour exits. Undecided:
- **The script dies during its wait of up to 11 minutes** (it runs over SSH). The next `deploy` takes the still-retiring colour as "idle" and recreates it, voiding exactly the games the wait protected. The wait must be resumable from `card_host.state = 2`. A second deploy during a retirement is safe only while the first script still holds the lock.
- **`tables-switch` to a slot whose door is closed:** the door is a process flag, invisible to SQL and to `313`.
- **An urgent fix** must wait 10 minutes or void. Say which, and give the flag.
- **Old code keeps driving Tài Xỉu** and serving lobby sockets for up to 11 minutes after "deployed".
- **A Caddyfile change cuts every socket** 5 minutes after the reload **(d)**, and P6's own rollout changes it.
- **Backup and deploy must not overlap,** and the window is now about 8 times longer.

**Cost later:** P5's C-2 (one-way deploy, no pause, no runbook) again, with tables.

### P6-11 [MAJOR] Capacity: the hot row is held longer than assumed, it couples to Tài Xỉu, and the connection arithmetic leaves nothing

**Where:** §5.6 l.751-756; §5.18 l.1125, 1128, 1147-1150.

- **Hot-row hold time.** Every account, `house_rake` included, is locked before the callback (`PostgresLedger.cs:580-591`). The row is held across the round update, the seat rows, the record and the fsync. P1's ceiling of about 190-213 tx/s was for fixed postings **(d)**, so the 25 % and 50 % figures apply a ceiling measured on another transaction.
- **Coupling to Tài Xỉu.** While queued for `house_rake`, a settle already holds its seats' main rows. Tài Xỉu posts one bet batch at a time and locks its bettors' mains **(d)**. A bettor who is also seated makes the whole host's betting wait for that table. V25's "Tài Xỉu no worse" sees this only if the same accounts sit and bet; the plan does not say so.
- **"8 permits".** The pool also carries `OutboxWakeUp` and the readiness probe: 26 + 3 + 1 + 1 + bus sender 1 = 32 of 40 **(d)**. That leaves 8 with nothing for the heartbeat. Ledger posts do not pass the gate today (`PostgresLedger.cs:538`).
- **Heartbeat.** A heartbeat waiting for a pooled connection during a herd is "a keep-alive that depends on the work it protects". Give it its own connection, as the bus listener has.

**Fix:** measure the settle shape against `house_rake` in P6.2 on real PostgreSQL (100/200/400 per second, with lock waits), not in P6.8. If a per-slot rake account is needed, decide now: it is a new account kind, and §11.1 promises the ledger is touched once.

### P6-12 [MINOR] Any lobby login while seated pulls that tab into the table; the tab the player is looking at can be the dead one

**Where:** §5.7 l.780; V11; §5.9 l.829-833; §5.12 l.967; G27.

**Fact.** The lobby scene acts on `lr` in `cmd 100` by loading the table list and calling `joinRoom` (`LobbyViewController.ts:2179-2197`). `cmd 100` follows every Simms LogIn.

**Consequence.** A second tab opened while seated, or an old lobby tab that reconnects, joins the table and takes the seat. The first tab keeps a live socket that is no longer bound; its `253`/`254` are dropped without a word (l.846). If the player is looking at it, his turns run out.

**Fix direction.**
- A room command from an unbound socket of the seat's player ⇒ close that socket (1012). The client reconnects and takes the seat through the proven path. It triggers only on the player's own action, so no ping-pong.
- `[4]` from an unbound socket leaves the seat alone only when another socket of that player is bound.
- Rewrite l.780 and V11: a lobby tab cannot coexist with a seat.

### P6-13 [MINOR] `252.m = BalanceAfter` has no value for a seat that loses its whole hold

**Where:** §5.6 l.722; §5.7 l.766-767; §5.14 l.1017 ("`m` trên mọi dòng").

- Zero postings are dropped (`LedgerCommand.cs:71-74`). A seat with net = −100 × stake, the proven maximum, gets `hold + net = 0` on its main: no entry, no `BalanceAfter`, no source for its `m`.
- On a retry answered `AlreadyApplied` the callback does not run (`PostgresLedger.cs:558-576`); the numbers must be re-read.

**Fix:** write each seat's main balance after settlement into `card_round_seat` inside the callback, from the locked balance; build `252` from the rows on both paths.

### P6-14 [MINOR] Reconciliation and record: what is not checked

**Where:** §5.17 l.1096-1108; §5.5 l.646; §5.10 l.881-884.

- **No per-seat check of the hold or the void.** A hold that debits A's main twice and B's not at all passes every listed check, and A has paid B's hold. Add `CardRoundHoldsEachSeat` (and for voids), with ownership.
- **No completeness check:** the transactions with reference (3, round) are exactly one hold, plus one settle or one void by status.
- **`CardRoundRecordReplays` has no rules version.** The first change to G1-G14 makes the full pass flag history; during a rule-changing deploy the old colour settles under old rules while the worker replays under new. Store a rules version and a record-format version now.
- **A voided round keeps no trace of its deal.** Say so, and decide whether a hash of the deal is committed at the hold.
- **The deal is shuffled before the hold** and thrown away on a refusal (l.881-884). Harmless, but simpler after the hold commits.

### P6-15 [MINOR] The epoch "fence" is a plain read; give the hold a structural guard

**Where:** §5.16 l.1046-1050, l.1077; V8.

- `EXISTS (…card_host…)` under READ COMMITTED with no row lock is not a fence (`PostgresLedger.cs:539-541`). Game #1 says the same of its own **(d)**.
- For settle and void the status compare-and-set carries correctness. For the hold there is no earlier row: a fenced process's hold can commit after the fencer's sweep. The 15 s re-sweep (l.1077) heals it, but in a two-colour overlap it opens P6-4.

**Fix:** the hold takes `FOR SHARE` on its own `card_table` row and requires status 1; recovery and the reaper close an old epoch's tables first, then sweep rounds. The heartbeat row stays lock-free. Add to V8 the interleaving "fence commits between the hold's read and its COMMIT". Put `ready_at` (door open) on `card_host`.

### P6-16 [MINOR] Timing and frame-order traps

**Where:** §5.3 l.555; §5.11 l.954-958; §5.2 l.525-530; §5.10 l.912-913.

- **Silence against margin.** A `251` giving the turn to a seat inside its 2,000 ms silence arrives up to 2 s late; the 20 s bar then ends up to 1 s after the server's 21 s deadline, and the machine plays while the bar runs, which T15 forbids. Tab returns mid-game are routine. Add the remaining silence to that seat's deadline; size the silence from the measured gap (0.25 s).
- **Re-join failures end in a blank table.** Causes: the 5 s waiter behind a slow hold or settle, the JoinRoom budget (the client sends two per switch), a full mailbox. Rule: a re-join that cannot be served ⇒ close the socket, never `[3,false]`.
- **Removal after a game.** The client's own reason-3 exit is cancelled by any `202` (TLFS:1474) and by a reconnect **(d)**, and the design sends `202`s in `Showing`. Always send `[4,true,0,0,0,text]` at the removal itself. But a `[4]` reaching a client already at the table list throws it to the main lobby (`BaseFullScreenGameView.ts:126-128`): unbind first, send once, probe both orders.
- **Queue class of room frames is undecided.** Droppable loses a legitimate move behind a waiting JoinRoom; Ordered closes the socket at 16 **(d)**.

### P6-17 [MINOR] Abuse the design enables; evidence it does not keep

**Where:** §5.5 l.657-670; §5.13; G34 l.1485-1486; R15.

- **TLMN is the first way coins move between players.** No transfer exists in `backend/src` outside the test harness (`HarnessTransfer.cs:72`). Two accounts at a solo table move up to 100 stakes per game at 2 %. With 10,000,000 coins granted at sign-up, a main account can be fed from fresh sign-ups. Tolerable with lab coins, but it is a decision (Q9).
- **Evidence.** `card_round_seat` gives pair flows. `login_id` gives ip and device (`V003_identity.sql:123-126`) only until housekeeping deletes the login row (`IdentityHousekeeping.cs:70-76`). Copy what an investigation needs into the seat row at the hold, or the fix is a schema change later.
- **"No chat at anonymous tables"** is client-side only **(d)**: drop `102` on four-seat tables or accept it.
- **Bots:** `login_id NOT NULL` and `player_id REFERENCES identity.player` will not fit P7. Decide the shape now.
- **Limits:** no cap on open tables per host; pool ids start at 2,000,000,000 by convention, so add a CHECK on `card_table.id`.

### P6-18 [NOTE] Stale or inexact statements

- **Branches** (l.150, §2.3, §9): main is `02cf588`. Merged: `p5/review-fixes`, `-r2`, `p5/chaos-tools`, `p6/tlmn`. Unmerged: `p5/review-fixes-narrator` (the only one touching the gateway) and 7 commits of `-harness` **(d)**. `PlayerBudgets` is per process, opt-in and hangs on type-6 commands; frame types 3/4/5 have no budget, queue class or refusal today.
- **Owner decisions** (l.68-72): "no invites, no password tables or join by number, all 15 cells" are not in `NHAT-KY.md:217-223`; G29 and G34 ask two of them again **(d)**.
- **Signatures:** `MaximumLoss(stake, players)`; `Settle` returns bills and totals, not per-seat `(Net, RakePaid)`.
- **Citations:** F24 cites GPM:315-327 for the lobby reopen; that is the reconnect, the reopen is GPM:138-152. F28's gate is TLFS:646-648, not CUCP **(d)**.
- **Client patch list:** `VA-CLIENT.md:125-133` assigns "logout inside a game screen does not return to the lobby" to P6 **(d)**; §6 does not list it. A `[1,false]` on a slot socket leaves a frozen table (`onLoggedOut(){}`, `BaseFullScreenGameView.ts:189-191`).

## Suspicions (unproven)

- **Caddy:** static upstreams with `lb_policy first` when one container is stopped and its name does not resolve. The design flags it (R5); nothing in the repo tests it.
- **Half-open sockets:** "bound" can lag reality by up to 40 s. This weakens "deal only bound seats" and G24; the client's own 5 s ping could serve as liveness.
- **Stale move:** a `253` meant for an earlier trick applied after the turn comes round again. The window is tiny in TLMN; Liêng needed two locks (`lieng-may-cuoc` note). The protocol has no turn number.
- **Durable void notice:** whether `cmd 7 {t:3}` or the common popup survives the scene change. If it does, it beats a 2.5 s toast.
- **Finish timer:** `initUI` does not reset `_state`, and a timer armed before a reconnect can send LeaveRoom or auto-ready on the new socket before its `202` **(d)**. Combined with "`[4]` from an unbound socket", a player who asked to leave is told he left and keeps his seat.
- **False fence:** thread-pool starvation (the V16 burst) delaying heartbeats beyond 75 s. Add a heartbeat-lag metric.
- **Stalling:** two colluders pushing a game past the retire limit to get it voided. They would learn of the deploy from an account at a waiting table that receives G30-o.
- **Ledger volume:** hold plus settle is about 9 entries per two-seat game, about 39 M entries a day at 50 games/s. Not P6's, but the hold doubles it.

## Claims about the client I verified

| Claim | Where in the client | Verdict |
|---|---|---|
| F24: `joinRoom` switches server via `servers[]` and `sid` | GPM:94-134 | Holds. Comparison is loose `==`; unknown `sid` logs to console only. |
| F24: leaving reopens the lobby endpoint | GPM:138-152 | Holds, wrong citation. The slot socket stays open about 1 s after the leave starts **(d)**. |
| F9: `cmd 100` at any time; `lr` ⇒ join, neither ⇒ leave | TLFS:590-608 | Holds. No LeaveRoom sent, no text shown; a no-op while a bundle loads (TLFS:286). |
| F8: table wiped after every `[1,true]` | GPM:559-562, TLFS:491-510 **(d)** | Holds. `_state` and the finish timer are not reset. |
| F10: tab return, waiting ⇒ LeaveRoom, else reconnect | TLFS:519-521 | Holds. "Else" includes viewing and the whole result phase; "waiting" includes a READY player and the owner. |
| F19: LeaveRoom reply branches | TLFS:536-544; BFS:162-164 | Holds, all branches. `ok=false` never shows its text. |
| Unsolicited `[4,true,0,0,0,text]` mid-game (§5.12) | same; TVC:98-104 | Leaves at once; nothing shown at the table; a 2.5 s toast at the table list; `""` shows nothing; only the last of several texts is visible **(d)**. |
| The same `[4]` reaching the table list | BFS:126-128, GPM:709-719 | Not in the design: ejects to the main lobby with no text. |
| F15: `202` | TLFS:658-714 **(d)**, 1470-1477 | Holds. `cs` read only on own row; any `202` cancels the finish timer and a pending reason-3 exit. |
| F6: hidden cards never on the wire | TLFS:740, 706, 710, 753, 775, 907-910 **(d)** | Holds. Add `252.fP.dCs` to the list. |
| F17: 20 s bar, client does nothing at zero | TLFS:1256, 1266, 876 **(d)** | Holds. The first bar starts when the 13th card lands, 1.2-2 s after `250`. |
| F11, F16: `250` while playing ⇒ reconnect; two shapes of `252` | TLFS:739 **(d)**, 786-789, 993-1003 | Holds. |
| F21: frames dropped while switching scene | TVC:386-399, 375 | Holds in kind. The gap is the 0.25 s fade on a preloaded scene, not a scene load. |
| F23, F25: `ri`; JoinRoom reply | TVC:418-443 **(d)**, 496-507; BFS:158-160 | Holds. |
| F26: reload, lobby acts on `lr` | LVC:2179-2197 | Holds, for any lobby login, not only a reload (P6-12). |
| F13, F14: ready and start | TLFS:614-633, 1184, 1226-1228, 1433 **(d)** | Holds. |
| §5.8: notice as `cmd 1` right after `cmd 100` | TLFS:790-792; fade and bundle code **(d)** | Does not hold as a readable notice (P6-6). |
| F28: chat gate at 20,000 | TLFS:646-648 **(d)** | Holds; not in CUCP as cited. |
| F22: 15 cells, 16th throws, `313` overlay has no timeout | TLV:411, 244-245; TIV:148-156 **(d)** | Holds. |
| Reconnect policy | GNRH:116-131, 79-87 **(d)** | One fast retry at 0.5-2.5 s (visible tab only), then every 10 s up to 100 times, same URL, never the lobby URL. |
| Two tabs | GNH:116-130 **(d)** | Nothing client-side prevents it. |

## The frame against the next card games

All rows from a delegated reading of the bundles **(d)**. Ba Cây has no code in this client (only a constant); Chắn, Xì Hoàng Gia and Poker AOF are on another protocol stack.

| Game | Verdict | Reason |
|---|---|---|
| Sâm (gid 2) | Fits, small bends | Declare window: `Handle` from every dealt seat under one table clock; an accepted command that keeps the running clock; hold depends on dealt count ("đền"); 5 seats. |
| Phỏm (8) | Bends | The draw needs "one frame to the actor, a censored one to the rest"; several commands per turn under one clock; the deal needs the previous owner; `Begin()` must be able to finish at once. |
| Mậu Binh (4) | Bends | Simultaneous; `Handle` from any seat repeatedly, sometimes with no narration; the client auto-submits about 1 s before the deadline; result length varies; start is countdown + `204` + `698`. |
| Liêng (5) | Money model breaks, rest bends | Hold is a player-chosen buy-in that persists across rounds: booking, top-up, return on leave; side pots; a command from any seat at any time. |
| Poker (6) | Money model breaks, rest bends | As Liêng, plus dealer button across rounds, staged public cards, split pots. |
| Xì Tố (7) | Money model breaks, rest bends | As Liêng, plus a simultaneous reveal phase and staged up-cards. |
| Blackjack (13) | Breaks | House counterparty, so `Σ net + rake = 0` over seats is false; bets precede the deal; money moves several times a round; side bets on another seat; no owner or ready. |

## Owner decisions

**The short list (10).**

| # | Question | Recommended default | Consequence in one sentence | Cost to change later |
|---|---|---|---|---|
| Q1 | When a 2 or a bomb is chopped, does the chopped player pay the chopper? | No chop money in the first release, said in the help page | Chopping wins the trick only; today no money moves for it. | High: settlement, hold proof, `252`, another money review. |
| Q2 | A player absent for a game: what he is charged, and is a seat with no connection dealt in? | Machine passes or leads its lowest card; a seat with no live connection is not dealt | A player who drops mid-game loses about 30 stakes for that game (up to 100) instead of a few. | Low until P7. |
| Q3 | Server dies mid-game, or an upgrade overruns 10 minutes (G15, G17) | Cancel and refund | The player who was losing escapes, the one winning loses the win; every upgrade sends seated players back to the table list once. | High for "resume": a route step and a review area. |
| Q4 | The 14 rule defaults G1-G14 | Accept as one bundle | They fix the worst bill at 100 stakes; G2/G6 (3♠ doubling) and G11 (opening round) move the most. | Medium: each is one place, but the maximum must be re-proved. |
| Q5 | Not enough for the next game (G21) | Leaves when the result screen ends | No way to top up inside a table. | Low. |
| Q6 | Idle rules as one package (G22-G25) | As proposed | Owner silent 15 s passes the role; not ready 60 s leaves; a game played entirely by the machine leaves. | Low (numbers). |
| Q7 | "Báo quây" promises a reward the server never pays (G31) | Patch the text | Otherwise a promise of money stays on screen. | Low; one client patch. |
| Q8 | Stakes served (G34) | All 15 cells | A new account (10,000,000) can sit up to the 100,000 cell. | Low. |
| Q9 | Coins can move between accounts by losing on purpose, at 2 % | Accept for lab coins, record flows | Sign-up coins can be funnelled into one account. | Medium once coins have value. |
| Q10 | Help page text (G33) | Agent drafts, owner approves | It must state the 2 % rake, 20 s, the machine's play and Q1. | Low. |

**G1-G34.**

| Item | Whose | Note |
|---|---|---|
| G1-G14 | Owner's | One bundle (Q4). |
| G15 | Owner's | Q3. |
| G16 | Lead's | B is not available yet; report. |
| G17 | Lead's | Report inside Q3. |
| G18 | Lead's | Report. |
| G19 | Lead's | Report once: the lobby balance drops by 100 × stake during each game. |
| G20 | Lead's | |
| G21 | Owner's | Q5. |
| G22-G24 | Owner's | Q6; G24 also Q2. |
| G25 | Lead's | |
| G26 | Lead's | Configuration. |
| G27 | Lead's | Rewrite; see P6-12. |
| G28 | Lead's | Report. |
| G29 | Lead's | |
| G30 | Drop as a question | Appendix the owner may edit. |
| G31 | Owner's | Q7. |
| G32 | Lead's | |
| G33 | Owner's for the text only | Q10. |
| G34 | Owner's | Q8. |

**Missing from §12:** Q1, Q2 (the not-dealt part) and Q9.

## Build order and parallelism

**First, before any stream starts.**
- **Client probes with a stub (P6.0), extended to ten.** S1-S6 as planned, plus:
  - S7: host killed mid-game: what the page shows, in which scene, for how long.
  - S8: unsolicited `[4,true,0,0,0,text]` mid-game, and the same frame arriving at the table list.
  - S9: reason 3 with a reconnect or a `202` in the result phase.
  - S10: a second tab opened while seated.
- **Freeze three seams on paper:**
  - the store's contract (hold, settle, void, and the seat protocol of P6-7);
  - `ITableGame` / `ITableRound` after P6-9;
  - the gateway's room dispatch and the per-binding watch with its identity check (P6-5).

**Then in parallel, as §9 has it,** with these corrections:
- **A (money, one writer):** add the settle-shape benchmark and the pause flag to P6.2. Do not wait for a pause migration that does not exist.
- **B (gateway):** blocked only by `p5/review-fixes-narrator`; merge it first or build on it.
- **C (frame, then TLMN):** no actor step is assigned against the real store. V6 and V9 need actor plus store on PostgreSQL; name that step.
- **D (contract, e2e):** as planned.

**Smallest slice that puts a real client at a real table.**
- One colour; `servers[]` with one entry whose endpoint is the lobby URL itself, so the client's switch path runs with no Caddy change.
- `313` for one stake; two-seat tables; hold, settle, void, and start-up recovery only.
- No retire, reaper, `308`, chat, viewers or owner rotation.
- Two browsers play two games and leave. Do it right after P6.4, not at P6.7.

## Checks the design lacks

- **Totality fuzz:** millions of arbitrary bodies and commands, out of turn, from viewers and from unbound sockets, against a live actor. Demand 0 faults and unchanged state. Mutation: remove one validation.
- **Non-interference oracle** (P6-5), and V1 interleavings: logout and login as another account on the same socket mid-game; kick; rebind with frames pending; both colours.
- **Real-client crash drill:** two browsers mid-game, kill the staging host. Each page shows the cancel text for at least 2 s, the balance is back, a click seats it. Same for a retire-limit void and a table fault.
- **Kill drill under load, with times:** kill to all voids committed; p95 back at the table list; first new deal; gate wait; notices seen as frames, not only marked.
- **Mixed load:** the same accounts seated and betting Tài Xỉu; bet-confirm p99 with and without tables.
- **Stranded hold:** stack ≠ 0 at the hold ⇒ seat refused. Mutation: remove the check ⇒ the settle brake closes.
- **Unvoidable round:** the door still opens; the round is quarantined; reconciler Error.
- **Reconciler mutations:** hold debits the wrong main; a fourth transaction on a round; a rules-version change.
- **Seat-registry chaos:** fail each seat statement (join, leave, removal, table close). Afterwards no open row without a seat in memory, none the other way, and the player can sit elsewhere within a bound.
- **Fence interleaving:** the fence commits between the hold's read and its COMMIT; the orphan is voided within one reaper pass.
- **Deploy drills:** script killed mid-wait then re-run; a second deploy during retirement; switch back; switch to a slot with its door closed; a changed Caddyfile.
- **Four-seat real client:** three browsers (two play, one views), owner leaves in the result phase, reason 3, anonymity reveal. V12 is two-seat only.
- **Bar against machine:** e2e measures bar-at-zero against the `251` of a timeout, including after a mid-game reconnect.
- **End of soak:** open tables 0, open seat rows 0, all stacks 0, mailboxes empty.
- **Mutations I would add:** private frame sent without the session check; `ClockDue` dropped on a full mailbox; "refunded" text after a committed settle; `left_at` write skipped; reason left in the void's intent; an unbound seat dealt in.
